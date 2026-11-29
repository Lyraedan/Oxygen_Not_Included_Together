using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Threading.Tasks;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.Transport.Relay;
using UnityEngine;

namespace ONI_Together.Patches
{
	internal static class FasterReloadPatches
	{
		private const int MinParallelCells = 2048;

		private static bool InMultiplayer => MultiplayerSession.InActiveSession || GameClient.HasCachedConnection() || RelaySession.HostAfterLoad;

		[HarmonyPatch(typeof(NavGridUpdater), nameof(NavGridUpdater.UpdateNavGrid))]
		private static class NavGridUpdater_UpdateNavGrid_Patch
		{
			private static bool Prefix(NavTable nav_table, NavTableValidator[] validators, CellOffset[] bounding_offsets, int max_links_per_cell,
				NavGrid.Link[] links, NavGrid.Transition[][] transitions_by_nav_type, Dictionary<int, int> teleport_transitions, List<int> dirty_nav_cells)
			{
				if (dirty_nav_cells.Count < MinParallelCells || !InMultiplayer)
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

		[HarmonyPatch(typeof(App), nameof(App.LateUpdate))]
		private static class App_LateUpdate_Patch
		{
			private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
			{
				var unload = AccessTools.Method(typeof(Resources), nameof(Resources.UnloadUnusedAssets));
				var collect = AccessTools.Method(typeof(GC), nameof(GC.Collect), Type.EmptyTypes);
				foreach (CodeInstruction instruction in instructions)
				{
					if (instruction.Calls(unload))
						yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(App_LateUpdate_Patch), nameof(Unload))).MoveLabelsFrom(instruction);
					else if (instruction.Calls(collect))
						yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(App_LateUpdate_Patch), nameof(Collect))).MoveLabelsFrom(instruction);
					else
						yield return instruction;
				}
			}

			private static AsyncOperation Unload() => SaveHelper.IsLoadingMultiplayerSave ? null : Resources.UnloadUnusedAssets();

			private static void Collect()
			{
				if (!SaveHelper.IsLoadingMultiplayerSave)
					GC.Collect();
			}
		}
	}
}
