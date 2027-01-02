using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.OxySync.OxyRecon.Codecs;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Orders
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("PlanningOrders")]
	[SyncPriority(250)]
	public class PlanningOrderSyncer : NetworkBehaviour
	{
		private const float HostSweepInterval = 60f;
		private const float PresenceManifestInterval = 30f;
		private const float ClientRequestRetryInterval = 2f;
		private const float ClientCommandFlushInterval = 0.05f;
		private const float HostDeltaFlushInterval = 0.1f;
		private const float UnappliedRetryInterval = 0.25f;
		private const int MaxDeltaBlobBytes = 800;
		private const int MaxSnapshotBlobBytes = 800;
		private const int MaxManifestBlobBytes = 800;

		public static PlanningOrderSyncer Instance { get; private set; }
		public static bool IsApplyingOrders { get; internal set; }

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private readonly struct PendingIntent
		{
			public readonly int Seq;
			public readonly PlanningOrderOp Op;

			public PendingIntent(int seq, PlanningOrderOp op)
			{
				Seq = seq;
				Op = op;
			}
		}

		private sealed class KeyIndex
		{
			private readonly Dictionary<PlanningOrderTarget, HashSet<PlanningOrderKey>> _byTarget =
				new Dictionary<PlanningOrderTarget, HashSet<PlanningOrderKey>>();

			public void Add(PlanningOrderKey key)
			{
				var target = new PlanningOrderTarget(key.WorldId, key.TargetNetId, key.Cell);
				if (!_byTarget.TryGetValue(target, out var keys))
				{
					keys = new HashSet<PlanningOrderKey>();
					_byTarget[target] = keys;
				}
				keys.Add(key);
			}

			public void Remove(PlanningOrderKey key)
			{
				var target = new PlanningOrderTarget(key.WorldId, key.TargetNetId, key.Cell);
				if (!_byTarget.TryGetValue(target, out var keys))
					return;
				keys.Remove(key);
				if (keys.Count == 0)
					_byTarget.Remove(target);
			}

			public void Clear()
			{
				_byTarget.Clear();
			}

			public void Collect(PlanningOrderTarget target, HashSet<PlanningOrderKind> kinds, HashSet<PlanningOrderKey> output)
			{
				if (!_byTarget.TryGetValue(target, out var keys))
					return;
				foreach (var key in keys)
				{
					if (kinds == null || kinds.Count == 0 || kinds.Contains((PlanningOrderKind)key.Kind))
						output.Add(key);
				}
			}
		}

		private sealed class ClientCommandState
		{
			public int Epoch;
			public int LastSeq;
		}

		private readonly Dictionary<PlanningOrderKey, PlanningOrderRecord> _authoritative =
			new Dictionary<PlanningOrderKey, PlanningOrderRecord>();
		private readonly KeyIndex _authoritativeIndex = new KeyIndex();
		private readonly Dictionary<PlanningOrderKey, PlanningOrderOp> _hostPendingOps =
			new Dictionary<PlanningOrderKey, PlanningOrderOp>();
		private readonly Dictionary<ulong, ClientCommandState> _clientCommandStates =
			new Dictionary<ulong, ClientCommandState>();

		private readonly Dictionary<PlanningOrderKey, PlanningOrderRecord> _confirmed =
			new Dictionary<PlanningOrderKey, PlanningOrderRecord>();
		private readonly Dictionary<PlanningOrderKey, int> _keyVersions =
			new Dictionary<PlanningOrderKey, int>();
		private readonly KeyIndex _confirmedIndex = new KeyIndex();
		private readonly Dictionary<PlanningOrderKey, PendingIntent> _pendingIntents =
			new Dictionary<PlanningOrderKey, PendingIntent>();
		private readonly KeyIndex _pendingIndex = new KeyIndex();
		private readonly Dictionary<PlanningOrderKey, PendingIntent> _unsentOps =
			new Dictionary<PlanningOrderKey, PendingIntent>();
		private readonly Dictionary<PlanningOrderKey, PlanningOrderRecord> _visibleApplied =
			new Dictionary<PlanningOrderKey, PlanningOrderRecord>();
		private readonly HashSet<PlanningOrderKey> _unappliedKeys = new HashSet<PlanningOrderKey>();

		private readonly List<PlanningOrderRecord> _captureBuffer = new List<PlanningOrderRecord>();
		private readonly Dictionary<PlanningOrderKey, PlanningOrderRecord> _captureMap =
			new Dictionary<PlanningOrderKey, PlanningOrderRecord>();
		private readonly HashSet<PlanningOrderKey> _affectedKeys = new HashSet<PlanningOrderKey>();

		private PlanningOrderDomain _domain;
		private ChunkReconciliationEngine<PlanningOrderKey, PlanningOrderRecord> _engine;
		private PlayerJoinReconciler _joinReconciler;

		private bool _hostInitialized;
		private bool _dirty;
		private bool _forceWorldManifest;
		private float _lastSweepTime;
		private float _hostDeltaFlushDue;
		private bool _hostFlushPending;
		private float _nextPresenceManifestTime;
		private int _nextChunkSnapshotId = 1;

		private bool _hasReceivedWorldManifest;
		private bool _wasClientInSession;
		private byte[] _pendingWorldManifestBlob;
		private float _requestRetryTimer;
		private float _fogRevealTimer;
		private readonly List<long> _revealedChunkKeys = new List<long>();
		private float _commandFlushTimer;
		private float _retryUnappliedTimer;
		private int _clientEpoch;
		private int _nextClientSeq;
		private int _ackedClientSeq = -1;
		private int _confirmedRevision = -1;
		private int _snapshotApplyRevision;

		public override void OnSpawn()
		{
			NetId = nameof(PlanningOrderSyncer).GetHashCode();
			InterestGroup = -1;
			base.OnSpawn();

			Instance = this;
			SyncInterval = 0.1f;
			ResetAllState();
			_domain = new PlanningOrderDomain();
			_engine = new ChunkReconciliationEngine<PlanningOrderKey, PlanningOrderRecord>(_domain);
			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			InterestGroupManager.OnPlayerSubscribed += HandlePlayerSubscribed;
		}

		public override void OnCleanUp()
		{
			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			if (Instance == this)
				Instance = null;
			ResetAllState();
			_engine?.ResetClientState();
			_engine?.ResetHostState();
			_joinReconciler.Reset();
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
				if (!parent.TryGetComponent<PlanningOrderSyncer>(out var existing) || existing == null)
					existing = parent.AddComponent<PlanningOrderSyncer>();
				Instance = existing;
			}
			Instance.NetId = nameof(PlanningOrderSyncer).GetHashCode();
		}

		private void ResetAllState()
		{
			_joinReconciler.Reset();
			_authoritative.Clear();
			_authoritativeIndex.Clear();
			_hostPendingOps.Clear();
			_clientCommandStates.Clear();
			_confirmed.Clear();
			_keyVersions.Clear();
			_confirmedIndex.Clear();
			_pendingIntents.Clear();
			_pendingIndex.Clear();
			_unsentOps.Clear();
			_visibleApplied.Clear();
			_unappliedKeys.Clear();
			_hostInitialized = false;
			_dirty = true;
			_forceWorldManifest = true;
			_hostFlushPending = false;
			_lastSweepTime = 0f;
			_nextPresenceManifestTime = 0f;
			_hasReceivedWorldManifest = false;
			_wasClientInSession = false;
			_pendingWorldManifestBlob = null;
			_requestRetryTimer = 0f;
			_fogRevealTimer = 0f;
			_revealedChunkKeys.Clear();
			_commandFlushTimer = 0f;
			_retryUnappliedTimer = 0f;
			_clientEpoch = unchecked((int)(Guid.NewGuid().GetHashCode() ^ this.GetHashCode()));
			if (_clientEpoch == 0)
				_clientEpoch = 1;
			_nextClientSeq = 0;
			_ackedClientSeq = -1;
			_confirmedRevision = -1;
			_snapshotApplyRevision = 0;
		}

		private static bool IsExternalSyncApplying()
		{
			return ONI_Together.Networking.OxySync.Building.BuildingLifecycleSyncer.IsApplyingLifecycle
				|| ONI_Together.Networking.OxySync.Components.GroundItemLifecycleSyncer.IsApplyingReconciliation
				|| ONI_Together.Networking.OxySync.Components.EntityLifecycleSyncer.IsApplyingReconciliation
				|| ONI_Together.Networking.OxySync.Components.CarryStorageItemApplier.IsApplying
				|| ONI_Together.Networking.OxySync.Components.PlantSyncer.IsApplyingState
				|| ONI_Together.Networking.OxySync.Components.PlantLifecycleSyncer.IsApplyingState;
		}

		private static bool IsGameObjectSpawned(GameObject go)
		{
			if (go == null)
				return false;
			if (go.TryGetComponent(out KPrefabID prefabId) && prefabId != null)
				return prefabId.isSpawned;
			return go.activeInHierarchy;
		}

		internal static void NotifyOrderChanged(GameObject go, Component source = null)
		{
			var instance = Instance;
			if (instance == null || go == null || IsApplyingOrders)
				return;
			if (IsExternalSyncApplying())
				return;
			if (source is KMonoBehaviour behaviour)
			{
				if (!behaviour.isSpawned)
					return;
			}
			else if (!IsGameObjectSpawned(go))
				return;
			if (!MultiplayerSession.InActiveSession || !instance.inSession)
				return;

			if (instance.isServer)
			{
				if (instance._hostInitialized)
					instance.ProcessMutationHost(go);
			}
			else if (instance.isClient)
			{
				instance.ProcessMutationClient(go);
			}
		}

		internal static void NotifyOrderRemoved(GameObject go, PlanningOrderKind? explicitKind = null)
		{
			var instance = Instance;
			if (instance == null || go == null || IsApplyingOrders)
				return;
			if (IsExternalSyncApplying())
				return;
			if (!MultiplayerSession.InActiveSession || !instance.inSession)
				return;

			if (instance.isServer)
			{
				if (instance._hostInitialized)
					instance.ProcessRemovalHost(go, explicitKind);
			}
			else if (instance.isClient)
			{
				instance.ProcessRemovalClient(go, explicitKind);
			}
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

		private void LateUpdate()
		{
			if (!inSession || Game.Instance == null || !Game.Instance.isSpawned)
				return;
			if (isServer)
			{
				if (_hostPendingOps.Count > 0)
					FlushHostOps(false);
			}
			else if (isClient)
			{
				if (_unsentOps.Count > 0)
					FlushClientOps();
			}
		}

		// --- Host ---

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
				_lastSweepTime = now;
				FullHostSync();
				_dirty = false;
				_forceWorldManifest = true;
			}
			else if (now - _lastSweepTime >= HostSweepInterval)
			{
				_lastSweepTime = now;
				FullHostSync();
				_dirty = false;
			}

			if (_hostFlushPending && now >= _hostDeltaFlushDue)
				FlushHostOps(false);

			if (_forceWorldManifest || now >= _nextPresenceManifestTime)
				PublishWorldManifest();
		}

		private void FullHostSync()
		{
			_captureBuffer.Clear();
			PlanningOrderCapture.CaptureAll(_captureBuffer);
			_captureMap.Clear();
			for (int i = 0; i < _captureBuffer.Count; i++)
			{
				var record = _captureBuffer[i];
				if (record != null)
					_captureMap[record.Key] = record;
			}

			_affectedKeys.Clear();
			foreach (var key in _authoritative.Keys)
				_affectedKeys.Add(key);
			foreach (var key in _captureMap.Keys)
				_affectedKeys.Add(key);

			foreach (var key in _affectedKeys)
			{
				_captureMap.TryGetValue(key, out var desired);
				RefreshHostKeyWithDesired(key, desired);
			}
		}

		private void ProcessMutationHost(GameObject go)
		{
			if (go == null)
				return;
			int cell = Grid.PosToCell(go);
			int worldId = go.GetMyWorldId();
			if (!Grid.IsValidCell(cell) || worldId < 0)
				return;

			int netId = 0;
			var identity = go.GetExistingNetIdentity();
			if (identity != null && identity.NetId != 0)
				netId = identity.NetId;

			_captureBuffer.Clear();
			PlanningOrderCapture.CaptureGameObject(go, _captureBuffer, null);
			_captureMap.Clear();
			for (int i = 0; i < _captureBuffer.Count; i++)
				_captureMap[_captureBuffer[i].Key] = _captureBuffer[i];

			var relevantKinds = GetRelevantKinds(go);
			foreach (var key in _captureMap.Keys)
				relevantKinds.Add((PlanningOrderKind)key.Kind);

			_affectedKeys.Clear();
			if (netId != 0)
				_authoritativeIndex.Collect(new PlanningOrderTarget(worldId, netId, 0), relevantKinds, _affectedKeys);
			else
				_authoritativeIndex.Collect(new PlanningOrderTarget(worldId, 0, cell), relevantKinds, _affectedKeys);

			var cellKinds = GetCellOrderKinds(netId, relevantKinds);
			if (cellKinds.Count > 0)
				_authoritativeIndex.Collect(new PlanningOrderTarget(worldId, 0, cell), cellKinds, _affectedKeys);

			foreach (var key in _captureMap.Keys)
				_affectedKeys.Add(key);

			foreach (var key in _affectedKeys)
			{
				_captureMap.TryGetValue(key, out var desired);
				RefreshHostKeyWithDesired(key, desired);
			}
		}

		private void ProcessRemovalHost(GameObject go, PlanningOrderKind? explicitKind)
		{
			if (go == null)
				return;
			int cell = Grid.PosToCell(go);
			int worldId = go.GetMyWorldId();
			if (!Grid.IsValidCell(cell) || worldId < 0)
				return;

			int netId = 0;
			var identity = go.GetExistingNetIdentity();
			if (identity != null && identity.NetId != 0)
				netId = identity.NetId;

			var relevantKinds = GetRelevantKinds(go);
			if (explicitKind.HasValue)
				relevantKinds.Add(explicitKind.Value);

			_affectedKeys.Clear();
			if (netId != 0)
				_authoritativeIndex.Collect(new PlanningOrderTarget(worldId, netId, 0), null, _affectedKeys);
			else
				_authoritativeIndex.Collect(new PlanningOrderTarget(worldId, 0, cell), relevantKinds, _affectedKeys);

			var cellKinds = GetCellOrderKinds(netId, relevantKinds);
			if (cellKinds.Count > 0)
				_authoritativeIndex.Collect(new PlanningOrderTarget(worldId, 0, cell), cellKinds, _affectedKeys);

			foreach (var key in _affectedKeys)
				RefreshHostKeyWithDesired(key, null);
		}

		private static HashSet<PlanningOrderKind> GetRelevantKinds(GameObject go)
		{
			var kinds = new HashSet<PlanningOrderKind>();
			if (go == null)
				return kinds;
			if (go.GetComponent<Diggable>() != null) kinds.Add(PlanningOrderKind.Dig);
			if (go.GetComponent<Moppable>() != null) kinds.Add(PlanningOrderKind.Mop);
			if (go.GetComponent<Clearable>() != null) kinds.Add(PlanningOrderKind.Clear);
			if (go.GetComponent<Disinfectable>() != null) kinds.Add(PlanningOrderKind.Disinfect);
			if (go.GetComponent<HarvestDesignatable>() != null) kinds.Add(PlanningOrderKind.Harvest);
			if (go.GetComponent<EmptyConduitWorkable>() != null || go.GetComponent<EmptySolidConduitWorkable>() != null)
				kinds.Add(PlanningOrderKind.EmptyPipe);
			if (go.GetComponent<Deconstructable>() != null) kinds.Add(PlanningOrderKind.Deconstruct);
			if (go.GetComponent<FactionAlignment>() != null) kinds.Add(PlanningOrderKind.Attack);
			if (go.GetComponent<Capturable>() != null) kinds.Add(PlanningOrderKind.Capture);
			if (go.GetComponent<Constructable>() != null) kinds.Add(PlanningOrderKind.Construct);
			if (go.GetComponent<Prioritizable>() != null) kinds.Add(PlanningOrderKind.Priority);
			return kinds;
		}

		private static HashSet<PlanningOrderKind> GetCellOrderKinds(int netId, HashSet<PlanningOrderKind> relevantKinds)
		{
			var result = new HashSet<PlanningOrderKind>();
			if (netId == 0)
			{
				result.UnionWith(relevantKinds);
				return result;
			}
			if (relevantKinds.Contains(PlanningOrderKind.Dig))
				result.Add(PlanningOrderKind.Dig);
			if (relevantKinds.Contains(PlanningOrderKind.Mop))
				result.Add(PlanningOrderKind.Mop);
			return result;
		}

		private void RefreshHostKeyWithDesired(PlanningOrderKey key, PlanningOrderRecord desired)
		{
			_authoritative.TryGetValue(key, out var existing);
			if (desired == null)
			{
				if (existing == null)
					return;
				_authoritative.Remove(key);
				_authoritativeIndex.Remove(key);
				_engine.RemoveHostRecord(key);
				int removalVersion = _engine.Revision;
				QueueHostOp(PlanningOrderOp.Remove(key, removalVersion));
				return;
			}

			if (existing == null)
			{
				var copy = PlanningOrderComparer.Clone(desired);
				copy.Version = _engine.Revision + 1;
				_authoritative[key] = copy;
				_authoritativeIndex.Add(key);
				_engine.UpsertHostRecord(copy);
				QueueHostOp(PlanningOrderOp.Upsert(copy));
				return;
			}

			if (PlanningOrderComparer.RecordsEqual(existing, desired))
				return;

			if (PlanningOrderComparer.RecordsEqual(existing, desired, ignoreCell: true))
			{
				var updated = PlanningOrderComparer.Clone(desired);
				updated.Version = existing.Version;
				_authoritative[key] = updated;
				_engine.RefreshHostRecord(updated);
				return;
			}

			var changed = PlanningOrderComparer.Clone(desired);
			changed.Version = _engine.Revision + 1;
			_authoritative[key] = changed;
			_engine.UpsertHostRecord(changed);
			QueueHostOp(PlanningOrderOp.Upsert(changed));
		}

		private void QueueHostOp(PlanningOrderOp op)
		{
			if (op?.Record == null)
				return;
			_hostPendingOps[op.Record.Key] = op;
			_hostFlushPending = true;
			_hostDeltaFlushDue = Time.unscaledTime + HostDeltaFlushInterval;
		}

		private void RefreshHostKeyFromHost(PlanningOrderKey key)
		{
			var desired = CaptureHostRecordForKey(key);
			RefreshHostKeyWithDesired(key, desired);
		}

		private PlanningOrderRecord CaptureHostRecordForKey(PlanningOrderKey key)
		{
			if (!Grid.IsValidCell(key.Cell) && key.TargetNetId == 0)
				return null;

			if (key.TargetNetId != 0)
			{
				if (!NetworkIdentityRegistry.TryGet(key.TargetNetId, out var identity)
					|| identity == null || identity.gameObject == null)
					return null;
				_captureBuffer.Clear();
				PlanningOrderCapture.CaptureGameObject(identity.gameObject, _captureBuffer, null);
				for (int i = 0; i < _captureBuffer.Count; i++)
				{
					if (_captureBuffer[i].Key == key)
						return _captureBuffer[i];
				}
				return null;
			}

			if (key.Kind == (byte)PlanningOrderKind.Dig)
			{
				var go = Grid.Objects[key.Cell, 7];
				return CaptureSingleObjectKey(go, key);
			}
			if (key.Kind == (byte)PlanningOrderKind.Mop)
			{
				var go = Grid.Objects[key.Cell, 8];
				return CaptureSingleObjectKey(go, key);
			}

			_captureBuffer.Clear();
			PlanningOrderCapture.CaptureCell(key.Cell, _captureBuffer);
			for (int i = 0; i < _captureBuffer.Count; i++)
			{
				if (_captureBuffer[i].Key == key)
					return _captureBuffer[i];
			}
			return null;
		}

		private PlanningOrderRecord CaptureSingleObjectKey(GameObject go, PlanningOrderKey key)
		{
			if (go == null)
				return null;
			_captureBuffer.Clear();
			PlanningOrderCapture.CaptureGameObject(go, _captureBuffer, null);
			for (int i = 0; i < _captureBuffer.Count; i++)
			{
				if (_captureBuffer[i].Key == key)
					return _captureBuffer[i];
			}
			return null;
		}

		private void FlushHostOps(bool force)
		{
			if (!isServer || _engine == null)
				return;

			if (_hostPendingOps.Count == 0)
			{
				if (!force)
				{
					_hostFlushPending = false;
					return;
				}
				var emptyDelta = new PlanningOrderDelta { Revision = _engine.Revision };
				CallClientRpc(nameof(RpcApplyDelta), PlanningOrderDeltaCodec.Instance.Encode(emptyDelta));
				_hostFlushPending = false;
				return;
			}

			var ops = new List<PlanningOrderOp>(_hostPendingOps.Values);
			_hostPendingOps.Clear();
			_hostFlushPending = false;
			int revision = _engine.Revision;

			var batch = new List<PlanningOrderOp>();
			for (int i = 0; i < ops.Count; i++)
			{
				var op = ops[i];
				batch.Add(op);
				if (batch.Count > 1)
				{
					var encoded = PlanningOrderDeltaCodec.Instance.Encode(new PlanningOrderDelta { Revision = revision, Ops = batch });
					if (encoded.Length > MaxDeltaBlobBytes)
					{
						batch.RemoveAt(batch.Count - 1);
						SendDeltaBatch(revision, batch);
						batch.Clear();
						batch.Add(op);
					}
				}
			}
			if (batch.Count > 0)
				SendDeltaBatch(revision, batch);
		}

		private void SendDeltaBatch(int revision, List<PlanningOrderOp> batch)
		{
			var delta = new PlanningOrderDelta { Revision = revision, Ops = new List<PlanningOrderOp>(batch) };
			CallClientRpc(nameof(RpcApplyDelta), PlanningOrderDeltaCodec.Instance.Encode(delta));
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

		// --- Client ---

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
				ResetClientPredictionState();
			}

			_engine.Prune(Time.unscaledTime);

			if (_pendingWorldManifestBlob != null)
			{
				byte[] blob = _pendingWorldManifestBlob;
				_pendingWorldManifestBlob = null;
				var mismatches = new List<int>();
				if (!_engine.ProcessWorldManifestBlob(blob, mismatches))
				{
					DebugConsole.LogWarning("[PlanningOrderSyncer] Rejected malformed world manifest.");
					_hasReceivedWorldManifest = false;
				}
				else if (mismatches.Count > 0)
				{
					mismatches.Sort();
					CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, mismatches);
				}
			}

			float dt = Time.unscaledDeltaTime;
			_commandFlushTimer += dt;
			if (_commandFlushTimer >= ClientCommandFlushInterval)
			{
				_commandFlushTimer = 0f;
				FlushClientOps();
			}

			_retryUnappliedTimer += dt;
			if (_retryUnappliedTimer >= UnappliedRetryInterval && _unappliedKeys.Count > 0)
			{
				_retryUnappliedTimer = 0f;
				var retry = new List<PlanningOrderKey>(_unappliedKeys);
				foreach (var key in retry)
					ApplyEffectiveForKey(key);
			}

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

		private void ResetClientPredictionState()
		{
			_confirmed.Clear();
			_keyVersions.Clear();
			_confirmedIndex.Clear();
			_pendingIntents.Clear();
			_pendingIndex.Clear();
			_unsentOps.Clear();
			_visibleApplied.Clear();
			_unappliedKeys.Clear();
			_ackedClientSeq = -1;
			_confirmedRevision = -1;
			_nextClientSeq = 0;
			_clientEpoch = unchecked((int)(Guid.NewGuid().GetHashCode() ^ this.GetHashCode()));
			if (_clientEpoch == 0)
				_clientEpoch = 1;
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

		private void ProcessMutationClient(GameObject go)
		{
			if (go == null)
				return;
			int cell = Grid.PosToCell(go);
			int worldId = go.GetMyWorldId();
			if (!Grid.IsValidCell(cell) || worldId < 0)
				return;

			int netId = 0;
			var identity = go.GetExistingNetIdentity();
			if (identity != null && identity.NetId != 0)
				netId = identity.NetId;

			_captureBuffer.Clear();
			PlanningOrderCapture.CaptureGameObject(go, _captureBuffer, null);
			_captureMap.Clear();
			for (int i = 0; i < _captureBuffer.Count; i++)
				_captureMap[_captureBuffer[i].Key] = _captureBuffer[i];

			var relevantKinds = GetRelevantKinds(go);
			foreach (var key in _captureMap.Keys)
				relevantKinds.Add((PlanningOrderKind)key.Kind);

			_affectedKeys.Clear();
			if (netId != 0)
			{
				var entityTarget = new PlanningOrderTarget(worldId, netId, 0);
				_confirmedIndex.Collect(entityTarget, relevantKinds, _affectedKeys);
				_pendingIndex.Collect(entityTarget, relevantKinds, _affectedKeys);
			}
			else
			{
				var cellTarget = new PlanningOrderTarget(worldId, 0, cell);
				_confirmedIndex.Collect(cellTarget, relevantKinds, _affectedKeys);
				_pendingIndex.Collect(cellTarget, relevantKinds, _affectedKeys);
			}

			var cellKinds = GetCellOrderKinds(netId, relevantKinds);
			if (cellKinds.Count > 0)
			{
				var cellTarget = new PlanningOrderTarget(worldId, 0, cell);
				_confirmedIndex.Collect(cellTarget, cellKinds, _affectedKeys);
				_pendingIndex.Collect(cellTarget, cellKinds, _affectedKeys);
			}

			foreach (var key in _captureMap.Keys)
				_affectedKeys.Add(key);

			foreach (var key in _affectedKeys)
			{
				_captureMap.TryGetValue(key, out var desired);
				QueueClientDesired(key, desired);
				if (desired == null)
					_visibleApplied.Remove(key);
				else
					_visibleApplied[key] = PlanningOrderComparer.Clone(desired);
			}
		}

		private void ProcessRemovalClient(GameObject go, PlanningOrderKind? explicitKind)
		{
			if (go == null)
				return;
			int cell = Grid.PosToCell(go);
			int worldId = go.GetMyWorldId();
			if (!Grid.IsValidCell(cell) || worldId < 0)
				return;

			int netId = 0;
			var identity = go.GetExistingNetIdentity();
			if (identity != null && identity.NetId != 0)
				netId = identity.NetId;

			var relevantKinds = GetRelevantKinds(go);
			if (explicitKind.HasValue)
				relevantKinds.Add(explicitKind.Value);

			_affectedKeys.Clear();
			if (netId != 0)
			{
				var entityTarget = new PlanningOrderTarget(worldId, netId, 0);
				_confirmedIndex.Collect(entityTarget, null, _affectedKeys);
				_pendingIndex.Collect(entityTarget, null, _affectedKeys);
			}
			else
			{
				var cellTarget = new PlanningOrderTarget(worldId, 0, cell);
				_confirmedIndex.Collect(cellTarget, relevantKinds, _affectedKeys);
				_pendingIndex.Collect(cellTarget, relevantKinds, _affectedKeys);
			}

			var cellKinds = GetCellOrderKinds(netId, relevantKinds);
			if (cellKinds.Count > 0)
			{
				var cellTarget = new PlanningOrderTarget(worldId, 0, cell);
				_confirmedIndex.Collect(cellTarget, cellKinds, _affectedKeys);
				_pendingIndex.Collect(cellTarget, cellKinds, _affectedKeys);
			}

			foreach (var key in _affectedKeys)
			{
				QueueClientDesired(key, null);
				_visibleApplied.Remove(key);
			}
		}

		private void QueueClientDesired(PlanningOrderKey key, PlanningOrderRecord desired)
		{
			_confirmed.TryGetValue(key, out var baseRecord);
			bool hasPending = _pendingIntents.TryGetValue(key, out var pending);

			if (desired == null)
			{
				if (baseRecord == null && !hasPending)
					return;
				if (hasPending && pending.Op.Kind == PlanningOrderOpKind.Remove)
					return;
				QueuePendingIntent(key, PlanningOrderOp.Remove(key));
				return;
			}

			if (hasPending && pending.Op.Kind == PlanningOrderOpKind.Upsert
				&& PlanningOrderComparer.RecordsEqual(pending.Op.Record, desired))
				return;
			if (!hasPending && baseRecord != null && PlanningOrderComparer.RecordsEqual(baseRecord, desired))
				return;

			QueuePendingIntent(key, PlanningOrderOp.Upsert(PlanningOrderComparer.Clone(desired)));
		}

		private void QueuePendingIntent(PlanningOrderKey key, PlanningOrderOp op)
		{
			var intent = new PendingIntent(++_nextClientSeq, op);
			_pendingIntents[key] = intent;
			_pendingIndex.Add(key);
			_unsentOps[key] = intent;
		}

		private void FlushClientOps()
		{
			if (_unsentOps.Count == 0 || MultiplayerSession.LocalUserID == 0)
				return;

			var intents = new List<PendingIntent>(_unsentOps.Values);
			_unsentOps.Clear();
			intents.Sort((a, b) => a.Seq.CompareTo(b.Seq));

			var batchIntents = new List<PendingIntent>();
			for (int i = 0; i < intents.Count; i++)
			{
				var intent = intents[i];
				batchIntents.Add(intent);
				if (batchIntents.Count > 1)
				{
					var ops = OpsFromIntents(batchIntents);
					var encoded = PlanningOrderCommandCodec.Instance.Encode(new PlanningOrderCommandBatch
					{
						ClientEpoch = _clientEpoch,
						ClientSeq = batchIntents[batchIntents.Count - 1].Seq,
						Ops = ops,
					});
					if (encoded.Length > MaxDeltaBlobBytes)
					{
						batchIntents.RemoveAt(batchIntents.Count - 1);
						var sendOps = OpsFromIntents(batchIntents);
						SendClientCommandBatch(batchIntents[batchIntents.Count - 1].Seq, sendOps);
						batchIntents.Clear();
						batchIntents.Add(intent);
					}
				}
			}
			if (batchIntents.Count > 0)
				SendClientCommandBatch(batchIntents[batchIntents.Count - 1].Seq, OpsFromIntents(batchIntents));
		}

		private static List<PlanningOrderOp> OpsFromIntents(List<PendingIntent> intents)
		{
			var ops = new List<PlanningOrderOp>(intents.Count);
			for (int i = 0; i < intents.Count; i++)
				ops.Add(intents[i].Op);
			return ops;
		}

		private void SendClientCommandBatch(int seq, List<PlanningOrderOp> ops)
		{
			var batch = new PlanningOrderCommandBatch
			{
				ClientEpoch = _clientEpoch,
				ClientSeq = seq,
				Ops = new List<PlanningOrderOp>(ops),
			};
			var blob = PlanningOrderCommandCodec.Instance.Encode(batch);
			CallCommand(nameof(CmdApplyOrderOps), MultiplayerSession.LocalUserID, blob);
		}

		private void TryClearAckedPending()
		{
			if (_ackedClientSeq < 0)
				return;

			List<PlanningOrderKey> cleared = null;
			foreach (var kvp in _pendingIntents)
			{
				if (kvp.Value.Seq <= _ackedClientSeq)
				{
					cleared ??= new List<PlanningOrderKey>();
					cleared.Add(kvp.Key);
				}
			}
			if (cleared == null)
				return;

			for (int i = 0; i < cleared.Count; i++)
			{
				var key = cleared[i];
				_pendingIntents.Remove(key);
				_pendingIndex.Remove(key);
			}
			for (int i = 0; i < cleared.Count; i++)
				ApplyEffectiveForKey(cleared[i]);
		}

		private void ApplyEffectiveForKey(PlanningOrderKey key)
		{
			PlanningOrderRecord desired = null;
			PlanningOrderOp removeOp = null;
			if (_pendingIntents.TryGetValue(key, out var pending))
			{
				if (pending.Op.Kind == PlanningOrderOpKind.Upsert)
					desired = pending.Op.Record;
				else
					removeOp = pending.Op;
			}
			else if (_confirmed.TryGetValue(key, out var confirmed))
			{
				desired = confirmed;
			}

			_visibleApplied.TryGetValue(key, out var previous);
			if (desired == null)
			{
				_unappliedKeys.Remove(key);
				if (previous != null)
				{
					bool prev = IsApplyingOrders;
					IsApplyingOrders = true;
					try
					{
						PlanningOrderApplier.RemoveRecord(previous);
					}
					finally
					{
						IsApplyingOrders = prev;
					}
					_visibleApplied.Remove(key);
				}
				else if (removeOp != null && removeOp.Record != null)
				{
					bool prev = IsApplyingOrders;
					IsApplyingOrders = true;
					try
					{
						PlanningOrderApplier.RemoveRecord(removeOp.Record);
					}
					finally
					{
						IsApplyingOrders = prev;
					}
				}
				return;
			}

			if (previous != null && PlanningOrderComparer.RecordsEqual(previous, desired))
			{
				_unappliedKeys.Remove(key);
				return;
			}

			bool previousGuard = IsApplyingOrders;
			IsApplyingOrders = true;
			bool applied;
			try
			{
				applied = PlanningOrderApplier.ApplyUpsert(desired);
			}
			finally
			{
				IsApplyingOrders = previousGuard;
			}

			if (applied)
			{
				_visibleApplied[key] = PlanningOrderComparer.Clone(desired);
				_unappliedKeys.Remove(key);
			}
			else
			{
				_unappliedKeys.Add(key);
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcApplyDelta(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			if (!PlanningOrderDeltaCodec.Instance.TryDecode(blob, out var delta))
			{
				DebugConsole.LogWarning("[PlanningOrderSyncer] Rejected malformed delta blob.");
				return;
			}

			ApplyAuthoritativeOps(delta);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcAckOps(int epoch, int seq, byte[] resultBlob)
		{
			using var _ = Profiler.Scope();
			if (isServer || epoch != _clientEpoch)
				return;

			if (resultBlob != null && resultBlob.Length > 0
				&& PlanningOrderDeltaCodec.Instance.TryDecode(resultBlob, out var result))
				ApplyAuthoritativeOps(result);

			_ackedClientSeq = Math.Max(_ackedClientSeq, seq);
			TryClearAckedPending();
		}

		private void ApplyAuthoritativeOps(PlanningOrderDelta delta)
		{
			if (delta == null)
				return;

			_affectedKeys.Clear();
			if (delta.Ops.Count > 0)
			{
				for (int i = 0; i < delta.Ops.Count; i++)
				{
					var op = delta.Ops[i];
					if (op?.Record == null)
						continue;
					var key = op.Record.Key;
					int version = op.Record.Version;
					if (_keyVersions.TryGetValue(key, out int currentVersion) && version <= currentVersion)
						continue;

					_keyVersions[key] = version;
					if (op.Kind == PlanningOrderOpKind.Upsert)
					{
						_confirmed[key] = PlanningOrderComparer.Clone(op.Record);
						_confirmedIndex.Add(key);
					}
					else
					{
						_confirmed.Remove(key);
						_confirmedIndex.Remove(key);
					}
					_affectedKeys.Add(key);
				}
			}

			_confirmedRevision = Math.Max(_confirmedRevision, delta.Revision);
			_engine?.ObserveAppliedRevision(_confirmedRevision);
			_engine?.RefreshLocalPresence();

			foreach (var key in _affectedKeys)
				ApplyEffectiveForKey(key);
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
				DebugConsole.LogWarning("[PlanningOrderSyncer] Rejected malformed region manifest.");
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
				DebugConsole.LogWarning("[PlanningOrderSyncer] Rejected malformed chunk manifest.");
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

			int previousSnapshotRevision = _snapshotApplyRevision;
			_snapshotApplyRevision = revision;
			try
			{
				if (!_engine.AccumulateChunkSnapshotPart(chunkKeyValue, snapshotId, revision, isLast, blob))
					DebugConsole.LogWarning("[PlanningOrderSyncer] Rejected malformed chunk snapshot part.");
				_confirmedRevision = Math.Max(_confirmedRevision, _engine.AppliedRevision);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[PlanningOrderSyncer] Chunk snapshot apply failed: {ex}");
			}
			finally
			{
				_snapshotApplyRevision = previousSnapshotRevision;
			}
		}

		// --- Recon / command endpoints ---

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdApplyOrderOps(ulong requesterId, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			if (!PlanningOrderCommandCodec.Instance.TryDecode(blob, out var batch))
				return;

			if (!_clientCommandStates.TryGetValue(requesterId, out var state))
			{
				state = new ClientCommandState();
				_clientCommandStates[requesterId] = state;
			}
			if (state.Epoch != batch.ClientEpoch)
			{
				state.Epoch = batch.ClientEpoch;
				state.LastSeq = 0;
			}
			if (batch.ClientSeq <= state.LastSeq)
			{
				byte[] duplicateResult = BuildAckResultBlob(requesterId, batch.ClientSeq, null);
				CallTargetRpc(requesterId, nameof(TargetRpcAckOps), batch.ClientEpoch, batch.ClientSeq, duplicateResult);
				return;
			}
			state.LastSeq = batch.ClientSeq;

			_affectedKeys.Clear();
			bool previousGuard = IsApplyingOrders;
			IsApplyingOrders = true;
			bool pushedOwner = false;
			try
			{
				Color ownerColor = PlanningOrderOwnership.ResolvePlayerColor(requesterId);
				PlanningOrderOwnership.PushPlacement(requesterId, ownerColor);
				pushedOwner = true;
				for (int i = 0; i < batch.Ops.Count; i++)
				{
					var op = batch.Ops[i];
					if (op?.Record == null)
						continue;
					try
					{
						if (op.Kind == PlanningOrderOpKind.Upsert)
							PlanningOrderApplier.ApplyUpsert(op.Record);
						else
							PlanningOrderApplier.RemoveRecord(op.Record);
					}
					catch (Exception ex)
					{
						DebugConsole.LogWarning($"[PlanningOrderSyncer] Apply op failed: {ex.Message}");
					}
					_affectedKeys.Add(op.Record.Key);
				}
			}
			finally
			{
				if (pushedOwner)
					PlanningOrderOwnership.PopPlacement();
				IsApplyingOrders = previousGuard;
			}

			foreach (var key in _affectedKeys)
				RefreshHostKeyFromHost(key);

			byte[] resultBlob = BuildAckResultBlob(requesterId, batch.ClientSeq, _affectedKeys);
			FlushHostOps(force: true);
			CallTargetRpc(requesterId, nameof(TargetRpcAckOps), batch.ClientEpoch, batch.ClientSeq, resultBlob);
		}

		private byte[] BuildAckResultBlob(ulong requesterId, int seq, HashSet<PlanningOrderKey> keys)
		{
			var result = new PlanningOrderDelta { Revision = _engine.Revision };
			if (keys != null)
			{
				foreach (var key in keys)
				{
					if (_authoritative.TryGetValue(key, out var record))
						result.Ops.Add(PlanningOrderOp.Upsert(PlanningOrderComparer.Clone(record)));
					else
						result.Ops.Add(PlanningOrderOp.Remove(key, _engine.Revision));
				}
			}
			return PlanningOrderDeltaCodec.Instance.Encode(result);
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

		// --- Domain hooks ---

		internal IReadOnlyList<PlanningOrderRecord> CaptureHostRecords()
		{
			var result = new List<PlanningOrderRecord>(_authoritative.Count);
			foreach (var record in _authoritative.Values)
				result.Add(PlanningOrderComparer.Clone(record));
			return result;
		}

		internal IReadOnlyList<LocalPresenceDescriptor<PlanningOrderKey>> CaptureConfirmedPresence()
		{
			var result = new List<LocalPresenceDescriptor<PlanningOrderKey>>(_confirmed.Count);
			foreach (var kvp in _confirmed)
			{
				var record = kvp.Value;
				result.Add(new LocalPresenceDescriptor<PlanningOrderKey>
				{
					Key = kvp.Key,
					Hash = PlanningOrderPresenceHash.HashRecord(record),
					Chunks = _domain.GetChunkKeys(record),
				});
			}
			return result;
		}

		internal void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<PlanningOrderRecord> records)
		{
			_affectedKeys.Clear();
			var oldKeys = new List<PlanningOrderKey>();
			foreach (var kvp in _confirmed)
			{
				var chunks = _domain.GetChunkKeys(kvp.Value);
				for (int i = 0; i < chunks.Count; i++)
				{
					if (chunks[i] == chunk)
					{
						oldKeys.Add(kvp.Key);
						break;
					}
				}
			}

			var snapshotKeys = new HashSet<PlanningOrderKey>();
			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record == null)
						continue;
					snapshotKeys.Add(record.Key);
				}
			}

			for (int i = 0; i < oldKeys.Count; i++)
			{
				var key = oldKeys[i];
				if (snapshotKeys.Contains(key))
					continue;
				_confirmed.Remove(key);
				_confirmedIndex.Remove(key);
				if (_snapshotApplyRevision > 0)
					_keyVersions[key] = Math.Max(GetKeyVersion(key), _snapshotApplyRevision);
				_affectedKeys.Add(key);
			}

			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record == null)
						continue;
					var key = record.Key;
					int version = record.Version;
					if (_keyVersions.TryGetValue(key, out int currentVersion) && version < currentVersion)
						continue;
					_keyVersions[key] = Math.Max(version, currentVersion);
					_confirmed[key] = PlanningOrderComparer.Clone(record);
					_confirmedIndex.Add(key);
					_affectedKeys.Add(key);
				}
			}

			_engine?.RefreshLocalPresence();
			foreach (var key in _affectedKeys)
				ApplyEffectiveForKey(key);
		}

		private int GetKeyVersion(PlanningOrderKey key)
		{
			return _keyVersions.TryGetValue(key, out int version) ? version : 0;
		}
	}
}
