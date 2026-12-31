using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Plants
{
	internal static class BlightPatches
	{
		[HarmonyPatch(typeof(BlightVulnerable), nameof(BlightVulnerable.OnSpawn))]
		public static class BlightVulnerable_OnSpawn_Patch
		{
			public static void Postfix(BlightVulnerable __instance)
			{
				using var _ = Profiler.Scope();
				__instance.gameObject.AddOrGet<BlightSyncer>();
			}
		}

		[HarmonyPatch(typeof(BlightVulnerable), nameof(BlightVulnerable.MakeBlighted))]
		public static class BlightVulnerable_MakeBlighted_Patch
		{
			public static bool Prefix(BlightVulnerable __instance)
			{
				return !__instance.TryGetComponent<BlightSyncer>(out var syncer) || syncer.MayBlight();
			}

			public static void Postfix(BlightVulnerable __instance)
			{
				if (__instance.TryGetComponent<BlightSyncer>(out var syncer))
					syncer.Publish();
			}
		}
	}
}
