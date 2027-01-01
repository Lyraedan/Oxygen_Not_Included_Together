using ONI_Together.Networking.OxySync.Building;
using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Tools;
using Shared.Profiling;

namespace ONI_Together.Patches.World.Buildings
{
	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnSpawn))]
	public static class BuildingLifecycleConstructableSpawnPatch
	{
		public static void Postfix(Constructable __instance)
		{
			using var _ = Profiler.Scope();
			if (__instance == null || __instance.gameObject == null)
				return;
			if (!BuildingLifecycleApplier.IsConstructableGridOwner(__instance.gameObject))
				return;
			BuildingLifecycleApplier.RegisterBuilding(__instance.gameObject);
		}
	}

	[HarmonyPatch(typeof(Constructable), nameof(Constructable.OnCleanUp))]
	public static class BuildingLifecycleConstructableCleanUpPatch
	{
		public static void Prefix(Constructable __instance)
		{
			using var _ = Profiler.Scope();
			BuildingLifecycleApplier.UnregisterBuilding(__instance.gameObject);
		}
	}

	// CancelTool and the right-click Cancel action trigger GameHashes.Cancel, which reaches
	// Cancellable.OnCancel (deletes the object) and Constructable.OnCancel (cleanup). On clients
	// the deletion is host-authoritative; the host applies the cancel command and publishes state.
	[HarmonyPatch(typeof(Cancellable), "OnCancel")]
	public static class BuildingLifecycleCancellableOnCancelPatch
	{
		public static bool Prefix(Cancellable __instance)
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || BuildingLifecycleSyncer.IsApplyingLifecycle)
				return true;
			if (__instance == null || __instance.gameObject == null)
				return true;
			if (__instance.GetComponent<Constructable>() == null)
				return true;
			if (BuildingLifecycleApplier.TryGetKey(__instance.gameObject, out var key))
				BuildingLifecycleSyncer.RequestCancelConstruction(key);
			return true;
		}
	}
}
