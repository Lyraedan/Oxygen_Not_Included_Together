using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.Duplicant
{
	internal static class OutfitPatches
	{
		// Only real duplicants get it, not the previews in the menus.
		[HarmonyPatch(typeof(BaseMinionConfig), nameof(BaseMinionConfig.BaseMinion))]
		public static class BaseMinionConfig_BaseMinion_Patch
		{
			public static void Postfix(GameObject __result)
			{
				using var _ = Profiler.Scope();
				__result.AddOrGet<OutfitSyncer>();
			}
		}

		[HarmonyPatch(typeof(WearableAccessorizer), nameof(WearableAccessorizer.ApplyClothingItems))]
		public static class WearableAccessorizer_ApplyClothingItems_Patch
		{
			public static void Postfix(WearableAccessorizer __instance)
			{
				if (__instance.TryGetComponent<OutfitSyncer>(out var syncer))
					syncer.OnApplied();
			}
		}
	}
}
