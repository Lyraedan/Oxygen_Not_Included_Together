using System;
using System.Collections.Generic;

namespace ONI_Together.Networking.OxySync.OxyRecon
{
	internal static class ReconWorlds
	{
		public static IReadOnlyList<int> GetKnownWorldIds()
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

		public static IReadOnlyList<ReconChunkKey> GetWorldChunks(int worldId)
		{
			var chunks = new List<ReconChunkKey>();
			if (ClusterManager.Instance == null)
				return chunks;

			var world = ClusterManager.Instance.GetWorld(worldId);
			if (world == null)
				return chunks;

			int startX = world.WorldOffset.x;
			int startY = world.WorldOffset.y;
			int endX = startX + world.WorldSize.x;
			int endY = startY + world.WorldSize.y;
			if (endX <= startX || endY <= startY)
				return chunks;

			int chunkSize = WorldChunkHelper.ChunkSize;
			int minChunkX = startX / chunkSize;
			int maxChunkX = (endX - 1) / chunkSize;
			int minChunkY = startY / chunkSize;
			int maxChunkY = (endY - 1) / chunkSize;
			for (int cy = minChunkY; cy <= maxChunkY; cy++)
			{
				for (int cx = minChunkX; cx <= maxChunkX; cx++)
					chunks.Add(new ReconChunkKey(worldId, cx, cy));
			}
			return chunks;
		}

		public static int GetLayoutSignature()
		{
			unchecked
			{
				int hash = 17;
				if (ClusterManager.Instance != null)
				{
					var containers = ClusterManager.Instance.WorldContainers;
					for (int i = 0; i < containers.Count; i++)
					{
						var world = containers[i];
						if (world == null)
							continue;
						hash = hash * 31 + world.id;
						hash = hash * 31 + world.WorldOffset.x;
						hash = hash * 31 + world.WorldOffset.y;
						hash = hash * 31 + world.WorldSize.x;
						hash = hash * 31 + world.WorldSize.y;
					}
				}
				return hash;
			}
		}
	}
}
