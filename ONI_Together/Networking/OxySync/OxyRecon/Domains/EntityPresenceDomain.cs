using System;
using System.Collections.Generic;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.Entities;
using ONI_Together.Networking.OxySync.Components;
using Shared.Helpers;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal sealed class EntityPresenceDomain : IReconciliationDomain<int, EntityReconRecord>
	{
		private sealed class Entry
		{
			public GameObject GameObject;
			public int InstanceId;
			public int Key;
			public bool HasIdentity;
			public EntityReconRecord Record;
			public ulong Hash;
			public ReconChunkKey Chunk;
			public float RegisteredAt;
		}

		private readonly EntityLifecycleSyncer _owner;
		private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
		private int _registryGameInstanceId;

		public EntityPresenceDomain(EntityLifecycleSyncer owner)
		{
			_owner = owner;
		}

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		internal static bool IsStoredEntity(GameObject go)
		{
			if (go == null)
				return true;

			if (go.TryGetComponent<Pickupable>(out var pickupable) && pickupable != null && pickupable.storage != null)
				return true;

			if (go.TryGetComponent<KPrefabID>(out var kpid) && kpid != null
				&& (kpid.HasTag(GameTags.Stored) || kpid.HasTag(GameTags.StoredPrivate)))
				return true;

			return false;
		}

		// MinionSelectPreviewConfig.CreatePrefab marks UI preview duplicants with
		// addToIdentityList = false; CharacterContainer.SetAnimator creates them for
		// the printing pod selection screen. They are UI-only, not world entities.
		internal static bool IsPrintingPodPreview(GameObject go)
		{
			if (go == null)
				return false;
			if (go.TryGetComponent<KPrefabID>(out var kpid) && kpid != null
				&& kpid.HasTag(GameTags.MinionSelectPreview))
				return true;
			if (go.TryGetComponent<MinionIdentity>(out var identity) && identity != null
				&& !identity.addToIdentityList)
				return true;
			return false;
		}

		internal static bool TryGetEntityKind(GameObject go, out byte kind)
		{
			kind = 0;
			if (go == null)
				return false;
			if (!go.TryGetComponent<KPrefabID>(out var kpid) || kpid == null || !kpid.isSpawned)
				return false;
			if (go.TryGetComponent<StoredMinionIdentity>(out _))
				return false;
			if (IsStoredEntity(go) || IsPrintingPodPreview(go))
				return false;

			if (go.TryGetComponent<MinionIdentity>(out _))
			{
				kind = EntityReconKind.Duplicant;
				return true;
			}

			if (CritterSpawnGuard.IsCritter(go))
			{
				kind = EntityReconKind.Critter;
				return true;
			}

			if (kpid.HasTag(GameTags.Egg))
			{
				kind = EntityReconKind.Egg;
				return true;
			}

			return false;
		}

		internal bool Register(GameObject go)
		{
			EnsureRegistryWorld();
			int instanceId = go != null ? go.GetInstanceID() : 0;
			if (!TryGetEntityKind(go, out byte kind))
			{
				if (go != null && _entries.TryGetValue(instanceId, out var stale) && stale.GameObject == go)
					_entries.Remove(instanceId);
				return false;
			}

			if (_entries.TryGetValue(instanceId, out var entry) && entry.GameObject == go)
			{
				RefreshEntry(entry, go, kind, ensureIdentity: false);
				return true;
			}

			entry = new Entry
			{
				GameObject = go,
				InstanceId = instanceId,
				Key = MakeFallbackKey(instanceId),
				RegisteredAt = Time.unscaledTime,
			};
			_entries[instanceId] = entry;
			RefreshEntry(entry, go, kind, ensureIdentity: true);
			return true;
		}

		internal bool TryUnregister(GameObject go, out int key, out bool hadIdentity)
		{
			key = 0;
			hadIdentity = false;
			if (go == null)
				return false;

			EnsureRegistryWorld();
			int instanceId = go.GetInstanceID();
			if (!_entries.TryGetValue(instanceId, out var entry) || entry.GameObject != go)
				return false;

			key = entry.Key;
			hadIdentity = entry.HasIdentity;
			_entries.Remove(instanceId);
			return true;
		}

		internal bool TryGetEntityKey(GameObject go, out int key, out bool hasIdentity)
		{
			key = 0;
			hasIdentity = false;
			if (go == null)
				return false;
			if (!_entries.TryGetValue(go.GetInstanceID(), out var entry) || entry.GameObject != go)
				return false;
			key = entry.Key;
			hasIdentity = entry.HasIdentity;
			return true;
		}

		internal bool IsRegistered(GameObject go)
		{
			return go != null && _entries.TryGetValue(go.GetInstanceID(), out var entry) && entry.GameObject == go;
		}

		internal bool TryFindEntityByNetId(int netId, out GameObject go)
		{
			go = null;
			if (netId == 0)
				return false;
			EnsureRegistryWorld();
			foreach (var entry in _entries.Values)
			{
				if (entry.HasIdentity && entry.Key == netId && entry.GameObject != null)
				{
					go = entry.GameObject;
					return true;
				}
			}
			return false;
		}

		internal bool IsRecentlyRegistered(GameObject go, float window)
		{
			if (go == null || !_entries.TryGetValue(go.GetInstanceID(), out var entry) || entry.GameObject != go)
				return false;
			return Time.unscaledTime - entry.RegisteredAt < window;
		}

		internal bool TryCaptureHostRecord(GameObject go, out EntityReconRecord record)
		{
			record = default;
			EnsureRegistryWorld();
			if (!TryGetEntityKind(go, out byte kind))
				return false;

			int instanceId = go.GetInstanceID();
			if (!_entries.TryGetValue(instanceId, out var entry) || entry.GameObject != go)
			{
				entry = new Entry
				{
					GameObject = go,
					InstanceId = instanceId,
					Key = MakeFallbackKey(instanceId),
					RegisteredAt = Time.unscaledTime,
				};
				_entries[instanceId] = entry;
			}

			RefreshEntry(entry, go, kind, ensureIdentity: true);
			if (!entry.HasIdentity || entry.Record.NetId == 0)
				return false;

			record = entry.Record;
			return true;
		}

		internal void UpdateEntryFromRecord(GameObject go, EntityReconRecord record)
		{
			if (go == null)
				return;
			EnsureRegistryWorld();
			if (!_entries.TryGetValue(go.GetInstanceID(), out var entry) || entry.GameObject != go)
			{
				if (!Register(go))
					return;
				if (!_entries.TryGetValue(go.GetInstanceID(), out entry))
					return;
			}

			entry.HasIdentity = record.NetId != 0;
			if (entry.HasIdentity)
				entry.Key = record.NetId;
			entry.Record = record;
			entry.Chunk = GetSingleChunk(record);
			entry.Hash = entry.HasIdentity
				? HashRecord(record)
				: ChunkPresenceHash.Mix(unchecked((ulong)entry.InstanceId));
		}

		internal void ClearRegistry()
		{
			_entries.Clear();
			_registryGameInstanceId = Game.Instance != null ? Game.Instance.GetInstanceID() : 0;
		}

		internal void CollectWorldChangedHostRecords(List<EntityReconRecord> changedRecords)
		{
			if (changedRecords == null)
				return;
			EnsureRegistryWorld();

			foreach (var entry in _entries.Values)
			{
				var go = entry.GameObject;
				if (go == null)
					continue;

				int currentWorld = GetWorldId(go);
				if (entry.Record.WorldId == currentWorld)
					continue;
				if (!TryGetEntityKind(go, out byte kind))
					continue;
				if (!RefreshEntry(entry, go, kind, ensureIdentity: true))
					continue;
				if (entry.HasIdentity && entry.Record.NetId != 0)
					changedRecords.Add(entry.Record);
			}
		}

		internal void CollectEntitiesInWorld(int worldId, List<GameObject> result)
		{
			result?.Clear();
			if (result == null)
				return;
			EnsureRegistryWorld();

			foreach (var kvp in _entries)
			{
				var entry = kvp.Value;
				var go = entry.GameObject;
				if (go == null || !go.activeInHierarchy || IsStoredEntity(go))
					continue;

				int currentWorld = GetWorldId(go);
				if (entry.Record.WorldId != currentWorld)
				{
					entry.Record.WorldId = currentWorld;
					entry.Chunk = GetSingleChunk(entry.Record);
				}
				if (entry.Record.WorldId == worldId)
					result.Add(go);
			}
		}

		public IReadOnlyList<EntityReconRecord> CaptureHostRecords()
		{
			EnsureRegistryWorld();
			PruneDeadEntries();
			var result = new List<EntityReconRecord>(_entries.Count);
			var entries = new List<Entry>(_entries.Values);
			for (int i = 0; i < entries.Count; i++)
			{
				var entry = entries[i];
				var go = entry.GameObject;
				if (go == null || !go.activeInHierarchy)
					continue;
				if (!TryGetEntityKind(go, out byte kind))
					continue;
				if (!RefreshEntry(entry, go, kind, ensureIdentity: true))
					continue;
				if (entry.HasIdentity && entry.Record.NetId != 0)
					result.Add(entry.Record);
			}
			return result;
		}

		public IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
		{
			EnsureRegistryWorld();
			PruneDeadEntries();
			var result = new List<LocalPresenceDescriptor<int>>(_entries.Count);
			foreach (var entry in _entries.Values)
			{
				var go = entry.GameObject;
				if (go == null || !go.activeInHierarchy || IsStoredEntity(go))
					continue;

				int netId = GetExistingIdentityId(go);
				if (netId != 0 && (!entry.HasIdentity || entry.Key != netId))
				{
					entry.HasIdentity = true;
					entry.Key = netId;
					entry.Record.NetId = netId;
					entry.Hash = HashRecord(entry.Record);
				}

				int currentWorld = GetWorldId(go);
				if (entry.Record.WorldId != currentWorld)
				{
					entry.Record.WorldId = currentWorld;
					entry.Chunk = GetSingleChunk(entry.Record);
				}

				ulong hash = entry.HasIdentity
					? entry.Hash
					: ChunkPresenceHash.Mix(unchecked((ulong)entry.InstanceId));
				result.Add(new LocalPresenceDescriptor<int>
				{
					Key = entry.Key,
					Hash = hash,
					Chunks = new[] { entry.Chunk },
				});
			}
			return result;
		}

		public int GetKey(EntityReconRecord record)
		{
			return record.NetId;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(EntityReconRecord record)
		{
			return new[] { GetSingleChunk(record) };
		}

		public ulong HashKey(int key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key);
			return builder.Finish();
		}

		public ulong HashRecord(EntityReconRecord record)
		{
			// Presence-only reconciliation: an entity exists or it does not.
			// Prefab/model/personality/name are spawn data, not part of presence.
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(record.NetId);
			return builder.Finish();
		}

		public ICodec<List<EntityReconRecord>> SnapshotCodec => EntityReconRecordListCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			// Entities are synced globally (InterestGroup = -1), and moving entities
			// may cross fog boundaries; reconciliation is not scoped to fogged chunks.
			return false;
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<EntityReconRecord> records)
		{
			_owner?.ReconcileChunkEntities(chunk, records);
		}

		private bool RefreshEntry(Entry entry, GameObject go, byte kind, bool ensureIdentity)
		{
			if (go == null || !BuildRecord(go, kind, out var record))
				return false;

			int netId = record.NetId;
			if (netId == 0 && ensureIdentity && MultiplayerSession.IsHost)
			{
				netId = EnsureIdentity(go, 0);
				record.NetId = netId;
			}

			if (netId != 0)
			{
				entry.HasIdentity = true;
				entry.Key = netId;
			}
			else if (!entry.HasIdentity)
			{
				entry.Key = entry.Key != 0 ? entry.Key : MakeFallbackKey(entry.InstanceId);
			}

			entry.Record = record;
			entry.Chunk = GetSingleChunk(record);
			entry.Hash = entry.HasIdentity
				? HashRecord(record)
				: ChunkPresenceHash.Mix(unchecked((ulong)entry.InstanceId));
			return true;
		}

		private bool BuildRecord(GameObject go, byte kind, out EntityReconRecord record)
		{
			record = default;
			if (go == null)
				return false;
			if (!go.TryGetComponent<KPrefabID>(out var kpid) || kpid == null)
				return false;

			string prefabTag = kpid.PrefabTag.Name;
			if (string.IsNullOrEmpty(prefabTag))
				prefabTag = go.PrefabID().Name;
			if (string.IsNullOrEmpty(prefabTag))
				return false;

			Vector3 position = go.transform.position;
			if (float.IsNaN(position.x) || float.IsInfinity(position.x)
				|| float.IsNaN(position.y) || float.IsInfinity(position.y)
				|| float.IsNaN(position.z) || float.IsInfinity(position.z))
				return false;

			record.NetId = GetExistingIdentityId(go);
			record.WorldId = GetWorldId(go);
			record.Position = position;
			record.Kind = kind;
			record.PrefabTag = prefabTag;
			record.DiseaseIdx = byte.MaxValue;

			if (go.TryGetComponent<PrimaryElement>(out var pe) && pe != null)
			{
				record.Mass = IsFinite(pe.Mass) ? pe.Mass : 0f;
				record.Temperature = IsFinite(pe.Temperature) ? pe.Temperature : 0f;
				record.DiseaseIdx = pe.DiseaseIdx;
				record.DiseaseCount = pe.DiseaseCount;
			}

			if (kind == EntityReconKind.Duplicant && go.TryGetComponent<MinionIdentity>(out var identity) && identity != null)
			{
				record.PersonalityHash = identity.personalityResourceId.HashValue;
				record.Name = identity.name ?? string.Empty;
				record.NameStringKey = identity.nameStringKey ?? string.Empty;
				record.GenderStringKey = identity.genderStringKey ?? identity.gender ?? string.Empty;
				record.StickerType = identity.stickerType ?? string.Empty;
				record.VoiceIdx = identity.voiceIdx;
				record.ArrivalTime = IsFinite(identity.arrivalTime) ? identity.arrivalTime : 0f;
			}

			return true;
		}

		private void EnsureRegistryWorld()
		{
			int gameInstanceId = Game.Instance != null ? Game.Instance.GetInstanceID() : 0;
			if (gameInstanceId == _registryGameInstanceId)
				return;
			_registryGameInstanceId = gameInstanceId;
			_entries.Clear();
		}

		private void PruneDeadEntries()
		{
			List<int> dead = null;
			foreach (var kvp in _entries)
			{
				if (kvp.Value.GameObject == null)
				{
					dead ??= new List<int>();
					dead.Add(kvp.Key);
				}
			}
			if (dead == null)
				return;
			for (int i = 0; i < dead.Count; i++)
				_entries.Remove(dead[i]);
		}

		private int MakeFallbackKey(int instanceId)
		{
			int key = -Math.Abs(instanceId);
			if (key == 0)
				key = int.MinValue;
			while (IsKeyInUse(key))
				key = key == int.MinValue ? int.MaxValue : key - 1;
			return key;
		}

		private bool IsKeyInUse(int key)
		{
			foreach (var entry in _entries.Values)
			{
				if (entry.Key == key && entry.HasIdentity == false)
					return true;
			}
			return false;
		}

		private static ReconChunkKey GetSingleChunk(EntityReconRecord record)
		{
			int worldId = record.WorldId < 0 ? 0 : record.WorldId;
			return new ReconChunkKey(worldId, 0, 0);
		}

		private static int GetWorldId(GameObject go)
		{
			if (go == null)
				return 0;
			int worldId = go.GetMyWorldId();
			return worldId < 0 ? 0 : worldId;
		}

		private static int GetExistingIdentityId(GameObject go)
		{
			if (go == null || !go.TryGetComponent<NetworkIdentity>(out var identity) || identity == null)
				return 0;
			return identity.NetId;
		}

		internal static int EnsureIdentity(GameObject go, int targetNetId)
		{
			if (go == null)
				return 0;
			if (targetNetId != 0)
				return NetIdentityHelper.OverrideNetId(go, targetNetId);
			return NetIdentityHelper.AddOrGetNetId(go, 0);
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}
	}
}
