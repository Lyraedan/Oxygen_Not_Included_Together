using System;
using System.Collections.Generic;
using KSerialization;
using ONI_Together.DebugTools;
using ONI_Together.Networking.OxySync.Codecs.ConduitContents;
using ONI_Together.Networking.OxySync.ConduitContents;
using ONI_Together.Networking.OxySync.OxyRecon;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("ConduitContents")]
	[SyncPriority(250)]
	public class ConduitContentsSyncer : NetworkBehaviour
	{
		private const float HostInitialDelay = 2f;
		private const float HostSweepInterval = 60f;
		private const float HostManifestMinInterval = 0.25f;
		private const float ManifestPublishInterval = 30f;
		private const float ClientManifestRetryInterval = 2f;
		private const float ClientManifestRefreshInterval = 30f;
		private const float RegionRequestThrottle = 1f;
		private const float FogRevealInterval = 0.25f;
		private const float PendingRetryInterval = 0.25f;
		private const float DeltaFlushInterval = 0.1f;
		private const int MaxBlobBytes = 800;
		private const int MaxOpsPerDelta = 4096;

		private static readonly int WorldManifestHash = nameof(_worldManifestBlob).GetHashCode();

		[SyncVar(Hook = nameof(OnWorldManifestChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _worldManifestBlob = Array.Empty<byte>();

		private ConduitContentsDomain _domain;
		private ChunkReconciliationEngine<ConduitContentsKey, ConduitContentsRecord> _engine;

		private int _hostWorldSignature;
		private bool _hostInitialized;
		private bool _hostHasPublishedManifest;
		private bool _wasHostInSession;
		private float _hostInitTimer;
		private float _hostSweepTimer;
		private float _hostManifestTimer;
		private bool _forceManifestPublish;
		private bool _hostFullRescanPending;
		private bool _flowTickPending;
		private int _hostVersion;
		private int _nextChunkSnapshotId = 1;

		private readonly Dictionary<ConduitContentsKey, ConduitContentsRecord> _authoritative =
			new Dictionary<ConduitContentsKey, ConduitContentsRecord>();
		private readonly Dictionary<ConduitContentsKey, ConduitContentsOp> _pendingOps =
			new Dictionary<ConduitContentsKey, ConduitContentsOp>();
		private readonly List<ConduitContentsRecord> _hostScanBuffer = new List<ConduitContentsRecord>();
		private readonly HashSet<ConduitContentsKey> _seenKeys = new HashSet<ConduitContentsKey>();
		private readonly List<ConduitContentsKey> _removeKeyBuffer = new List<ConduitContentsKey>();
		private readonly HashSet<int> _dirtyCells = new HashSet<int>();
		private readonly Dictionary<int, List<ConduitContentsOp>> _flushGroups =
			new Dictionary<int, List<ConduitContentsOp>>();
		private readonly List<int> _flushGroupKeys = new List<int>();
		private float _pendingSince = -1f;

		private int _clientWorldSignature;
		private bool _wasClientInSession;
		private bool _clientHasManifest;
		private float _clientRequestTimer;
		private float _fogRevealTimer;
		private float _pendingRetryTimer;
		private byte[] _pendingWorldManifestBlob;
		private readonly List<int> _pendingRegionMismatchWorlds = new List<int>();
		private float _lastRegionRequestTime = -10f;
		private readonly List<long> _revealedChunkKeys = new List<long>();

		private ConduitFlow _hookedGasFlow;
		private ConduitFlow _hookedLiquidFlow;
		private System.Action<float> _flowTickCallback;
		private System.Action _conduitsRebuiltCallback;

		public static ConduitContentsSyncer Instance { get; private set; }

		public override void OnSpawn()
		{
			NetId = nameof(ConduitContentsSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
			InterestGroup = -1;
			SyncInterval = 0.1f;

			_domain = new ConduitContentsDomain();
			_engine = new ChunkReconciliationEngine<ConduitContentsKey, ConduitContentsRecord>(_domain);
			_flowTickCallback = OnConduitFlowTick;
			_conduitsRebuiltCallback = OnConduitsRebuilt;

			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			InterestGroupManager.OnPlayerSubscribed += HandlePlayerSubscribed;
		}

		public override void OnCleanUp()
		{
			InterestGroupManager.OnPlayerSubscribed -= HandlePlayerSubscribed;
			UnhookFlows();
			if (Instance == this)
				Instance = null;

			_authoritative.Clear();
			_pendingOps.Clear();
			_hostScanBuffer.Clear();
			_seenKeys.Clear();
			_removeKeyBuffer.Clear();
			_dirtyCells.Clear();
			_flushGroups.Clear();
			_flushGroupKeys.Clear();
			_pendingRegionMismatchWorlds.Clear();
			_revealedChunkKeys.Clear();
			_pendingWorldManifestBlob = null;
			_domain?.ClearTargets();
			_engine?.ResetClientState();
			_engine?.ResetHostState();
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
				if (!parent.TryGetComponent<ConduitContentsSyncer>(out var existing) || existing == null)
					existing = parent.AddComponent<ConduitContentsSyncer>();
				Instance = existing;
			}
			Instance.NetId = nameof(ConduitContentsSyncer).GetHashCode();
		}

		public static void NotifyCellChanged(ConduitFlow flow, int cell)
		{
			using var _ = Profiler.Scope();
			if (!MultiplayerSession.IsHost || ConduitContentsApplier.IsApplying)
				return;
			var instance = Instance;
			if (instance == null || !Grid.IsValidCell(cell))
				return;
			if (instance._hookedGasFlow != flow && instance._hookedLiquidFlow != flow && Game.Instance != null)
			{
				if (!ReferenceEquals(flow, Game.Instance.gasConduitFlow)
					&& !ReferenceEquals(flow, Game.Instance.liquidConduitFlow))
					return;
			}
			instance._dirtyCells.Add(cell);
		}

		private void OnConduitFlowTick(float dt)
		{
			if (MultiplayerSession.IsHost)
				_flowTickPending = true;
		}

		private void OnConduitsRebuilt()
		{
			if (MultiplayerSession.IsHost)
			{
				_hostFullRescanPending = true;
				return;
			}
			if (MultiplayerSession.IsClient)
				_domain?.RetryPendingTargets();
		}

		private void EnsureFlowHooks()
		{
			var game = Game.Instance;
			var gas = game != null ? game.gasConduitFlow : null;
			var liquid = game != null ? game.liquidConduitFlow : null;

			if (!ReferenceEquals(_hookedGasFlow, gas))
			{
				if (_hookedGasFlow != null)
				{
					_hookedGasFlow.RemoveConduitUpdater(_flowTickCallback);
					_hookedGasFlow.onConduitsRebuilt -= _conduitsRebuiltCallback;
				}
				_hookedGasFlow = gas;
				if (gas != null)
				{
					gas.AddConduitUpdater(_flowTickCallback);
					gas.onConduitsRebuilt += _conduitsRebuiltCallback;
				}
			}

			if (!ReferenceEquals(_hookedLiquidFlow, liquid))
			{
				if (_hookedLiquidFlow != null)
				{
					_hookedLiquidFlow.RemoveConduitUpdater(_flowTickCallback);
					_hookedLiquidFlow.onConduitsRebuilt -= _conduitsRebuiltCallback;
				}
				_hookedLiquidFlow = liquid;
				if (liquid != null)
				{
					liquid.AddConduitUpdater(_flowTickCallback);
					liquid.onConduitsRebuilt += _conduitsRebuiltCallback;
				}
			}
		}

		private void UnhookFlows()
		{
			if (_hookedGasFlow != null)
			{
				if (_flowTickCallback != null)
					_hookedGasFlow.RemoveConduitUpdater(_flowTickCallback);
				if (_conduitsRebuiltCallback != null)
					_hookedGasFlow.onConduitsRebuilt -= _conduitsRebuiltCallback;
				_hookedGasFlow = null;
			}
			if (_hookedLiquidFlow != null)
			{
				if (_flowTickCallback != null)
					_hookedLiquidFlow.RemoveConduitUpdater(_flowTickCallback);
				if (_conduitsRebuiltCallback != null)
					_hookedLiquidFlow.onConduitsRebuilt -= _conduitsRebuiltCallback;
				_hookedLiquidFlow = null;
			}
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			EnsureFlowHooks();
			if (MultiplayerSession.IsHost)
			{
				UpdateHost();
				return;
			}
			if (MultiplayerSession.IsClient)
				UpdateClient();
		}

		private static int GetWorldSignature()
		{
			return (Game.Instance != null ? Game.Instance.GetInstanceID() : 0)
				^ (Grid.WidthInCells << 16)
				^ (Grid.HeightInCells << 8)
				^ ReconWorlds.GetLayoutSignature();
		}

		// --- Host ---

		private void UpdateHost()
		{
			if (!inSession)
			{
				_wasHostInSession = false;
				return;
			}
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;

			if (!_wasHostInSession)
			{
				_wasHostInSession = true;
				ResetHostWorld(GetWorldSignature());
			}

			int signature = GetWorldSignature();
			if (signature != _hostWorldSignature)
				ResetHostWorld(signature);

			float dt = Time.unscaledDeltaTime;
			if (!_hostInitialized)
			{
				_hostInitTimer += dt;
				if (_hostInitTimer >= HostInitialDelay)
					InitializeHost();
				return;
			}

			if (_hostFullRescanPending)
			{
				_hostFullRescanPending = false;
				ReconcileHostFromActive(removeMissing: true);
			}
			if (_flowTickPending)
			{
				_flowTickPending = false;
				ReconcileHostFromActive(removeMissing: false);
			}
			ProcessDirtyCells();

			_hostSweepTimer += dt;
			if (_hostSweepTimer >= HostSweepInterval)
			{
				_hostSweepTimer = 0f;
				ReconcileHostFromActive(removeMissing: true);
			}

			FlushPendingOps();

			_hostManifestTimer += dt;
			if (_forceManifestPublish
				&& (!_hostHasPublishedManifest || _hostManifestTimer >= HostManifestMinInterval)
				|| _hostManifestTimer >= ManifestPublishInterval)
			{
				PublishWorldManifest();
			}
		}

		private void ResetHostWorld(int signature)
		{
			_hostWorldSignature = signature;
			_hostInitialized = false;
			_hostHasPublishedManifest = false;
			_hostInitTimer = 0f;
			_hostSweepTimer = 0f;
			_hostManifestTimer = 0f;
			_forceManifestPublish = true;
			_hostFullRescanPending = false;
			_flowTickPending = false;
			_hostVersion = 0;
			_nextChunkSnapshotId = 1;
			_pendingSince = -1f;
			_authoritative.Clear();
			_pendingOps.Clear();
			_hostScanBuffer.Clear();
			_seenKeys.Clear();
			_removeKeyBuffer.Clear();
			_dirtyCells.Clear();
			_engine.ResetHostState();
		}

		private void InitializeHost()
		{
			if (_engine == null || _domain == null || Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
				return;
			if (_hostWorldSignature == 0)
				_hostWorldSignature = GetWorldSignature();

			_hostScanBuffer.Clear();
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance != null ? Game.Instance.gasConduitFlow : null,
				ConduitContentsConstants.Gas, _hostScanBuffer);
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance != null ? Game.Instance.liquidConduitFlow : null,
				ConduitContentsConstants.Liquid, _hostScanBuffer);

			_authoritative.Clear();
			for (int i = 0; i < _hostScanBuffer.Count; i++)
			{
				var record = _hostScanBuffer[i];
				record.Version = NextVersion();
				_authoritative[record.Key] = record;
			}
			_engine.RebuildHostRecords(new List<ConduitContentsRecord>(_authoritative.Values));

			_hostInitialized = true;
			_hostHasPublishedManifest = false;
			_hostInitTimer = 0f;
			_hostSweepTimer = 0f;
			_hostManifestTimer = 0f;
			_forceManifestPublish = true;
		}

		private void ReconcileHostFromActive(bool removeMissing)
		{
			if (!_hostInitialized || _engine == null)
				return;

			_hostScanBuffer.Clear();
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance != null ? Game.Instance.gasConduitFlow : null,
				ConduitContentsConstants.Gas, _hostScanBuffer);
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance != null ? Game.Instance.liquidConduitFlow : null,
				ConduitContentsConstants.Liquid, _hostScanBuffer);

			if (removeMissing)
				_seenKeys.Clear();

			for (int i = 0; i < _hostScanBuffer.Count; i++)
			{
				var record = _hostScanBuffer[i];
				if (removeMissing)
					_seenKeys.Add(record.Key);
				ApplyHostRecord(record);
			}

			if (!removeMissing)
				return;

			_removeKeyBuffer.Clear();
			foreach (var kvp in _authoritative)
			{
				if (!_seenKeys.Contains(kvp.Key))
					_removeKeyBuffer.Add(kvp.Key);
			}
			for (int i = 0; i < _removeKeyBuffer.Count; i++)
				RemoveHostRecord(_removeKeyBuffer[i]);
		}

		private void ReconcileHostChunk(ReconChunkKey chunk)
		{
			if (!_hostInitialized || _engine == null)
				return;

			_hostScanBuffer.Clear();
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance != null ? Game.Instance.gasConduitFlow : null,
				ConduitContentsConstants.Gas, _hostScanBuffer);
			ConduitContentsApplier.AppendHostFlowRecords(
				Game.Instance != null ? Game.Instance.liquidConduitFlow : null,
				ConduitContentsConstants.Liquid, _hostScanBuffer);

			_seenKeys.Clear();
			for (int i = 0; i < _hostScanBuffer.Count; i++)
			{
				var record = _hostScanBuffer[i];
				if (record.WorldId != chunk.WorldId || !Grid.IsValidCell(record.Cell))
					continue;
				if (ReconChunkKey.FromCell(record.WorldId, record.Cell) != chunk)
					continue;
				_seenKeys.Add(record.Key);
				ApplyHostRecord(record);
			}

			_removeKeyBuffer.Clear();
			foreach (var kvp in _authoritative)
			{
				var key = kvp.Key;
				if (key.WorldId != chunk.WorldId || _seenKeys.Contains(key))
					continue;
				if (key.Cell >= 0 && Grid.IsValidCell(key.Cell)
					&& ReconChunkKey.FromCell(key.WorldId, key.Cell) == chunk)
					_removeKeyBuffer.Add(key);
			}
			for (int i = 0; i < _removeKeyBuffer.Count; i++)
				RemoveHostRecord(_removeKeyBuffer[i]);
		}

		private void ProcessDirtyCells()
		{
			if (_dirtyCells.Count == 0)
				return;

			foreach (int cell in _dirtyCells)
				ReconcileHostCell(cell);
			_dirtyCells.Clear();
		}

		private void ReconcileHostCell(int cell)
		{
			if (!Grid.IsValidCell(cell))
				return;
			int worldId = ConduitContentsApplier.GetCellWorldId(cell);
			if (worldId < 0)
				return;

			ReconcileHostCellForFlow(worldId, cell, ConduitContentsConstants.Gas,
				Game.Instance != null ? Game.Instance.gasConduitFlow : null);
			ReconcileHostCellForFlow(worldId, cell, ConduitContentsConstants.Liquid,
				Game.Instance != null ? Game.Instance.liquidConduitFlow : null);
		}

		private void ReconcileHostCellForFlow(int worldId, int cell, byte conduitType, ConduitFlow flow)
		{
			var key = new ConduitContentsKey(worldId, cell, conduitType);
			if (flow != null && flow.HasConduit(cell))
			{
				var record = ConduitContentsApplier.CaptureRecord(flow, cell, conduitType, worldId, 0);
				ApplyHostRecord(record);
			}
			else if (_authoritative.ContainsKey(key))
			{
				RemoveHostRecord(key);
			}
		}

		private void ApplyHostRecord(ConduitContentsRecord record)
		{
			if (record == null)
				return;
			var key = record.Key;
			if (_authoritative.TryGetValue(key, out var previous))
			{
				if (ConduitContentsComparer.CanonicalEquals(previous, record))
					return;
				record.Version = NextVersion();
				_authoritative[key] = record;
				_engine.RefreshHostRecord(record);
				QueueOp(ConduitContentsOp.Upsert(record));
				return;
			}

			record.Version = NextVersion();
			_authoritative[key] = record;
			_engine.UpsertHostRecord(record);
			_forceManifestPublish = true;
			QueueOp(ConduitContentsOp.Upsert(record));
		}

		private void RemoveHostRecord(ConduitContentsKey key)
		{
			if (!_authoritative.Remove(key))
				return;
			_engine.RemoveHostRecord(key);
			_forceManifestPublish = true;
			QueueOp(ConduitContentsOp.Remove(key, NextVersion()));
		}

		private int NextVersion()
		{
			_hostVersion++;
			if (_hostVersion <= 0)
				_hostVersion = 1;
			return _hostVersion;
		}

		private void QueueOp(ConduitContentsOp op)
		{
			if (op?.Record == null)
				return;
			_pendingOps[op.Record.Key] = op;
			if (_pendingSince < 0f)
				_pendingSince = Time.unscaledTime;
		}

		private void FlushPendingOps()
		{
			if (_pendingOps.Count == 0)
				return;
			if (GameServerHardSync.IsHardSyncInProgress)
				return;
			float now = Time.unscaledTime;
			if (_pendingSince >= 0f && now - _pendingSince < DeltaFlushInterval)
				return;

			foreach (var list in _flushGroups.Values)
				list.Clear();
			_flushGroups.Clear();
			_flushGroupKeys.Clear();

			foreach (var kvp in _pendingOps)
			{
				var record = kvp.Value?.Record;
				if (record == null || !Grid.IsValidCell(record.Cell))
					continue;
				var chunk = ReconChunkKey.FromCell(record.WorldId, record.Cell);
				int groupId = ReconChunkKey.GetGroupId(chunk);
				if (!_flushGroups.TryGetValue(groupId, out var list))
				{
					list = new List<ConduitContentsOp>();
					_flushGroups[groupId] = list;
					_flushGroupKeys.Add(groupId);
				}
				list.Add(kvp.Value);
			}

			for (int g = 0; g < _flushGroupKeys.Count; g++)
			{
				int groupId = _flushGroupKeys[g];
				var ops = _flushGroups[groupId];
				if (ops.Count == 0)
					continue;
				ops.Sort((a, b) => ConduitContentsComparer.CompareKeys(a.Record.Key, b.Record.Key));
				SendDeltaForGroup(groupId, ops);
			}

			_pendingOps.Clear();
			_pendingSince = -1f;
		}

		private void SendDeltaForGroup(int groupId, List<ConduitContentsOp> ops)
		{
			if (ops == null || ops.Count == 0)
				return;
			if (!InterestGroupManager.HasPlayersInGroup(groupId))
				return;

			var batch = new List<ConduitContentsOp>();
			for (int i = 0; i < ops.Count; i++)
			{
				var op = ops[i];
				batch.Add(op);
				bool overLimit = batch.Count > 1
					&& EncodeDelta(batch).Length > MaxBlobBytes;
				if (overLimit)
				{
					batch.RemoveAt(batch.Count - 1);
					CallClientRpc(groupId, nameof(RpcApplyDelta), EncodeDelta(batch));
					batch.Clear();
					batch.Add(op);
				}
			}
			if (batch.Count > 0)
				CallClientRpc(groupId, nameof(RpcApplyDelta), EncodeDelta(batch));
		}

		private byte[] EncodeDelta(List<ConduitContentsOp> ops)
		{
			var delta = new ConduitContentsDelta { Revision = _hostVersion };
			int count = Math.Min(ops.Count, MaxOpsPerDelta);
			for (int i = 0; i < count; i++)
				delta.Ops.Add(ops[i]);
			return ConduitContentsDeltaCodec.Instance.Encode(delta);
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

		private void EnsureHostInitialized()
		{
			if (_hostInitialized || _engine == null || _domain == null)
				return;
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;
			if (_hostWorldSignature == 0)
				_hostWorldSignature = GetWorldSignature();
			InitializeHost();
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

		// --- Client ---

		private void UpdateClient()
		{
			if (!inSession)
			{
				if (_wasClientInSession)
				{
					_wasClientInSession = false;
					ResetClientWorld(0);
				}
				return;
			}
			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0 || Game.Instance == null)
				return;

			int signature = GetWorldSignature();
			if (!_wasClientInSession || signature != _clientWorldSignature)
			{
				_wasClientInSession = true;
				ResetClientWorld(signature);
			}

			_engine.Prune(Time.unscaledTime);

			float dt = Time.unscaledDeltaTime;
			_clientRequestTimer += dt;
			if (!_clientHasManifest && _pendingWorldManifestBlob == null)
			{
				if (_clientRequestTimer >= ClientManifestRetryInterval)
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

			if (_pendingWorldManifestBlob != null)
			{
				byte[] blob = _pendingWorldManifestBlob;
				_pendingWorldManifestBlob = null;
				var mismatches = new List<int>();
				if (!_engine.ProcessWorldManifestBlob(blob, mismatches))
				{
					DebugConsole.LogWarning("[ConduitContentsSyncer] Ignored malformed world manifest.");
					_clientHasManifest = false;
				}
				else
				{
					_clientHasManifest = true;
					if (mismatches.Count > 0)
					{
						_pendingRegionMismatchWorlds.Clear();
						_pendingRegionMismatchWorlds.AddRange(mismatches);
					}
				}
			}

			if (_pendingRegionMismatchWorlds.Count > 0
				&& Time.unscaledTime - _lastRegionRequestTime >= RegionRequestThrottle)
			{
				_lastRegionRequestTime = Time.unscaledTime;
				var worlds = new List<int>(_pendingRegionMismatchWorlds);
				_pendingRegionMismatchWorlds.Clear();
				worlds.Sort();
				_engine.Diagnostics.RecordRegionManifestRequest();
				CallCommand(nameof(CmdRequestRegionManifests), MultiplayerSession.LocalUserID, worlds);
			}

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

			_pendingRetryTimer += dt;
			if (_pendingRetryTimer >= PendingRetryInterval)
			{
				_pendingRetryTimer = 0f;
				_domain.RetryPendingTargets();
			}
		}

		private void ResetClientWorld(int signature)
		{
			_clientWorldSignature = signature;
			_clientHasManifest = false;
			_clientRequestTimer = 0f;
			_fogRevealTimer = 0f;
			_pendingRetryTimer = 0f;
			_lastRegionRequestTime = -10f;
			_pendingWorldManifestBlob = null;
			_pendingRegionMismatchWorlds.Clear();
			_revealedChunkKeys.Clear();
			_domain?.ClearTargets();
			_engine?.ResetClientState();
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
			ReconcileHostChunk(chunk);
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
				DebugConsole.LogWarning("[ConduitContentsSyncer] Ignored malformed region manifest.");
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
				DebugConsole.LogWarning("[ConduitContentsSyncer] Ignored malformed chunk manifest.");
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
				ReconcileHostChunk(chunk);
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
					DebugConsole.LogWarning("[ConduitContentsSyncer] Ignored malformed chunk snapshot part.");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[ConduitContentsSyncer] Error applying pipe contents snapshot: {ex.Message}");
			}
		}

		[ClientRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void RpcApplyDelta(byte[] blob)
		{
			using var _ = Profiler.Scope();
			if (isServer || !MultiplayerSession.InActiveSession || _engine == null)
				return;
			if (!ConduitContentsDeltaCodec.Instance.TryDecode(blob, out var delta))
			{
				DebugConsole.LogWarning("[ConduitContentsSyncer] Ignored malformed pipe contents delta.");
				return;
			}
			try
			{
				_domain.ApplyDelta(delta);
				_engine.RefreshLocalPresence();
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[ConduitContentsSyncer] Error applying pipe contents delta: {ex.Message}");
			}
		}
	}
}
