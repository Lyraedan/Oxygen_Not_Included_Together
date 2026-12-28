using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(Electrobank), nameof(Electrobank.OnSpawn))]
	public static class Electrobank_OnSpawn_Patch
	{
		public static void Postfix(Electrobank __instance)
		{
			using var _ = Profiler.Scope();
			__instance.gameObject.AddOrGet<ElectrobankSyncer>();
		}
	}
}
