using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Building;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.Patches.World
{
	// The game only animates the change when a player picks or copies a skin, not when it builds or loads.
	internal static class SkinPatches
	{
		private static void OnFacadeChanged(BuildingFacade facade, bool shouldTryAnimate)
		{
			if (BuildingLifecycleSyncer.IsApplyingLifecycle)
				return;
			if (MultiplayerSession.InActiveSession && MultiplayerSession.IsHost)
				BuildingLifecycleSyncer.NotifyFacadeChanged(facade.gameObject);
			if (shouldTryAnimate && SkinSyncer.Instance != null)
				SkinSyncer.Instance.OnPicked(facade);
		}

		[HarmonyPatch(typeof(BuildingFacade), nameof(BuildingFacade.ApplyBuildingFacade))]
		public static class BuildingFacade_ApplyBuildingFacade_Patch
		{
			public static void Postfix(BuildingFacade __instance, bool shouldTryAnimate)
			{
				OnFacadeChanged(__instance, shouldTryAnimate);
			}
		}

		[HarmonyPatch(typeof(BuildingFacade), nameof(BuildingFacade.ApplyDefaultFacade))]
		public static class BuildingFacade_ApplyDefaultFacade_Patch
		{
			public static void Postfix(BuildingFacade __instance, bool shouldTryAnimate)
			{
				OnFacadeChanged(__instance, shouldTryAnimate);
			}
		}
	}
}
