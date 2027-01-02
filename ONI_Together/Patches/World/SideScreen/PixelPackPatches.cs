using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.SideScreen
{
	internal static class PixelPackPatches
	{
		[HarmonyPatch(typeof(PixelPack), nameof(PixelPack.OnSpawn))]
		public static class PixelPack_OnSpawn_Patch
		{
			public static void Postfix(PixelPack __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<PixelPackSyncer>();
			}
		}

		[HarmonyPatch(typeof(PixelPack), nameof(PixelPack.UpdateColors))]
		public static class PixelPack_UpdateColors_Patch
		{
			public static void Postfix(PixelPack __instance)
			{
				if (__instance.TryGetComponent<PixelPackSyncer>(out var syncer) && syncer.isSpawned)
					syncer.OnColorsUpdated();
			}
		}
	}
}
