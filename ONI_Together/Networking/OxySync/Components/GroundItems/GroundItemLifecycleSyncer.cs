using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.GroundItems;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.Packets.World;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("GroundItems")]
	[SyncPriority(250)]
	public class GroundItemLifecycleSyncer : NetworkBehaviour
	{
		public static GroundItemLifecycleSyncer Instance { get; private set; }
		public static bool IsApplyingReconciliation { get; internal set; }

		private const float HostInitialSweepDelay = 2f;
		private const float HostSweepInterval = 60f;
		private const float HostMinManifestInterval = 0.25f;
		private const float ManifestPublishInterval = 30f;
		private const float ClientManifestInitialDelay = 2f;
		private const float ClientManifestRetryInterval = 2f;
		private const float ClientManifestRefreshInterval = 30f;
		private const float RegionRequestThrottle = 1f;
		private const float LiveSpawnGraceWindow = 3f;
		private const float StuckFallingGrace = 1.5f;
		private const int MaxManifestBlobBytes = 800;
		private const int MaxSnapshotBlobBytes = 800;

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private GroundItemPresenceDomain _domain;
		private ChunkReconciliationEngine<int, GroundItemReconRecord> _engine;

		private int _hostWorldSignature;
		private bool _hostInitialized;
		private bool _hostHasPublishedManifest;
		private float _hostSweepTimer;
		private float _hostManifestTimer;
		private bool _forceManifestPublish;

		private int _clientWorldSignature;
		private float _clientRequestTimer;
		private bool _clientHasManifest;
		private byte[] _pendingWorldManifestBlob;
		private readonly List<int> _pendingRegionMismatchWorlds = new List<int>();
		private float _lastRegionRequestTime = -10f;
		private int _nextChunkSnapshotId = 1;
		private float _fogRevealTimer;
		private readonly List<long> _revealedChunkKeys = new List<long>();
		private readonly Dictionary<int, float> _clientLocalSpawnTimes = new Dictionary<int, float>();
		private readonly Dictionary<int, float> _stuckFallingSince = new Dictionary<int, float>();

		public static bool CanBroadcastLive =>
			Instance != null &&
			MultiplayerSession.IsHost &&
			MultiplayerSession.InActiveSession &&
			MultiplayerSession.ConnectedPlayers.Count > 0 &&
			!GameServerHardSync.IsHardSyncInProgress &&
			Game.Instance != null &&
			Game.Instance.isSpawned &&
			!IsApplyingReconciliation;

		public override void OnSpawn()
		{
			NetId = nameof(GroundItemLifecycleSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
			InterestGroup = -1;
			SyncInterval = 0.1f;

			_domain = new GroundItemPresenceDomain(this);
			_engine = new ChunkReconciliationEngine<int, GroundItemReconRecord>(_domain);
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;

			_clientLocalSpawnTimes.Clear();
			_stuckFallingSince.Clear();
			_pendingRegionMismatchWorlds.Clear();
			_revealedChunkKeys.Clear();
			_pendingWorldManifestBlob = null;
			_domain?.ClearRegistry();
			_engine?.ResetClientState();
			_engine?.ResetHostState();
			base.OnCleanUp();
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			if (MultiplayerSession.IsHost)
			{
				UpdateHost();
				return;
			}
			if (MultiplayerSession.IsClient)
				UpdateClient();
		}

		private void UpdateHost()
		{
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;

			int signature = GetWorldSignature();
			if (signature != _hostWorldSignature)
			{
				_hostWorldSignature = signature;
				_hostInitialized = false;
				_hostHasPublishedManifest = false;
				_hostSweepTimer = 0f;
				_hostManifestTimer = 0f;
				_forceManifestPublish = true;
				_engine.ResetHostState();
			}

			float dt = Time.unscaledDeltaTime;
			_hostSweepTimer += dt;
			if (!_hostInitialized)
			{
				if (_hostSweepTimer >= HostInitialSweepDelay)
				{
					RebuildHostRecords();
					_hostInitialized = true;
					_hostSweepTimer = 0f;
					_forceManifestPublish = true;
				}
			}
			else if (_hostSweepTimer >= HostSweepInterval)
			{
				_hostSweepTimer = 0f;
				RebuildHostRecords();
				_forceManifestPublish = true;
			}

			if (!_hostInitialized)
				return;

			_hostManifestTimer += dt;
			bool shouldPublishNow = _forceManifestPublish
				&& (!_hostHasPublishedManifest || _hostManifestTimer >= HostMinManifestInterval);
			if (shouldPublishNow || _hostManifestTimer >= ManifestPublishInterval)
			{
				_hostManifestTimer = 0f;
				PublishWorldManifest();
			}
		}

		private void UpdateClient()
		{
			if (!inSession)
			{
				if (_clientWorldSignature != 0)
					ResetClientWorld(0);
				return;
			}
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;

			int signature = GetWorldSignature();
			if (signature != _clientWorldSignature)
				ResetClientWorld(signature);

			_engine.Prune(Time.unscaledTime);

			float dt = Time.unscaledDeltaTime;
			_clientRequestTimer += dt;

			if (!_clientHasManifest && _pendingWorldManifestBlob == null)
			{
				float interval = _clientRequestTimer == 0f ? ClientManifestInitialDelay : ClientManifestRetryInterval;
				if (_clientRequestTimer >= interval)
				{
					_clientRequestTimer = 0f;
					_engine?.Diagnostics.RecordWorldManifestRequest();
					CallCommand(nameof(CmdRequestWorldManifest));
				}
			}
			else if (_clientHasManifest && _clientRequestTimer >= ClientManifestRefreshInterval)
			{
				_clientRequestTimer = 0f;
				_engine?.Diagnostics.RecordWorldManifestRequest();
				CallCommand(nameof(CmdRequestWorldManifest));
			}

			FlushPendingWorldManifest();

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

			if (_pendingRegionMismatchWorlds.Count > 0 && Time.unscaledTime - _lastRegionRequestTime >= RegionRequestThrottle)
			{
				_lastRegionRequestTime = Time.unscaledTime;
				var worlds = new List<int>(_pendingRegionMismatchWorlds);
				_pendingRegionMismatchWorlds.Clear();
				worlds.Sort();
				_engine?.Diagnostics.RecordRegionManifestRequest();
				CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, worlds);
			}
		}

		private void ResetClientWorld(int signature)
		{
			_clientWorldSignature = signature;
			_clientRequestTimer = 0f;
			_clientHasManifest = false;
			_pendingWorldManifestBlob = null;
			_pendingRegionMismatchWorlds.Clear();
			_lastRegionRequestTime = -10f;
			_fogRevealTimer = 0f;
			_revealedChunkKeys.Clear();
			_clientLocalSpawnTimes.Clear();
			_engine.ResetClientState();
		}

		private void FlushPendingWorldManifest()
		{
			if (_pendingWorldManifestBlob == null || Grid.WidthInCells <= 0)
				return;

			byte[] blob = _pendingWorldManifestBlob;
			_pendingWorldManifestBlob = null;
			var mismatches = new List<int>();
			if (!_engine.ProcessWorldManifestBlob(blob, mismatches))
			{
				DebugConsole.LogWarning("[GroundItemLifecycle] Ignored malformed ground item world manifest");
				return;
			}

			_clientHasManifest = true;
			if (mismatches.Count > 0)
			{
				_pendingRegionMismatchWorlds.Clear();
				_pendingRegionMismatchWorlds.AddRange(mismatches);
			}
		}

		private static int GetWorldSignature()
		{
			return Game.Instance.GetInstanceID()
				^ (Grid.WidthInCells << 16)
				^ (Grid.HeightInCells << 8);
		}

		private void RebuildHostRecords()
		{
			using var _ = Profiler.Scope();
			if (_engine == null || _domain == null)
				return;
			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			var records = _domain.CaptureHostRecords();
			_engine.RebuildHostRecords(records);
			float elapsedMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
				/ System.Diagnostics.Stopwatch.Frequency);
			_engine.Diagnostics.RecordHostSweep(records != null ? records.Count : 0, elapsedMs);
		}

		private void EnsureHostInitialized()
		{
			if (_hostInitialized || _engine == null)
				return;
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;
			if (_hostWorldSignature == 0)
				_hostWorldSignature = GetWorldSignature();
			RebuildHostRecords();
			_hostInitialized = true;
			_hostSweepTimer = 0f;
		}

		private void PublishWorldManifest()
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.IsHost || _engine == null)
				return;
			EnsureHostInitialized();
			if (!_hostInitialized)
				return;

			_worldManifestBlob = _engine.BuildWorldManifestBlob();
			MarkSyncVarAsDirty(WorldManifestHash);
			_forceManifestPublish = false;
			_hostHasPublishedManifest = true;
			_hostManifestTimer = 0f;
		}

		private void OnWorldManifestChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;
			if (newValue == null || newValue.Length == 0)
				return;
			_pendingWorldManifestBlob = newValue;
		}

		public void NotifyItemSpawned(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;
			if (CarryStorageItemApplier.IsApplying)
				return;
			if (!_domain.Register(go))
				return;

			if (MultiplayerSession.IsHost)
			{
				if (!_hostInitialized)
					return;
				if (!_domain.TryCaptureHostRecord(go, out var record))
					return;

				_engine.UpsertHostRecord(record);
				_forceManifestPublish = true;
				if (CanBroadcastLive)
					BroadcastSpawnRpc(record);
			}
			else if (MultiplayerSession.IsClient)
			{
				if (_domain.TryGetItemKey(go, out int key, out bool hasIdentity) && hasIdentity && key != 0)
				{
					bool expectedSpawn = _clientLocalSpawnTimes.ContainsKey(key)
						|| CarryStorageItemApplier.IsExpectedGroundSpawn(key);
					_clientLocalSpawnTimes[key] = Time.unscaledTime;
					if (_clientHasManifest && !IsApplyingReconciliation && !expectedSpawn)
						DebugConsole.LogWarning($"[GroundItemLifecycle] Client spawned local ground item outside reconciliation: NetId={key} prefab='{go.PrefabID().Name}' world={go.GetMyWorldId()} cell={Grid.PosToCell(go)}");
				}
			}
		}

		/// <summary>
		/// Used by SpawnUtils/Scenario for prefabs that are already spawned on the host.
		/// The OnSpawn hook usually gets there first; duplicate live spawns are idempotent.
		/// </summary>
		public void BroadcastSpawn(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;
			if (!MultiplayerSession.IsHost)
				return;
			if (!_domain.Register(go))
				return;
			if (!_hostInitialized)
				return;
			if (!_domain.TryCaptureHostRecord(go, out var record))
				return;

			_engine.UpsertHostRecord(record);
			_forceManifestPublish = true;
			if (CanBroadcastLive)
				BroadcastSpawnRpc(record);
		}

		/// <summary>
		/// Announces an item that came out of a building and may still be falling.
		/// </summary>
		public void BroadcastDrop(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || !_hostInitialized || !CanBroadcastLive || !GroundItemPresenceDomain.IsLooseItem(go)
				|| !_domain.BuildRecord(go, out var record))
				return;
			if (record.NetId == 0)
				record.NetId = GroundItemPresenceDomain.EnsureIdentity(go, 0);
			if (record.NetId == 0)
				return;
			byte[] payload = GroundItemReconRecordListCodec.Instance.Encode(new List<GroundItemReconRecord>(1) { record });
			CallClientRpc(nameof(RpcDropItem), payload);
		}

		public void NotifyItemChanged(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;
			if (CarryStorageItemApplier.IsApplying)
				return;
			if (!GroundItemPresenceDomain.IsGroundItem(go))
			{
				NotifyItemRemoved(go, broadcastRemoval: false);
				return;
			}
			bool wasRegistered = _domain.IsRegistered(go);
			if (!_domain.Register(go))
				return;

			if (!MultiplayerSession.IsHost || !_hostInitialized)
			{
				if (MultiplayerSession.IsClient && !wasRegistered
					&& _domain.TryGetItemKey(go, out int landedKey, out bool landedHasIdentity)
					&& landedHasIdentity && landedKey != 0)
				{
					// The client can land before the host lands/publishes the record.
					_clientLocalSpawnTimes[landedKey] = Time.unscaledTime;
				}
				return;
			}
			if (!_domain.TryCaptureHostRecord(go, out var record))
				return;

			bool hadPrevious = _engine.TryGetHostRecord(record.NetId, out var previous);
			if (hadPrevious && _domain.HashRecord(previous) == _domain.HashRecord(record))
			{
				_engine.RefreshHostRecord(record);
				return;
			}

			_engine.UpsertHostRecord(record);
			_forceManifestPublish = true;
			if (!hadPrevious && CanBroadcastLive)
				BroadcastSpawnRpc(record);
		}

		public void NotifyItemRemoved(GameObject go, bool broadcastRemoval = true)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;
			if (!_domain.TryUnregister(go, out int key, out bool hadIdentity))
				return;

			if (MultiplayerSession.IsHost)
			{
				if (_hostInitialized && hadIdentity && key != 0)
				{
					_engine.RemoveHostRecord(key);
					_forceManifestPublish = true;
				}
				if (broadcastRemoval && CanBroadcastLive && hadIdentity && key != 0)
					CallClientRpc(nameof(RpcRemoveItem), key);
			}
			else if (MultiplayerSession.IsClient && hadIdentity && key != 0)
			{
				_clientLocalSpawnTimes.Remove(key);
			}
		}

		public void NotifyItemStorageChanged(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;
			if (!GroundItemPresenceDomain.IsGroundItem(go))
			{
				// StorageItemPacket / CarryStorageSyncer / storage syncers own the
				// visual transition into a container. Presence is updated here, and the
				// chunk snapshot removes any client ground copy that those paths missed.
				NotifyItemRemoved(go, broadcastRemoval: false);
				return;
			}
			if (_domain.IsRegistered(go))
				NotifyItemChanged(go);
			else
				NotifyItemSpawned(go);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestWorldManifest()
		{
			using var _ = Profiler.Scope();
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
			EnsureHostInitialized();

			for (int i = 0; i < worldIds.Count; i++)
			{
				var blobs = _engine.BuildRegionManifestBlobs(worldIds[i], MaxManifestBlobBytes);
				for (int j = 0; j < blobs.Count; j++)
					CallTargetRpc(requesterId, nameof(TargetRpcRegionManifests), blobs[j]);
			}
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
				DebugConsole.LogWarning("[GroundItemLifecycle] Ignored malformed ground item region manifest");
				return;
			}
			if (mismatches.Count > 0)
			{
				mismatches.Sort();
				_engine?.Diagnostics.RecordChunkManifestRequest();
				CallCommand(nameof(CmdRequestChunkManifests), MultiplayerSession.LocalUserID, mismatches);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkManifests(ulong requesterId, List<long> regionKeys)
		{
			using var _ = Profiler.Scope();
			if (!isServer || regionKeys == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			EnsureHostInitialized();

			var regions = new List<ReconRegionKey>(regionKeys.Count);
			for (int i = 0; i < regionKeys.Count; i++)
				regions.Add(ReconRegionKey.FromLong(regionKeys[i]));

			var blobs = _engine.BuildChunkManifestBlobs(regions, MaxManifestBlobBytes);
			for (int i = 0; i < blobs.Count; i++)
				CallTargetRpc(requesterId, nameof(TargetRpcChunkManifests), blobs[i]);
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
				DebugConsole.LogWarning("[GroundItemLifecycle] Ignored malformed ground item chunk manifest");
				return;
			}
			if (mismatches.Count > 0)
			{
				mismatches.Sort();
				_engine?.Diagnostics.RecordChunkSnapshotRequest();
				_engine?.Monitor.MarkSnapshotsRequested(mismatches);
				CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, mismatches);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkSnapshots(ulong requesterId, List<long> chunkKeys)
		{
			using var _ = Profiler.Scope();
			if (!isServer || chunkKeys == null || !MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			EnsureHostInitialized();

			for (int i = 0; i < chunkKeys.Count; i++)
				SendChunkSnapshotToPlayer(requesterId, ReconChunkKey.FromLong(chunkKeys[i]));
		}

		private void SendChunkSnapshotToPlayer(ulong playerId, ReconChunkKey chunk)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !MultiplayerSession.InActiveSession)
				return;
			EnsureHostInitialized();
			if (!_hostInitialized || playerId == MultiplayerSession.HostUserID)
				return;

			int snapshotId = _nextChunkSnapshotId++;
			if (_nextChunkSnapshotId <= 0)
				_nextChunkSnapshotId = 1;

			RefreshHostRecordsForSnapshot();
			var packets = _engine.BuildChunkSnapshotPackets(chunk, MaxSnapshotBlobBytes, playerId);
			for (int i = 0; i < packets.Count; i++)
			{
				var packet = packets[i];
				CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart),
					chunk.ToLong(), snapshotId, packet.Revision, packet.IsLast, packet.Payload);
			}
		}

		private void RefreshHostRecordsForSnapshot()
		{
			if (_domain == null || _engine == null)
				return;
			var records = _domain.CaptureHostRecords();
			for (int i = 0; i < records.Count; i++)
				_engine.RefreshHostRecord(records[i]);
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
					DebugConsole.LogWarning("[GroundItemLifecycle] Ignored malformed ground item chunk snapshot part");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[GroundItemLifecycle] Error applying ground item chunk snapshot: {ex.Message}");
			}
		}

		private void BroadcastSpawnRpc(GroundItemReconRecord record)
		{
			var list = new List<GroundItemReconRecord>(1) { record };
			byte[] payload = GroundItemReconRecordListCodec.Instance.Encode(list);
			CallClientRpc(nameof(RpcSpawnItem), payload);
		}

		[ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediate)]
		private void RpcSpawnItem(byte[] payload)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession)
				return;

			if (!GroundItemReconRecordListCodec.Instance.TryDecode(payload, out var records)
				|| records == null || records.Count == 0)
			{
				DebugConsole.LogWarning("[GroundItemLifecycle] Ignored malformed ground item spawn payload");
				return;
			}

			bool previousApplying = IsApplyingReconciliation;
			IsApplyingReconciliation = true;
			try
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					bool existed = _domain.TryFindItemByNetId(record.NetId, out var existingItem);
					if (SpawnOrUpdateItem(record) != null && !existed)
						_clientLocalSpawnTimes[record.NetId] = Time.unscaledTime;
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[GroundItemLifecycle] Error spawning ground item: {ex.Message}");
			}
			finally
			{
				IsApplyingReconciliation = previousApplying;
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediate)]
		private void RpcDropItem(byte[] payload)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession
				|| !GroundItemReconRecordListCodec.Instance.TryDecode(payload, out var records) || records == null)
				return;
			// It was stored before it was dropped. Without this the client remembers "stored, delete it"
			// and kills the item the moment it shows up. Yes, we shipped that shit.
			for (int i = 0; i < records.Count; i++)
				StorageItemPacket.TryConsumePending(records[i].NetId);
			RpcSpawnItem(payload);
		}

		[ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediate)]
		private void RpcRemoveItem(int netId)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession || netId == 0 || _domain == null)
				return;

			if (!_domain.TryFindItemByNetId(netId, out var go, allowPending: true) || go == null)
			{
				// The host's item already landed on a pile and merged, ours is still in the air.
				if (!NetworkIdentityRegistry.TryGet(netId, out var identity) || identity == null
					|| !GroundItemPresenceDomain.IsFalling(identity.gameObject))
					return;
				go = identity.gameObject;
			}

			bool previousApplying = IsApplyingReconciliation;
			IsApplyingReconciliation = true;
			try
			{
				DestroyLocalItem(go, netId);
			}
			finally
			{
				IsApplyingReconciliation = previousApplying;
			}
		}

		internal void ReconcileChunkItems(ReconChunkKey chunk, IReadOnlyList<GroundItemReconRecord> records)
		{
			using var _ = Profiler.Scope();
			long start = System.Diagnostics.Stopwatch.GetTimestamp();

			var authoritative = new Dictionary<int, GroundItemReconRecord>();
			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record.NetId != 0)
						authoritative[record.NetId] = record;
				}
			}

			var localItems = new List<GameObject>();
			_domain.CollectItemsInChunk(chunk, localItems);
			var localById = new Dictionary<int, List<GameObject>>();
			var extras = new List<GameObject>();
			var removedKeys = new List<int>();
			var spawnedKeys = new List<int>();
			int removed = 0, spawned = 0, updated = 0, rekeyed = 0;
			bool previousApplying = IsApplyingReconciliation;
			IsApplyingReconciliation = true;
			try
			{
				for (int i = 0; i < localItems.Count; i++)
				{
					var go = localItems[i];
					if (go == null)
						continue;

					if (!_domain.TryGetItemKey(go, out int key, out bool hasIdentity) || !hasIdentity || key == 0
						|| !authoritative.ContainsKey(key))
					{
						extras.Add(go);
						continue;
					}

					if (!localById.TryGetValue(key, out var list))
					{
						list = new List<GameObject>();
						localById[key] = list;
					}
					list.Add(go);
				}

				foreach (var kvp in localById)
				{
					var list = kvp.Value;
					if (list.Count <= 1)
						continue;
					var keep = ChooseDuplicateToKeep(kvp.Key, list);
					for (int i = 0; i < list.Count; i++)
					{
						if (list[i] == null || list[i] == keep)
							continue;
						DestroyLocalItem(list[i], kvp.Key, unregisterIdentity: false);
						removed++;
						removedKeys.Add(kvp.Key);
					}
					list.Clear();
					if (keep != null)
					{
						list.Add(keep);
						if (keep.TryGetComponent<NetworkIdentity>(out var keepIdentity) && keepIdentity != null)
						{
							NetworkIdentityRegistry.RegisterExisting(keepIdentity, kvp.Key);
							OxySyncManager.OnIdentityNetIdChanged(keepIdentity, kvp.Key, kvp.Key);
						}
					}
				}

				PruneClientSpawnTimes();

				var usedExtras = new HashSet<GameObject>();
				var missing = new List<GroundItemReconRecord>();
				foreach (var kvp in authoritative)
				{
					var record = kvp.Value;
					if (localById.TryGetValue(record.NetId, out var list) && list.Count > 0 && list[0] != null)
					{
						var existing = list[0];
						if (GroundItemMatches(existing, record))
						{
							UpdateExistingItem(existing, record);
							_domain.UpdateEntryFromRecord(existing, record);
							updated++;
							continue;
						}

						DestroyLocalItem(existing, record.NetId);
						removed++;
						removedKeys.Add(record.NetId);
					}

					var matchedExtra = FindMatchingExtra(record, extras, usedExtras);
					if (matchedExtra != null)
					{
						if (_domain.TryGetItemKey(matchedExtra, out int oldKey, out bool hadOldIdentity) && hadOldIdentity && oldKey != 0)
							_clientLocalSpawnTimes.Remove(oldKey);
						if (RekeyExistingItem(matchedExtra, record))
						{
							usedExtras.Add(matchedExtra);
							localById[record.NetId] = new List<GameObject> { matchedExtra };
							rekeyed++;
							updated++;
							continue;
						}
					}

					if (TryAdoptExistingItem(record))
					{
						updated++;
						continue;
					}

					missing.Add(record);
				}

				for (int i = 0; i < extras.Count; i++)
				{
					var go = extras[i];
					if (go == null || usedExtras.Contains(go))
						continue;

					if (_domain.TryGetItemKey(go, out int key, out bool hasIdentity) && hasIdentity && key != 0)
					{
						if (IsRecentlySpawned(key))
							continue;
						DestroyLocalItem(go, key);
						removed++;
						removedKeys.Add(key);
						continue;
					}

					if (_domain.IsRecentlyRegistered(go, LiveSpawnGraceWindow))
						continue;
					DestroyLocalItem(go, 0);
					removed++;
					removedKeys.Add(0);
				}

				for (int i = 0; i < missing.Count; i++)
				{
					var record = missing[i];
					if (SpawnOrUpdateItem(record) != null)
					{
						spawned++;
						spawnedKeys.Add(record.NetId);
						_clientLocalSpawnTimes[record.NetId] = Time.unscaledTime;
					}
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[GroundItemLifecycle] Error reconciling chunk {chunk.WorldId}:{chunk.ChunkX},{chunk.ChunkY}: {ex.Message}");
			}
			finally
			{
				IsApplyingReconciliation = previousApplying;
			}

			if (removed > 0 || spawned > 0 || rekeyed > 0)
			{
				DebugConsole.Log($"[GroundItemLifecycle] Reconciled chunk {chunk.WorldId}:{chunk.ChunkX},{chunk.ChunkY}: removed={removed}, spawned={spawned}, rekeyed={rekeyed}, updated={updated}, authoritative={authoritative.Count}, local={localItems.Count}");
				if (removedKeys.Count > 0)
					DebugConsole.Log($"[GroundItemLifecycle] Removed keys: {FormatKeys(removedKeys)}");
				if (spawnedKeys.Count > 0)
					DebugConsole.Log($"[GroundItemLifecycle] Spawned keys: {FormatKeys(spawnedKeys)}");
			}

			float elapsedMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
				/ System.Diagnostics.Stopwatch.Frequency);
			_engine?.Diagnostics.RecordReconcile(chunk, authoritative.Count, removed, spawned, updated, elapsedMs);
		}

		private static string FormatKeys(List<int> keys)
		{
			int count = Math.Min(keys.Count, 8);
			var parts = new string[count];
			for (int i = 0; i < count; i++)
				parts[i] = keys[i].ToString();
			string suffix = keys.Count > count ? $", +{keys.Count - count} more" : string.Empty;
			return string.Join(", ", parts) + suffix;
		}

		private static GameObject FindMatchingExtra(GroundItemReconRecord record, List<GameObject> extras, HashSet<GameObject> usedExtras)
		{
			GameObject best = null;
			float bestScore = float.MaxValue;
			for (int i = 0; i < extras.Count; i++)
			{
				var go = extras[i];
				if (go == null || usedExtras.Contains(go))
					continue;
				if (!GroundItemMatches(go, record))
					continue;
				float distance = Vector3.Distance(go.transform.position, record.Position);
				if (distance > 2f)
					continue;
				if (distance < bestScore)
				{
					bestScore = distance;
					best = go;
				}
			}
			return best;
		}

		private bool RekeyExistingItem(GameObject go, GroundItemReconRecord record)
		{
			if (go == null)
				return false;
			try
			{
				var identity = go.AddOrGet<NetworkIdentity>();
				identity.OverrideNetId(record.NetId);
				UpdateExistingItem(go, record);
				_domain.UpdateEntryFromRecord(go, record);
				return true;
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[GroundItemLifecycle] Failed to rekey ground item {go.name} to NetId {record.NetId}: {ex.Message}");
				return false;
			}
		}

		private bool TryAdoptStuckFallingItem(GroundItemReconRecord record, out GameObject adopted)
		{
			adopted = null;
			if (record.NetId == 0)
				return false;
			if (!NetworkIdentityRegistry.TryGet(record.NetId, out var identity) || identity == null || identity.gameObject == null)
				return false;

			var go = identity.gameObject;
			if (!GroundItemPresenceDomain.IsFalling(go) || !GroundItemMatches(go, record))
			{
				_stuckFallingSince.Remove(record.NetId);
				return false;
			}

			if (!_stuckFallingSince.TryGetValue(record.NetId, out float since))
			{
				_stuckFallingSince[record.NetId] = Time.unscaledTime;
				return false;
			}
			if (Time.unscaledTime - since < StuckFallingGrace)
				return false;

			int cell = Grid.PosToCell(go);
			int below = Grid.CellBelow(cell);
			bool belowSolid = Grid.IsValidCell(below) && Grid.Solid[below];
			DebugConsole.LogWarning($"[GroundItemLifecycle] Force-landing stuck falling NetId {record.NetId} after {Time.unscaledTime - since:F1}s (prefab='{record.PrefabTag}' clientCell={cell} hostCell={Grid.PosToCell(record.Position)} belowSolid={belowSolid})");
			GameComps.Gravities.Remove(go);
			if (go.TryGetComponent<Pickupable>(out var pickupable) && pickupable != null)
				pickupable.handleFallerComponents = false;
			go.transform.SetPosition(record.Position);
			UpdateExistingItem(go, record);
			_domain.Register(go);
			_domain.UpdateEntryFromRecord(go, record);
			_stuckFallingSince.Remove(record.NetId);
			adopted = go;
			return true;
		}

		private bool TryAdoptExistingItem(GroundItemReconRecord record)
		{
			if (record.NetId == 0)
				return false;
			if (TryAdoptStuckFallingItem(record, out _))
				return true;
			if (!_domain.TryFindItemByNetId(record.NetId, out var go, allowPending: true) || go == null)
				return false;
			if (!GroundItemMatches(go, record))
				return false;
			UpdateExistingItem(go, record);
			_domain.UpdateEntryFromRecord(go, record);
			return true;
		}

		private GameObject SpawnOrUpdateItem(GroundItemReconRecord record)
		{
			if (record.NetId == 0 || string.IsNullOrEmpty(record.PrefabTag))
				return null;
			if (CarryStorageItemApplier.IsSpawnSuppressed(record.NetId))
				return null;

			if (_domain.TryFindItemByNetId(record.NetId, out var existing, allowPending: true) && existing != null)
			{
				if (GroundItemMatches(existing, record))
				{
					UpdateExistingItem(existing, record);
					_domain.Register(existing);
					_domain.UpdateEntryFromRecord(existing, record);
					return existing;
				}
				DestroyLocalItem(existing, record.NetId);
			}

			if (NetworkIdentityRegistry.TryGet(record.NetId, out var identity) && identity != null && identity.gameObject != null)
			{
				var existingGo = identity.gameObject;
				// The client kept the real item object in a carrier Storage; the host says it is
				// on the ground now (dropped/emptied), so put the same object back in the world.
				if (existingGo.TryGetComponent<Pickupable>(out var existingPickupable) && existingPickupable != null
					&& existingPickupable.storage != null && GroundItemMatches(existingGo, record))
				{
					CarryStorageItemApplier.MoveToWorld(existingGo, record.Position);
					UpdateExistingItem(existingGo, record);
					if (_domain.Register(existingGo))
						_domain.UpdateEntryFromRecord(existingGo, record);
					return existingGo;
				}
				if (GroundItemPresenceDomain.IsFalling(existingGo) && GroundItemMatches(existingGo, record))
				{
					return TryAdoptStuckFallingItem(record, out var landedGo) ? landedGo : null;
				}
				if ((GroundItemPresenceDomain.IsGroundItem(existingGo) || GroundItemPresenceDomain.IsGroundItemCandidate(existingGo)) && GroundItemMatches(existingGo, record))
				{
					UpdateExistingItem(existingGo, record);
					_domain.Register(existingGo);
					_domain.UpdateEntryFromRecord(existingGo, record);
					return existingGo;
				}
				// still falling here, in a world the host's has left (a rocket interior that was taken down): made anew
				if (GroundItemPresenceDomain.IsFalling(existingGo) && existingGo.GetMyWorldId() != record.WorldId
					&& existingGo.PrefabID().Name == record.PrefabTag)
				{
					DestroyLocalItem(existingGo, record.NetId);
				}
				else
				{
					DebugConsole.LogWarning($"[GroundItemLifecycle] NetId {record.NetId} already belongs to non-ground object '{existingGo.name}'; not spawning ground item prefab='{record.PrefabTag}' substance={record.IsSubstance} world={record.WorldId} cell={Grid.PosToCell(record.Position)} state=[{GroundItemPresenceDomain.DescribeGroundItemState(existingGo)}]");
					return null;
				}
			}

			var go = SpawnNewItem(record);
			if (go == null)
				return null;

			if (StorageItemPacket.TryConsumePending(record.NetId))
			{
				DestroyLocalItem(go, record.NetId);
				return null;
			}

			if (GroundItemPresenceDomain.IsGroundItemCandidate(go))
			{
				_domain.Register(go);
				_domain.UpdateEntryFromRecord(go, record);
			}
			return go;
		}

		private GameObject SpawnNewItem(GroundItemReconRecord record)
		{
			using var _ = Profiler.Scope();

			if (record.IsSubstance)
			{
				var element = ElementLoader.FindElementByHash((SimHashes)record.ElementId);
				if (element == null || element.substance == null)
				{
					DebugConsole.LogWarning($"[GroundItemLifecycle] Could not resolve substance for element {record.ElementId} (NetId {record.NetId})");
					return null;
				}

				GameObject go = element.substance.SpawnResource(
					record.Position,
					record.Mass,
					record.Temperature,
					record.DiseaseIdx,
					record.DiseaseCount,
					prevent_merge: true);
				if (go == null)
					return null;

				var identity = go.AddOrGet<NetworkIdentity>();
				identity.OverrideNetId(record.NetId);
				if (!record.IsActive)
					go.SetActive(false);
				return go;
			}

			GameObject prefab = Assets.GetPrefab(new Tag(record.PrefabTag));
			if (prefab == null)
				prefab = Assets.GetPrefab(record.PrefabTag);
			if (prefab == null)
			{
				DebugConsole.LogWarning($"[GroundItemLifecycle] Could not find prefab '{record.PrefabTag}' (NetId {record.NetId})");
				return null;
			}

			GameObject spawned = Util.KInstantiate(prefab, record.Position);
			if (spawned == null)
				return null;

			spawned.transform.SetPosition(record.Position);
			var spawnedIdentity = spawned.AddOrGet<NetworkIdentity>();
			spawnedIdentity.NetId = record.NetId;
			spawned.SetActive(record.IsActive);
			ApplyPrimaryData(spawned, record);
			spawnedIdentity.OverrideNetId(record.NetId);
			return spawned;
		}

		private static void ApplyPrimaryData(GameObject go, GroundItemReconRecord record)
		{
			if (go == null)
				return;
			if (go.TryGetComponent<PrimaryElement>(out var primaryElement) && primaryElement != null)
			{
				if (record.Mass > 0f)
					primaryElement.Mass = record.Mass;
				if (record.Temperature > 0f)
					primaryElement.Temperature = record.Temperature;
				if (record.DiseaseIdx != byte.MaxValue && record.DiseaseCount > 0)
					primaryElement.AddDisease(record.DiseaseIdx, record.DiseaseCount, "Ground item reconciliation");
			}
		}

		private static void UpdateExistingItem(GameObject go, GroundItemReconRecord record)
		{
			if (go == null)
				return;

			if (Vector3.Distance(go.transform.position, record.Position) > 0.01f)
				go.transform.SetPosition(record.Position);
			if (go.activeInHierarchy != record.IsActive)
				go.SetActive(record.IsActive);
		}

		private static bool GroundItemMatches(GameObject go, GroundItemReconRecord record)
		{
			if (go == null || record.NetId == 0)
				return false;
			if (go.GetMyWorldId() != record.WorldId)
				return false;

			string prefabTag = string.Empty;
			if (go.TryGetComponent<KPrefabID>(out var kpid) && kpid != null)
				prefabTag = kpid.PrefabTag.Name;
			if (string.IsNullOrEmpty(prefabTag))
				prefabTag = go.PrefabID().Name;
			if (!string.Equals(prefabTag, record.PrefabTag, StringComparison.Ordinal))
				return false;

			bool isSubstance = false;
			int elementId = 0;
			if (go.TryGetComponent<PrimaryElement>(out var pe) && pe != null)
			{
				elementId = (int)pe.ElementID;
				isSubstance = pe.Element != null
					&& pe.Mass > 0f
					&& pe.ElementID != SimHashes.Creature
					&& pe.ElementID != SimHashes.Void
					&& go.TryGetComponent<SubstanceChunk>(out _);
			}

			if (isSubstance != record.IsSubstance)
				return false;
			if (record.IsSubstance && elementId != record.ElementId)
				return false;
			return true;
		}

		private static GameObject ChooseDuplicateToKeep(int netId, List<GameObject> list)
		{
			if (NetworkIdentityRegistry.TryGet(netId, out var identity) && identity != null)
			{
				var registeredGo = identity.gameObject;
				for (int i = 0; i < list.Count; i++)
				{
					if (list[i] == registeredGo)
						return registeredGo;
				}
			}

			for (int i = 0; i < list.Count; i++)
			{
				if (list[i] != null)
					return list[i];
			}
			return null;
		}

		private void DestroyLocalItem(GameObject go, int netId, bool unregisterIdentity = true)
		{
			if (go != null)
				_domain?.TryUnregister(go, out _, out _);
			if (go != null)
				Util.KDestroyGameObject(go);
			if (unregisterIdentity && netId != 0)
			{
				if (go != null && go.TryGetComponent<NetworkIdentity>(out var identity) && identity != null)
					NetworkIdentityRegistry.Unregister(identity);
				else
					NetworkIdentityRegistry.Unregister(netId);
			}
			if (netId != 0)
				_clientLocalSpawnTimes.Remove(netId);
		}

		private bool IsRecentlySpawned(int netId)
		{
			if (netId == 0)
				return false;
			return _clientLocalSpawnTimes.TryGetValue(netId, out float spawnTime)
				&& Time.unscaledTime - spawnTime < LiveSpawnGraceWindow;
		}

		private void PruneClientSpawnTimes()
		{
			if (_clientLocalSpawnTimes.Count == 0)
				return;
			float cutoff = Time.unscaledTime - LiveSpawnGraceWindow;
			List<int> stale = null;
			foreach (var kvp in _clientLocalSpawnTimes)
			{
				if (kvp.Value < cutoff)
				{
					stale ??= new List<int>();
					stale.Add(kvp.Key);
				}
			}
			if (stale == null)
				return;
			for (int i = 0; i < stale.Count; i++)
				_clientLocalSpawnTimes.Remove(stale[i]);
		}
	}
}
