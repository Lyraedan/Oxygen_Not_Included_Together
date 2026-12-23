using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

[HarmonyPatch(typeof(Constructable), nameof(Constructable.FinishConstruction))]
public static class ConstructablePatch
{
	public static void Prefix(Constructable __instance, WorkerBase workerForGameplayEvent)
	{
		using var _ = Profiler.Scope();
		if (__instance == null)
			return;
		BuildingLifecycleSyncer.NotifyObjectChanged(__instance.gameObject);
	}
}
