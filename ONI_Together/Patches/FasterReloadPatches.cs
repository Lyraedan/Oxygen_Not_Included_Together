using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Transport.Relay;

namespace ONI_Together.Patches
{
	internal static class FasterReloadPatches
	{
		private const int MinParallelCells = 2048;

		private static bool OnDedicatedServer => RelayModSync.OnServer;

		[HarmonyPatch(typeof(NavGridUpdater), nameof(NavGridUpdater.UpdateNavGrid))]
		private static class NavGridUpdater_UpdateNavGrid_Patch
		{
			private static bool Prefix(NavTable nav_table, NavTableValidator[] validators, CellOffset[] bounding_offsets, int max_links_per_cell,
				NavGrid.Link[] links, NavGrid.Transition[][] transitions_by_nav_type, Dictionary<int, int> teleport_transitions, List<int> dirty_nav_cells)
			{
				if (dirty_nav_cells.Count < MinParallelCells || !OnDedicatedServer)
					return true;

				try
				{
					var ranges = Partitioner.Create(0, dirty_nav_cells.Count);
					Parallel.ForEach(ranges, range =>
					{
						for (int i = range.Item1; i < range.Item2; i++)
							foreach (NavTableValidator validator in validators)
								validator.UpdateCell(dirty_nav_cells[i], nav_table, bounding_offsets);
					});
					Parallel.ForEach(ranges, range =>
					{
						for (int i = range.Item1; i < range.Item2; i++)
							NavGridUpdater.CreateLinks(dirty_nav_cells[i], nav_table, max_links_per_cell, links, transitions_by_nav_type, teleport_transitions);
					});
					return false;
				}
				catch (AggregateException ex)
				{
					DebugConsole.LogWarning($"[FasterReload] Falling back to the game's own navigation update: {ex.InnerException?.Message}");
					return true;
				}
			}
		}
	}
}
