using System;

namespace ONI_Together.Networking.OxySync.Reconciliation
{
	internal readonly struct ReconChunkKey : IEquatable<ReconChunkKey>
	{
		public readonly int WorldId;
		public readonly int ChunkX;
		public readonly int ChunkY;

		public ReconChunkKey(int worldId, int chunkX, int chunkY)
		{
			WorldId = worldId;
			ChunkX = chunkX;
			ChunkY = chunkY;
		}

		public ReconRegionKey Region => new ReconRegionKey(WorldId, ChunkX / 2, ChunkY / 2);

		public byte LocalIndex => (byte)((ChunkY & 1) * 2 + (ChunkX & 1));

		public long ToLong()
		{
			return ((long)WorldId << 32) | ((long)(ushort)ChunkY << 16) | (ushort)ChunkX;
		}

		public static ReconChunkKey FromLong(long value)
		{
			return new ReconChunkKey(
				(int)(value >> 32),
				(ushort)(value & 0xFFFF),
				(ushort)((value >> 16) & 0xFFFF));
		}

		public static ReconChunkKey FromCell(int worldId, int cell)
		{
			var (chunkX, chunkY) = WorldChunkHelper.CellToChunk(cell);
			return new ReconChunkKey(worldId, chunkX, chunkY);
		}

		public static int GetGroupId(ReconChunkKey chunk)
		{
			return WorldChunkHelper.GetGroupId(chunk.WorldId, chunk.ChunkX, chunk.ChunkY);
		}

		public static bool TryDecodeGroupId(int groupId, out ReconChunkKey chunk)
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

			chunk = new ReconChunkKey(worldId, chunkX, chunkY);
			return true;
		}

		public bool Equals(ReconChunkKey other)
		{
			return WorldId == other.WorldId && ChunkX == other.ChunkX && ChunkY == other.ChunkY;
		}

		public override bool Equals(object obj) => obj is ReconChunkKey other && Equals(other);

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

		public static bool operator ==(ReconChunkKey a, ReconChunkKey b) => a.Equals(b);
		public static bool operator !=(ReconChunkKey a, ReconChunkKey b) => !a.Equals(b);
	}

	internal readonly struct ReconRegionKey : IEquatable<ReconRegionKey>
	{
		public readonly int WorldId;
		public readonly int RegionX;
		public readonly int RegionY;

		public ReconRegionKey(int worldId, int regionX, int regionY)
		{
			WorldId = worldId;
			RegionX = regionX;
			RegionY = regionY;
		}

		public long ToLong()
		{
			return ((long)WorldId << 32) | ((long)(ushort)RegionY << 16) | (ushort)RegionX;
		}

		public static ReconRegionKey FromLong(long value)
		{
			return new ReconRegionKey(
				(int)(value >> 32),
				(ushort)(value & 0xFFFF),
				(ushort)((value >> 16) & 0xFFFF));
		}

		public bool Equals(ReconRegionKey other)
		{
			return WorldId == other.WorldId && RegionX == other.RegionX && RegionY == other.RegionY;
		}

		public override bool Equals(object obj) => obj is ReconRegionKey other && Equals(other);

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

		public static bool operator ==(ReconRegionKey a, ReconRegionKey b) => a.Equals(b);
		public static bool operator !=(ReconRegionKey a, ReconRegionKey b) => !a.Equals(b);
	}
}
