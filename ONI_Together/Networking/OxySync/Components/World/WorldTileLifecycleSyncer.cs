using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Codecs.Tiles;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("WorldTiles")]
	[SyncPriority(250)]
	public class WorldTileLifecycleSyncer : NetworkBehaviour
	{
		public static WorldTileLifecycleSyncer Instance { get; private set; }
		public static bool IsApplyingReconciliation { get; internal set; }

		private const float HostInitialSweepDelay = 2f;
		private const float HostMinManifestInterval = 0.25f;
		private const float ManifestPublishInterval = 30f;
		private const float ClientManifestInitialDelay = 2f;
		private const float ClientManifestRetryInterval = 2f;
		private const float ClientManifestRefreshInterval = 30f;
		private const float RegionRequestThrottle = 1f;
		private const float FogRevealInterval = 0.25f;
		private const int MaxBlobBytes = 800;
		private const int SweepChunksPerFrame = 4;

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private WorldTilePresenceDomain _domain;
		private ChunkReconciliationEngine<int, WorldTileCellRecord> _engine;

		private int _hostWorldSignature;
		private bool _hostInitialized;
		private bool _hostHasPublishedManifest;
		private float _hostSweepTimer;
		private float _hostManifestTimer;
		private bool _forceManifestPublish;
		private int[] _hostShadowStates;
		private bool[] _dirtyCellFlags;
		private int[] _dirtyCellFrames;
		private readonly List<int> _dirtyCells = new List<int>();
		private List<ReconChunkKey> _sweepChunks = new List<ReconChunkKey>();
		private int _sweepChunkIndex;
		private readonly Dictionary<ReconChunkKey, List<WorldTileCellRecord>> _pendingChanges =
			new Dictionary<ReconChunkKey, List<WorldTileCellRecord>>();
		private readonly List<ReconChunkKey> _pendingChangedChunks = new List<ReconChunkKey>();

		private int _clientWorldSignature;
		private float _clientRequestTimer;
		private bool _clientHasManifest;
		private byte[] _pendingWorldManifestBlob;
		private readonly List<int> _pendingRegionMismatchWorlds = new List<int>();
		private float _lastRegionRequestTime = -10f;
		private float _fogRevealTimer;
		private int _nextChunkSnapshotId = 1;
		private readonly List<long> _revealedChunkKeys = new List<long>();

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
			NetId = nameof(WorldTileLifecycleSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
			InterestGroup = -1;
			SyncInterval = 0.1f;

			_domain = new WorldTilePresenceDomain();
			_engine = new ChunkReconciliationEngine<int, WorldTileCellRecord>(_domain);

			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			InterestGroupManager.OnPlayerSubscribed += HandlePlayerSubscribed;
		}

		public override void OnCleanUp()
		{
			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			if (Instance == this)
				Instance = null;

			ClearPendingChanges();
			_dirtyCells.Clear();
			_sweepChunks.Clear();
			_pendingChangedChunks.Clear();
			_pendingRegionMismatchWorlds.Clear();
			_revealedChunkKeys.Clear();
			_pendingWorldManifestBlob = null;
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

		public static void NotifyCellMutation(int cell)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.IsHost || IsApplyingReconciliation)
				return;
			var instance = Instance;
			if (instance == null || !instance._hostInitialized || instance._engine == null)
				return;
			instance.MarkCellDirty(cell);
		}

		private void MarkCellDirty(int cell)
		{
			if (!Grid.IsValidCell(cell) || _hostShadowStates == null)
				return;
			if (cell < 0 || cell >= _hostShadowStates.Length)
				return;
			if (_dirtyCellFlags == null || _dirtyCellFlags.Length != Grid.CellCount)
			{
				_dirtyCellFlags = new bool[Grid.CellCount];
				_dirtyCellFrames = new int[Grid.CellCount];
			}
			if (_dirtyCellFlags[cell])
				return;
			_dirtyCellFlags[cell] = true;
			_dirtyCellFrames[cell] = Time.frameCount;
			_dirtyCells.Add(cell);
		}

		private static int GetWorldSignature()
		{
			return (Game.Instance != null ? Game.Instance.GetInstanceID() : 0)
				^ (Grid.WidthInCells << 16)
				^ (Grid.HeightInCells << 8)
				^ ReconWorlds.GetLayoutSignature();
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
				_hostShadowStates = null;
				_dirtyCellFlags = null;
				_dirtyCellFrames = null;
				_dirtyCells.Clear();
				ClearPendingChanges();
				_sweepChunks.Clear();
				_sweepChunkIndex = 0;
				_engine.ResetHostState();
			}

			float dt = Time.unscaledDeltaTime;
			_hostSweepTimer += dt;
			if (!_hostInitialized)
			{
				if (_hostSweepTimer >= HostInitialSweepDelay)
					EnsureHostInitialized();
				return;
			}

			_hostManifestTimer += dt;
			ProcessDirtyCells();
			ProcessRotatingSweep();
			FlushPendingChanges();

			bool shouldPublish = (_forceManifestPublish
					&& (!_hostHasPublishedManifest || _hostManifestTimer >= HostMinManifestInterval))
				|| _hostManifestTimer >= ManifestPublishInterval;
			if (shouldPublish)
				PublishWorldManifest();
		}

		private void EnsureHostInitialized()
		{
			if (_hostInitialized || _engine == null || Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;

			if (_hostWorldSignature == 0)
				_hostWorldSignature = GetWorldSignature();

			long start = System.Diagnostics.Stopwatch.GetTimestamp();
			int cellCount = Grid.CellCount;
			_hostShadowStates = new int[cellCount];
			for (int cell = 0; cell < cellCount; cell++)
				_hostShadowStates[cell] = WorldTilePresenceDomain.GetStructuralState(cell);

			_dirtyCellFlags = new bool[cellCount];
			_dirtyCellFrames = new int[cellCount];
			_dirtyCells.Clear();
			_engine.RebuildHostRecords(_domain.CaptureHostRecords());

			_sweepChunks.Clear();
			var worlds = _domain.GetKnownWorldIds();
			if (worlds != null)
			{
				for (int i = 0; i < worlds.Count; i++)
				{
					var chunks = ReconWorlds.GetWorldChunks(worlds[i]);
					if (chunks != null)
						_sweepChunks.AddRange(chunks);
				}
			}
			_sweepChunkIndex = 0;

			_hostInitialized = true;
			_hostHasPublishedManifest = false;
			_hostSweepTimer = 0f;
			_hostManifestTimer = 0f;
			_forceManifestPublish = true;

			float elapsedMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
				/ System.Diagnostics.Stopwatch.Frequency);
			_engine.Diagnostics.RecordHostSweep(_sweepChunks.Count, elapsedMs);
		}

		private void ProcessDirtyCells()
		{
			if (_dirtyCells.Count == 0)
				return;

			int write = 0;
			for (int i = 0; i < _dirtyCells.Count; i++)
			{
				int cell = _dirtyCells[i];
				bool changed = ReconcileHostCell(cell);
				int markedFrame = _dirtyCellFrames != null && cell >= 0 && cell < _dirtyCellFrames.Length
					? _dirtyCellFrames[cell]
					: Time.frameCount;
				bool retry = !changed && Time.frameCount - markedFrame < 2;
				if (retry)
				{
					_dirtyCells[write++] = cell;
					continue;
				}
				if (_dirtyCellFlags != null && cell >= 0 && cell < _dirtyCellFlags.Length)
					_dirtyCellFlags[cell] = false;
			}
			if (write < _dirtyCells.Count)
				_dirtyCells.RemoveRange(write, _dirtyCells.Count - write);
		}

		private void ProcessRotatingSweep()
		{
			if (_sweepChunks.Count == 0)
				return;

			int count = Math.Min(SweepChunksPerFrame, _sweepChunks.Count);
			for (int i = 0; i < count; i++)
			{
				if (_sweepChunkIndex >= _sweepChunks.Count)
					_sweepChunkIndex = 0;
				var chunk = _sweepChunks[_sweepChunkIndex++];
				ScanHostChunk(chunk);
			}
		}

		private void ScanHostChunk(ReconChunkKey chunk)
		{
			for (int local = 0; local < 256; local++)
			{
				if (!WorldTilePresenceDomain.TryGetChunkCell(chunk, local, out int cell))
					continue;
				ReconcileHostCell(cell);
			}
		}

		private bool ReconcileHostCell(int cell)
		{
			if (_hostShadowStates == null || cell < 0 || cell >= _hostShadowStates.Length)
				return false;

			int oldState = _hostShadowStates[cell];
			int newState = cell < Grid.CellCount ? WorldTilePresenceDomain.GetStructuralState(cell) : 0;
			if (oldState == newState)
				return false;
			_hostShadowStates[cell] = newState;

			bool worldValid = Grid.IsValidCell(cell) && Grid.WorldIdx != null;
			int worldId = worldValid ? Grid.WorldIdx[cell] : -1;
			if (worldId < 0 || worldId == byte.MaxValue)
				worldValid = false;

			WorldTileCellRecord record;
			if (newState != 0 && worldValid)
			{
				record = WorldTilePresenceDomain.CaptureCellRecord(cell, worldId);
				_engine.UpsertHostRecord(record);
			}
			else
			{
				_engine.RemoveHostRecord(cell);
				if (!worldValid)
					return true;
				record = new WorldTileCellRecord
				{
					WorldId = worldId,
					Cell = cell,
					DiseaseIdx = byte.MaxValue,
					Present = false,
				};
			}

			var chunk = ReconChunkKey.FromCell(worldId, cell);
			if (!_pendingChanges.TryGetValue(chunk, out var list))
			{
				list = new List<WorldTileCellRecord>();
				_pendingChanges[chunk] = list;
				_pendingChangedChunks.Add(chunk);
			}
			list.Add(record);
			_forceManifestPublish = true;
			return true;
		}

		private void RefreshHostChunk(ReconChunkKey chunk)
		{
			if (_hostShadowStates == null)
				return;

			bool changed = false;
			for (int local = 0; local < 256; local++)
			{
				if (!WorldTilePresenceDomain.TryGetChunkCell(chunk, local, out int cell))
					continue;
				int oldState = _hostShadowStates[cell];
				int newState = WorldTilePresenceDomain.GetStructuralState(cell);
				if (oldState == newState)
					continue;

				_hostShadowStates[cell] = newState;
				changed = true;
				if (newState != 0)
				{
					_engine.UpsertHostRecord(WorldTilePresenceDomain.CaptureCellRecord(cell, chunk.WorldId));
				}
				else
				{
					_engine.RemoveHostRecord(cell);
				}
			}
			if (changed)
				_forceManifestPublish = true;
		}

		private void FlushPendingChanges()
		{
			if (_pendingChangedChunks.Count == 0)
				return;

			bool anyChanged = false;
			for (int i = 0; i < _pendingChangedChunks.Count; i++)
			{
				var chunk = _pendingChangedChunks[i];
				if (!_pendingChanges.TryGetValue(chunk, out var list) || list.Count == 0)
					continue;

				if (CanBroadcastLive)
					SendLiveChanges(chunk, list);
				list.Clear();
				anyChanged = true;
			}
			_pendingChangedChunks.Clear();
			_pendingChanges.Clear();
			if (anyChanged)
				_forceManifestPublish = true;
		}

		private void SendLiveChanges(ReconChunkKey chunk, List<WorldTileCellRecord> changes)
		{
			if (changes.Count == 0)
				return;
			changes.Sort((a, b) => a.Cell.CompareTo(b.Cell));

			var batch = new List<WorldTileCellRecord>();
			for (int i = 0; i < changes.Count; i++)
			{
				batch.Add(changes[i]);
				if (batch.Count > 1 && WorldTileChunkCodec.Instance.Encode(batch).Length > MaxBlobBytes)
				{
					batch.RemoveAt(batch.Count - 1);
					CallClientRpc(nameof(RpcTileChunkChanged), chunk.ToLong(), WorldTileChunkCodec.Instance.Encode(batch));
					batch = new List<WorldTileCellRecord> { changes[i] };
				}
			}
			if (batch.Count > 0)
				CallClientRpc(nameof(RpcTileChunkChanged), chunk.ToLong(), WorldTileChunkCodec.Instance.Encode(batch));
		}

		private void ClearPendingChanges()
		{
			foreach (var list in _pendingChanges.Values)
				list.Clear();
			_pendingChanges.Clear();
			_pendingChangedChunks.Clear();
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

		// --- Client side ---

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
				if (_clientRequestTimer >= ClientManifestInitialDelay)
				{
					_clientRequestTimer = 0f;
					_engine.Diagnostics.RecordWorldManifestRequest();
					CallCommand(nameof(CmdRequestWorldManifest));
				}
			}
			else if (_clientHasManifest && _clientRequestTimer >= ClientManifestRefreshInterval)
			{
				_clientRequestTimer = 0f;
				_engine.Diagnostics.RecordWorldManifestRequest();
				CallCommand(nameof(CmdRequestWorldManifest));
			}

			FlushPendingWorldManifest();

			_fogRevealTimer += dt;
			if (_fogRevealTimer >= FogRevealInterval)
			{
				_fogRevealTimer = 0f;
				_engine.CollectRevealedSuppressedChunks(_revealedChunkKeys);
				if (_revealedChunkKeys.Count > 0)
				{
					var requests = new List<long>(_revealedChunkKeys);
					_revealedChunkKeys.Clear();
					_engine.Diagnostics.RecordChunkSnapshotRequest();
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
				_engine.Diagnostics.RecordRegionManifestRequest();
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
				DebugConsole.LogWarning("[WorldTileLifecycle] Ignored malformed world tile manifest");
				return;
			}

			_clientHasManifest = true;
			if (mismatches.Count > 0)
			{
				_pendingRegionMismatchWorlds.Clear();
				_pendingRegionMismatchWorlds.AddRange(mismatches);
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
			EnsureHostInitialized();
			if (!_hostInitialized)
				return;

			RefreshHostChunk(chunk);
			SendChunkSnapshotToPlayer(playerId, chunk);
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
			if (!_hostInitialized)
				return;

			for (int i = 0; i < worldIds.Count; i++)
			{
				var blobs = _engine.BuildRegionManifestBlobs(worldIds[i], MaxBlobBytes);
				for (int j = 0; j < blobs.Count; j++)
					CallTargetRpc(requesterId, nameof(TargetRpcRegionManifests), blobs[j]);
			}
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcRegionManifests(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession || _engine == null)
				return;

			var mismatches = new List<long>();
			if (!_engine.AccumulateRegionManifestBlob(blob, mismatches))
			{
				DebugConsole.LogWarning("[WorldTileLifecycle] Ignored malformed world tile region manifest");
				return;
			}
			if (mismatches.Count > 0)
			{
				mismatches.Sort();
				_engine.Diagnostics.RecordChunkManifestRequest();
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
			if (!_hostInitialized)
				return;

			var regions = new List<ReconRegionKey>(regionKeys.Count);
			for (int i = 0; i < regionKeys.Count; i++)
				regions.Add(ReconRegionKey.FromLong(regionKeys[i]));

			var blobs = _engine.BuildChunkManifestBlobs(regions, MaxBlobBytes);
			for (int i = 0; i < blobs.Count; i++)
				CallTargetRpc(requesterId, nameof(TargetRpcChunkManifests), blobs[i]);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkManifests(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession || _engine == null)
				return;

			var mismatches = new List<long>();
			if (!_engine.AccumulateChunkManifestBlob(blob, mismatches))
			{
				DebugConsole.LogWarning("[WorldTileLifecycle] Ignored malformed world tile chunk manifest");
				return;
			}
			if (mismatches.Count > 0)
			{
				mismatches.Sort();
				_engine.Diagnostics.RecordChunkSnapshotRequest();
				_engine.Monitor.MarkSnapshotsRequested(mismatches);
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
			if (!_hostInitialized)
				return;

			for (int i = 0; i < chunkKeys.Count; i++)
			{
				var chunk = ReconChunkKey.FromLong(chunkKeys[i]);
				RefreshHostChunk(chunk);
				SendChunkSnapshotToPlayer(requesterId, chunk);
			}
		}

		private void SendChunkSnapshotToPlayer(ulong playerId, ReconChunkKey chunk)
		{
			using var _ = Profiler.Scope();
			if (!isServer || !MultiplayerSession.InActiveSession || !_hostInitialized)
				return;
			if (playerId == MultiplayerSession.HostUserID)
				return;

			int snapshotId = _nextChunkSnapshotId++;
			if (_nextChunkSnapshotId <= 0)
				_nextChunkSnapshotId = 1;

			var packets = _engine.BuildChunkSnapshotPackets(chunk, MaxBlobBytes, playerId);
			for (int i = 0; i < packets.Count; i++)
			{
				var packet = packets[i];
				CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart),
					chunk.ToLong(), snapshotId, packet.Revision, packet.IsLast, packet.Payload);
			}
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkSnapshotPart(long chunkKeyValue, int snapshotId, int revision, bool isLast, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession || _engine == null)
				return;

			try
			{
				if (!_engine.AccumulateChunkSnapshotPart(chunkKeyValue, snapshotId, revision, isLast, blob))
					DebugConsole.LogWarning("[WorldTileLifecycle] Ignored malformed world tile chunk snapshot part");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[WorldTileLifecycle] Error applying world tile chunk snapshot: {ex.Message}");
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediate)]
		private void RpcTileChunkChanged(long chunkKeyValue, byte[] payload)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession || _engine == null)
				return;

			if (!WorldTileChunkCodec.Instance.TryDecode(payload, out var changes)
				|| changes == null || changes.Count == 0)
			{
				DebugConsole.LogWarning("[WorldTileLifecycle] Ignored malformed live tile payload");
				return;
			}

			try
			{
				var chunk = ReconChunkKey.FromLong(chunkKeyValue);
				if (_domain.IsChunkSuppressedOnClient(chunk))
					return;
				long start = System.Diagnostics.Stopwatch.GetTimestamp();
				var result = _domain.ApplyCellChanges(chunk, changes);
				float elapsedMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
					/ System.Diagnostics.Stopwatch.Frequency);
				_engine.Diagnostics.RecordReconcile(chunk, result.Expected, result.Removed, result.Spawned, result.Updated, elapsedMs);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[WorldTileLifecycle] Error applying live tile delta: {ex.Message}");
			}
		}
	}
}
