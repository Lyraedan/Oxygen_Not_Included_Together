using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Building;

namespace ONI_Together.Networking.OxySync.Building
{
	internal static class BuildingLifecyclePresenceHash
	{
		private const ulong FnvOffset = 14695981039346656037UL;
		private const ulong FnvPrime = 1099511628211UL;

		public static ulong HashRecord(BuildingLifecycleRecord record)
		{
			if (record == null)
				return 0;

			ulong hash = FnvOffset;
			HashInt(ref hash, record.WorldId);
			HashInt(ref hash, record.Cell);
			HashInt(ref hash, record.Layer);
			HashByte(ref hash, (byte)record.Phase);
			HashString(ref hash, record.PrefabId);
			HashInt(ref hash, record.Orientation);
			HashString(ref hash, NormalizeFacade(record.FacadeId));

			var materials = record.MaterialTags ?? new List<string>();
			int materialCount = Math.Min(materials.Count, 64);
			HashInt(ref hash, materialCount);
			for (int i = 0; i < materialCount; i++)
				HashString(ref hash, materials[i]);

			HashByte(ref hash, record.HasPriority ? (byte)1 : (byte)0);
			HashInt(ref hash, record.PriorityClass);
			HashInt(ref hash, record.PriorityValue);
			HashByte(ref hash, record.IsReplacement ? (byte)1 : (byte)0);
			HashFloat(ref hash, record.CreationTime);
			HashByte(ref hash, record.IsMarkedForDeconstruction ? (byte)1 : (byte)0);
			HashByte(ref hash, record.AllowDeconstruction ? (byte)1 : (byte)0);
			return Mix(hash);
		}

		public static ulong HashKey(BuildingLifecycleKey key)
		{
			ulong hash = FnvOffset;
			HashInt(ref hash, key.WorldId);
			HashInt(ref hash, key.Cell);
			HashInt(ref hash, key.Layer);
			return Mix(hash);
		}

		public static ulong HashChunkKey(BuildingChunkKey key)
		{
			ulong hash = FnvOffset;
			HashInt(ref hash, key.WorldId);
			HashInt(ref hash, key.ChunkX);
			HashInt(ref hash, key.ChunkY);
			return Mix(hash);
		}

		public static ulong HashRegionKey(BuildingRegionKey key)
		{
			ulong hash = FnvOffset;
			HashInt(ref hash, key.WorldId);
			HashInt(ref hash, key.RegionX);
			HashInt(ref hash, key.RegionY);
			return Mix(hash);
		}

		public static ulong CombineKeyed(IEnumerable<(ulong KeyHash, ulong ValueHash)> entries)
		{
			ulong xor = 0;
			ulong sum = 0;
			int count = 0;
			if (entries != null)
			{
				foreach (var entry in entries)
				{
					ulong mixed = Mix(entry.KeyHash ^ RotateLeft(entry.ValueHash, 23));
					xor ^= mixed;
					sum += entry.ValueHash;
					count++;
				}
			}

			if (count == 0)
				return 0;

			return Mix(xor ^ RotateLeft(sum, 17) ^ (ulong)count);
		}

		public static ulong Mix(ulong value)
		{
			value ^= value >> 30;
			value *= 0xbf58476d1ce4e5b9UL;
			value ^= value >> 27;
			value *= 0x94d049bb133111ebUL;
			value ^= value >> 31;
			return value;
		}

		private static ulong RotateLeft(ulong value, int bits)
		{
			return (value << bits) | (value >> (64 - bits));
		}

		private static void HashByte(ref ulong hash, byte value)
		{
			hash ^= value;
			hash *= FnvPrime;
		}

		private static void HashInt(ref ulong hash, int value)
		{
			unchecked
			{
				HashByte(ref hash, (byte)value);
				HashByte(ref hash, (byte)(value >> 8));
				HashByte(ref hash, (byte)(value >> 16));
				HashByte(ref hash, (byte)(value >> 24));
			}
		}

		private static void HashFloat(ref ulong hash, float value)
		{
			if (float.IsNaN(value))
				value = 0f;
			var bytes = BitConverter.GetBytes(value);
			for (int i = 0; i < bytes.Length; i++)
				HashByte(ref hash, bytes[i]);
		}

		private static void HashString(ref ulong hash, string value)
		{
			if (value == null)
			{
				HashInt(ref hash, -1);
				return;
			}

			HashInt(ref hash, value.Length);
			for (int i = 0; i < value.Length; i++)
			{
				char c = value[i];
				HashByte(ref hash, (byte)c);
				HashByte(ref hash, (byte)(c >> 8));
			}
		}

		private static string NormalizeFacade(string facade)
		{
			return string.IsNullOrEmpty(facade) ? "DEFAULT_FACADE" : facade;
		}
	}

	internal sealed class BuildingLifecyclePresenceIndex
	{
		private sealed class Entry
		{
			public ulong Hash;
			public BuildingChunkKey[] Chunks;
		}

		private readonly Dictionary<BuildingLifecycleKey, Entry> _entries = new Dictionary<BuildingLifecycleKey, Entry>();
		private readonly Dictionary<BuildingChunkKey, Dictionary<BuildingLifecycleKey, ulong>> _chunks =
			new Dictionary<BuildingChunkKey, Dictionary<BuildingLifecycleKey, ulong>>();

		public int Count => _entries.Count;

		public void Clear()
		{
			_entries.Clear();
			_chunks.Clear();
		}

		public void SetRecord(BuildingLifecycleRecord record)
		{
			if (record == null)
				return;
			SetRecord(record, BuildingLifecycleChunks.GetChunkKeys(record));
		}

		internal void SetRecord(BuildingLifecycleRecord record, IReadOnlyList<BuildingChunkKey> chunks)
		{
			if (record == null)
				return;

			Remove(record.Key);

			BuildingChunkKey[] chunkArray;
			if (chunks != null && chunks.Count > 0)
			{
				chunkArray = new BuildingChunkKey[chunks.Count];
				for (int i = 0; i < chunks.Count; i++)
					chunkArray[i] = chunks[i];
			}
			else
			{
				chunkArray = new[] { new BuildingChunkKey(record.WorldId, 0, 0) };
			}

			ulong hash = BuildingLifecyclePresenceHash.HashRecord(record);
			_entries[record.Key] = new Entry { Hash = hash, Chunks = chunkArray };
			for (int i = 0; i < chunkArray.Length; i++)
			{
				var chunk = chunkArray[i];
				if (!_chunks.TryGetValue(chunk, out var map))
				{
					map = new Dictionary<BuildingLifecycleKey, ulong>();
					_chunks[chunk] = map;
				}
				map[record.Key] = hash;
			}
		}

		public void Remove(BuildingLifecycleKey key)
		{
			if (!_entries.TryGetValue(key, out var existing))
				return;

			_entries.Remove(key);
			for (int i = 0; i < existing.Chunks.Length; i++)
			{
				var chunk = existing.Chunks[i];
				if (!_chunks.TryGetValue(chunk, out var map))
					continue;
				map.Remove(key);
				if (map.Count == 0)
					_chunks.Remove(chunk);
			}
		}

		public bool TryGetRecordHash(BuildingLifecycleKey key, out ulong hash)
		{
			if (_entries.TryGetValue(key, out var entry))
			{
				hash = entry.Hash;
				return true;
			}
			hash = 0;
			return false;
		}

		public ulong GetChunkHash(BuildingChunkKey chunk)
		{
			if (!_chunks.TryGetValue(chunk, out var map) || map.Count == 0)
				return 0;

			ulong chunkKeyHash = BuildingLifecyclePresenceHash.HashChunkKey(chunk);
			var entries = new List<(ulong KeyHash, ulong ValueHash)>(map.Count);
			foreach (var kvp in map)
				entries.Add((BuildingLifecyclePresenceHash.Mix(chunkKeyHash ^ BuildingLifecyclePresenceHash.HashKey(kvp.Key)), kvp.Value));
			return BuildingLifecyclePresenceHash.CombineKeyed(entries);
		}

		public ulong GetRegionHash(BuildingRegionKey region)
		{
			var entries = new List<(ulong KeyHash, ulong ValueHash)>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId != region.WorldId
					|| chunk.ChunkX / 2 != region.RegionX
					|| chunk.ChunkY / 2 != region.RegionY)
					continue;
				entries.Add((BuildingLifecyclePresenceHash.HashChunkKey(chunk), GetChunkHash(chunk)));
			}
			if (entries.Count == 0)
				return 0;
			return BuildingLifecyclePresenceHash.CombineKeyed(entries);
		}

		public ulong GetWorldHash(int worldId)
		{
			var regionHashes = new Dictionary<BuildingRegionKey, ulong>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId != worldId)
					continue;
				var region = chunk.Region;
				if (!regionHashes.ContainsKey(region))
					regionHashes[region] = GetRegionHash(region);
			}
			if (regionHashes.Count == 0)
				return 0;

			var entries = new List<(ulong KeyHash, ulong ValueHash)>(regionHashes.Count);
			foreach (var kvp in regionHashes)
				entries.Add((BuildingLifecyclePresenceHash.HashRegionKey(kvp.Key), kvp.Value));
			return BuildingLifecyclePresenceHash.CombineKeyed(entries);
		}

		public List<int> GetWorldIds()
		{
			var worlds = new HashSet<int>();
			foreach (var chunk in _chunks.Keys)
				worlds.Add(chunk.WorldId);
			var list = new List<int>(worlds);
			list.Sort();
			return list;
		}

		public List<BuildingRegionKey> GetRegions(int worldId)
		{
			var regions = new HashSet<BuildingRegionKey>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId == worldId)
					regions.Add(chunk.Region);
			}
			var list = new List<BuildingRegionKey>(regions);
			list.Sort((a, b) =>
			{
				int compare = a.RegionX.CompareTo(b.RegionX);
				return compare != 0 ? compare : a.RegionY.CompareTo(b.RegionY);
			});
			return list;
		}

		public List<BuildingChunkKey> GetChunks(BuildingRegionKey region)
		{
			var chunks = new List<BuildingChunkKey>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId == region.WorldId
					&& chunk.ChunkX / 2 == region.RegionX
					&& chunk.ChunkY / 2 == region.RegionY)
					chunks.Add(chunk);
			}
			chunks.Sort((a, b) =>
			{
				int compare = a.ChunkX.CompareTo(b.ChunkX);
				return compare != 0 ? compare : a.ChunkY.CompareTo(b.ChunkY);
			});
			return chunks;
		}

		public List<BuildingLifecycleKey> GetKeysForChunk(BuildingChunkKey chunk)
		{
			if (!_chunks.TryGetValue(chunk, out var map))
				return new List<BuildingLifecycleKey>();
			return new List<BuildingLifecycleKey>(map.Keys);
		}
	}
}
