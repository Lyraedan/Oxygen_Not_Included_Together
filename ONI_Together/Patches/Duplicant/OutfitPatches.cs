using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Patches.InterfacePatches;

namespace ONI_Together.Patches.Duplicant
{
	internal static class OutfitPatches
	{
		[HarmonyPatch(typeof(WearableAccessorizer), nameof(WearableAccessorizer.ApplyClothingItems))]
		public static class WearableAccessorizer_ApplyClothingItems_Patch
		{
			public static void Postfix(WearableAccessorizer __instance)
			{
				if (!__instance.TryGetComponent<OutfitSyncer>(out var syncer))
					return;
				syncer.OnApplied();
				if (syncer.IsApplyingSyncedOutfit)
					CosmeticSelectionUiRefresh.RefreshForTarget(__instance.gameObject);
			}
		}
	}
}
