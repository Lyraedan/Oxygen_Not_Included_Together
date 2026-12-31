using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class GeneShufflerPatches
	{
		[HarmonyPatch(typeof(GeneShuffler), nameof(GeneShuffler.OnSpawn))]
		public static class GeneShuffler_OnSpawn_Patch
		{
			public static void Postfix(GeneShuffler __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<GeneShufflerSyncer>();
			}
		}

		[HarmonyPatch(typeof(GeneShufflerSideScreen), nameof(GeneShufflerSideScreen.OnButtonClick))]
		public static class GeneShufflerSideScreen_OnButtonClick_Patch
		{
			public static bool Prefix(GeneShufflerSideScreen __instance)
			{
				using var _ = Profiler.Scope();
				return __instance.target == null || !__instance.target.TryGetComponent<GeneShufflerSyncer>(out var syncer) || !syncer.TryRequestClick();
			}
		}
	}
}
