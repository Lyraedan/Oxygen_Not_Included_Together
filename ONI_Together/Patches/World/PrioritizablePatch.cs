using HarmonyLib;
using ONI_Together.Networking.OxySync.Building;
using ONI_Together.Networking.OxySync.Orders;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	[HarmonyPatch(typeof(Prioritizable), nameof(Prioritizable.SetMasterPriority))]
	public static class PrioritizablePatch
	{
		public static void Postfix(Prioritizable __instance)
		{
			using var _ = Profiler.Scope();

			if (PlanningOrderSyncer.IsApplyingOrders) return;
			if (BuildingLifecycleSyncer.IsApplyingLifecycle) return;
			if (__instance == null || __instance.gameObject == null) return;
			if (!__instance.isSpawned) return;

			PlanningOrderSyncer.NotifyOrderChanged(__instance.gameObject, __instance);
		}
	}
}
