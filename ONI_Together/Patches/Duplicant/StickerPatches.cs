using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;

namespace ONI_Together.Patches.Duplicant
{
	[HarmonyPatch(typeof(StickerBomb), nameof(StickerBomb.OnSpawn))]
	public static class StickerBomb_OnSpawn_Patch
	{
		public static void Postfix(StickerBomb __instance) => StickerSyncer.OnStickerSpawned(__instance);
	}
}
