using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Plants
{
	[HarmonyPatch(typeof(PlantablePlot), nameof(PlantablePlot.OnSpawn))]
	public static class PlantablePlot_OnSpawn_FarmStorage_Patch
	{
		public static void Postfix(PlantablePlot __instance)
		{
			using var _ = Profiler.Scope();
			// Flower pots hold nothing.
			if (__instance.AcceptsFertilizer || __instance.AcceptsIrrigation)
				__instance.gameObject.AddOrGet<FarmStorageSyncer>();
		}
	}
}
