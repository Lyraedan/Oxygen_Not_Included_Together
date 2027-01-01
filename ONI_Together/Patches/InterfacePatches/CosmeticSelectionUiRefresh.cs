using UnityEngine;

namespace ONI_Together.Patches.InterfacePatches
{
	internal static class CosmeticSelectionUiRefresh
	{
		private const string DefaultFacade = "DEFAULT_FACADE";

		public static void RefreshForTarget(GameObject target)
		{
			if (target == null || DetailsScreen.Instance == null || DetailsScreen.Instance.target != target)
				return;
			var tab = DetailsScreen.Instance.GetTabOfType(DetailsScreen.SidescreenTabTypes.Blueprints);
			if (tab?.bodyInstance == null || !tab.bodyInstance.activeInHierarchy)
				return;

			var selectionPanel = tab.bodyInstance.GetComponentInChildren<FacadeSelectionPanel>(true);
			var cosmeticsPanel = tab.bodyInstance.GetComponentInChildren<CosmeticsPanel>(true);
			if (selectionPanel == null || cosmeticsPanel == null)
				return;

			if (target.TryGetComponent<BuildingFacade>(out var facade) && facade != null)
				RefreshBuilding(selectionPanel, cosmeticsPanel, facade);
			else if (target.TryGetComponent<MinionIdentity>(out _))
				RefreshOutfit(selectionPanel, cosmeticsPanel, target);
		}

		private static void RefreshBuilding(
			FacadeSelectionPanel selectionPanel, CosmeticsPanel cosmeticsPanel, BuildingFacade facade)
		{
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

		private static void RefreshOutfit(
			FacadeSelectionPanel selectionPanel, CosmeticsPanel cosmeticsPanel, GameObject target)
		{
			var category = selectionPanel.SelectedOutfitCategory;
			var outfitTarget = ClothingOutfitTarget.FromMinion(category, target);
			var callback = selectionPanel.OnFacadeSelectionChanged;
			selectionPanel.OnFacadeSelectionChanged = null;
			try
			{
				selectionPanel.SetOutfitTarget(outfitTarget, category);
			}
			finally
			{
				selectionPanel.OnFacadeSelectionChanged = callback;
			}
			cosmeticsPanel.Refresh();
		}
	}
}
