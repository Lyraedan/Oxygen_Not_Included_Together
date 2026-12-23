using System;
using System.Collections.Generic;
using ONI_Together.Networking.OxySync.Codecs.Building;

namespace ONI_Together.Networking.OxySync.Building
{
	internal readonly struct BuildingChunkKey : IEquatable<BuildingChunkKey>
	{
		public readonly int WorldId;
		public readonly int ChunkX;
		public readonly int ChunkY;

		public BuildingChunkKey(int worldId, int chunkX, int chunkY)
		{
			WorldId = worldId;
			ChunkX = chunkX;
			ChunkY = chunkY;
		}

		public BuildingRegionKey Region => new BuildingRegionKey(WorldId, ChunkX / 2, ChunkY / 2);

		public byte LocalIndex => (byte)((ChunkY & 1) * 2 + (ChunkX & 1));

		public long ToLong()
		{
			return ((long)WorldId << 32) | ((long)(ushort)ChunkY << 16) | (ushort)ChunkX;
		}

		public static BuildingChunkKey FromLong(long value)
		{
			return new BuildingChunkKey(
				(int)(value >> 32),
				(ushort)(value & 0xFFFF),
				(ushort)((value >> 16) & 0xFFFF));
		}

		public bool Equals(BuildingChunkKey other)
		{
			return WorldId == other.WorldId && ChunkX == other.ChunkX && ChunkY == other.ChunkY;
		}

		public override bool Equals(object obj) => obj is BuildingChunkKey other && Equals(other);

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = WorldId;
				hash = (hash * 397) ^ ChunkX;
				hash = (hash * 397) ^ ChunkY;
				return hash;
			}
		}

		public static bool operator ==(BuildingChunkKey a, BuildingChunkKey b) => a.Equals(b);
		public static bool operator !=(BuildingChunkKey a, BuildingChunkKey b) => !a.Equals(b);
	}

	internal readonly struct BuildingRegionKey : IEquatable<BuildingRegionKey>
	{
		public readonly int WorldId;
		public readonly int RegionX;
		public readonly int RegionY;

		public BuildingRegionKey(int worldId, int regionX, int regionY)
		{
			WorldId = worldId;
			RegionX = regionX;
			RegionY = regionY;
		}

		public long ToLong()
		{
			return ((long)WorldId << 32) | ((long)(ushort)RegionY << 16) | (ushort)RegionX;
		}

		public static BuildingRegionKey FromLong(long value)
		{
			return new BuildingRegionKey(
				(int)(value >> 32),
				(ushort)(value & 0xFFFF),
				(ushort)((value >> 16) & 0xFFFF));
		}

		public bool Equals(BuildingRegionKey other)
		{
			return WorldId == other.WorldId && RegionX == other.RegionX && RegionY == other.RegionY;
		}

		public override bool Equals(object obj) => obj is BuildingRegionKey other && Equals(other);

		public override int GetHashCode()
		{
			unchecked
			{
				int hash = WorldId;
				hash = (hash * 397) ^ RegionX;
				hash = (hash * 397) ^ RegionY;
				return hash;
			}
		}

		public static bool operator ==(BuildingRegionKey a, BuildingRegionKey b) => a.Equals(b);
		public static bool operator !=(BuildingRegionKey a, BuildingRegionKey b) => !a.Equals(b);
	}

	internal static class BuildingLifecycleChunks
	{
		public static int GetGroupId(BuildingChunkKey chunk)
		{
			return WorldChunkHelper.GetGroupId(chunk.WorldId, chunk.ChunkX, chunk.ChunkY);
		}

		public static bool TryDecodeGroupId(int groupId, out BuildingChunkKey chunk)
		{
			chunk = default;
			if (groupId < 10000)
				return false;

			int worldId = groupId / 10000 - 1;
			int remainder = groupId % 10000;
			int chunkY = remainder / 100;
			int chunkX = remainder % 100;
			if (worldId < 0 || chunkX < 0 || chunkY < 0)
				return false;

			chunk = new BuildingChunkKey(worldId, chunkX, chunkY);
			return true;
		}

		public static BuildingChunkKey GetChunk(int worldId, int cell)
		{
			var (cx, cy) = WorldChunkHelper.CellToChunk(cell);
			return new BuildingChunkKey(worldId, cx, cy);
		}

		public static List<BuildingChunkKey> GetChunkKeys(BuildingLifecycleRecord record)
		{
			if (record == null)
				return new List<BuildingChunkKey>();
			return GetChunkKeys(record.WorldId, record.Cell, record.PrefabId, (Orientation)record.Orientation);
		}

		public static List<BuildingChunkKey> GetChunkKeys(int worldId, int cell, BuildingDef def, Orientation orientation)
		{
			return GetChunkKeys(worldId, cell, def != null ? def.PrefabID : null, orientation);
		}

		public static List<BuildingChunkKey> GetChunkKeys(int worldId, int cell, string prefabId, Orientation orientation)
		{
			var result = new List<BuildingChunkKey>(4);
			var seen = new HashSet<BuildingChunkKey>();
			if (!Grid.IsValidCell(cell))
				return result;

			var def = string.IsNullOrEmpty(prefabId) ? null : Assets.GetBuildingDef(prefabId);
			if (def != null && def.PlacementOffsets != null && def.PlacementOffsets.Length > 0)
			{
				for (int i = 0; i < def.PlacementOffsets.Length; i++)
				{
					var rotated = Rotatable.GetRotatedCellOffset(def.PlacementOffsets[i], orientation);
					int placementCell = Grid.OffsetCell(cell, rotated);
					if (!Grid.IsValidCell(placementCell))
						continue;
					var chunk = GetChunk(worldId, placementCell);
					if (seen.Add(chunk))
						result.Add(chunk);
				}
			}

			if (result.Count == 0)
			{
				var anchorChunk = GetChunk(worldId, cell);
				if (seen.Add(anchorChunk))
					result.Add(anchorChunk);
			}

			return result;
		}
	}
}
