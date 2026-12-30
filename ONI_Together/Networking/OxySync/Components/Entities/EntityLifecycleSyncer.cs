using System;
using System.Collections.Generic;
using KSerialization;
using Klei.AI;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Entities;
using ONI_Together.Networking.OxySync.OxyRecon;
using ONI_Together.Scripts.Creatures;
using ONI_Together.Scripts.Duplicants;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[OxyReconSource("Entities")]
	public class EntityLifecycleSyncer : NetworkBehaviour
	{
		public static EntityLifecycleSyncer Instance { get; private set; }
		public static bool IsApplyingReconciliation { get; internal set; }

		private const float HostInitialSweepDelay = 2f;
		private const float HostSweepInterval = 60f;
		private const float HostWorldCheckInterval = 0.25f;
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

		private EntityPresenceDomain _domain;
		private ChunkReconciliationEngine<int, EntityReconRecord> _engine;

		private int _hostWorldSignature;
		private bool _hostInitialized;
		private float _hostSweepTimer;
		private float _hostWorldCheckTimer;
		private float _hostManifestTimer;
		private bool _forceManifestPublish;
		private readonly List<EntityReconRecord> _changedWorldRecords = new List<EntityReconRecord>();
		private int _gameMigrationSubscriptionId;
		private int _minionMigrationHandle = -1;
		private int _entityMigrationHandle = -1;

		private int _clientWorldSignature;
		private float _clientRequestTimer;
		private bool _clientHasManifest;
		private byte[] _pendingWorldManifestBlob;
		private readonly List<int> _pendingRegionMismatchWorlds = new List<int>();
		private float _lastRegionRequestTime = -10f;
		private int _nextChunkSnapshotId = 1;
		private readonly Dictionary<int, float> _clientLocalSpawnTimes = new Dictionary<int, float>();

		public override void OnSpawn()
		{
			NetId = nameof(EntityLifecycleSyncer).GetHashCode();
			base.OnSpawn();
			Instance = this;
			InterestGroup = -1;
			SyncInterval = 0.1f;

			_domain = new EntityPresenceDomain(this);
			_engine = new ChunkReconciliationEngine<int, EntityReconRecord>(_domain);
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;

			if (Game.Instance != null && Game.Instance.GetInstanceID() == _gameMigrationSubscriptionId)
			{
				Game.Instance.Unsubscribe(ref _minionMigrationHandle);
				Game.Instance.Unsubscribe(ref _entityMigrationHandle);
			}
			_gameMigrationSubscriptionId = 0;

			_clientLocalSpawnTimes.Clear();
			_changedWorldRecords.Clear();
			_pendingRegionMismatchWorlds.Clear();
			_pendingWorldManifestBlob = null;
			_domain?.ClearRegistry();
			_engine?.ResetClientState();
			_engine?.ResetHostState();
			base.OnCleanUp();
		}

		private void Update()
		{
			using var _ = Profiler.Scope();
			EnsureGameMigrationSubscription();
			if (MultiplayerSession.IsHost)
			{
				UpdateHost();
				return;
			}
			if (MultiplayerSession.IsClient)
				UpdateClient();
		}

		private void EnsureGameMigrationSubscription()
		{
			int gameId = Game.Instance != null ? Game.Instance.GetInstanceID() : 0;
			if (gameId == _gameMigrationSubscriptionId)
				return;
			_gameMigrationSubscriptionId = gameId;
			_minionMigrationHandle = -1;
			_entityMigrationHandle = -1;
			if (Game.Instance == null)
				return;

			_minionMigrationHandle = Game.Instance.Subscribe((int)GameHashes.MinionMigration, OnMinionMigrated);
			_entityMigrationHandle = Game.Instance.Subscribe((int)GameHashes.EntityMigration, OnEntityMigrated);
		}

		private void OnMinionMigrated(object data)
		{
			using var _ = Profiler.Scope();
			if (data is MinionMigrationEventArgs args && args.minionId != null)
				NotifyEntityChanged(args.minionId.gameObject);
		}

		private void OnEntityMigrated(object data)
		{
			using var _ = Profiler.Scope();
			if (data is MigrationEventArgs args && args.entity != null)
				NotifyEntityChanged(args.entity);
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
				_hostWorldCheckTimer = 0f;
				_hostManifestTimer = 0f;
				_forceManifestPublish = true;
				_engine.ResetHostState();
			}

			float dt = Time.unscaledDeltaTime;
			_hostSweepTimer += dt;
			_hostWorldCheckTimer += dt;
			if (!_hostInitialized)
			{
				if (_hostSweepTimer >= HostInitialSweepDelay)
				{
					RebuildHostRecords();
					_hostInitialized = true;
					_hostSweepTimer = 0f;
					_hostWorldCheckTimer = 0f;
					_forceManifestPublish = true;
				}
			}
			else
			{
				if (_hostSweepTimer >= HostSweepInterval)
				{
					_hostSweepTimer = 0f;
					RebuildHostRecords();
					_forceManifestPublish = true;
				}
				if (_hostWorldCheckTimer >= HostWorldCheckInterval)
				{
					_hostWorldCheckTimer = 0f;
					_changedWorldRecords.Clear();
					_domain.CollectWorldChangedHostRecords(_changedWorldRecords);
					if (_changedWorldRecords.Count > 0)
					{
						for (int i = 0; i < _changedWorldRecords.Count; i++)
							_engine.UpsertHostRecord(_changedWorldRecords[i]);
						_forceManifestPublish = true;
					}
				}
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
				DebugConsole.LogWarning("[EntityLifecycle] Ignored malformed entity world manifest");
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

		public void NotifyEntitySpawned(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;
			if (!_domain.Register(go))
				return;

			if (MultiplayerSession.IsHost)
			{
				if (!_hostInitialized)
					return;
				if (_domain.TryCaptureHostRecord(go, out var record))
				{
					_engine.UpsertHostRecord(record);
					_forceManifestPublish = true;
				}
			}
			else if (MultiplayerSession.IsClient)
			{
				if (_domain.TryGetEntityKey(go, out int key, out bool hasIdentity) && hasIdentity && key != 0)
					_clientLocalSpawnTimes[key] = Time.unscaledTime;
			}
		}

		public void NotifyEntityChanged(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;

			if (EntityPresenceDomain.IsStoredEntity(go))
			{
				NotifyEntityRemoved(go);
				return;
			}

			if (!_domain.Register(go))
				return;

			if (MultiplayerSession.IsHost && _hostInitialized
				&& _domain.TryCaptureHostRecord(go, out var record))
			{
				_engine.UpsertHostRecord(record);
				_forceManifestPublish = true;
			}
			else if (MultiplayerSession.IsClient
				&& _domain.TryGetEntityKey(go, out int key, out bool hasIdentity)
				&& hasIdentity && key != 0
				&& !_clientLocalSpawnTimes.ContainsKey(key))
			{
				_clientLocalSpawnTimes[key] = Time.unscaledTime;
			}
		}

		public void NotifyEntityRemoved(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;

			if (!_domain.TryUnregister(go, out int key, out bool hadIdentity))
				return;

			if (MultiplayerSession.IsHost && _hostInitialized && hadIdentity && key != 0)
			{
				_engine.RemoveHostRecord(key);
				_forceManifestPublish = true;
			}
			else if (MultiplayerSession.IsClient && hadIdentity && key != 0)
			{
				_clientLocalSpawnTimes.Remove(key);
			}
		}

		public void NotifyEntityStorageChanged(GameObject go)
		{
			using var _ = Profiler.Scope();
			if (_domain == null || go == null)
				return;

			if (EntityPresenceDomain.IsStoredEntity(go))
				NotifyEntityRemoved(go);
			else
				NotifyEntityChanged(go);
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
				DebugConsole.LogWarning("[EntityLifecycle] Ignored malformed entity region manifest");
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
				DebugConsole.LogWarning("[EntityLifecycle] Ignored malformed entity chunk manifest");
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
			// Snapshots carry a spawn position for genuinely missing entities. Refresh it
			// from the live host transform so a repair never spawns at the last 60s sweep.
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
					DebugConsole.LogWarning("[EntityLifecycle] Ignored malformed entity chunk snapshot part");
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[EntityLifecycle] Error applying entity chunk snapshot: {ex.Message}");
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestEntityState(ulong requesterId, int netId)
		{
			using var _ = Profiler.Scope();
			if (!isServer)
				return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(requesterId))
				return;
			OxySyncManager.SendFullStateForEntityToPlayer(requesterId, netId);
		}

		internal void ReconcileChunkEntities(ReconChunkKey chunk, IReadOnlyList<EntityReconRecord> records)
		{
			using var _ = Profiler.Scope();
			long start = System.Diagnostics.Stopwatch.GetTimestamp();

			var authoritative = new Dictionary<int, EntityReconRecord>();
			if (records != null)
			{
				for (int i = 0; i < records.Count; i++)
				{
					var record = records[i];
					if (record.NetId != 0)
						authoritative[record.NetId] = record;
				}
			}

			var localEntities = new List<GameObject>();
			_domain.CollectEntitiesInWorld(chunk.WorldId, localEntities);
			var localById = new Dictionary<int, List<GameObject>>();
			var extras = new List<GameObject>();
			var removedKeys = new List<int>();
			var spawnedKeys = new List<int>();
			int removed = 0, spawned = 0, updated = 0, rekeyed = 0;
			bool previousApplying = IsApplyingReconciliation;
			IsApplyingReconciliation = true;
			try
			{
				for (int i = 0; i < localEntities.Count; i++)
				{
					var go = localEntities[i];
					if (go == null)
						continue;

					if (!_domain.TryGetEntityKey(go, out int key, out bool hasIdentity) || !hasIdentity || key == 0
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
						DestroyLocalEntity(list[i], kvp.Key, unregisterIdentity: false);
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
				var missing = new List<EntityReconRecord>();
				foreach (var kvp in authoritative)
				{
					var record = kvp.Value;
					if (localById.TryGetValue(record.NetId, out var list) && list.Count > 0 && list[0] != null)
					{
						// Presence-only: never recreate or move an entity that already exists
						// with the authoritative NetId. Position/state belong to the existing syncers.
						_domain.UpdateEntryFromRecord(list[0], record);
						updated++;
						continue;
					}

					var matchedExtra = FindMatchingExtra(record, extras, usedExtras);
					if (matchedExtra != null)
					{
						if (_domain.TryGetEntityKey(matchedExtra, out int oldKey, out bool hadOldIdentity) && hadOldIdentity && oldKey != 0)
							_clientLocalSpawnTimes.Remove(oldKey);
						if (RekeyExistingEntity(matchedExtra, record))
						{
							usedExtras.Add(matchedExtra);
							localById[record.NetId] = new List<GameObject> { matchedExtra };
							rekeyed++;
							updated++;
							continue;
						}
					}

					if (TryAdoptExistingEntity(record))
					{
						updated++;
						continue;
					}

					if (record.Kind == EntityReconKind.Duplicant && Rockets.StoredDupes.IsStoredHere(record.Name))
						continue;

					missing.Add(record);
				}

				for (int i = 0; i < extras.Count; i++)
				{
					var go = extras[i];
					if (go == null || usedExtras.Contains(go))
						continue;

					if (_domain.TryGetEntityKey(go, out int key, out bool hasIdentity) && hasIdentity && key != 0)
					{
						if (IsRecentlySpawned(key) || Rockets.StoredDupes.MayBeTakenIn(go, key))
							continue;
						DestroyLocalEntity(go, key);
						removed++;
						removedKeys.Add(key);
						continue;
					}

					if (_domain.IsRecentlyRegistered(go, LiveSpawnGraceWindow))
						continue;
					DestroyLocalEntity(go, 0);
					removed++;
					removedKeys.Add(0);
				}

				for (int i = 0; i < missing.Count; i++)
				{
					var record = missing[i];
					if (SpawnEntity(record))
					{
						spawned++;
						spawnedKeys.Add(record.NetId);
						_clientLocalSpawnTimes[record.NetId] = Time.unscaledTime;
						CallCommand(nameof(CmdRequestEntityState), MultiplayerSession.LocalUserID, record.NetId);
					}
				}
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[EntityLifecycle] Error reconciling world {chunk.WorldId}: {ex.Message}");
			}
			finally
			{
				IsApplyingReconciliation = previousApplying;
			}

			if (removed > 0 || spawned > 0 || rekeyed > 0)
			{
				DebugConsole.Log($"[EntityLifecycle] Reconciled world {chunk.WorldId}: removed={removed}, spawned={spawned}, rekeyed={rekeyed}, updated={updated}, authoritative={authoritative.Count}, local={localEntities.Count}");
				if (removedKeys.Count > 0)
					DebugConsole.Log($"[EntityLifecycle] Removed keys: {FormatKeys(removedKeys)}");
				if (spawnedKeys.Count > 0)
					DebugConsole.Log($"[EntityLifecycle] Spawned keys: {FormatKeys(spawnedKeys)}");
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

		private static GameObject FindMatchingExtra(EntityReconRecord record, List<GameObject> extras, HashSet<GameObject> usedExtras)
		{
			GameObject best = null;
			float bestScore = float.MaxValue;
			for (int i = 0; i < extras.Count; i++)
			{
				var go = extras[i];
				if (go == null || usedExtras.Contains(go))
					continue;
				if (!MatchesExtraCandidate(go, record, out float score))
					continue;
				if (score < bestScore)
				{
					bestScore = score;
					best = go;
				}
			}
			return best;
		}

		private static bool MatchesExtraCandidate(GameObject go, EntityReconRecord record, out float score)
		{
			score = float.MaxValue;
			if (go == null)
				return false;
			if (go.TryGetComponent<NetworkIdentity>(out var existingIdentity) && existingIdentity != null
				&& existingIdentity.NetId == record.NetId)
			{
				score = -1f;
				return true;
			}
			if (!EntityPresenceDomain.TryGetEntityKind(go, out byte kind) || kind != record.Kind)
				return false;
			if (!go.TryGetComponent<KPrefabID>(out var kpid) || kpid == null
				|| !string.Equals(kpid.PrefabTag.Name, record.PrefabTag))
				return false;

			float distance = Vector3.Distance(go.transform.position, record.Position);
			if (record.Kind == EntityReconKind.Duplicant)
			{
				if (!go.TryGetComponent<MinionIdentity>(out var identity) || identity == null)
					return false;
				bool personalityMatch = identity.personalityResourceId.HashValue == record.PersonalityHash;
				bool nameKeyMatch = !string.IsNullOrEmpty(record.NameStringKey)
					&& string.Equals(identity.nameStringKey, record.NameStringKey);
				if (!personalityMatch && !nameKeyMatch)
					return false;
				score = distance;
				return true;
			}

			if (distance > 25f)
				return false;
			score = distance;
			return true;
		}

		private bool RekeyExistingEntity(GameObject go, EntityReconRecord record)
		{
			if (go == null)
				return false;
			try
			{
				var identity = go.AddOrGet<NetworkIdentity>();
				identity.OverrideNetId(record.NetId);
				_domain.UpdateEntryFromRecord(go, record);
				return true;
			}
			catch (Exception ex)
			{
				DebugConsole.LogWarning($"[EntityLifecycle] Failed to rekey entity {go.name} to NetId {record.NetId}: {ex.Message}");
				return false;
			}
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

		private void DestroyLocalEntity(GameObject go, int netId, bool unregisterIdentity = true)
		{
			if (go != null)
				_domain?.TryUnregister(go, out _, out _);
			if (go != null)
				Util.KDestroyGameObject(go);
			if (unregisterIdentity && netId != 0)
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

		private bool TryAdoptExistingEntity(EntityReconRecord record)
		{
			if (record.NetId == 0)
				return false;
			if (!_domain.TryFindEntityByNetId(record.NetId, out var go) || go == null)
				return false;

			_domain.UpdateEntryFromRecord(go, record);
			return true;
		}

		private bool SpawnEntity(EntityReconRecord record)
		{
			using var _ = Profiler.Scope();
			if (record.NetId == 0 || string.IsNullOrEmpty(record.PrefabTag))
				return false;
			if (Rockets.LanderDeploySyncer.HoldsRover(record.NetId))
				return false;
			if (string.Equals(record.PrefabTag, GameTags.MinionSelectPreview.Name, StringComparison.Ordinal))
			{
				DebugConsole.LogWarning($"[EntityLifecycle] Refusing to spawn printing pod preview '{record.PrefabTag}' (NetId {record.NetId})");
				return false;
			}

			bool previousApplying = IsApplyingReconciliation;
			IsApplyingReconciliation = true;
			try
			{
				GameObject go = record.Kind == EntityReconKind.Duplicant
					? SpawnDuplicant(record)
					: SpawnPrefabEntity(record);
				if (go == null)
					return false;

				_domain?.Register(go);
				_domain?.UpdateEntryFromRecord(go, record);
				return true;
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[EntityLifecycle] Error spawning entity '{record.PrefabTag}' (NetId {record.NetId}): {ex}");
				return false;
			}
			finally
			{
				IsApplyingReconciliation = previousApplying;
			}
		}

		private static Personality ResolvePersonality(EntityReconRecord record)
		{
			Db db = Db.Get();
			if (db?.Personalities == null)
				return null;

			Personality personality = null;
			if (record.PersonalityHash != 0)
				personality = db.Personalities.TryGet(new HashedString(record.PersonalityHash));
			if (personality == null && !string.IsNullOrEmpty(record.NameStringKey))
				personality = db.Personalities.GetPersonalityFromNameStringKey(record.NameStringKey);
			if (personality == null && db.Personalities.resources != null && db.Personalities.resources.Count > 0)
				personality = db.Personalities.resources[0];
			return personality;
		}

		private static GameObject SpawnDuplicant(EntityReconRecord record)
		{
			var personality = ResolvePersonality(record);
			if (personality == null)
			{
				DebugConsole.LogWarning($"[EntityLifecycle] Could not resolve personality for duplicant NetId {record.NetId}");
				return null;
			}

			GameObject prefab = Assets.GetPrefab(new Tag(record.PrefabTag));
			if (prefab == null)
				prefab = Assets.GetPrefab(personality.model);
			if (prefab == null)
			{
				DebugConsole.LogWarning($"[EntityLifecycle] Could not find duplicant prefab '{record.PrefabTag}'");
				return null;
			}
			if (EntityPresenceDomain.IsPrintingPodPreview(prefab))
			{
				DebugConsole.LogWarning($"[EntityLifecycle] Refusing to spawn printing pod preview prefab '{record.PrefabTag}' (NetId {record.NetId})");
				return null;
			}

			GameObject go = Util.KInstantiate(prefab);
			if (go == null)
				return null;

			go.name = prefab.name;
			go.transform.SetLocalPosition(record.Position);

			var identity = go.AddOrGet<NetworkIdentity>();
			identity.NetId = record.NetId;
			go.AddOrGet<OxySyncEntityPositionHandler>();
			go.AddOrGet<AnimStateSyncer>();
			go.AddOrGet<MinionMultiplayerInitializer>();

			if (Immigration.Instance != null)
				Immigration.Instance.ApplyDefaultPersonalPriorities(go);

			go.SetActive(true);

			var stats = new MinionStartingStats(personality);
			if (!string.IsNullOrEmpty(record.Name))
				stats.Name = record.Name;
			if (!string.IsNullOrEmpty(record.NameStringKey))
				stats.NameStringKey = record.NameStringKey;
			if (!string.IsNullOrEmpty(record.GenderStringKey))
				stats.GenderStringKey = record.GenderStringKey;
			if (!string.IsNullOrEmpty(record.StickerType))
				stats.stickerType = record.StickerType;
			stats.voiceIdx = record.VoiceIdx;
			stats.Apply(go);

			var minionIdentity = go.GetComponent<MinionIdentity>();
			if (minionIdentity != null)
				minionIdentity.arrivalTime = record.ArrivalTime;

			identity.OverrideNetId(record.NetId);
			return go;
		}

		private static GameObject SpawnPrefabEntity(EntityReconRecord record)
		{
			GameObject prefab = Assets.GetPrefab(new Tag(record.PrefabTag));
			if (prefab == null)
			{
				DebugConsole.LogWarning($"[EntityLifecycle] Could not find entity prefab '{record.PrefabTag}'");
				return null;
			}

			GameObject go = Util.KInstantiate(prefab, record.Position);
			if (go == null)
				return null;

			go.transform.SetPosition(record.Position);
			var identity = go.AddOrGet<NetworkIdentity>();
			identity.NetId = record.NetId;

			if (record.Kind == EntityReconKind.Critter)
			{
				go.AddOrGet<OxySyncEntityPositionHandler>();
				go.AddOrGet<AnimStateSyncer>();
				if (go.GetComponent<WorkerBase>() != null)
					go.AddOrGet<WorkerToolEffectSyncer>();
				if (go.GetComponent<Modifiers>() != null && go.GetComponent<PrimaryElement>() != null)
					go.AddOrGet<VitalStatsSyncer>();
				var initializer = go.AddOrGet<CreatureMultiplayerInitializer>();
				if (initializer != null)
					initializer.MarkHostSpawned();
			}
			else
			{
				if (go.GetComponent<Modifiers>() != null && go.GetComponent<PrimaryElement>() != null)
					go.AddOrGet<VitalStatsSyncer>();
			}

			go.SetActive(true);
			ApplyPrimaryData(go, record);

			identity.OverrideNetId(record.NetId);
			return go;
		}

		private static void ApplyPrimaryData(GameObject go, EntityReconRecord record)
		{
			if (go == null)
				return;
			if (record.Mass <= 0f && record.Temperature <= 0f && record.DiseaseCount <= 0)
				return;

			var primaryElement = go.GetComponent<PrimaryElement>();
			if (primaryElement == null)
				return;

			if (record.Mass > 0f)
				primaryElement.Mass = record.Mass;
			if (record.Temperature > 0f)
				primaryElement.Temperature = record.Temperature;
			if (record.DiseaseIdx != byte.MaxValue && record.DiseaseCount > 0)
				primaryElement.AddDisease(record.DiseaseIdx, record.DiseaseCount, "Multiplayer Sync");
		}
	}
}
