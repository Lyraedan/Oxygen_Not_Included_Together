using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World.Plants
{
	[HarmonyPatch]
	internal static class PlantPlotPatches
	{
		[HarmonyPatch(typeof(SingleEntityReceptacle), nameof(SingleEntityReceptacle.CreateFetchChore))]
		private static class SingleEntityReceptacle_CreateFetchChore_Patch
		{
			private static bool Prefix(SingleEntityReceptacle __instance)
			{
				using var _ = Profiler.Scope();

				// Fetch chores and material-need bookkeeping are host simulation state.
				// Clients only mirror the requested tags and the preview outline.
				if (MultiplayerSession.InActiveSession
					&& !MultiplayerSession.IsHost
					&& __instance is PlantablePlot)
				{
					return false;
				}
				return true;
			}
		}

		[HarmonyPatch(typeof(PlantablePlot), nameof(PlantablePlot.CreateOrder))]
		private static class PlantablePlot_CreateOrder_Patch
		{
			private static bool Prefix(PlantablePlot __instance, Tag entityTag, Tag additionalFilterTag)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.InActiveSession)
					return true;
				if (PlantLifecycleSyncer.IsApplyingState || PlantPlotSyncer.IsApplyingRemoteState)
					return true;
				if (__instance == null || !__instance.TryGetComponent<PlantPlotSyncer>(out var syncer) || syncer == null)
					return true;
				if (MultiplayerSession.IsHost)
					return true;

				syncer.RequestOrder(entityTag, additionalFilterTag);
				return false;
			}

			private static void Postfix(PlantablePlot __instance)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHostInSession)
					return;
				if (PlantLifecycleSyncer.IsApplyingState || PlantPlotSyncer.IsApplyingRemoteState)
					return;
				if (__instance != null && __instance.TryGetComponent<PlantPlotSyncer>(out var syncer) && syncer != null)
					syncer.NotifyHostOrderChanged();
			}
		}
	}
}
