using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.OxySync.Codecs;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Building
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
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
		private readonly BuildingLifecyclePresenceIndex _presenceIndex = new BuildingLifecyclePresenceIndex();

		private readonly HashSet<GameObject> _dirtyObjects = new HashSet<GameObject>();
		private readonly HashSet<BuildingLifecycleKey> _removedKeys = new HashSet<BuildingLifecycleKey>();
		private readonly HashSet<GameObject> _pendingClientRefreshes = new HashSet<GameObject>();

		private PlayerJoinReconciler _joinReconciler;
		private bool _hostInitialized;
		private bool _dirty;
		private bool _forceWorldManifest;
		private float _lastRebuildTime;
		private float _lastSweepTime;
		private float _pendingSince = -1f;
		private float _nextPresenceManifestTime;
		private int _revision;
		private int _manifestRevision;
		private int _appliedRevision = -1;
		private int _nextChunkSnapshotId = 1;
		private readonly Dictionary<int, List<BuildingLifecycleRecord>> _chunkSnapshotParts =
			new Dictionary<int, List<BuildingLifecycleRecord>>();
		private readonly Dictionary<int, (BuildingChunkKey Chunk, int Revision, float Time)> _chunkSnapshotMeta =
			new Dictionary<int, (BuildingChunkKey, int, float)>();

		private sealed class RegionManifestAccumulator
		{
			public readonly Dictionary<BuildingRegionKey, ulong> Expected = new Dictionary<BuildingRegionKey, ulong>();
			public readonly HashSet<int> Parts = new HashSet<int>();
			public int TotalParts = 1;
		}

		private readonly Dictionary<int, RegionManifestAccumulator> _regionManifestAccumulators =
			new Dictionary<int, RegionManifestAccumulator>();

		private bool _presenceInitialized;
		private PresenceWorldManifest _latestWorldManifest;
		private bool _hasReceivedWorldManifest;
		private bool _wasClientInSession;
		private float _requestRetryTimer;
		private float _lastRegionRequestTime = -10f;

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
			_manifestRevision = 0;
			_presenceInitialized = false;
			_latestWorldManifest = null;
			_hasReceivedWorldManifest = false;
			_wasClientInSession = false;
			_authoritative.Clear();
			_pendingOps.Clear();
			_dirtyObjects.Clear();
			_removedKeys.Clear();
			_pendingClientRefreshes.Clear();
			_presenceIndex.Clear();
			_chunkSnapshotParts.Clear();
			_chunkSnapshotMeta.Clear();
			_regionManifestAccumulators.Clear();
			BuildingLifecycleApplier.ResetTracking();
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
			_pendingClientRefreshes.Clear();
			_presenceIndex.Clear();
			_chunkSnapshotParts.Clear();
			_chunkSnapshotMeta.Clear();
			_regionManifestAccumulators.Clear();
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
			{
				instance._dirtyObjects.Add(go);
				return;
			}
			if (instance.isClient && !IsApplyingLifecycle)
				instance._pendingClientRefreshes.Add(go);
		}

		internal static void NotifyObjectUnregistered(BuildingLifecycleKey key)
		{
			var instance = Instance;
			if (instance == null)
				return;
			if (instance.isServer)
			{
				instance._removedKeys.Add(key);
				return;
			}
			if (instance.isClient && !IsApplyingLifecycle)
				instance._presenceIndex.Remove(key);
		}

		public static void NotifyObjectChanged(GameObject go)
		{
			var instance = Instance;
			if (instance == null || go == null)
				return;
			if (instance.isServer)
			{
				instance._dirtyObjects.Add(go);
				return;
			}
			if (instance.isClient && !IsApplyingLifecycle)
				instance._pendingClientRefreshes.Add(go);
		}

		internal void RefreshClientPresenceForKeys(IEnumerable<BuildingLifecycleKey> keys)
		{
			if (!isClient || keys == null)
				return;
			if (!_presenceInitialized)
				return;
			foreach (var key in keys)
				RefreshClientPresenceForKey(key);
		}

		private void RefreshClientPresenceForKey(BuildingLifecycleKey key)
		{
			if (!_presenceInitialized || !isClient)
				return;
			if (BuildingLifecycleApplier.TryFindLocalObject(key, out var go)
				&& BuildingLifecycleApplier.TryCaptureRecord(go, out var record))
				_presenceIndex.SetRecord(record);
			else
				_presenceIndex.Remove(key);
		}

		private void RefreshClientPresenceForKey(GameObject go)
		{
			if (!_presenceInitialized || !isClient || go == null)
				return;
			if (BuildingLifecycleApplier.TryCaptureRecord(go, out var record))
				_presenceIndex.SetRecord(record);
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
				_presenceInitialized = false;
				_regionManifestAccumulators.Clear();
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
			var currentRecords = BuildingLifecycleApplier.CaptureAllRecords();
			for (int i = 0; i < currentRecords.Count; i++)
			{
				var record = currentRecords[i];
				if (record != null)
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
				_presenceIndex.Remove(key);
				QueueOp(BuildingLifecycleOp.Remove(key));
			}

			foreach (var kvp in next)
			{
				if (!_authoritative.TryGetValue(kvp.Key, out var previous))
				{
					_authoritative[kvp.Key] = kvp.Value;
					_presenceIndex.SetRecord(kvp.Value);
					QueueOp(BuildingLifecycleOp.Upsert(kvp.Value));
				}
				else if (BuildingLifecycleReconciler.NeedsHostOp(previous, kvp.Value))
				{
					_authoritative[kvp.Key] = kvp.Value;
					_presenceIndex.SetRecord(kvp.Value);
					QueueOp(BuildingLifecycleOp.Upsert(kvp.Value));
				}
				else
				{
					_authoritative[kvp.Key] = kvp.Value;
				}
			}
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
						_presenceIndex.Remove(key);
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
				_presenceIndex.SetRecord(record);
				QueueOp(BuildingLifecycleOp.Upsert(record));
				return;
			}

			if (BuildingLifecycleReconciler.NeedsHostOp(previous, record))
			{
				_authoritative[record.Key] = record;
				_presenceIndex.SetRecord(record);
				QueueOp(BuildingLifecycleOp.Upsert(record));
				return;
			}

			_authoritative[record.Key] = record;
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
			return BuildingLifecycleSyncCodec.EncodeDelta(delta);
		}

		private void SendDeltaBatch(List<BuildingLifecycleOp> ops)
		{
			var delta = new BuildingLifecycleDelta { Revision = ++_revision };
			delta.Ops.AddRange(ops);
			byte[] blob = BuildingLifecycleSyncCodec.EncodeDelta(delta);
			CallClientRpc(nameof(RpcApplyDelta), blob);
		}

		private void PublishWorldManifest()
		{
			using var _ = Profiler.Scope();

			var manifest = new PresenceWorldManifest { Revision = ++_manifestRevision };
			var worlds = _presenceIndex.GetWorldIds();
			for (int i = 0; i < worlds.Count; i++)
			{
				manifest.Worlds.Add(new PresenceWorldEntry
				{
					WorldId = worlds[i],
					Hash = _presenceIndex.GetWorldHash(worlds[i]),
				});
			}

			_worldManifestBlob = BuildingLifecyclePresenceCodec.EncodeWorldManifest(manifest);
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
					_presenceInitialized = false;
				}
				return;
			}

			if (!_wasClientInSession)
			{
				_wasClientInSession = true;
				_hasReceivedWorldManifest = false;
				_presenceInitialized = false;
				_requestRetryTimer = 0f;
			}

			if (!_presenceInitialized)
			{
				InitializeClientPresence();
			}

			PruneChunkSnapshotParts();
			FlushPendingClientRefreshes();

			_requestRetryTimer += Time.unscaledDeltaTime;
			if (!_hasReceivedWorldManifest && _requestRetryTimer >= ClientRequestRetryInterval)
			{
				_requestRetryTimer = 0f;
				CallCommand(nameof(CmdRequestWorldManifest));
			}
		}

		private void FlushPendingClientRefreshes()
		{
			if (_pendingClientRefreshes.Count == 0)
				return;
			foreach (var go in _pendingClientRefreshes)
			{
				if (go == null)
					continue;
				RefreshClientPresenceForKey(go);
			}
			_pendingClientRefreshes.Clear();
		}

		private void InitializeClientPresence()
		{
			if (_presenceInitialized || Grid.WidthInCells == 0)
				return;

			_presenceIndex.Clear();
			var records = BuildingLifecycleApplier.CaptureAllRecords();
			for (int i = 0; i < records.Count; i++)
				_presenceIndex.SetRecord(records[i]);
			_presenceInitialized = true;

			if (_latestWorldManifest != null)
				ProcessWorldManifest(_latestWorldManifest);
		}

		private void OnWorldManifestChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			if (!BuildingLifecyclePresenceCodec.TryDecodeWorldManifest(newValue, out var manifest))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed world manifest.");
				return;
			}

			_latestWorldManifest = manifest;
			_hasReceivedWorldManifest = true;
			if (_presenceInitialized)
				ProcessWorldManifest(manifest);
		}

		private void ProcessWorldManifest(PresenceWorldManifest manifest)
		{
			float now = Time.unscaledTime;
			if (now - _lastRegionRequestTime < 1f)
				return;

			var expected = new Dictionary<int, ulong>();
			for (int i = 0; i < manifest.Worlds.Count; i++)
				expected[manifest.Worlds[i].WorldId] = manifest.Worlds[i].Hash;

			var localWorlds = _presenceIndex.GetWorldIds();
			var mismatchWorlds = new HashSet<int>();
			foreach (var kvp in expected)
			{
				if (_presenceIndex.GetWorldHash(kvp.Key) != kvp.Value)
					mismatchWorlds.Add(kvp.Key);
			}
			for (int i = 0; i < localWorlds.Count; i++)
			{
				if (!expected.ContainsKey(localWorlds[i]))
					mismatchWorlds.Add(localWorlds[i]);
			}

			if (mismatchWorlds.Count == 0)
				return;

			_lastRegionRequestTime = now;
			var worldList = new List<int>(mismatchWorlds);
			worldList.Sort();
			CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, worldList);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcRegionManifests(byte[] blob)
		{
			if (isServer)
				return;
			if (!BuildingLifecyclePresenceCodec.TryDecodeRegionManifestBatch(blob, out var batch))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed region manifest.");
				return;
			}
			if (!_presenceInitialized)
				return;

			for (int i = 0; i < batch.Worlds.Count; i++)
			{
				var world = batch.Worlds[i];
				if (!_regionManifestAccumulators.TryGetValue(world.WorldId, out var accumulator))
				{
					accumulator = new RegionManifestAccumulator();
					_regionManifestAccumulators[world.WorldId] = accumulator;
				}
				accumulator.TotalParts = world.TotalParts;
				accumulator.Parts.Add(world.PartIndex);
				for (int j = 0; j < world.Regions.Count; j++)
				{
					var entry = world.Regions[j];
					accumulator.Expected[new BuildingRegionKey(world.WorldId, entry.RegionX, entry.RegionY)] = entry.Hash;
				}

				if (accumulator.Parts.Count < accumulator.TotalParts)
					continue;

				_regionManifestAccumulators.Remove(world.WorldId);
				CompareRegionManifest(world.WorldId, accumulator.Expected);
			}
		}

		private void CompareRegionManifest(int worldId, Dictionary<BuildingRegionKey, ulong> expected)
		{
			var localRegions = _presenceIndex.GetRegions(worldId);
			var allRegions = new HashSet<BuildingRegionKey>(expected.Keys);
			allRegions.UnionWith(localRegions);
			var mismatches = new List<long>();
			foreach (var region in allRegions)
			{
				ulong expectedHash = expected.TryGetValue(region, out var value) ? value : 0UL;
				if (_presenceIndex.GetRegionHash(region) != expectedHash)
					mismatches.Add(region.ToLong());
			}
			if (mismatches.Count == 0)
				return;
			mismatches.Sort();
			CallCommand(nameof(CmdRequestChunkManifests), MultiplayerSession.LocalUserID, mismatches);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkManifests(byte[] blob)
		{
			if (isServer)
				return;
			if (!BuildingLifecyclePresenceCodec.TryDecodeChunkManifestBatch(blob, out var batch))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed chunk manifest.");
				return;
			}
			if (!_presenceInitialized)
				return;

			var mismatches = new HashSet<long>();
			for (int i = 0; i < batch.Regions.Count; i++)
			{
				var regionEntry = batch.Regions[i];
				var region = new BuildingRegionKey(regionEntry.WorldId, regionEntry.RegionX, regionEntry.RegionY);
				var expected = new Dictionary<byte, ulong>();
				for (int j = 0; j < regionEntry.Chunks.Count; j++)
				{
					var entry = regionEntry.Chunks[j];
					expected[entry.LocalChunkIndex] = entry.Hash;
				}

				var localChunks = _presenceIndex.GetChunks(region);
				var seenLocal = new HashSet<byte>();
				for (int j = 0; j < localChunks.Count; j++)
				{
					var chunk = localChunks[j];
					byte localIndex = chunk.LocalIndex;
					seenLocal.Add(localIndex);
					ulong expectedHash = expected.TryGetValue(localIndex, out var value) ? value : 0UL;
					if (_presenceIndex.GetChunkHash(chunk) != expectedHash)
						mismatches.Add(chunk.ToLong());
				}

				foreach (var kvp in expected)
				{
					if (seenLocal.Contains(kvp.Key) || kvp.Value == 0UL)
						continue;
					var chunk = new BuildingChunkKey(
						region.WorldId,
						region.RegionX * 2 + (kvp.Key % 2),
						region.RegionY * 2 + (kvp.Key / 2));
					mismatches.Add(chunk.ToLong());
				}
			}

			if (mismatches.Count > 0)
			{
				var list = new List<long>(mismatches);
				list.Sort();
				CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, list);
			}
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkSnapshotPart(long chunkKeyValue, int snapshotId, int revision, bool isLast, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			if (!BuildingLifecycleSyncCodec.TryDecodeSnapshot(blob, out var part))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed chunk snapshot part.");
				return;
			}
			if (revision < _appliedRevision)
				return;

			var chunk = BuildingChunkKey.FromLong(chunkKeyValue);
			if (!_chunkSnapshotParts.TryGetValue(snapshotId, out var records))
			{
				records = new List<BuildingLifecycleRecord>();
				_chunkSnapshotParts[snapshotId] = records;
			}
			if (part.Records != null)
				records.AddRange(part.Records);
			_chunkSnapshotMeta[snapshotId] = (chunk, revision, Time.unscaledTime);

			if (!isLast)
				return;

			_chunkSnapshotParts.Remove(snapshotId);
			_chunkSnapshotMeta.Remove(snapshotId);
			var snapshot = new BuildingLifecycleSnapshot { Revision = revision, Records = records };
			ApplyGuarded(() => BuildingLifecycleApplier.ApplyChunkSnapshot(chunk, snapshot));
			_appliedRevision = revision;
		}

		private void PruneChunkSnapshotParts()
		{
			if (_chunkSnapshotMeta.Count == 0)
				return;
			float cutoff = Time.unscaledTime - 30f;
			List<int> expired = null;
			foreach (var kvp in _chunkSnapshotMeta)
			{
				if (kvp.Value.Time < cutoff)
				{
					(expired ??= new List<int>()).Add(kvp.Key);
				}
			}
			if (expired == null)
				return;
			for (int i = 0; i < expired.Count; i++)
			{
				_chunkSnapshotParts.Remove(expired[i]);
				_chunkSnapshotMeta.Remove(expired[i]);
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcApplyDelta(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			if (!BuildingLifecycleSyncCodec.TryDecodeDelta(blob, out var delta))
			{
				DebugConsole.LogWarning("[BuildingLifecycleSyncer] Rejected malformed delta blob.");
				return;
			}
			if (delta.Revision <= _appliedRevision)
				return;

			ApplyGuarded(() => BuildingLifecycleApplier.ApplyDelta(delta));
			_appliedRevision = delta.Revision;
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
			if (!BuildingLifecycleChunks.TryDecodeGroupId(groupId, out var chunk))
				return;
			SendChunkSnapshotToPlayer(playerId, chunk);
		}

		private void SendChunkSnapshotToPlayer(ulong playerId, BuildingChunkKey chunk)
		{
			if (!isServer || !_hostInitialized || playerId == MultiplayerSession.HostUserID)
				return;

			int snapshotId = _nextChunkSnapshotId++;
			if (_nextChunkSnapshotId <= 0)
				_nextChunkSnapshotId = 1;
			int revision = _revision;
			var keys = _presenceIndex.GetKeysForChunk(chunk);
			var records = new List<BuildingLifecycleRecord>(keys.Count);
			for (int i = 0; i < keys.Count; i++)
			{
				if (_authoritative.TryGetValue(keys[i], out var record))
					records.Add(record);
			}

			if (records.Count == 0)
			{
				byte[] emptyBlob = BuildingLifecycleSyncCodec.EncodeSnapshot(
					new BuildingLifecycleSnapshot { Revision = revision });
				CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart), chunk.ToLong(), snapshotId, revision, true, emptyBlob);
				return;
			}

			var batch = new List<BuildingLifecycleRecord>();
			for (int i = 0; i < records.Count; i++)
			{
				batch.Add(records[i]);
				if (batch.Count > 1 && EncodeSnapshotBatch(batch, revision).Length > MaxSnapshotBlobBytes)
				{
					batch.RemoveAt(batch.Count - 1);
					SendChunkSnapshotPart(playerId, chunk, snapshotId, revision, false, batch);
					batch.Clear();
					batch.Add(records[i]);
				}
			}
			if (batch.Count > 0)
				SendChunkSnapshotPart(playerId, chunk, snapshotId, revision, true, batch);
		}

		private static byte[] EncodeSnapshotBatch(List<BuildingLifecycleRecord> records, int revision)
		{
			var snapshot = new BuildingLifecycleSnapshot { Revision = revision, Records = records };
			return BuildingLifecycleSyncCodec.EncodeSnapshot(snapshot);
		}

		private void SendChunkSnapshotPart(
			ulong playerId,
			BuildingChunkKey chunk,
			int snapshotId,
			int revision,
			bool isLast,
			List<BuildingLifecycleRecord> records)
		{
			byte[] blob = EncodeSnapshotBatch(records, revision);
			CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart), chunk.ToLong(), snapshotId, revision, isLast, blob);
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
				instantBuild);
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
				instantBuild);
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
			if (!isServer || worldIds == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;

			for (int i = 0; i < worldIds.Count; i++)
				SendRegionManifestForWorld(requesterId, worldIds[i]);
		}

		private void SendRegionManifestForWorld(ulong requesterId, int worldId)
		{
			var allEntries = new List<PresenceRegionEntry>();
			var regions = _presenceIndex.GetRegions(worldId);
			for (int j = 0; j < regions.Count; j++)
			{
				var region = regions[j];
				allEntries.Add(new PresenceRegionEntry
				{
					RegionX = (byte)region.RegionX,
					RegionY = (byte)region.RegionY,
					Hash = _presenceIndex.GetRegionHash(region),
				});
			}

			if (allEntries.Count == 0)
			{
				SendRegionManifestPart(requesterId, worldId, 0, 1, allEntries);
				return;
			}

			var parts = new List<List<PresenceRegionEntry>>();
			var current = new List<PresenceRegionEntry>();
			for (int i = 0; i < allEntries.Count; i++)
			{
				var entry = allEntries[i];
				current.Add(entry);
				if (current.Count > 1 && EncodeRegionManifest(worldId, 0, 1, current).Length > MaxManifestBlobBytes)
				{
					current.RemoveAt(current.Count - 1);
					parts.Add(current);
					current = new List<PresenceRegionEntry> { entry };
				}
			}
			if (current.Count > 0)
				parts.Add(current);

			for (int i = 0; i < parts.Count; i++)
				SendRegionManifestPart(requesterId, worldId, i, parts.Count, parts[i]);
		}

		private byte[] EncodeRegionManifest(int worldId, int partIndex, int totalParts, List<PresenceRegionEntry> regions)
		{
			var batch = new PresenceRegionManifestBatch { Revision = _manifestRevision };
			batch.Worlds.Add(new PresenceRegionManifestEntry
			{
				WorldId = worldId,
				PartIndex = partIndex,
				TotalParts = totalParts,
				Regions = regions,
			});
			return BuildingLifecyclePresenceCodec.EncodeRegionManifestBatch(batch);
		}

		private void SendRegionManifestPart(
			ulong requesterId, int worldId, int partIndex, int totalParts, List<PresenceRegionEntry> regions)
		{
			byte[] blob = EncodeRegionManifest(worldId, partIndex, totalParts, regions);
			CallTargetRpc(requesterId, nameof(TargetRpcRegionManifests), blob);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkManifests(ulong requesterId, List<long> regionKeys)
		{
			if (!isServer || regionKeys == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;

			var entries = new List<PresenceChunkManifestEntry>(regionKeys.Count);
			for (int i = 0; i < regionKeys.Count; i++)
			{
				var region = BuildingRegionKey.FromLong(regionKeys[i]);
				var entry = new PresenceChunkManifestEntry
				{
					WorldId = region.WorldId,
					RegionX = (byte)region.RegionX,
					RegionY = (byte)region.RegionY,
				};
				var chunks = _presenceIndex.GetChunks(region);
				for (int j = 0; j < chunks.Count; j++)
				{
					var chunk = chunks[j];
					entry.Chunks.Add(new PresenceChunkEntry
					{
						LocalChunkIndex = chunk.LocalIndex,
						Hash = _presenceIndex.GetChunkHash(chunk),
					});
				}
				entries.Add(entry);
			}

			if (entries.Count == 0)
				return;

			var batchEntries = new List<PresenceChunkManifestEntry>();
			for (int i = 0; i < entries.Count; i++)
			{
				batchEntries.Add(entries[i]);
				if (batchEntries.Count > 1 && EncodeChunkManifest(batchEntries).Length > MaxManifestBlobBytes)
				{
					batchEntries.RemoveAt(batchEntries.Count - 1);
					SendChunkManifestBatch(requesterId, batchEntries);
					batchEntries = new List<PresenceChunkManifestEntry> { entries[i] };
				}
			}
			if (batchEntries.Count > 0)
				SendChunkManifestBatch(requesterId, batchEntries);
		}

		private byte[] EncodeChunkManifest(List<PresenceChunkManifestEntry> entries)
		{
			var batch = new PresenceChunkManifestBatch { Revision = _manifestRevision, Regions = entries };
			return BuildingLifecyclePresenceCodec.EncodeChunkManifestBatch(batch);
		}

		private void SendChunkManifestBatch(ulong requesterId, List<PresenceChunkManifestEntry> entries)
		{
			byte[] blob = EncodeChunkManifest(entries);
			CallTargetRpc(requesterId, nameof(TargetRpcChunkManifests), blob);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkSnapshots(ulong requesterId, List<long> chunkKeys)
		{
			if (!isServer || chunkKeys == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			for (int i = 0; i < chunkKeys.Count; i++)
				SendChunkSnapshotToPlayer(requesterId, BuildingChunkKey.FromLong(chunkKeys[i]));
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
			bool instantBuild)
		{
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			try
			{
				var priority = new PrioritySetting((PriorityScreen.PriorityClass)priorityClass, priorityValue);
				var placed = BuildingLifecycleApplier.HostPlaceBuilding(
					prefabId, cell, (Orientation)orientation, materialTags, facadeId, priority, instantBuild);
				ProcessHostDirty();
				if (placed == null)
				{
					ReconcileRequesterChunks(
						requesterId, prefabId, new[] { cell }, (Orientation)orientation);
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
			bool instantBuild)
		{
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			try
			{
				var priority = new PrioritySetting((PriorityScreen.PriorityClass)priorityClass, priorityValue);
				BuildingLifecycleApplier.HostPlaceUtilityPath(
					prefabId, pathChunks, materialTags, facadeId, priority, instantBuild);
				ProcessHostDirty();
				ReconcileRequesterChunksFromPath(requesterId, prefabId, pathChunks);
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
				SendChunkSnapshotToPlayer(requesterId, chunk);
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
