using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Plants;
using ONI_Together.Networking.OxySync.Components;
using Shared.OxySync;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Reconciliation
{
	internal sealed class PlantPresenceDomain : IReconciliationDomain<int, PlantSpawnData>
	{
		private sealed class Entry
		{
			public Growing Plant;
			public int InstanceId;
			public int Key;
			public bool HasIdentity;
			public PlantSpawnData Record;
			public ulong Hash;
			public ReconChunkKey Chunk;
		}

		private readonly PlantLifecycleSyncer _owner;
		private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
		private readonly Dictionary<ReconChunkKey, HashSet<int>> _byChunk =
			new Dictionary<ReconChunkKey, HashSet<int>>();
		private int _registryGameInstanceId;

		public PlantPresenceDomain(PlantLifecycleSyncer owner)
		{
			_owner = owner;
		}

		public IReadOnlyList<int> GetKnownWorldIds()
		{
			var ids = new List<int>();
			if (ClusterManager.Instance != null)
			{
				var containers = ClusterManager.Instance.WorldContainers;
				for (int i = 0; i < containers.Count; i++)
				{
					var world = containers[i];
					if (world != null)
						ids.Add(world.id);
				}
			}
			return ids;
		}

		internal void RegisterPlant(Growing growing, PlantablePlot plot = null)
		{
			if (growing == null || growing.gameObject == null)
				return;
			EnsureRegistryWorld();

			int instanceId = growing.GetInstanceID();
			if (!PlantLifecycleSyncer.TryCapturePlantData(growing, plot, true, out var data))
				return;

			if (_entries.TryGetValue(instanceId, out var entry) && entry.Plant == growing)
			{
				UpdateEntry(entry, data);
				return;
			}

			entry = new Entry
			{
				Plant = growing,
				InstanceId = instanceId,
				HasIdentity = data.PlantNetId != 0,
				Key = data.PlantNetId != 0 ? data.PlantNetId : MakeFallbackKey(instanceId),
				Record = data,
				Hash = HashRecord(data),
				Chunk = GetSingleChunk(data),
			};
			_entries[instanceId] = entry;
			AddToChunk(entry);
		}

		internal void UnregisterPlant(Growing growing)
		{
			if (growing == null)
				return;
			int instanceId = growing.GetInstanceID();
			if (!_entries.TryGetValue(instanceId, out var entry))
				return;
			RemoveFromChunk(entry);
			_entries.Remove(instanceId);
		}

		internal void ClearRegistry()
		{
			_entries.Clear();
			_byChunk.Clear();
		}

		internal void CollectPlantsInChunk(ReconChunkKey chunk, List<Growing> result)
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
				if (!_entries.TryGetValue(instanceId, out var entry) || entry.Plant == null || entry.Plant.gameObject == null)
				{
					dead ??= new List<int>();
					dead.Add(instanceId);
					continue;
				}
				result.Add(entry.Plant);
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

		public IReadOnlyList<PlantSpawnData> CaptureHostRecords()
		{
			EnsureRegistryWorld();
			PruneDeadEntries();
			var result = new List<PlantSpawnData>(_entries.Count);
			List<Entry> entries = new List<Entry>(_entries.Values);
			for (int i = 0; i < entries.Count; i++)
			{
				var entry = entries[i];
				var growing = entry.Plant;
				if (growing == null || growing.gameObject == null || !growing.isSpawned || !growing.gameObject.activeInHierarchy)
					continue;
				if (!PlantLifecycleSyncer.TryCapturePlantData(growing, null, true, out var data))
					continue;
				data.WorldId = growing.GetMyWorldId();
				UpdateEntry(entry, data);
				result.Add(data);
			}
			return result;
		}

		public IReadOnlyList<LocalPresenceDescriptor<int>> CaptureLocalPresence()
		{
			EnsureRegistryWorld();
			PruneDeadEntries();
			var result = new List<LocalPresenceDescriptor<int>>(_entries.Count);
			var counts = new Dictionary<int, int>();
			foreach (var entry in _entries.Values)
			{
				if (entry.Plant == null || entry.Plant.gameObject == null)
					continue;

				int key = entry.Key;
				counts.TryGetValue(key, out int count);
				counts[key] = count + 1;

				ulong hash = entry.HasIdentity
					? entry.Hash
					: ChunkPresenceHash.Mix(unchecked((ulong)entry.InstanceId));
				if (count > 0)
					hash ^= ChunkPresenceHash.Mix(0x9E3779B97F4A7C15UL ^ (ulong)count);

				result.Add(new LocalPresenceDescriptor<int>
				{
					Key = key,
					Hash = hash,
					Chunks = new[] { entry.Chunk },
				});
			}
			return result;
		}

		public int GetKey(PlantSpawnData record)
		{
			return record.PlantNetId;
		}

		public IReadOnlyList<ReconChunkKey> GetChunkKeys(PlantSpawnData record)
		{
			if (Grid.IsValidCell(record.Cell))
				return new[] { ReconChunkKey.FromCell(record.WorldId, record.Cell) };
			return new[] { new ReconChunkKey(record.WorldId, 0, 0) };
		}

		public ulong HashKey(int key)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(key);
			return builder.Finish();
		}

		public ulong HashRecord(PlantSpawnData record)
		{
			var builder = ChunkPresenceHashBuilder.Create();
			builder.AddInt(record.WorldId);
			builder.AddInt(record.Cell);
			builder.AddString(record.PrefabTag);
			builder.AddInt(record.ReceptacleNetId);
			builder.AddByte(record.IsWild ? (byte)1 : (byte)0);

			var mutations = record.MutationIds;
			int count = mutations != null ? mutations.Length : 0;
			if (count > 1)
			{
				var sorted = new string[count];
				Array.Copy(mutations, sorted, count);
				Array.Sort(sorted, StringComparer.Ordinal);
				for (int i = 0; i < count; i++)
					builder.AddString(sorted[i]);
			}
			else if (count == 1)
			{
				builder.AddString(mutations[0]);
			}
			builder.AddInt(count);
			builder.AddByte(record.Analyzed ? (byte)1 : (byte)0);
			return builder.Finish();
		}

		public ICodec<List<PlantSpawnData>> SnapshotCodec => PlantSpawnBatchCodec.Instance;

		public bool IsChunkSuppressedOnClient(ReconChunkKey chunk)
		{
			return WorldChunkHelper.IsChunkFullyFogged(chunk.WorldId, chunk.ChunkX, chunk.ChunkY);
		}

		public void ApplyChunkSnapshot(ReconChunkKey chunk, IReadOnlyList<PlantSpawnData> records)
		{
			_owner.ReconcileChunkPlants(chunk, records);
		}

		private void EnsureRegistryWorld()
		{
			int gameInstanceId = Game.Instance != null ? Game.Instance.GetInstanceID() : 0;
			if (gameInstanceId == _registryGameInstanceId)
				return;
			_registryGameInstanceId = gameInstanceId;
			ClearRegistry();
		}

		private void PruneDeadEntries()
		{
			List<int> dead = null;
			foreach (var kvp in _entries)
			{
				if (kvp.Value.Plant == null || kvp.Value.Plant.gameObject == null)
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

		private void UpdateEntry(Entry entry, PlantSpawnData data)
		{
			entry.Record = data;
			entry.Hash = HashRecord(data);
			if (data.PlantNetId != 0)
			{
				entry.HasIdentity = true;
				entry.Key = data.PlantNetId;
			}
			else if (!entry.HasIdentity)
			{
				entry.Key = MakeFallbackKey(entry.InstanceId);
			}

			var newChunk = GetSingleChunk(data);
			if (newChunk != entry.Chunk)
			{
				RemoveFromChunk(entry);
				entry.Chunk = newChunk;
				AddToChunk(entry);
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
				if (entry.Key == key)
					return true;
			}
			return false;
		}

		private static ReconChunkKey GetSingleChunk(PlantSpawnData data)
		{
			if (Grid.IsValidCell(data.Cell))
				return ReconChunkKey.FromCell(data.WorldId, data.Cell);
			return new ReconChunkKey(data.WorldId, 0, 0);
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
			if (!_byChunk.TryGetValue(entry.Chunk, out var set))
				return;
			set.Remove(entry.InstanceId);
			if (set.Count == 0)
				_byChunk.Remove(entry.Chunk);
		}
	}
}
