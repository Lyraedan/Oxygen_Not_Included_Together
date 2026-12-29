using HarmonyLib;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Building;
using ONI_Together.Networking.OxySync.Components;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	// The game only animates the change when a player picks or copies a skin, not when it builds or loads.
	internal static class SkinPatches
	{
		private const string DefaultFacade = "DEFAULT_FACADE";

		private static void OnFacadeChanged(BuildingFacade facade, bool shouldTryAnimate)
		{
			if (!BuildingLifecycleSyncer.IsApplyingLifecycle)
			{
				if (MultiplayerSession.InActiveSession && MultiplayerSession.IsHost
					&& !SkinSyncer.IsApplyingSyncedSkin)
					BuildingLifecycleSyncer.NotifyFacadeChanged(facade.gameObject);
				if (shouldTryAnimate && SkinSyncer.Instance != null)
					SkinSyncer.Instance.OnPicked(facade);
			}

			if (!shouldTryAnimate)
				RefreshFacadeUi(facade);
		}

		private static void RefreshFacadeUi(BuildingFacade facade)
		{
			if (facade == null || DetailsScreen.Instance == null || DetailsScreen.Instance.target != facade.gameObject)
				return;
			var tab = DetailsScreen.Instance.GetTabOfType(DetailsScreen.SidescreenTabTypes.Blueprints);
			if (tab?.bodyInstance == null || !tab.bodyInstance.activeInHierarchy)
				return;

			var selectionPanel = tab.bodyInstance.GetComponentInChildren<FacadeSelectionPanel>(true);
			var cosmeticsPanel = tab.bodyInstance.GetComponentInChildren<CosmeticsPanel>(true);
			if (selectionPanel == null || cosmeticsPanel == null)
				return;

			string facadeId = facade.IsOriginal || string.IsNullOrEmpty(facade.CurrentFacade)
				? DefaultFacade
				: facade.CurrentFacade;
			var callback = selectionPanel.OnFacadeSelectionChanged;
			selectionPanel.OnFacadeSelectionChanged = null;
			try
			{
				selectionPanel.SelectedFacade = facadeId;
			}
			finally
			{
				selectionPanel.OnFacadeSelectionChanged = callback;
			}
			cosmeticsPanel.Refresh();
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
