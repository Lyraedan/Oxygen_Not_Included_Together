using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Codecs.Navigation;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.Transport;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("Navigators")]
	[SyncPriority(300)]
	public class NavigatorReconciliationSyncer : NetworkBehaviour
	{
		public static NavigatorReconciliationSyncer Instance { get; private set; }
		internal static bool IsApplyingReconciliation { get; private set; }

		private const float HostInitialSweepDelay = 2f;
		private const float HostLiveRefreshInterval = 0.5f;
		private const float HostSweepInterval = 30f;
		private const float HostMinManifestInterval = 0.25f;
		private const float ManifestPublishInterval = 10f;
		private const float ClientManifestInitialDelay = 1f;
		private const float ClientManifestRetryInterval = 2f;
		private const float ClientManifestRefreshInterval = 20f;
		private const float RegionRequestThrottle = 1f;
		private const float ChunkSnapshotRequestThrottle = 0.5f;
		private const int MaxChunkSnapshotRequestsPerBatch = 8;
		private const int MaxChunkSnapshotRequestsPerCommand = 16;
		private const int MaxManifestBlobBytes = 800;
		private const int MaxSnapshotBlobBytes = 800;

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private readonly List<NavigatorSyncer> _registered = new List<NavigatorSyncer>();
		private readonly Dictionary<int, NavigatorSyncer> _byNetId = new Dictionary<int, NavigatorSyncer>();

		private NavigatorReconDomain _domain;
		private ChunkReconciliationEngine<int, NavigatorStateData> _engine;

		private int _hostWorldSignature;
		private bool _hostInitialized;
		private bool _hostHasPublishedManifest;
		private float _hostSweepTimer;
		private float _hostRefreshTimer;
		private float _hostManifestTimer;
		private bool _forceManifestPublish;

		private int _clientWorldSignature;
		private float _clientRequestTimer;
		private bool _clientHasManifest;
		private byte[] _pendingWorldManifestBlob;
		private readonly List<int> _pendingRegionMismatchWorlds = new List<int>();
		private float _lastRegionRequestTime = -10f;
		private readonly HashSet<long> _pendingChunkSnapshotRequests = new HashSet<long>();
		private float _lastChunkSnapshotRequestTime = -10f;
		private bool _clientHasRequestedSnapshotBatch;
		private float _clientRefreshJitterSeconds;
		private int _nextChunkSnapshotId = 1;

		internal int RegisteredCount => _registered.Count;
		internal int PendingClientSnapshotRequestCount => _pendingChunkSnapshotRequests.Count;
		internal int PendingRegionMismatchCount => _pendingRegionMismatchWorlds.Count;
		internal IReadOnlyList<NavigatorSyncer> RegisteredNavigators => _registered;

		public override void OnSpawn()
		{
			NetId = nameof(NavigatorReconciliationSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
			InterestGroup = -1;
			SyncInterval = 0.1f;
			_domain = new NavigatorReconDomain(this);
			_engine = new ChunkReconciliationEngine<int, NavigatorStateData>(_domain);
			uint hash = (uint)(MultiplayerSession.LocalUserID * 2654435761u);
			_clientRefreshJitterSeconds = ((hash >> 10) % 1000) / 1000f * 10f;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			_registered.Clear();
			_byNetId.Clear();
			_pendingRegionMismatchWorlds.Clear();
			_pendingChunkSnapshotRequests.Clear();
			_pendingWorldManifestBlob = null;
			_engine?.ResetClientState();
			_engine?.ResetHostState();
			base.OnCleanUp();
		}

		internal void Register(NavigatorSyncer syncer)
		{
			if (syncer == null || _registered.Contains(syncer))
				return;
			_registered.Add(syncer);
			int netId = syncer.NetId;
			if (netId != 0)
				_byNetId[netId] = syncer;
		}

		internal void Unregister(NavigatorSyncer syncer)
		{
			if (syncer == null)
				return;
			_registered.Remove(syncer);
			List<int> stale = null;
			foreach (var kvp in _byNetId)
			{
				if (kvp.Value == syncer)
				{
					stale ??= new List<int>();
					stale.Add(kvp.Key);
				}
			}
			if (stale != null)
			{
				for (int i = 0; i < stale.Count; i++)
					_byNetId.Remove(stale[i]);
			}
		}

		private NavigatorSyncer FindSyncer(int netId)
		{
			if (netId == 0)
				return null;
			if (_byNetId.TryGetValue(netId, out var syncer) && syncer != null && syncer.NetId == netId)
				return syncer;
			for (int i = 0; i < _registered.Count; i++)
			{
				syncer = _registered[i];
				if (syncer != null && syncer.NetId == netId)
				{
					_byNetId[netId] = syncer;
					return syncer;
				}
			}
			return null;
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

		internal IReadOnlyList<NavigatorStateData> CaptureHostRecords()
		{
			var result = new List<NavigatorStateData>(_registered.Count);
			for (int i = 0; i < _registered.Count; i++)
			{
				var syncer = _registered[i];
				if (syncer == null)
					continue;
				if (syncer.TryCaptureHostRecord(out var record))
					result.Add(record);
			}
			return result;
		}

		internal IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
		{
			var result = new List<LocalPresenceDescriptor<int>>(_registered.Count);
			for (int i = 0; i < _registered.Count; i++)
			{
				var syncer = _registered[i];
				if (syncer == null || !syncer.TryCaptureLocalRecord(out var record))
					continue;
				ulong hash = _domain != null ? _domain.HashRecord(record) : 0UL;
				var chunks = _domain != null
					? _domain.GetChunkKeys(record)
					: new[] { new ReconChunkKey(record.WorldId < 0 ? 0 : record.WorldId, 0, 0) };
				result.Add(new LocalPresenceDescriptor<int>
				{
					Key = record.NetId,
					Hash = hash,
					Chunks = chunks,
				});
			}
			return result;
		}

		internal void NotifyNavigatorChanged(NavigatorSyncer syncer, bool forceManifest)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.IsHost || !_hostInitialized || _engine == null || syncer == null)
				return;
			if (!syncer.TryCaptureHostRecord(out var record))
				return;

			bool hadPrevious = _engine.TryGetHostRecord(record.NetId, out var previous);
			if (hadPrevious && _domain.HashRecord(previous) == _domain.HashRecord(record))
			{
				_engine.RefreshHostRecord(record);
				return;
			}

			_engine.UpsertHostRecord(record);
			if (forceManifest)
				_forceManifestPublish = true;
		}

		internal void ReconcileRecords(IReadOnlyList<NavigatorStateData> records)
		{
			using var _ = Profiler.Scope();
			if (records == null)
				return;
			bool previousApplying = IsApplyingReconciliation;
			IsApplyingReconciliation = true;
			try
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record.NetId == 0)
						continue;
					var syncer = FindSyncer(record.NetId);
					syncer?.ApplyReconciliationState(record);
				}
			}
			finally
			{
				IsApplyingReconciliation = previousApplying;
			}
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
				_hostRefreshTimer = 0f;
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
					_hostRefreshTimer = 0f;
					_forceManifestPublish = true;
				}
			}
			else
			{
				_hostRefreshTimer += dt;
				if (_hostRefreshTimer >= HostLiveRefreshInterval)
				{
					_hostRefreshTimer = 0f;
					RefreshHostRecordsLive();
				}
				if (_hostSweepTimer >= HostSweepInterval)
				{
					_hostSweepTimer = 0f;
					RebuildHostRecords();
					_forceManifestPublish = true;
				}
			}

			if (!_hostInitialized)
				return;

			_hostManifestTimer += dt;
			bool shouldPublishNow = _forceManifestPublish
				&& (!_hostHasPublishedManifest || _hostManifestTimer >= HostMinManifestInterval);
			if (shouldPublishNow || _hostManifestTimer >= ManifestPublishInterval)
			{
				if (PublishWorldManifest())
					_hostManifestTimer = 0f;
			}
		}

		private void RebuildHostRecords()
		{
			using var _ = Profiler.Scope();
			if (_engine == null || _domain == null)
				return;
			var records = CaptureHostRecords();
			_engine.RebuildHostRecords(records);
		}

		private void RefreshHostRecordsLive()
		{
			if (_engine == null || _domain == null)
				return;
			var records = CaptureHostRecords();
			for (int i = 0; i < records.Count; i++)
			{
				var record = records[i];
				bool hadPrevious = _engine.TryGetHostRecord(record.NetId, out var previous);
				if (hadPrevious && _domain.HashRecord(previous) == _domain.HashRecord(record))
					_engine.RefreshHostRecord(record);
				else
					_engine.UpsertHostRecord(record);
			}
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

		private bool PublishWorldManifest()
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.IsHost || _engine == null)
				return false;
			EnsureHostInitialized();
			if (!_hostInitialized)
				return false;
			if (NetworkCongestion.HasCongestedHostClient())
			{
				NavigatorSyncDiagnostics.RecordManifestDeferred();
				return false;
			}

			_worldManifestBlob = _engine.BuildWorldManifestBlob();
			MarkSyncVarAsDirty(WorldManifestHash);
			_forceManifestPublish = false;
			_hostHasPublishedManifest = true;
			_hostManifestTimer = 0f;
			NavigatorSyncDiagnostics.RecordManifestPublished();
			return true;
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
				float interval = _clientRequestTimer == 0f
					? ClientManifestInitialDelay
					: ClientManifestRetryInterval;
				if (_clientRequestTimer >= interval)
				{
					_clientRequestTimer = 0f;
					_engine?.Diagnostics.RecordWorldManifestRequest();
					NavigatorSyncDiagnostics.RecordWorldManifestRequestSent();
					CallCommand(nameof(CmdRequestWorldManifest));
				}
			}
			else if (_clientHasManifest
				&& _clientRequestTimer >= ClientManifestRefreshInterval + _clientRefreshJitterSeconds)
			{
				_clientRequestTimer = 0f;
				_engine?.Diagnostics.RecordWorldManifestRequest();
				NavigatorSyncDiagnostics.RecordWorldManifestRequestSent();
				CallCommand(nameof(CmdRequestWorldManifest));
			}

			FlushPendingWorldManifest();

			if (_pendingRegionMismatchWorlds.Count > 0 && Time.unscaledTime - _lastRegionRequestTime >= RegionRequestThrottle)
			{
				_lastRegionRequestTime = Time.unscaledTime;
				var worlds = new List<int>(_pendingRegionMismatchWorlds);
				_pendingRegionMismatchWorlds.Clear();
				worlds.Sort();
				_engine?.Diagnostics.RecordRegionManifestRequest();
				CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, worlds);
			}

			if (_pendingChunkSnapshotRequests.Count > 0
				&& (!_clientHasRequestedSnapshotBatch
					|| Time.unscaledTime - _lastChunkSnapshotRequestTime >= ChunkSnapshotRequestThrottle))
			{
				_lastChunkSnapshotRequestTime = Time.unscaledTime;
				_clientHasRequestedSnapshotBatch = true;
				var batch = new List<long>(MaxChunkSnapshotRequestsPerBatch);
				foreach (long key in _pendingChunkSnapshotRequests)
				{
					batch.Add(key);
					if (batch.Count >= MaxChunkSnapshotRequestsPerBatch)
						break;
				}
				for (int i = 0; i < batch.Count; i++)
					_pendingChunkSnapshotRequests.Remove(batch[i]);
				batch.Sort();
				_engine?.Diagnostics.RecordChunkSnapshotRequest();
				_engine?.Monitor.MarkSnapshotsRequested(batch);
				NavigatorSyncDiagnostics.RecordChunkSnapshotBatchRequested(batch.Count);
				CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, batch);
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
			_pendingChunkSnapshotRequests.Clear();
			_lastChunkSnapshotRequestTime = -10f;
			_clientHasRequestedSnapshotBatch = false;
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
				DebugConsole.LogWarning("[NavigatorRecon] Ignored malformed navigator world manifest");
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
			if (!isServer || worldIds == null)
				return;
			if (!MultiplayerSession.ConnectedPlayers.TryGetValue(requesterId, out var player) || player?.Connection == null)
				return;
			if (NetworkCongestion.ShouldDeferReliable(player.Connection))
			{
				NavigatorSyncDiagnostics.RecordRegionManifestRequestDeferred();
				return;
			}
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
				DebugConsole.LogWarning("[NavigatorRecon] Ignored malformed navigator region manifest");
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
			if (!isServer || regionKeys == null)
				return;
			if (!MultiplayerSession.ConnectedPlayers.TryGetValue(requesterId, out var player) || player?.Connection == null)
				return;
			if (NetworkCongestion.ShouldDeferReliable(player.Connection))
			{
				NavigatorSyncDiagnostics.RecordChunkManifestRequestDeferred();
				return;
			}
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
				DebugConsole.LogWarning("[NavigatorRecon] Ignored malformed navigator chunk manifest");
				return;
			}
			if (mismatches.Count > 0)
			{
				for (int i = 0; i < mismatches.Count; i++)
					_pendingChunkSnapshotRequests.Add(mismatches[i]);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkSnapshots(ulong requesterId, List<long> chunkKeys)
		{
			using var _ = Profiler.Scope();
			if (!isServer || chunkKeys == null)
				return;
			if (!MultiplayerSession.ConnectedPlayers.TryGetValue(requesterId, out var player) || player?.Connection == null)
				return;
			if (NetworkCongestion.ShouldDeferReliable(player.Connection))
			{
				NavigatorSyncDiagnostics.RecordChunkSnapshotRequestDeferred();
				return;
			}
			EnsureHostInitialized();

			int count = Math.Min(chunkKeys.Count, MaxChunkSnapshotRequestsPerCommand);
			for (int i = 0; i < count; i++)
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
			if (!MultiplayerSession.ConnectedPlayers.TryGetValue(playerId, out var player)
				|| player?.Connection == null)
				return;
			if (NetworkCongestion.ShouldDeferReliable(player.Connection))
			{
				NavigatorSyncDiagnostics.RecordChunkSnapshotRequestDeferred();
				return;
			}

			int snapshotId = _nextChunkSnapshotId++;
			if (_nextChunkSnapshotId <= 0)
				_nextChunkSnapshotId = 1;

			RefreshHostRecordsForSnapshot();
			var packets = _engine.BuildChunkSnapshotPackets(chunk, MaxSnapshotBlobBytes, playerId);
			NavigatorSyncDiagnostics.RecordChunkSnapshotChunksSent(packets.Count);
			for (int i = 0; i < packets.Count; i++)
			{
				var packet = packets[i];
				CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart),
					chunk.ToLong(), snapshotId, packet.Revision, packet.IsLast, packet.Payload);
			}
		}

		private void RefreshHostRecordsForSnapshot()
		{
			if (_engine == null)
				return;
			var records = CaptureHostRecords();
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
					DebugConsole.LogWarning("[NavigatorRecon] Ignored malformed navigator chunk snapshot part");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[NavigatorRecon] Error applying navigator chunk snapshot: {ex.Message}");
			}
		}
	}
}
