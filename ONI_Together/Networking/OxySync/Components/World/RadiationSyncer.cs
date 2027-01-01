using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Codecs.Radiation;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(250)]
	public class RadiationSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float HostInitialDelay = 2f;
		private const float ManifestPublishInterval = 60f;
		private const float ManifestRequestInterval = 2f;
		private const float RevealInterval = 0.25f;
		private const float EnforceInterval = 0.5f;
		private const float MinSweepSeconds = 1f;
		private const int SweepChunksPerFrame = 4;
		private const int MaxBlobBytes = 800;

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private RadiationPresenceDomain _domain;
		private ChunkReconciliationEngine<long, RadiationChunkRecord> _engine;
		private int _worldSignature;

		private bool _hostInitialized;
		private float _hostTimer;
		private float _lastSweepStart;
		private readonly List<ReconChunkKey> _sweepChunks = new List<ReconChunkKey>();
		private int _sweepIndex;
		private int _nextSnapshotId = 1;

		private bool _clientHasManifest;
		private bool _localPresenceStale;
		private byte[] _pendingManifest;
		private readonly List<long> _revealedChunks = new List<long>();

		public override void OnSpawn()
		{
			NetId = nameof(RadiationSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
			SyncInterval = 0.1f;
			_domain = new RadiationPresenceDomain();
			_engine = new ChunkReconciliationEngine<long, RadiationChunkRecord>(_domain);
			InterestGroupManager.OnPlayerSubscribed += OnPlayerSubscribed;
		}

		public override void OnCleanUp()
		{
			InterestGroupManager.OnPlayerSubscribed -= OnPlayerSubscribed;
			base.OnCleanUp();
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			if (!inSession || Game.Instance == null || !Game.Instance.isSpawned || !Sim.IsRadiationEnabled())
			{
				if (_worldSignature != 0)
					ResetWorld(0);
				return;
			}

			int signature = Game.Instance.GetInstanceID() ^ ReconWorlds.GetLayoutSignature();
			if (signature != _worldSignature)
				ResetWorld(signature);

			if (isServer)
				UpdateHost();
			else if (isClient)
				UpdateClient();
		}

		private void ResetWorld(int signature)
		{
			_worldSignature = signature;
			_hostInitialized = false;
			_hostTimer = 0f;
			_sweepChunks.Clear();
			_sweepIndex = 0;
			_clientHasManifest = false;
			_localPresenceStale = false;
			_pendingManifest = null;
			_domain.ClearTargets();
			_engine.ResetHostState();
			_engine.ResetClientState();
		}

		// --- Host side ---

		private void UpdateHost()
		{
			if (MultiplayerSession.ConnectedPlayers.Count == 0)
				return;

			if (!_hostInitialized)
			{
				_hostTimer += Time.unscaledDeltaTime;
				if (_hostTimer >= HostInitialDelay)
					InitializeHost();
				return;
			}

			SweepChunks();
		}

		[Every(ManifestPublishInterval)]
		private void PublishManifestOnInterval()
		{
			if (isServer && inSession && _hostInitialized && MultiplayerSession.ConnectedPlayers.Count > 0)
				PublishManifest();
		}

		private void InitializeHost()
		{
			_engine.RebuildHostRecords(_domain.CaptureHostRecords());
			_sweepChunks.Clear();
			var worlds = _domain.GetKnownWorldIds();
			for (int i = 0; i < worlds.Count; i++)
				_sweepChunks.AddRange(ReconWorlds.GetWorldChunks(worlds[i]));
			_sweepIndex = 0;
			_hostInitialized = true;
			PublishManifest();
		}

		private void SweepChunks()
		{
			for (int i = 0; i < SweepChunksPerFrame && _sweepChunks.Count > 0; i++)
			{
				if (_sweepIndex >= _sweepChunks.Count)
					_sweepIndex = 0;
				if (_sweepIndex == 0)
				{
					if (Time.unscaledTime - _lastSweepStart < MinSweepSeconds)
						return;
					_lastSweepStart = Time.unscaledTime;
				}

				var chunk = _sweepChunks[_sweepIndex++];
				if (RefreshHostChunk(chunk, out var record))
					SendToViewers(chunk, record);
			}
		}

		private bool RefreshHostChunk(ReconChunkKey chunk, out RadiationChunkRecord record)
		{
			byte[] previous = _engine.TryGetHostRecord(chunk.ToLong(), out var known) ? known.Bands : null;
			if (!RadiationPresenceDomain.TryCaptureChunk(chunk, previous, out record))
				return false;
			_engine.UpsertHostRecord(record);
			return true;
		}

		private void SendToViewers(ReconChunkKey chunk, RadiationChunkRecord record)
		{
			var viewers = InterestGroupManager.GetPlayersInGroup(ReconChunkKey.GetGroupId(chunk));
			byte[] blob = null;
			for (int i = 0; i < viewers.Count; i++)
			{
				if (viewers[i] == MultiplayerSession.HostUserID)
					continue;
				blob ??= RadiationChunkCodec.Instance.Encode(new List<RadiationChunkRecord> { record });
				CallTargetRpc(viewers[i], nameof(TargetRpcChunkChanged), blob);
			}
		}

		private void PublishManifest()
		{
			_worldManifestBlob = _engine.BuildWorldManifestBlob();
			MarkSyncVarAsDirty(WorldManifestHash);
		}

		private void OnPlayerSubscribed(ulong playerId, int groupId)
		{
			if (CanServe(playerId) && ReconChunkKey.TryDecodeGroupId(groupId, out var chunk))
				SendSnapshot(playerId, chunk);
		}

		private bool CanServe(ulong playerId)
		{
			return isServer && inSession && _hostInitialized
				&& playerId != MultiplayerSession.HostUserID
				&& MultiplayerSession.ConnectedPlayers.ContainsKey(playerId);
		}

		private void SendSnapshot(ulong playerId, ReconChunkKey chunk)
		{
			// the key comes from the client, it might not exist
			if (!_engine.TryGetHostRecord(chunk.ToLong(), out _))
				return;
			if (RefreshHostChunk(chunk, out var changed))
				SendToViewers(chunk, changed);

			int snapshotId = _nextSnapshotId;
			_nextSnapshotId = _nextSnapshotId == int.MaxValue ? 1 : _nextSnapshotId + 1;
			var packets = _engine.BuildChunkSnapshotPackets(chunk, MaxBlobBytes);
			for (int i = 0; i < packets.Count; i++)
			{
				CallTargetRpc(playerId, nameof(TargetRpcChunkSnapshotPart),
					chunk.ToLong(), snapshotId, packets[i].Revision, packets[i].IsLast, packets[i].Payload);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestWorldManifest()
		{
			using var _ = Profiler.Scope();
			if (isServer && _hostInitialized)
				PublishManifest();
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestRegionManifests(ulong requesterId, List<int> worldIds)
		{
			using var _ = Profiler.Scope();
			if (!CanServe(requesterId) || worldIds == null)
				return;
			for (int i = 0; i < worldIds.Count; i++)
			{
				var blobs = _engine.BuildRegionManifestBlobs(worldIds[i], MaxBlobBytes);
				for (int j = 0; j < blobs.Count; j++)
					CallTargetRpc(requesterId, nameof(TargetRpcRegionManifests), blobs[j]);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkManifests(ulong requesterId, List<long> regionKeys)
		{
			using var _ = Profiler.Scope();
			if (!CanServe(requesterId) || regionKeys == null)
				return;
			var regions = new List<ReconRegionKey>(regionKeys.Count);
			for (int i = 0; i < regionKeys.Count; i++)
				regions.Add(ReconRegionKey.FromLong(regionKeys[i]));

			var blobs = _engine.BuildChunkManifestBlobs(regions, MaxBlobBytes);
			for (int i = 0; i < blobs.Count; i++)
				CallTargetRpc(requesterId, nameof(TargetRpcChunkManifests), blobs[i]);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestChunkSnapshots(ulong requesterId, List<long> chunkKeys)
		{
			using var _ = Profiler.Scope();
			if (!CanServe(requesterId) || chunkKeys == null)
				return;
			for (int i = 0; i < chunkKeys.Count; i++)
				SendSnapshot(requesterId, ReconChunkKey.FromLong(chunkKeys[i]));
		}

		// --- Client side ---

		private void UpdateClient()
		{
			_engine.Prune(Time.unscaledTime);
			ProcessPendingManifest();
		}

		// Update clears the signature when the colony is gone.
		private bool IsClientReady => !isServer && isClient && inSession && _worldSignature != 0 && Game.Instance != null;

		[Every(ManifestRequestInterval)]
		private void RequestManifestOnInterval()
		{
			if (IsClientReady && !_clientHasManifest && _pendingManifest == null)
				CallCommand(nameof(CmdRequestWorldManifest));
		}

		[Every(RevealInterval)]
		private void RequestRevealedChunksOnInterval()
		{
			if (!IsClientReady)
				return;
			_engine.CollectRevealedSuppressedChunks(_revealedChunks);
			if (_revealedChunks.Count > 0)
				CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, new List<long>(_revealedChunks));
		}

		[Every(EnforceInterval)]
		private void EnforceTargetsOnInterval()
		{
			if (IsClientReady)
				_domain.EnforceTargets();
		}

		private void OnWorldManifestChanged(byte[] oldValue, byte[] newValue)
		{
			if (!isServer && newValue != null && newValue.Length > 0)
				_pendingManifest = newValue;
		}

		private void ProcessPendingManifest()
		{
			if (_pendingManifest == null)
				return;
			byte[] blob = _pendingManifest;
			_pendingManifest = null;

			var mismatches = new List<int>();
			if (!_engine.ProcessWorldManifestBlob(blob, mismatches))
			{
				DebugConsole.LogWarning("[RadiationSyncer] Ignored malformed world manifest");
				return;
			}
			_localPresenceStale = false;
			_clientHasManifest = true;
			if (mismatches.Count > 0)
				CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, mismatches);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcRegionManifests(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!CanReceive())
				return;
			var mismatches = new List<long>();
			if (!_engine.AccumulateRegionManifestBlob(blob, mismatches))
				DebugConsole.LogWarning("[RadiationSyncer] Ignored malformed region manifest");
			else if (mismatches.Count > 0)
				CallCommand(nameof(CmdRequestChunkManifests), MultiplayerSession.LocalUserID, mismatches);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkManifests(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!CanReceive())
				return;
			var mismatches = new List<long>();
			if (!_engine.AccumulateChunkManifestBlob(blob, mismatches))
				DebugConsole.LogWarning("[RadiationSyncer] Ignored malformed chunk manifest");
			else if (mismatches.Count > 0)
				CallCommand(nameof(CmdRequestChunkSnapshots), MultiplayerSession.LocalUserID, mismatches);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkSnapshotPart(long chunkKey, int snapshotId, int revision, bool isLast, byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!CanReceive())
				return;
			if (!_engine.AccumulateChunkSnapshotPart(chunkKey, snapshotId, revision, isLast, blob))
				DebugConsole.LogWarning("[RadiationSyncer] Ignored malformed chunk snapshot");
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetRpcChunkChanged(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (!CanReceive())
				return;
			if (!RadiationChunkCodec.Instance.TryDecode(blob, out var records))
			{
				DebugConsole.LogWarning("[RadiationSyncer] Ignored malformed live update");
				return;
			}
			for (int i = 0; i < records.Count; i++)
				_domain.SetTarget(records[i]);
			_localPresenceStale = true;
		}

		private bool CanReceive()
		{
			if (isServer || !inSession || _engine == null)
				return false;
			// otherwise the engine compares the snapshot with old data and skips it
			if (_localPresenceStale)
			{
				_localPresenceStale = false;
				_engine.RefreshLocalPresence();
			}
			return true;
		}
	}
}
