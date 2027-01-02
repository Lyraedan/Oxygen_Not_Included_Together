using System;
using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	// ConduitFlow.SetContents is the shared write path for AddElement, RemoveElement,
	// EmptyConduit and DeactivateCell. Flow-tick writes bypass it, so the syncer also
	// subscribes to ConduitFlow.AddConduitUpdater; together they cover every host write.
	// Decomp: ConduitFlow.SetContents / ConduitFlow.AddConduitUpdater.
	[HarmonyPatch(typeof(ConduitFlow), nameof(ConduitFlow.SetContents))]
	public static class ConduitContents_SetContents_Patch
	{
		[HarmonyPostfix]
		public static void Postfix(ConduitFlow __instance, int cell)
		{
			try
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.IsHost || Game.Instance == null)
					return;
				if (!ReferenceEquals(__instance, Game.Instance.gasConduitFlow)
					&& !ReferenceEquals(__instance, Game.Instance.liquidConduitFlow))
					return;
				ConduitContentsSyncer.NotifyCellChanged(__instance, cell);
			}
			catch (Exception ex)
			{
				DebugConsole.LogError($"[ConduitContentsSyncPatch] Postfix threw: {ex}");
			}
		}
	}
}
