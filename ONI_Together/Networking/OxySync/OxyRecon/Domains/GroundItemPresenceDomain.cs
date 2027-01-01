using System;
using System.Collections.Generic;
using System.Text;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Codecs.GroundItems;
using ONI_Together.Networking.OxySync.Components;
using Shared.Helpers;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal sealed class GroundItemPresenceDomain : IReconciliationDomain<int, GroundItemReconRecord>
	{
		private sealed class Entry
		{
			public GameObject GameObject;
			public int InstanceId;
			public int Key;
			public bool HasIdentity;
			public GroundItemReconRecord Record;
			public ulong Hash;
			public ReconChunkKey Chunk;
			public float RegisteredAt;
		}

		private readonly GroundItemLifecycleSyncer _owner;
		private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
		private readonly Dictionary<ReconChunkKey, HashSet<int>> _byChunk =
			new Dictionary<ReconChunkKey, HashSet<int>>();
		private int _registryGameInstanceId;
		private int _scannedGridSignature;

		public GroundItemPresenceDomain(GroundItemLifecycleSyncer owner)
		{
			_owner = owner;
		}

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			return ReconWorlds.GetKnownWorldIds();
		}

		internal static bool IsStoredOrEquipped(GameObject go, Pickupable pickupable)
		{
			if (pickupable != null && pickupable.storage != null)
				return true;

			if (go != null && go.TryGetComponent<KPrefabID>(out var kpid) && kpid != null
				&& (kpid.HasTag(GameTags.Stored) || kpid.HasTag(GameTags.StoredPrivate) || kpid.HasTag(GameTags.Equipped)))
				return true;

			return false;
		}

		internal static bool IsFalling(GameObject go)
		{
			if (go == null)
				return false;
			var gravities = GameComps.Gravities;
			return gravities != null && gravities.Has(go);
		}

		internal static bool IsGroundItemCandidate(GameObject go)
		{
			return IsLooseItem(go) && !IsFalling(go);
		}

		// On the ground or on its way there.
		internal static bool IsLooseItem(GameObject go)
		{
			if (go == null)
				return false;
			if (!go.TryGetComponent<Pickupable>(out var pickupable) || pickupable == null)
				return false;
			if (pickupable.wasAbsorbed || IsStoredOrEquipped(go, pickupable))
				return false;

			if (go.TryGetComponent<CreatureBrain>(out _)
				|| go.TryGetComponent<Health>(out _)
				|| go.TryGetComponent<MinionIdentity>(out _)
				|| go.TryGetComponent<StoredMinionIdentity>(out _)
				|| go.TryGetComponent<Baggable>(out _)
				|| go.TryGetComponent<WorkerBase>(out _)
				|| go.TryGetComponent<Rockets.PayloadSyncer>(out _))
				return false;

			if (go.TryGetComponent<KPrefabID>(out var rootKpid) && rootKpid != null
				&& rootKpid.HasTag(GameTags.Egg))
				return false;

			if (go.name.Contains("TargetLocator"))
				return false;

			return true;
		}

		internal static bool IsGroundItem(GameObject go)
		{
			if (!IsGroundItemCandidate(go))
				return false;
			return go.TryGetComponent<Pickupable>(out var pickupable) && pickupable != null && pickupable.isSpawned;
		}

		internal static string DescribeGroundItemState(GameObject go)
		{
			if (go == null)
				return "null";
			if (!go.TryGetComponent<Pickupable>(out var pickupable) || pickupable == null)
				return "no Pickupable";

			var sb = new StringBuilder();
			sb.Append("isSpawned=").Append(pickupable.isSpawned);
			sb.Append(", falling=").Append(IsFalling(go));
			sb.Append(", storage=").Append(pickupable.storage != null ? pickupable.storage.name : "null");
			sb.Append(", active=").Append(go.activeInHierarchy);
			sb.Append(", world=").Append(go.GetMyWorldId());
			sb.Append(", cell=").Append(Grid.PosToCell(go));
			if (go.TryGetComponent<KPrefabID>(out var kpid) && kpid != null)
			{
				sb.Append(", stored=").Append(kpid.HasTag(GameTags.Stored));
				sb.Append(", storedPrivate=").Append(kpid.HasTag(GameTags.StoredPrivate));
				sb.Append(", equipped=").Append(kpid.HasTag(GameTags.Equipped));
			}
			sb.Append(", candidate=").Append(IsGroundItemCandidate(go));
			sb.Append(", groundItem=").Append(IsGroundItem(go));
			return sb.ToString();
		}

		internal bool Register(GameObject go)
		{
			EnsureRegistryWorld();
			return RegisterInternal(go);
		}

		private bool RegisterInternal(GameObject go)
		{
			if (!IsGroundItem(go))
				return false;

			int instanceId = go.GetInstanceID();
			if (_entries.TryGetValue(instanceId, out var entry) && entry.GameObject == go)
			{
				RefreshEntry(entry, go, ensureIdentity: MultiplayerSession.IsHost);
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
			if (!RefreshEntry(entry, go, ensureIdentity: MultiplayerSession.IsHost))
			{
				_entries.Remove(instanceId);
				return false;
			}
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
			RemoveFromChunk(entry);
			_entries.Remove(instanceId);
			return true;
		}

		internal bool TryGetItemKey(GameObject go, out int key, out bool hasIdentity)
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

		internal bool TryFindItemByNetId(int netId, out GameObject go, bool allowPending = false)
		{
			go = null;
			if (netId == 0)
				return false;
			EnsureRegistryWorld();
			foreach (var entry in _entries.Values)
			{
				if (entry.HasIdentity && entry.Key == netId && entry.GameObject != null
					&& (IsGroundItem(entry.GameObject) || (allowPending && IsGroundItemCandidate(entry.GameObject))))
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

		internal bool TryCaptureHostRecord(GameObject go, out GroundItemReconRecord record)
		{
			record = default;
			EnsureRegistryWorld();
			if (!IsGroundItem(go))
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

			if (!RefreshEntry(entry, go, ensureIdentity: true))
				return false;
			if (!entry.HasIdentity || entry.Record.NetId == 0)
				return false;

			record = entry.Record;
			return true;
		}

		internal void UpdateEntryFromRecord(GameObject go, GroundItemReconRecord record)
		{
			if (go == null)
				return;
			EnsureRegistryWorld();
			if (!_entries.TryGetValue(go.GetInstanceID(), out var entry) || entry.GameObject != go)
			{
				entry = new Entry
				{
					GameObject = go,
					InstanceId = go.GetInstanceID(),
					Key = record.NetId != 0 ? record.NetId : MakeFallbackKey(go.GetInstanceID()),
					RegisteredAt = Time.unscaledTime,
				};
				_entries[entry.InstanceId] = entry;
			}

			var oldChunk = entry.Chunk;
			entry.HasIdentity = record.NetId != 0;
			if (entry.HasIdentity)
				entry.Key = record.NetId;
			entry.Record = record;
			entry.Chunk = GetSingleChunk(record);
			entry.Hash = entry.HasIdentity
				? HashRecord(record)
				: ChunkPresenceHash.Mix(unchecked((ulong)entry.InstanceId));
			if (entry.Chunk != oldChunk)
			{
				RemoveFromChunk(entry, oldChunk);
				AddToChunk(entry);
			}
			else if (!_byChunk.TryGetValue(entry.Chunk, out var set) || !set.Contains(entry.InstanceId))
			{
				AddToChunk(entry);
			}
		}

		internal void ClearRegistry()
		{
			_entries.Clear();
			_byChunk.Clear();
			_registryGameInstanceId = 0;
			_scannedGridSignature = 0;
		}

		internal void CollectItemsInChunk(ReconChunkKey chunk, List<GameObject> result)
		{
			result?.Clear();
			if (result == null)
				return;
			EnsureRegistryWorld();
			if (!_byChunk.TryGetValue(chunk, out var instanceIds))
				return;

			List<int> dead = null;
			foreach (int instanceId in instanceIds)
			{
				if (!_entries.TryGetValue(instanceId, out var entry) || entry.GameObject == null || !IsGroundItem(entry.GameObject))
				{
					dead ??= new List<int>();
					dead.Add(instanceId);
					continue;
				}
				result.Add(entry.GameObject);
			}
			if (dead != null)
			{
				for (int i = 0; i < dead.Count; i++)
				{
					if (_entries.TryGetValue(dead[i], out var entry))
					{
						RemoveFromChunk(entry);
						_entries.Remove(dead[i]);
					}
				}
			}
		}

		public IReadOnlyList<GroundItemReconRecord> CaptureHostRecords()
		{
			EnsureRegistryWorld();
			PruneDeadEntries();
			var result = new List<GroundItemReconRecord>(_entries.Count);
			var entries = new List<Entry>(_entries.Values);
			for (int i = 0; i < entries.Count; i++)
			{
				var entry = entries[i];
				var go = entry.GameObject;
				if (go == null)
					continue;
				if (!IsGroundItem(go))
				{
					RemoveFromChunk(entry);
					_entries.Remove(entry.InstanceId);
					continue;
				}
				if (!RefreshEntry(entry, go, ensureIdentity: true))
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
			var entries = new List<Entry>(_entries.Values);
			for (int i = 0; i < entries.Count; i++)
			{
				var entry = entries[i];
				var go = entry.GameObject;
				if (go == null)
					continue;
				if (!IsGroundItem(go))
				{
					RemoveFromChunk(entry);
					_entries.Remove(entry.InstanceId);
					continue;
				}
				if (!RefreshEntry(entry, go, ensureIdentity: false))
					continue;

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

		public int GetKey(GroundItemReconRecord record)
		{
			return record.NetId;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(GroundItemReconRecord record)
		{
			return new[] { GetSingleChunk(record) };
		}

		public ulong HashKey(int key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key);
			return builder.Finish();
		}

		public ulong HashRecord(GroundItemReconRecord record)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(record.NetId);
			builder.AddInt(record.WorldId);
			builder.AddInt(GetCell(record));
			builder.AddString(record.PrefabTag);
			builder.AddByte(record.IsSubstance ? (byte)1 : (byte)0);
			if (record.IsSubstance)
				builder.AddInt(record.ElementId);
			builder.AddByte(record.IsActive ? (byte)1 : (byte)0);
			return builder.Finish();
		}

		public ICodec<List<GroundItemReconRecord>> SnapshotCodec => GroundItemReconRecordListCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			return WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY);
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<GroundItemReconRecord> records)
		{
			_owner?.ReconcileChunkItems(chunk, records);
		}

		private bool RefreshEntry(Entry entry, GameObject go, bool ensureIdentity)
		{
			if (go == null || !BuildRecord(go, out var record))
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

			var oldChunk = entry.Chunk;
			entry.Record = record;
			entry.Chunk = GetSingleChunk(record);
			entry.Hash = entry.HasIdentity
				? HashRecord(record)
				: ChunkPresenceHash.Mix(unchecked((ulong)entry.InstanceId));
			if (entry.Chunk != oldChunk)
			{
				RemoveFromChunk(entry, oldChunk);
				AddToChunk(entry);
			}
			else if (!_byChunk.TryGetValue(entry.Chunk, out var set) || !set.Contains(entry.InstanceId))
			{
				AddToChunk(entry);
			}
			return true;
		}

		internal bool BuildRecord(GameObject go, out GroundItemReconRecord record)
		{
			record = default;
			if (go == null || Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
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
			record.PrefabTag = prefabTag;
			record.IsActive = go.activeInHierarchy;
			record.DiseaseIdx = byte.MaxValue;

			if (go.TryGetComponent<PrimaryElement>(out var pe) && pe != null)
			{
				record.Mass = IsFinite(pe.Mass) ? pe.Mass : 0f;
				record.Temperature = IsFinite(pe.Temperature) ? pe.Temperature : 0f;
				record.DiseaseIdx = pe.DiseaseIdx;
				record.DiseaseCount = pe.DiseaseCount;
				record.ElementId = (int)pe.ElementID;
				record.IsSubstance = pe.Element != null
					&& pe.Mass > 0f
					&& pe.ElementID != SimHashes.Creature
					&& pe.ElementID != SimHashes.Void
					&& go.TryGetComponent<SubstanceChunk>(out _);
			}
			return true;
		}

		private void EnsureRegistryWorld()
		{
			int gameInstanceId = Game.Instance != null ? Game.Instance.GetInstanceID() : 0;
			if (gameInstanceId != _registryGameInstanceId)
			{
				_registryGameInstanceId = gameInstanceId;
				_scannedGridSignature = 0;
				_entries.Clear();
				_byChunk.Clear();
			}

			if (Grid.WidthInCells <= 0 || Grid.HeightInCells <= 0)
				return;

			int gridSignature = Grid.WidthInCells * 397 ^ Grid.HeightInCells;
			if (gridSignature == _scannedGridSignature)
				return;
			_scannedGridSignature = gridSignature;
			ScanExistingItems();
		}

		private void ScanExistingItems()
		{
			var items = global::Components.Pickupables?.Items;
			if (items == null)
				return;
			for (int i = 0; i < items.Count; i++)
			{
				var pickupable = items[i];
				if (pickupable == null || pickupable.gameObject == null || !pickupable.isSpawned)
					continue;
				RegisterInternal(pickupable.gameObject);
			}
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
			{
				if (_entries.TryGetValue(dead[i], out var entry))
				{
					RemoveFromChunk(entry);
					_entries.Remove(dead[i]);
				}
			}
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

		private static int GetCell(GroundItemReconRecord record)
		{
			return Grid.PosToCell(record.Position);
		}

		private static ReconChunkKey GetSingleChunk(GroundItemReconRecord record)
		{
			int worldId = record.WorldId < 0 ? 0 : record.WorldId;
			int cell = GetCell(record);
			if (Grid.IsValidCell(cell))
				return ReconChunkKey.FromCell(worldId, cell);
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

		private void AddToChunk(Entry entry)
		{
			if (!_byChunk.TryGetValue(entry.Chunk, out var set))
			{
				set = new HashSet<int>();
				_byChunk[entry.Chunk] = set;
			}
			set.Add(entry.InstanceId);
		}

		private void RemoveFromChunk(Entry entry)
		{
			RemoveFromChunk(entry, entry.Chunk);
		}

		private void RemoveFromChunk(Entry entry, ReconChunkKey chunk)
		{
			if (!_byChunk.TryGetValue(chunk, out var set))
				return;
			set.Remove(entry.InstanceId);
			if (set.Count == 0)
				_byChunk.Remove(chunk);
		}

		private static bool IsFinite(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value);
		}
	}
}
