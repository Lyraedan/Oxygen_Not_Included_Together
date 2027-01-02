using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.Codecs.Building;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.OxySync.OxyRecon.Codecs;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Building
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("Buildings")]
	[SyncPriority(250)]
	public class BuildingLifecycleSyncer : NetworkBehaviour
	{
		private const float RebuildDelay = 0.05f;
		private const float DeltaFlushDelay = 0.1f;
		private const float HostSweepInterval = 60f;
		private const float PresenceManifestInterval = 30f;
		private const float ClientRequestRetryInterval = 2f;
		private const int MaxDeltaBlobBytes = 800;
		private const int MaxSnapshotBlobBytes = 800;
		private const int MaxManifestBlobBytes = 800;

		public static BuildingLifecycleSyncer Instance { get; private set; }
		public static bool IsApplyingLifecycle { get; internal set; }

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private readonly Dictionary<BuildingLifecycleKey, BuildingLifecycleRecord> _authoritative =
			new Dictionary<BuildingLifecycleKey, BuildingLifecycleRecord>();
		private readonly Dictionary<BuildingLifecycleKey, BuildingLifecycleOp> _pendingOps =
			new Dictionary<BuildingLifecycleKey, BuildingLifecycleOp>();

		private sealed class HostFacadeOverride
		{
			public GameObject Object;
			public string FacadeId;
		}

		private readonly HashSet<GameObject> _dirtyObjects = new HashSet<GameObject>();
		private readonly HashSet<BuildingLifecycleKey> _removedKeys = new HashSet<BuildingLifecycleKey>();
		private readonly Dictionary<BuildingLifecycleKey, HostFacadeOverride> _logicalFacades =
			new Dictionary<BuildingLifecycleKey, HostFacadeOverride>();

		private BuildingPresenceDomain _domain;
		private ChunkReconciliationEngine<BuildingLifecycleKey, BuildingLifecycleRecord> _engine;

		private PlayerJoinReconciler _joinReconciler;
		private bool _hostInitialized;
		private bool _dirty;
		private bool _forceWorldManifest;
		private float _lastRebuildTime;
		private float _lastSweepTime;
		private float _pendingSince = -1f;
		private float _nextPresenceManifestTime;
		private int _revision;
		private int _appliedRevision = -1;
		private int _nextChunkSnapshotId = 1;

		private bool _hasReceivedWorldManifest;
		private bool _wasClientInSession;
		private float _requestRetryTimer;
		private byte[] _pendingWorldManifestBlob;
		private float _fogRevealTimer;
		private readonly List<long> _revealedChunkKeys = new List<long>();

		public override void OnSpawn()
		{
			NetId = nameof(BuildingLifecycleSyncer).GetHashCode();
			InterestGroup = -1;
			base.OnSpawn();

			Instance = this;
			SyncInterval = 0.1f;
			_hostInitialized = false;
			_dirty = true;
			_forceWorldManifest = true;
			_nextPresenceManifestTime = 0f;
			_appliedRevision = -1;
			_hasReceivedWorldManifest = false;
			_wasClientInSession = false;
			_pendingWorldManifestBlob = null;
			_fogRevealTimer = 0f;
			_revealedChunkKeys.Clear();
			_authoritative.Clear();
			_pendingOps.Clear();
			_dirtyObjects.Clear();
			_removedKeys.Clear();
			_logicalFacades.Clear();
			BuildingLifecycleApplier.PrepareWorldTracking();
			_domain = new BuildingPresenceDomain();
			_engine = new ChunkReconciliationEngine<BuildingLifecycleKey, BuildingLifecycleRecord>(_domain);
			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			InterestGroupManager.OnPlayerSubscribed += HandlePlayerSubscribed;
		}

		public override void OnCleanUp()
		{
			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			if (Instance == this)
				Instance = null;

			_authoritative.Clear();
			_pendingOps.Clear();
			_dirtyObjects.Clear();
			_removedKeys.Clear();
			_logicalFacades.Clear();
			_pendingWorldManifestBlob = null;
			_revealedChunkKeys.Clear();
			_engine?.ResetClientState();
			_engine?.ResetHostState();
			_joinReconciler.Reset();
			BuildingLifecycleApplier.ResetTracking();
			base.OnCleanUp();
		}

		public static void RegisterNetId(GameObject parent = null)
		{
			if (parent == null && Game.Instance != null)
				parent = Game.Instance.gameObject;
			if (parent == null)
				return;

			if (Instance == null)
			{
				if (!parent.TryGetComponent<BuildingLifecycleSyncer>(out var existing) || existing == null)
					existing = parent.AddComponent<BuildingLifecycleSyncer>();
				Instance = existing;
			}
			Instance.NetId = nameof(BuildingLifecycleSyncer).GetHashCode();
		}

		public static void MarkDirty()
		{
			if (Instance != null)
				Instance._dirty = true;
		}

		public static void NotifyObjectRegistered(GameObject go)
		{
			var instance = Instance;
			if (instance == null || go == null)
				return;
			if (instance.isServer)
				instance._dirtyObjects.Add(go);
		}

		internal static void NotifyObjectUnregistered(BuildingLifecycleKey key)
		{
			var instance = Instance;
			if (instance == null)
				return;
			if (instance.isServer)
				instance._removedKeys.Add(key);
		}

		public static void NotifyObjectChanged(GameObject go)
		{
			var instance = Instance;
			if (instance == null || go == null)
				return;
			if (instance.isServer)
				instance._dirtyObjects.Add(go);
		}

		internal static string ResolveLogicalFacade(string capturedFacade, string requestedFacade)
		{
			return BuildingLifecycleReconciler.NormalizeFacade(requestedFacade ?? capturedFacade);
		}

		internal static void NotifyFacadeChanged(GameObject go, string facadeId = null)
		{
			var instance = Instance;
			if (instance == null || go == null || IsApplyingLifecycle)
				return;
			if (!instance.isServer || !instance.inSession || !instance._hostInitialized)
				return;
			if (!BuildingLifecycleApplier.TryCaptureRecord(go, out var record))
				return;

			string logicalFacade = ResolveLogicalFacade(record.FacadeId, facadeId);
			instance._logicalFacades[record.Key] = new HostFacadeOverride
			{
				Object = go,
				FacadeId = logicalFacade,
			};
			record.FacadeId = logicalFacade;
			instance.ApplyHostRecordChange(record);
		}

		private void ApplyLogicalFacade(BuildingLifecycleRecord record, GameObject go)
		{
			if (record == null || go == null)
				return;
			if (!_logicalFacades.TryGetValue(record.Key, out var entry))
				return;
			if (entry == null || entry.Object != go)
			{
				_logicalFacades.Remove(record.Key);
				return;
			}
			record.FacadeId = entry.FacadeId;
		}

		private void RemoveLogicalFacadeIfUnused(BuildingLifecycleKey key)
		{
			if (!_logicalFacades.TryGetValue(key, out var entry))
				return;
			if (entry != null && entry.Object != null
				&& BuildingLifecycleApplier.TryFindLocalObject(key, out var current)
				&& current == entry.Object)
				return;
			_logicalFacades.Remove(key);
		}

		internal void RefreshClientPresenceForKeys(IEnumerable<BuildingLifecycleKey> keys)
		{
			// Local presence is captured by BuildingPresenceDomain from the applier's tracked registry.
		}

		private void Update()
		{
			using var _ = Profiler.Scope();

			if (Game.Instance == null || !Game.Instance.isSpawned || Grid.WidthInCells == 0)
				return;

			if (isServer)
			{
				UpdateHost();
				return;
			}

			if (isClient)
			{
				UpdateClient();
				return;
			}

			if (_wasClientInSession)
			{
				_wasClientInSession = false;
				_hasReceivedWorldManifest = false;
			}
		}

		private void UpdateHost()
		{
			if (!inSession)
			{
				_joinReconciler.Poll();
				return;
			}

			bool joined = _joinReconciler.Poll();
			if (joined)
				_forceWorldManifest = true;

			float now = Time.unscaledTime;
			if (!_hostInitialized)
			{
				_hostInitialized = true;
				_lastRebuildTime = now;
				_lastSweepTime = now;
				FullHostSync();
				_dirty = false;
				_forceWorldManifest = true;
			}
			else if (now - _lastRebuildTime >= RebuildDelay)
			{
				bool fullSync = _dirty;
				bool sweepDue = now - _lastSweepTime >= HostSweepInterval;
				if (fullSync || sweepDue)
				{
					_dirty = false;
					_lastRebuildTime = now;
					_lastSweepTime = now;
					FullHostSync();
				}
				else if (_dirtyObjects.Count > 0 || _removedKeys.Count > 0)
				{
					_lastRebuildTime = now;
					ProcessHostDirty();
				}
			}

			if (_pendingOps.Count > 0 && _pendingSince < 0f)
				_pendingSince = now;
			if (_pendingOps.Count > 0 && _pendingSince >= 0f && now - _pendingSince >= DeltaFlushDelay)
				SendPendingDelta();

			if (_forceWorldManifest || now >= _nextPresenceManifestTime)
				PublishWorldManifest();
		}

		private void FullHostSync()
		{
			using var _ = Profiler.Scope();

			var next = new Dictionary<BuildingLifecycleKey, BuildingLifecycleRecord>();
			var localObjects = BuildingLifecycleApplier.CaptureLocalMap();
			foreach (var kvp in localObjects)
			{
				if (!BuildingLifecycleApplier.TryCaptureRecord(kvp.Value, out var record) || record == null)
					continue;
				ApplyLogicalFacade(record, kvp.Value);
				next[record.Key] = record;
			}

			var removed = new List<BuildingLifecycleKey>();
			foreach (var existing in _authoritative)
			{
				if (!next.ContainsKey(existing.Key))
					removed.Add(existing.Key);
			}
			for (int i = 0; i < removed.Count; i++)
			{
				var key = removed[i];
				_authoritative.Remove(key);
				_engine.RemoveHostRecord(key);
				RemoveLogicalFacadeIfUnused(key);
				QueueOp(BuildingLifecycleOp.Remove(key));
			}

			foreach (var kvp in next)
			{
				if (!_authoritative.TryGetValue(kvp.Key, out var previous))
				{
					_authoritative[kvp.Key] = kvp.Value;
					QueueOp(BuildingLifecycleOp.Upsert(kvp.Value));
				}
				else if (BuildingLifecycleReconciler.NeedsHostOp(previous, kvp.Value))
				{
					_authoritative[kvp.Key] = kvp.Value;
					QueueOp(BuildingLifecycleOp.Upsert(kvp.Value));
				}
				else
				{
					_authoritative[kvp.Key] = kvp.Value;
				}
			}
			_engine.RebuildHostRecords(new List<BuildingLifecycleRecord>(_authoritative.Values));
			_dirtyObjects.Clear();
			_removedKeys.Clear();
		}

		private void ProcessHostDirty()
		{
			using var _ = Profiler.Scope();

			if (_removedKeys.Count > 0)
			{
				foreach (var key in _removedKeys)
				{
					if (_authoritative.Remove(key))
					{
						_engine.RemoveHostRecord(key);
						RemoveLogicalFacadeIfUnused(key);
						QueueOp(BuildingLifecycleOp.Remove(key));
					}
				}
				_removedKeys.Clear();
			}

			if (_dirtyObjects.Count > 0)
			{
				foreach (var go in _dirtyObjects)
				{
					if (go == null)
						continue;
					if (!BuildingLifecycleApplier.TryCaptureRecord(go, out var record))
						continue;
					ApplyLogicalFacade(record, go);
					ApplyHostRecordChange(record);
				}
				_dirtyObjects.Clear();
			}
		}

		private void ApplyHostRecordChange(BuildingLifecycleRecord record)
		{
			if (!_authoritative.TryGetValue(record.Key, out var previous))
			{
				_authoritative[record.Key] = record;
				_engine.UpsertHostRecord(record);
				QueueOp(BuildingLifecycleOp.Upsert(record));
				return;
			}

			if (BuildingLifecycleReconciler.NeedsHostOp(previous, record))
			{
				_authoritative[record.Key] = record;
				_engine.UpsertHostRecord(record);
				QueueOp(BuildingLifecycleOp.Upsert(record));
				return;
			}

			_authoritative[record.Key] = record;
			_engine.UpsertHostRecord(record);
		}

		private void QueueOp(BuildingLifecycleOp op)
		{
			if (op?.Record == null)
				return;
			_pendingOps[op.Record.Key] = op;
		}

		private void SendPendingDelta()
		{
			if (_pendingOps.Count == 0)
				return;

			var ops = new List<BuildingLifecycleOp>(_pendingOps.Values);
			_pendingOps.Clear();
			_pendingSince = -1f;

			var batch = new List<BuildingLifecycleOp>();
			for (int i = 0; i < ops.Count; i++)
			{
				var op = ops[i];
				batch.Add(op);
				if (batch.Count > 1 && EncodeDeltaBatch(batch).Length > MaxDeltaBlobBytes)
				{
					batch.RemoveAt(batch.Count - 1);
					SendDeltaBatch(batch);
					batch.Clear();
					batch.Add(op);
				}
			}
			if (batch.Count > 0)
				SendDeltaBatch(batch);
		}

		private byte[] EncodeDeltaBatch(List<BuildingLifecycleOp> ops)
		{
			var delta = new BuildingLifecycleDelta { Revision = _revision + 1 };
			delta.Ops.AddRange(ops);
			return BuildingLifecycleDeltaCodec.Instance.Encode(delta);
		}

		private void SendDeltaBatch(List<BuildingLifecycleOp> ops)
		{
			var delta = new BuildingLifecycleDelta { Revision = ++_revision };
			delta.Ops.AddRange(ops);
			byte[] blob = BuildingLifecycleDeltaCodec.Instance.Encode(delta);
			CallClientRpc(nameof(RpcApplyDelta), blob);
		}

		private void PublishWorldManifest()
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.IsHost || _engine == null || !_hostInitialized)
				return;

			_worldManifestBlob = _engine.BuildWorldManifestBlob();
			MarkSyncVarAsDirty(WorldManifestHash);
			_forceWorldManifest = false;
			_nextPresenceManifestTime = Time.unscaledTime + PresenceManifestInterval;
		}

		private void UpdateClient()
		{
			if (!inSession)
			{
				if (_wasClientInSession)
				{
					_wasClientInSession = false;
					_hasReceivedWorldManifest = false;
					_pendingWorldManifestBlob = null;
				}
				return;
			}

			if (!_wasClientInSession)
			{
				_wasClientInSession = true;
				_hasReceivedWorldManifest = false;
				_pendingWorldManifestBlob = null;
				_requestRetryTimer = 0f;
				_fogRevealTimer = 0f;
				_revealedChunkKeys.Clear();
				_engine.ResetClientState();
			}

			_engine.Prune(Time.unscaledTime);

			if (_pendingWorldManifestBlob != null)
			{
				byte[] blob = _pendingWorldManifestBlob;
				_pendingWorldManifestBlob = null;
				var mismatches = new List<int>();
				if (!_engine.ProcessWorldManifestBlob(blob, mismatches))
				{
					DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed world manifest.");
					_hasReceivedWorldManifest = false;
				}
				else if (mismatches.Count > 0)
				{
					mismatches.Sort();
					CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, mismatches);
				}
			}

			float dt = Time.unscaledDeltaTime;
			_fogRevealTimer += dt;
			if (_fogRevealTimer >= 0.25f)
			{
				_fogRevealTimer = 0f;
				_engine.CollectRevealedSuppressedChunks(_revealedChunkKeys);
				if (_revealedChunkKeys.Count > 0)
				{
					var requests = new List<long>(_revealedChunkKeys);
					_revealedChunkKeys.Clear();
					_engine.Monitor.MarkSnapshotsRequested(requests);
					CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, requests);
				}
			}

			_requestRetryTimer += dt;
			if (!_hasReceivedWorldManifest && _requestRetryTimer >= ClientRequestRetryInterval)
			{
				_requestRetryTimer = 0f;
				CallCommand(nameof(CmdRequestWorldManifest));
			}
		}

		private void OnWorldManifestChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;
			if (newValue == null || newValue.Length == 0)
				return;
			_pendingWorldManifestBlob = newValue;
			_hasReceivedWorldManifest = true;
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcRegionManifests(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;

			var mismatches = new List<long>();
			if (!_engine.AccumulateRegionManifestBlob(blob, mismatches))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed region manifest.");
				return;
			}
			if (mismatches.Count > 0)
			{
				mismatches.Sort();
				CallCommand(nameof(CmdRequestChunkManifests), MultiplayerSession.LocalUserID, mismatches);
			}
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkManifests(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;

			var mismatches = new List<long>();
			if (!_engine.AccumulateChunkManifestBlob(blob, mismatches))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed chunk manifest.");
				return;
			}
			if (mismatches.Count > 0)
			{
				mismatches.Sort();
				_engine.Monitor.MarkSnapshotsRequested(mismatches);
				CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, mismatches);
			}
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkSnapshotPart(long chunkKeyValue, int snapshotId, int revision, bool isLast, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;

			try
			{
				if (!_engine.AccumulateChunkSnapshotPart(chunkKeyValue, snapshotId, revision, isLast, blob))
					DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed chunk snapshot part.");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] Chunk snapshot apply failed: {ex}");
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcApplyDelta(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			if (!BuildingLifecycleDeltaCodec.Instance.TryDecode(blob, out var delta))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed delta blob.");
				return;
			}
			if (delta.Revision <= _appliedRevision)
				return;

			ApplyGuarded(() => BuildingLifecycleApplier.ApplyDelta(delta));
			_appliedRevision = delta.Revision;
			_engine?.RefreshLocalPresence();
		}

		private static void ApplyGuarded(System.Action action)
		{
			bool previous = IsApplyingLifecycle;
			IsApplyingLifecycle = true;
			try
			{
				action?.Invoke();
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] Apply failed: {ex}");
			}
			finally
			{
				IsApplyingLifecycle = previous;
			}
		}

		private static void HandlePlayerSubscribed(ulong playerId, int groupId)
		{
			var instance = Instance;
			if (instance == null)
				return;
			instance.OnPlayerSubscribedToGroup(playerId, groupId);
		}

		private void OnPlayerSubscribedToGroup(ulong playerId, int groupId)
		{
			if (!isServer || !inSession)
				return;
			if (!ReconChunkKey.TryDecodeGroupId(groupId, out var chunk))
				return;
			SendChunkSnapshotToPlayer(playerId, chunk);
		}

		private void SendChunkSnapshotToPlayer(ulong playerId, ReconChunkKey chunk)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !_hostInitialized || playerId == MultiplayerSession.HostUserID)
				return;

			int snapshotId = _nextChunkSnapshotId++;
			if (_nextChunkSnapshotId <= 0)
				_nextChunkSnapshotId = 1;

			var packets = _engine.BuildChunkSnapshotPackets(chunk, MaxSnapshotBlobBytes, playerId);
			for (int i = 0; i < packets.Count; i++)
			{
				var packet = packets[i];
				CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart),
					chunk.ToLong(), snapshotId, packet.Revision, packet.IsLast, packet.Payload);
			}
		}

		public static void RequestPlaceBuilding(
			string prefabId,
			int cell,
			Orientation orientation,
			List<string> materialTags,
			string facadeId,
			PrioritySetting priority,
			bool instantBuild)
		{
			if (Instance == null)
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Cannot request build, syncer missing.");
				return;
			}
			Instance.CallCommand(
				nameof(CmdPlaceBuilding),
				MultiplayerSession.LocalUserID,
				prefabId ?? string.Empty,
				cell,
				(int)orientation,
				materialTags ?? new List<string>(),
				facadeId ?? "DEFAULT_FACADE",
				(int)priority.priority_class,
				priority.priority_value,
				instantBuild,
				PlanningOrderOwnership.ResolvePlayerColor(MultiplayerSession.LocalUserID));
		}

		public static void RequestPlaceUtilityPath(
			string prefabId,
			ulong[] pathChunks,
			List<string> materialTags,
			string facadeId,
			PrioritySetting priority,
			bool instantBuild)
		{
			if (Instance == null)
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Cannot request utility build, syncer missing.");
				return;
			}
			Instance.CallCommand(
				nameof(CmdPlaceUtilityPath),
				MultiplayerSession.LocalUserID,
				prefabId ?? string.Empty,
				pathChunks ?? Array.Empty<ulong>(),
				materialTags ?? new List<string>(),
				facadeId ?? string.Empty,
				(int)priority.priority_class,
				priority.priority_value,
				instantBuild,
				PlanningOrderOwnership.ResolvePlayerColor(MultiplayerSession.LocalUserID));
		}

		internal static bool RequestAutoPlumb(global::Building building, AutoPlumberOperation operation)
		{
			var instance = Instance;
			if (instance == null)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleSyncer] RequestAutoPlumb failed: syncer missing for op={operation}");
				return false;
			}
			if (building == null)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleSyncer] RequestAutoPlumb failed: building missing for op={operation}");
				return false;
			}

			var identity = building.GetComponent<NetworkIdentity>();
			if (identity != null && identity.NetId == 0)
				identity.RegisterIdentity();
			int netId = identity != null ? identity.NetId : 0;

			bool hasKey = BuildingLifecycleApplier.TryGetKey(building.gameObject, out var key);
			if (netId == 0 && !hasKey)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleSyncer] RequestAutoPlumb failed: no NetId or lifecycle key for {building.name} op={operation}");
				return false;
			}

			instance.CallCommand(
				nameof(CmdAutoPlumb),
				MultiplayerSession.LocalUserID,
				netId,
				hasKey ? key.WorldId : -1,
				hasKey ? key.Cell : -1,
				hasKey ? key.Layer : -1,
				(int)operation);
			DebugConsole.Log($"[BuildingLifecycleSyncer] RequestAutoPlumb sent: netId={netId} key={(hasKey ? key.Cell.ToString() : "none")} op={operation} building={building.name}");
			return true;
		}

		public static void RequestDeconstructCell(int cell)
		{
			Instance?.CallCommand(nameof(CmdDeconstructCell), cell);
		}

		internal static void RequestQueueDeconstruct(BuildingLifecycleKey key)
		{
			Instance?.CallCommand(nameof(CmdQueueDeconstruct), key.WorldId, key.Cell, key.Layer);
		}

		internal static void RequestCancelDeconstruct(BuildingLifecycleKey key)
		{
			Instance?.CallCommand(nameof(CmdCancelDeconstruct), key.WorldId, key.Cell, key.Layer);
		}

		internal static void RequestCancelConstruction(BuildingLifecycleKey key)
		{
			Instance?.CallCommand(nameof(CmdCancelConstruction), key.WorldId, key.Cell, key.Layer);
		}

		public static void RequestEntityState(int netId)
		{
			if (netId == 0 || Instance == null)
				return;
			Instance.CallCommand(nameof(CmdRequestEntityState), MultiplayerSession.LocalUserID, netId);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestWorldManifest()
		{
			if (!isServer)
				return;
			PublishWorldManifest();
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestRegionManifests(ulong requesterId, List<int> worldIds)
		{
			using var _ = Profiler.Scope();
			if (!isServer || worldIds == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;

			for (int i = 0; i < worldIds.Count; i++)
			{
				var blobs = _engine.BuildRegionManifestBlobs(worldIds[i], MaxManifestBlobBytes);
				for (int j = 0; j < blobs.Count; j++)
					CallTargetRpc(requesterId, nameof(TargetRpcRegionManifests), blobs[j]);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkManifests(ulong requesterId, List<long> regionKeys)
		{
			using var _ = Profiler.Scope();
			if (!isServer || regionKeys == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;

			var regions = new List<ReconRegionKey>(regionKeys.Count);
			for (int i = 0; i < regionKeys.Count; i++)
				regions.Add(ReconRegionKey.FromLong(regionKeys[i]));

			var blobs = _engine.BuildChunkManifestBlobs(regions, MaxManifestBlobBytes);
			for (int i = 0; i < blobs.Count; i++)
				CallTargetRpc(requesterId, nameof(TargetRpcChunkManifests), blobs[i]);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkSnapshots(ulong requesterId, List<long> chunkKeys)
		{
			using var _ = Profiler.Scope();
			if (!isServer || chunkKeys == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;

			for (int i = 0; i < chunkKeys.Count; i++)
				SendChunkSnapshotToPlayer(requesterId, ReconChunkKey.FromLong(chunkKeys[i]));
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdPlaceBuilding(
			ulong requesterId,
			string prefabId,
			int cell,
			int orientation,
			List<string> materialTags,
			string facadeId,
			int priorityClass,
			int priorityValue,
			bool instantBuild,
			Color ownerColor)
		{
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			try
			{
				var priority = new PrioritySetting((PriorityScreen.PriorityClass)priorityClass, priorityValue);
				Color resolvedOwnerColor = PlanningOrderOwnership.SanitizeColor(ownerColor);
				if (resolvedOwnerColor == Color.white)
					resolvedOwnerColor = PlanningOrderOwnership.ResolvePlayerColor(requesterId);
				PlanningOrderOwnership.PushPlacement(requesterId, resolvedOwnerColor);
				try
				{
					var result = BuildingLifecycleApplier.HostPlaceBuilding(
						prefabId, cell, (Orientation)orientation, materialTags, facadeId, priority, instantBuild, out _);
					ProcessHostDirty();
					if (result == HostPlacementResult.Rejected)
					{
						ReconcileRequesterChunks(
							requesterId, prefabId, new[] { cell }, (Orientation)orientation);
					}
				}
				finally
				{
					PlanningOrderOwnership.PopPlacement();
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdPlaceBuilding failed: {ex}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdPlaceUtilityPath(
			ulong requesterId,
			string prefabId,
			ulong[] pathChunks,
			List<string> materialTags,
			string facadeId,
			int priorityClass,
			int priorityValue,
			bool instantBuild,
			Color ownerColor)
		{
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			try
			{
				var priority = new PrioritySetting((PriorityScreen.PriorityClass)priorityClass, priorityValue);
				Color resolvedOwnerColor = PlanningOrderOwnership.SanitizeColor(ownerColor);
				if (resolvedOwnerColor == Color.white)
					resolvedOwnerColor = PlanningOrderOwnership.ResolvePlayerColor(requesterId);
				PlanningOrderOwnership.PushPlacement(requesterId, resolvedOwnerColor);
				try
				{
					BuildingLifecycleApplier.HostPlaceUtilityPath(
						prefabId, pathChunks, materialTags, facadeId, priority, instantBuild);
					ProcessHostDirty();
					ReconcileRequesterChunksFromPath(requesterId, prefabId, pathChunks);
				}
				finally
				{
					PlanningOrderOwnership.PopPlacement();
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdPlaceUtilityPath failed: {ex}");
			}
		}

		private void ReconcileRequesterChunksFromPath(ulong requesterId, string prefabId, ulong[] pathChunks)
		{
			if (pathChunks == null || pathChunks.Length == 0)
				return;
			var cells = new List<int>();
			for (int i = 0; i < pathChunks.Length; i++)
			{
				int[] chunkCells = BuildingUtils.DecodeUtilityPathChunk((uint)(pathChunks[i] & 0xFFFFFFFF));
				if (chunkCells != null)
					cells.AddRange(chunkCells);
			}
			ReconcileRequesterChunks(requesterId, prefabId, cells, Orientation.Neutral);
		}

		private void ReconcileRequesterChunks(
			ulong requesterId, string prefabId, IEnumerable<int> cells, Orientation orientation)
		{
			if (!isServer || requesterId == MultiplayerSession.HostUserID)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			var chunks = new HashSet<BuildingChunkKey>();
			if (cells != null)
			{
				foreach (int cell in cells)
				{
					if (!Grid.IsValidCell(cell))
						continue;
					int worldId = Grid.WorldIdx[cell];
					if (worldId < 0 || worldId >= 255)
						continue;
					var cellChunks = BuildingLifecycleChunks.GetChunkKeys(worldId, cell, prefabId, orientation);
					for (int i = 0; i < cellChunks.Count; i++)
						chunks.Add(cellChunks[i]);
				}
			}
			foreach (var chunk in chunks)
				SendChunkSnapshotToPlayer(requesterId, new ReconChunkKey(chunk.WorldId, chunk.ChunkX, chunk.ChunkY));
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdAutoPlumb(ulong requesterId, int netId, int worldId, int cell, int layer, int operation)
		{
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;

			DebugConsole.Log($"[BuildingLifecycleSyncer] CmdAutoPlumb received: requester={requesterId} netId={netId} world={worldId} cell={cell} layer={layer} op={operation}");

			GameObject go = null;
			if (netId != 0 && NetworkIdentityRegistry.TryGet(netId, out var identity) && identity != null)
				go = identity.gameObject;

			if ((go == null || go.GetComponent<global::Building>() == null)
				&& worldId >= 0 && cell >= 0 && layer >= 0)
			{
				var key = new BuildingLifecycleKey(worldId, cell, layer);
				if (BuildingLifecycleApplier.TryFindLocalObject(key, out var keyedGo))
					go = keyedGo;
			}

			if (go == null || !go.TryGetComponent<global::Building>(out var building) || building == null)
			{
				DebugConsole.LogWarning($"[BuildingLifecycleSyncer] CmdAutoPlumb target missing: netId={netId} world={worldId} cell={cell} layer={layer} op={operation}");
				if (cell >= 0)
					ReconcileRequesterChunks(requesterId, string.Empty, new[] { cell }, Orientation.Neutral);
				return;
			}

			try
			{
				DebugConsole.Log($"[BuildingLifecycleSyncer] CmdAutoPlumb running op={operation} on {building.Def?.PrefabID} at cell {Grid.PosToCell(building)}");
				if (!AutoPlumberSync.RunOnHost(building, (AutoPlumberOperation)operation))
				{
					DebugConsole.LogWarning($"[BuildingLifecycleSyncer] CmdAutoPlumb rejected operation {operation} for {building.Def?.PrefabID}");
					return;
				}
				ProcessHostDirty();
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdAutoPlumb failed: {ex}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdDeconstructCell(int cell)
		{
			if (!isServer)
				return;
			try
			{
				BuildingLifecycleApplier.HostDeconstructCell(cell);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdDeconstructCell failed: {ex}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdQueueDeconstruct(int worldId, int cell, int layer)
		{
			if (!isServer)
				return;
			try
			{
				BuildingLifecycleApplier.HostQueueDeconstruct(new BuildingLifecycleKey(worldId, cell, layer), out _);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdQueueDeconstruct failed: {ex}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdCancelDeconstruct(int worldId, int cell, int layer)
		{
			if (!isServer)
				return;
			try
			{
				BuildingLifecycleApplier.HostCancelDeconstruct(new BuildingLifecycleKey(worldId, cell, layer), out _);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdCancelDeconstruct failed: {ex}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.ReliableImmediatePriority)]
		private void CmdCancelConstruction(int worldId, int cell, int layer)
		{
			if (!isServer)
				return;
			try
			{
				BuildingLifecycleApplier.HostCancelConstruction(new BuildingLifecycleKey(worldId, cell, layer), out _);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[BuildingLifecycleSyncer] CmdCancelConstruction failed: {ex}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestEntityState(ulong requesterId, int netId)
		{
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			OxySyncManager.SendFullStateForEntityToPlayer(requesterId, netId);
		}
	}
}
