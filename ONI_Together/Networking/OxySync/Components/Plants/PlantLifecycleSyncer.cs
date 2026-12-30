using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Plants;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Networking.Packets.World;
using Shared.Helpers;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [FixedInterestGroup]
    [OxyReconSource("Plants")]
    [SyncPriority(250)]
    public class PlantLifecycleSyncer : NetworkBehaviour
    {
        public static PlantLifecycleSyncer Instance { get; private set; }

        public static bool IsApplyingState;
        public static bool IsSpawningFromReceptacle;

        private const float LIVE_EVENT_DELAY = 2f;
        private const float HostInitialSweepDelay = 2f;
        private const float HostSweepInterval = 60f;
        private const float ManifestPublishInterval = 30f;
        private const float ClientManifestInitialDelay = 2f;
        private const float ClientManifestRetryInterval = 2f;
        private const float ClientManifestRefreshInterval = 30f;
        private const float RegionRequestThrottle = 1f;
        private const float LiveSpawnGraceWindow = 3f;
        private const int MaxManifestBlobBytes = 800;
        private const int MaxSnapshotBlobBytes = 800;

        private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

        [SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
        private byte[] _worldManifestBlob = Array.Empty<byte>();

        private bool _initialized;
        private float _initializationTime;

        private PlantPresenceDomain _domain;
        private ChunkReconciliationEngine<int, PlantSpawnData> _engine;

        private int _hostWorldSignature;
        private bool _hostInitialized;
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

        public static bool CanBroadcast =>
            Instance != null &&
            Instance._initialized &&
            Time.unscaledTime - Instance._initializationTime >= LIVE_EVENT_DELAY &&
            MultiplayerSession.InActiveSession &&
            MultiplayerSession.IsHost &&
            MultiplayerSession.ConnectedPlayers.Count > 0 &&
            !GameServerHardSync.IsHardSyncInProgress;

        public override void OnSpawn()
        {
            NetId = nameof(PlantLifecycleSyncer).GetHashCode();
            base.OnSpawn();
            Instance = this;
            InterestGroup = -1;
            SyncInterval = 0.1f;
            _initializationTime = Time.unscaledTime;
            _initialized = true;

            _domain = new PlantPresenceDomain(this);
            _engine = new ChunkReconciliationEngine<int, PlantSpawnData>(_domain);

            InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
            InterestGroupManager.OnPlayerSubscribed += HandlePlayerSubscribed;
        }

        public override void OnCleanUp()
        {
            InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
            if (Instance == this)
                Instance = null;

            _clientLocalSpawnTimes.Clear();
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
            if (_forceManifestPublish || _hostManifestTimer >= ManifestPublishInterval)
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
                DebugConsole.LogWarning("[PlantLifecycle] Ignored malformed plant world manifest");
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

        public void RegisterPlantForReconciliation(Growing growing, PlantablePlot plot = null)
        {
            _domain?.RegisterPlant(growing, plot);
        }

        public void UnregisterPlantForReconciliation(Growing growing)
        {
            _domain?.UnregisterPlant(growing);
        }

        public void NotifyHostPlantSpawned(Growing growing, PlantablePlot plot = null)
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerSession.IsHost || _engine == null || growing == null)
                return;
            _domain?.RegisterPlant(growing, plot);
            if (!_hostInitialized)
                return;
            if (!TryCaptureSpawn(growing, plot, out var data))
                return;

            _engine.UpsertHostRecord(data);
            _forceManifestPublish = true;
        }

        public void NotifyHostPlantRemoved(Growing growing)
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerSession.IsHost || _engine == null || !_hostInitialized || growing == null || growing.gameObject == null)
                return;
            _domain?.UnregisterPlant(growing);
            int netId = GetExistingIdentityId(growing.gameObject);
            if (netId == 0)
                return;

            _engine.RemoveHostRecord(netId);
            _forceManifestPublish = true;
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
                DebugConsole.LogWarning("[PlantLifecycle] Ignored malformed plant region manifest");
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
                DebugConsole.LogWarning("[PlantLifecycle] Ignored malformed plant chunk manifest");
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

            var packets = _engine.BuildChunkSnapshotPackets(chunk, MaxSnapshotBlobBytes, playerId);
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
            if (isServer || !MultiplayerSession.InActiveSession)
                return;

            try
            {
                if (!_engine.AccumulateChunkSnapshotPart(chunkKeyValue, snapshotId, revision, isLast, blob))
                    DebugConsole.LogWarning("[PlantLifecycle] Ignored malformed plant chunk snapshot part");
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[PlantLifecycle] Error applying plant chunk snapshot: {ex.Message}");
            }
        }

        private static void HandlePlayerSubscribed(ulong playerId, int groupId)
        {
            var instance = Instance;
            if (instance == null || !instance.isServer || !instance.inSession)
                return;
            if (!ReconChunkKey.TryDecodeGroupId(groupId, out var chunk))
                return;
            instance.SendChunkSnapshotToPlayer(playerId, chunk);
        }

        public void BroadcastSpawn(Growing growing, PlantablePlot plot = null)
        {
            using var _ = Profiler.Scope();

            if (!CanBroadcast)
                return;

            if (!TryCaptureSpawn(growing, plot, out var data))
                return;

            byte[] payload = PlantSpawnCodec.Instance.Encode(data);
            CallClientRpc(nameof(RpcSpawnPlant), payload);
        }

        public void BroadcastRemove(Growing growing)
        {
            using var _ = Profiler.Scope();

            if (!CanBroadcast || IsApplyingState)
                return;

            if (growing == null || growing.gameObject == null)
                return;

            var identity = growing.GetComponent<NetworkIdentity>();
            if (identity == null || identity.NetId == 0)
                return;

            using (PacketTrafficTracker.PushBehaviour(typeof(PlantLifecycleSyncer)))
                PacketSender.SendToAllClients(new EntityRemovalPacket { NetId = identity.NetId });
        }

        [ClientRpc(SendMode = (int)PacketSendMode.ReliableImmediate)]
        private void RpcSpawnPlant(byte[] payload)
        {
            using var _ = Profiler.Scope();

            if (MultiplayerSession.IsHost || Grid.WidthInCells == 0)
                return;

            if (!PlantSpawnCodec.Instance.TryDecode(payload, out var data))
            {
                DebugConsole.LogWarning("[PlantLifecycle] Ignored malformed plant spawn payload");
                return;
            }

            bool previousApplying = IsApplyingState;
            IsApplyingState = true;
            try
            {
                if (SpawnOrUpdatePlant(data))
                    _clientLocalSpawnTimes[data.PlantNetId] = Time.unscaledTime;
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[PlantLifecycle] Error spawning plant at cell {data.Cell}: {ex.Message}");
            }
            finally
            {
                IsApplyingState = previousApplying;
            }
        }

        public static bool TryCaptureSpawn(Growing growing, PlantablePlot plot, out PlantSpawnData data)
        {
            return TryCapturePlantData(growing, plot, ensureIdentity: true, out data);
        }

        internal static bool TryCapturePlantData(Growing growing, PlantablePlot plot, bool ensureIdentity, out PlantSpawnData data)
        {
            using var _ = Profiler.Scope();

            data = default;
            if (growing == null || growing.gameObject == null)
                return false;

            int cell = Grid.PosToCell(growing.gameObject);
            if (!Grid.IsValidCell(cell))
                return false;

            if (growing.TryGetComponent<KPrefabID>(out var kpid) && kpid != null)
            {
                data.PrefabTag = kpid.PrefabTag.Name;
            }
            if (string.IsNullOrEmpty(data.PrefabTag))
            {
                data.PrefabTag = growing.gameObject.PrefabID().Name;
            }
            if (string.IsNullOrEmpty(data.PrefabTag))
                return false;

            if (plot == null)
            {
                if (growing.TryGetComponent<ReceptacleMonitor>(out var rm) && rm != null)
                    plot = rm.GetReceptacle();
            }

            int plantNetId = ensureIdentity
                ? EnsureIdentity(growing.gameObject, 0)
                : GetExistingIdentityId(growing.gameObject);
            if (ensureIdentity && plantNetId == 0)
                return false;
            int receptacleNetId = 0;
            if (plot != null && plot.gameObject != null)
            {
                receptacleNetId = ensureIdentity
                    ? EnsureIdentity(plot.gameObject, 0)
                    : GetExistingIdentityId(plot.gameObject);
            }

            data.PlantNetId = plantNetId;
            data.ReceptacleNetId = receptacleNetId;
            data.Cell = cell;
            data.WorldId = growing.GetMyWorldId();
            data.IsWild = plot == null && growing.IsWildPlanted();
            data.State = PlantSyncer.CaptureState(growing);

            if (growing.TryGetComponent<MutantPlant>(out var mutant) && mutant != null)
            {
                var mutations = mutant.MutationIDs;
                data.MutationIds = mutations != null ? mutations.ToArray() : Array.Empty<string>();
                data.Analyzed = mutant.analyzed;
            }
            else
            {
                data.MutationIds = Array.Empty<string>();
                data.Analyzed = false;
            }

            return true;
        }

        internal void ReconcileChunkPlants(ReconChunkKey chunk, IReadOnlyList<PlantSpawnData> records)
        {
            using var _ = Profiler.Scope();
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var authoritative = new Dictionary<int, PlantSpawnData>();
            if (records != null)
            {
                for (int i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    if (record.PlantNetId != 0)
                        authoritative[record.PlantNetId] = record;
                }
            }

            var localById = new Dictionary<int, List<Growing>>();
            int removed = 0, spawned = 0, updated = 0;
            string firstMismatch = null;
            List<PlantSpawnData> deferredBranches = null;
            bool previousApplying = IsApplyingState;
            IsApplyingState = true;
            try
            {
                var localPlants = new List<Growing>();
                _domain.CollectPlantsInChunk(chunk, localPlants);
                for (int i = 0; i < localPlants.Count; i++)
                {
                    var growing = localPlants[i];
                    if (growing == null || growing.gameObject == null)
                        continue;

                    int netId = GetExistingIdentityId(growing.gameObject);
                    if (netId == 0 || !authoritative.ContainsKey(netId))
                    {
                        if (netId != 0 && IsRecentlySpawned(netId))
                            continue;
                        DestroyLocalPlant(growing, netId);
                        removed++;
                        continue;
                    }

                    if (!localById.TryGetValue(netId, out var list))
                    {
                        list = new List<Growing>();
                        localById[netId] = list;
                    }
                    list.Add(growing);
                }

                List<int> duplicateIds = null;
                foreach (var kvp in localById)
                {
                    if (kvp.Value.Count <= 1)
                        continue;
                    duplicateIds ??= new List<int>();
                    duplicateIds.Add(kvp.Key);
                    for (int i = 0; i < kvp.Value.Count; i++)
                    {
                        DestroyLocalPlant(kvp.Value[i], kvp.Key);
                        removed++;
                    }
                }
                if (duplicateIds != null)
                {
                    for (int i = 0; i < duplicateIds.Count; i++)
                        localById.Remove(duplicateIds[i]);
                }

                PruneClientSpawnTimes();

                foreach (var kvp in authoritative)
                {
                    var data = kvp.Value;
                    if (localById.TryGetValue(data.PlantNetId, out var list) && list.Count > 0)
                    {
                        var current = list[0];
                        if (current != null && !PlantMatches(current, data))
                        {
                            // Host records carry the plot's host NetId. Bind it before
                            // deciding the plant is stale, otherwise a plot loaded with a
                            // different identity causes destroy/respawn every snapshot.
                            var rm = current.GetComponent<ReceptacleMonitor>();
                            var plot = rm != null ? rm.GetReceptacle() : null;
                            BindReceptacleIdentity(plot, data.ReceptacleNetId);
                        }

                        if (current != null && PlantMatches(current, data))
                        {
                            ApplyClientState(current, data.State, force: false);
                            updated++;
                            continue;
                        }

                        if (current != null)
                        {
                            firstMismatch ??= $"NetId={data.PlantNetId}: {DescribePlantMismatch(current, data)}";
                            DestroyLocalPlant(current, data.PlantNetId);
                            removed++;
                        }
                    }

                    if (SpawnOrUpdatePlant(data, skipExistingLookup: true))
                    {
                        spawned++;
                        _clientLocalSpawnTimes[data.PlantNetId] = Time.unscaledTime;
                    }
                    else if (IsBranchPrefab(data.PrefabTag))
                    {
                        deferredBranches ??= new List<PlantSpawnData>();
                        deferredBranches.Add(data);
                    }
                }

                if (deferredBranches != null)
                {
                    for (int i = 0; i < deferredBranches.Count; i++)
                    {
                        var data = deferredBranches[i];
                        if (SpawnOrUpdatePlant(data, skipExistingLookup: true))
                        {
                            spawned++;
                            _clientLocalSpawnTimes[data.PlantNetId] = Time.unscaledTime;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                DebugConsole.LogError($"[PlantLifecycle] Error reconciling plant chunk {chunk.WorldId}:{chunk.ChunkX},{chunk.ChunkY}: {ex.Message}");
            }
            finally
            {
                IsApplyingState = previousApplying;
            }

            if (removed > 0 || spawned > 0 || updated > 0)
            {
                DebugConsole.Log($"[PlantLifecycle] Reconciled chunk {chunk.WorldId}:{chunk.ChunkX},{chunk.ChunkY}: removed={removed}, spawned={spawned}, updated={updated}");
                if (firstMismatch != null)
                    DebugConsole.LogWarning($"[PlantLifecycle] Plant mismatch in chunk {chunk.WorldId}:{chunk.ChunkX},{chunk.ChunkY}: {firstMismatch}");
            }

            float elapsedMs = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0
                / System.Diagnostics.Stopwatch.Frequency);
            _engine?.Diagnostics.RecordReconcile(chunk, authoritative.Count, removed, spawned, updated, elapsedMs);
        }

        private void DestroyLocalPlant(Growing growing, int netId)
        {
            if (growing != null)
                _domain?.UnregisterPlant(growing);
            if (growing != null && growing.gameObject != null)
                Util.KDestroyGameObject(growing.gameObject);
            if (netId != 0)
            {
                NetworkIdentityRegistry.Unregister(netId);
                _clientLocalSpawnTimes.Remove(netId);
            }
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

        private static bool PlantMatches(Growing growing, PlantSpawnData data)
        {
            if (growing == null || growing.gameObject == null)
                return false;
            if (Grid.PosToCell(growing.gameObject) != data.Cell)
                return false;
            if (!growing.TryGetComponent<KPrefabID>(out var kpid) || kpid == null
                || !string.Equals(kpid.PrefabTag.Name, data.PrefabTag))
                return false;

            var rm = growing.GetComponent<ReceptacleMonitor>();
            var plot = rm != null ? rm.GetReceptacle() : null;
            int plotNetId = plot != null ? GetExistingIdentityId(plot.gameObject) : 0;
            if (plotNetId != data.ReceptacleNetId)
                return false;

            bool isBranch = IsBranchPlant(growing);
            if (isBranch)
            {
                var branch = growing.gameObject.GetSMI<PlantBranch.Instance>();
                if (branch == null || !branch.HasTrunk)
                    return false;
            }
            else if (plot != null && plot.Occupant != growing.gameObject)
            {
                return false;
            }

            return MutationsMatch(growing, data);
        }

        private static bool IsBranchPlant(Growing growing)
        {
            return growing != null && growing.TryGetComponent<KPrefabID>(out var kpid)
                && kpid != null && kpid.HasTag(GameTags.PlantBranch);
        }

        private static bool IsBranchPrefab(string prefabTag)
        {
            if (string.IsNullOrEmpty(prefabTag))
                return false;
            GameObject prefab = Assets.GetPrefab(new Tag(prefabTag));
            if (prefab == null)
                prefab = Assets.GetPrefab(prefabTag);
            return prefab != null && prefab.TryGetComponent<KPrefabID>(out var kpid)
                && kpid != null && kpid.HasTag(GameTags.PlantBranch);
        }

        private static PlantBranchGrower.Instance FindTrunkGrower(PlantablePlot plot, int branchCell)
        {
            if (plot != null && plot.Occupant != null)
            {
                var onPlot = plot.Occupant.GetSMI<PlantBranchGrower.Instance>();
                if (onPlot != null)
                    return onPlot;
            }
            if (!Grid.IsValidCell(branchCell))
                return null;

            Grid.CellToXY(branchCell, out int cx, out int cy);
            ObjectLayer[] layers = { ObjectLayer.Building, ObjectLayer.FoundationTile, ObjectLayer.Plants };
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int x = cx + dx;
                    int y = cy + dy;
                    if (x < 0 || y < 0 || x >= Grid.WidthInCells || y >= Grid.HeightInCells)
                        continue;
                    int cell = Grid.XYToCell(x, y);
                    for (int i = 0; i < layers.Length; i++)
                    {
                        var obj = Grid.Objects[cell, (int)layers[i]];
                        if (obj == null)
                            continue;
                        var grower = obj.GetSMI<PlantBranchGrower.Instance>();
                        if (grower != null)
                            return grower;
                    }
                }
            }
            return null;
        }

        private static string DescribePlantMismatch(Growing growing, PlantSpawnData data)
        {
            if (growing == null || growing.gameObject == null)
                return "growing missing";

            var sb = new StringBuilder();
            int cell = Grid.PosToCell(growing.gameObject);
            if (cell != data.Cell)
                sb.Append($"cell={cell} expected={data.Cell}; ");

            string prefab = string.Empty;
            if (growing.TryGetComponent<KPrefabID>(out var kpid) && kpid != null)
                prefab = kpid.PrefabTag.Name;
            if (!string.Equals(prefab, data.PrefabTag))
                sb.Append($"prefab='{prefab}' expected='{data.PrefabTag}'; ");

            var rm = growing.GetComponent<ReceptacleMonitor>();
            var plot = rm != null ? rm.GetReceptacle() : null;
            int plotNetId = plot != null ? GetExistingIdentityId(plot.gameObject) : 0;
            if (plotNetId != data.ReceptacleNetId)
                sb.Append($"plotNetId={plotNetId} expected={data.ReceptacleNetId} plot={(plot != null ? plot.name : "null")}; ");
            if (IsBranchPlant(growing))
            {
                var branch = growing.gameObject.GetSMI<PlantBranch.Instance>();
                if (branch == null || !branch.HasTrunk)
                    sb.Append($"branchHasTrunk={branch != null && branch.HasTrunk}; ");
            }
            else if (plot != null && plot.Occupant != growing.gameObject)
                sb.Append($"plotOccupant={(plot.Occupant != null ? plot.Occupant.name : "null")} plant={growing.name}; ");

            var mutant = growing.GetComponent<MutantPlant>();
            int expectedCount = data.MutationIds != null ? data.MutationIds.Length : 0;
            int actualCount = mutant != null && mutant.MutationIDs != null ? mutant.MutationIDs.Count : 0;
            bool actualAnalyzed = mutant != null && mutant.analyzed;
            if (!MutationsMatch(growing, data))
                sb.Append($"mutations={actualCount} expected={expectedCount} analyzed={actualAnalyzed}/{data.Analyzed}; ");

            if (sb.Length == 0)
                sb.Append("unknown mismatch");
            return sb.ToString();
        }

        private static bool MutationsMatch(Growing growing, PlantSpawnData data)
        {
            var mutant = growing.GetComponent<MutantPlant>();
            var expected = data.MutationIds;
            int expectedCount = expected != null ? expected.Length : 0;
            if (mutant == null)
                return expectedCount == 0 && !data.Analyzed;
            if (mutant.analyzed != data.Analyzed)
                return false;

            var mutations = mutant.MutationIDs;
            int count = mutations != null ? mutations.Count : 0;
            if (count != expectedCount)
                return false;
            for (int i = 0; i < count; i++)
            {
                if (!string.Equals(mutations[i], expected[i]))
                    return false;
            }
            return true;
        }

        private bool SpawnOrUpdatePlant(PlantSpawnData data, bool skipExistingLookup = false)
        {
            using var _ = Profiler.Scope();

            if (!Grid.IsValidCell(data.Cell) || string.IsNullOrEmpty(data.PrefabTag))
                return false;

            if (!skipExistingLookup && data.PlantNetId != 0 &&
                NetworkIdentityRegistry.TryGetComponent(data.PlantNetId, out Growing byId) &&
                byId != null)
            {
                ApplyClientState(byId, data.State, force: false);
                _domain?.RegisterPlant(byId);
                return true;
            }

            var plot = ResolvePlot(data);
            bool isBranch = IsBranchPrefab(data.PrefabTag);
            if (!isBranch && !skipExistingLookup && plot != null && plot.Occupant != null)
            {
                if (plot.Occupant.TryGetComponent<Growing>(out var occupantPlant) && occupantPlant != null)
                {
                    bool samePlant = GetExistingIdentityId(occupantPlant.gameObject) == data.PlantNetId;
                    if (!samePlant &&
                        occupantPlant.TryGetComponent<KPrefabID>(out var occupantKpid) &&
                        occupantKpid != null &&
                        string.Equals(occupantKpid.PrefabTag.Name, data.PrefabTag))
                    {
                        samePlant = true;
                    }

                    if (samePlant)
                    {
                        EnsureIdentity(occupantPlant.gameObject, data.PlantNetId);
                        ApplyClientState(occupantPlant, data.State, force: true);
                        _domain?.RegisterPlant(occupantPlant, plot);
                        return true;
                    }
                }

                Util.KDestroyGameObject(plot.Occupant);
            }

            var prefab = Assets.GetPrefab(new Tag(data.PrefabTag));
            if (prefab == null)
            {
                DebugConsole.LogWarning($"[PlantLifecycle] Could not find prefab for plant '{data.PrefabTag}'");
                return false;
            }

            Grid.SceneLayer layer = plot != null ? plot.plantLayer : Grid.SceneLayer.BuildingFront;
            Vector3 pos = Grid.CellToPosCBC(data.Cell, layer);
            GameObject plantGo = GameUtil.KInstantiate(prefab, pos, layer);
            if (plantGo == null)
                return false;

            if (plantGo.TryGetComponent<MutantPlant>(out var mutant) && mutant != null)
            {
                var mutationIds = data.MutationIds != null ? new List<string>(data.MutationIds) : new List<string>();
                mutant.SetSubSpecies(mutationIds);
                mutant.analyzed = data.Analyzed;
            }

            var identity = plantGo.AddOrGet<NetworkIdentity>();
            if (data.PlantNetId != 0)
            {
                identity.NetId = data.PlantNetId;
                identity.RegisterIdentity();
            }

            plantGo.SetActive(true);

            if (isBranch)
            {
                var trunk = FindTrunkGrower(plot, data.Cell);
                var branch = plantGo.GetSMI<PlantBranch.Instance>();
                if (trunk == null || branch == null)
                {
                    Util.KDestroyGameObject(plantGo);
                    return false;
                }
                branch.SetTrunk(trunk);
            }
            else if (plot != null)
            {
                plot.ReplacePlant(plantGo, keepStorage: true);
            }

            if (!plantGo.TryGetComponent<Growing>(out var growing) || growing == null)
            {
                DebugConsole.LogWarning($"[PlantLifecycle] Spawned plant '{data.PrefabTag}' but could not resolve Growing at cell {data.Cell}");
                return false;
            }

            ApplyClientState(growing, data.State, force: true);
            _domain?.RegisterPlant(growing, plot);
            return true;
        }

        private static void ApplyClientState(Growing growing, PlantStateData state, bool force)
        {
            if (growing == null || growing.gameObject == null)
                return;

            var syncer = growing.gameObject.AddOrGet<PlantSyncer>();
            if (syncer != null)
                syncer.ApplyState(state, force);
        }

        private static PlantablePlot ResolvePlot(PlantSpawnData data)
        {
            using var _ = Profiler.Scope();

            if (data.ReceptacleNetId != 0 &&
                NetworkIdentityRegistry.TryGet(data.ReceptacleNetId, out var identity) &&
                identity != null &&
                identity.gameObject.TryGetComponent<PlantablePlot>(out var byId) &&
                byId != null)
            {
                return BindReceptacleIdentity(byId, data.ReceptacleNetId);
            }

            if (!Grid.IsValidCell(data.Cell))
                return null;

            ObjectLayer[] layersToCheck =
            {
                ObjectLayer.Building,
                ObjectLayer.FoundationTile,
                ObjectLayer.Plants,
                ObjectLayer.AttachableBuilding,
            };

            foreach (var layer in layersToCheck)
            {
                var obj = Grid.Objects[data.Cell, (int)layer];
                if (obj != null && obj.TryGetComponent<PlantablePlot>(out var plot) && plot != null)
                    return BindReceptacleIdentity(plot, data.ReceptacleNetId);
            }

            return null;
        }

        private static PlantablePlot BindReceptacleIdentity(PlantablePlot plot, int receptacleNetId)
        {
            using var _ = Profiler.Scope();

            if (plot == null || plot.gameObject == null || receptacleNetId == 0)
                return plot;
            if (GetExistingIdentityId(plot.gameObject) != receptacleNetId)
                EnsureIdentity(plot.gameObject, receptacleNetId);
            return plot;
        }

        private static int EnsureIdentity(GameObject go, int targetNetId)
        {
            using var _ = Profiler.Scope();

            if (go == null)
                return 0;

            if (targetNetId != 0)
                return NetIdentityHelper.OverrideNetId(go, targetNetId);

            return NetIdentityHelper.AddOrGetNetId(go, 0);
        }

        internal static int GetExistingIdentityId(GameObject go)
        {
            using var _ = Profiler.Scope();

            if (go == null || !go.TryGetComponent<NetworkIdentity>(out var identity) || identity == null)
                return 0;

            return identity.NetId;
        }
    }
}
