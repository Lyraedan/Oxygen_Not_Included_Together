using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.Patches.World
{
	// The game only animates the change when a player picks or copies a skin, not when it builds or loads.
	internal static class SkinPatches
	{
		[HarmonyPatch(typeof(BuildingFacade), nameof(BuildingFacade.ApplyBuildingFacade))]
		public static class BuildingFacade_ApplyBuildingFacade_Patch
		{
			public static void Postfix(BuildingFacade __instance, bool shouldTryAnimate)
			{
				if (shouldTryAnimate && SkinSyncer.Instance != null)
					SkinSyncer.Instance.OnPicked(__instance);
			}
		}

		[HarmonyPatch(typeof(BuildingFacade), nameof(BuildingFacade.ApplyDefaultFacade))]
		public static class BuildingFacade_ApplyDefaultFacade_Patch
		{
			public static void Postfix(BuildingFacade __instance, bool shouldTryAnimate)
			{
				if (shouldTryAnimate && SkinSyncer.Instance != null)
					SkinSyncer.Instance.OnPicked(__instance);
			}
		}
	}
}
