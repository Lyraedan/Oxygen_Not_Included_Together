using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	// All suits can wear out, so this covers the tanks as well.
	[HarmonyPatch(typeof(Durability), nameof(Durability.OnSpawn))]
	public static class Durability_OnSpawn_Patch
	{
		public static void Postfix(Durability __instance)
		{
			using var _ = Profiler.Scope();
			__instance.gameObject.AddOrGet<SuitSyncer>();
		}
	}
}
