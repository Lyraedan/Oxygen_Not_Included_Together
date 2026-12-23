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
	}
}
