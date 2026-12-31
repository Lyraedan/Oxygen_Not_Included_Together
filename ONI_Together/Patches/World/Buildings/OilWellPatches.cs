using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	[HarmonyPatch(typeof(OilWellCap), nameof(OilWellCap.OnSpawn))]
	public static class OilWellCap_OnSpawn_Patch
	{
		public static void Postfix(OilWellCap __instance)
		{
			using var _ = Profiler.Scope();
			__instance.gameObject.AddOrGet<OilWellSyncer>();
		}
	}
}
