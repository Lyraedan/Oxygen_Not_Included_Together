using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class SeedAnalysisPatches
	{
		[HarmonyPatch(typeof(GeneticAnalysisStation.StatesInstance), nameof(GeneticAnalysisStation.StatesInstance.StartSM))]
		public static class GeneticAnalysisStation_StartSM_Patch
		{
			public static void Postfix(GeneticAnalysisStation.StatesInstance __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<SeedAnalysisSyncer>();
			}
		}

		[HarmonyPatch(typeof(GeneticAnalysisStation.StatesInstance), nameof(GeneticAnalysisStation.StatesInstance.SetSeedForbidden))]
		public static class GeneticAnalysisStation_SetSeedForbidden_Patch
		{
			public static bool Prefix(GeneticAnalysisStation.StatesInstance __instance, Tag seedID, bool forbidden)
			{
				using var _ = Profiler.Scope();
				return !__instance.gameObject.TryGetComponent<SeedAnalysisSyncer>(out var syncer) || !syncer.TryRequest(seedID, forbidden);
			}

			public static void Postfix(GeneticAnalysisStation.StatesInstance __instance)
			{
				if (__instance.gameObject.TryGetComponent<SeedAnalysisSyncer>(out var syncer))
					syncer.Publish();
			}
		}
	}
}
