using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal sealed class ChunkPresenceIndex<TKey>
	{
		private sealed class Entry
		{
			public ulong Hash;
			public ReconChunkKey[] Chunks;
		}

		private readonly Func<TKey, ulong> _keyHash;
		private readonly Dictionary<TKey, Entry> _entries = new Dictionary<TKey, Entry>();
		private readonly Dictionary<ReconChunkKey, Dictionary<TKey, Entry>> _chunks =
			new Dictionary<ReconChunkKey, Dictionary<TKey, Entry>>();

		public ChunkPresenceIndex(Func<TKey, ulong> keyHash)
		{
			_keyHash = keyHash;
		}

		public int Count => _entries.Count;
		public int ChunkCount => _chunks.Count;

		public int GetRegionCount()
		{
			var regions = new HashSet<ReconRegionKey>();
			foreach (var chunk in _chunks.Keys)
				regions.Add(chunk.Region);
			return regions.Count;
		}

		public void Clear()
		{
			_entries.Clear();
			_chunks.Clear();
		}

		public bool TryGetHash(TKey key, out ulong hash)
		{
			if (_entries.TryGetValue(key, out var entry))
			{
				hash = entry.Hash;
				return true;
			}
			hash = 0;
			return false;
		}

		public void SetRecord(TKey key, ulong hash, IReadOnlyList<ReconChunkKey> chunks)
		{
			Remove(key);

			ReconChunkKey[] chunkArray;
			if (chunks != null && chunks.Count > 0)
			{
				chunkArray = new ReconChunkKey[chunks.Count];
				for (int i = 0; i < chunks.Count; i++)
					chunkArray[i] = chunks[i];
			}
			else
			{
				chunkArray = new[] { new ReconChunkKey(0, 0, 0) };
			}

			var entry = new Entry { Hash = hash, Chunks = chunkArray };
			_entries[key] = entry;
			for (int i = 0; i < chunkArray.Length; i++)
			{
				var chunk = chunkArray[i];
				if (!_chunks.TryGetValue(chunk, out var map))
				{
					map = new Dictionary<TKey, Entry>();
					_chunks[chunk] = map;
				}
				if (!_entries.TryGetValue(key, out var storedEntry))
				{
					storedEntry = entry;
					_entries[key] = storedEntry;
				}
				map[key] = storedEntry;
			}
		}

		public void Remove(TKey key)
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

		public List<TKey> GetKeysForChunk(ReconChunkKey chunk)
		{
			var result = new List<TKey>();
			if (_chunks.TryGetValue(chunk, out var map))
			{
				foreach (var key in map.Keys)
					result.Add(key);
			}
			return result;
		}

		public int GetRecordCountForChunk(ReconChunkKey chunk)
		{
			return _chunks.TryGetValue(chunk, out var map) ? map.Count : 0;
		}

		public ulong GetChunkHash(ReconChunkKey chunk)
		{
			if (!_chunks.TryGetValue(chunk, out var map) || map.Count == 0)
				return 0;

			ulong chunkKeyHash = ChunkPresenceHash.HashChunkKey(chunk);
			var entries = new List<(ulong KeyHash, ulong ValueHash)>(map.Count);
			foreach (var kvp in map)
			{
				entries.Add((
					ChunkPresenceHash.Mix(chunkKeyHash ^ _keyHash(kvp.Key)),
					kvp.Value.Hash));
			}
			return ChunkPresenceHash.CombineKeyed(entries);
		}

		public List<ReconChunkKey> GetChunks(ReconRegionKey region)
		{
			var result = new List<ReconChunkKey>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId == region.WorldId
					&& chunk.ChunkX / 2 == region.RegionX
					&& chunk.ChunkY / 2 == region.RegionY)
				{
					result.Add(chunk);
				}
			}
			result.Sort((a, b) => a.LocalIndex.CompareTo(b.LocalIndex));
			return result;
		}

		public ulong GetRegionHash(ReconRegionKey region)
		{
			var entries = new List<(ulong KeyHash, ulong ValueHash)>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId != region.WorldId
					|| chunk.ChunkX / 2 != region.RegionX
					|| chunk.ChunkY / 2 != region.RegionY)
					continue;
				entries.Add((ChunkPresenceHash.HashChunkKey(chunk), GetChunkHash(chunk)));
			}
			if (entries.Count == 0)
				return 0;
			return ChunkPresenceHash.CombineKeyed(entries);
		}

		public ulong GetWorldHash(int worldId)
		{
			var regionHashes = new Dictionary<ReconRegionKey, ulong>();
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
				entries.Add((ChunkPresenceHash.HashRegionKey(kvp.Key), kvp.Value));
			return ChunkPresenceHash.CombineKeyed(entries);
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

		public List<ReconRegionKey> GetRegions(int worldId)
		{
			var regions = new HashSet<ReconRegionKey>();
			foreach (var chunk in _chunks.Keys)
			{
				if (chunk.WorldId == worldId)
					regions.Add(chunk.Region);
			}
			var list = new List<ReconRegionKey>(regions);
			list.Sort((a, b) =>
			{
				int c = a.RegionX.CompareTo(b.RegionX);
				return c != 0 ? c : a.RegionY.CompareTo(b.RegionY);
			});
			return list;
		}
	}
}
