using HarmonyLib;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;

namespace ONI_Together.Patches.World
{
	public static class PickupablePatches
	{
		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnSpawn))]
		public static class PickupableOnSpawnPatch
		{
			public static void Postfix(Pickupable __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || __instance.gameObject == null || GroundItemLifecycleSyncer.Instance == null)
					return;
				GroundItemLifecycleSyncer.Instance.NotifyItemSpawned(__instance.gameObject);
			}
		}

		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnCleanUp))]
		public static class PickupableCleanedUpPatch
		{
			public static void Postfix(Pickupable __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || GroundItemLifecycleSyncer.Instance == null)
					return;
				GroundItemLifecycleSyncer.Instance.NotifyItemRemoved(__instance.gameObject);
			}
		}

		// Pickupable.OnStore is the single storage/unstorage event (Storage.Store and
		// Storage.MakeWorldActive both trigger it). Keep parked/stored pickupables out of
		// ground-item presence while leaving their storage sync to the storage systems.
		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.OnStore))]
		public static class PickupableOnStorePatch
		{
			public static void Postfix(Pickupable __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || __instance.gameObject == null || GroundItemLifecycleSyncer.Instance == null)
					return;
				GroundItemLifecycleSyncer.Instance.NotifyItemStorageChanged(__instance.gameObject);
			}
		}

		// OnCellChange is private in Pickupable; nameof cannot reference it from outside.
		[HarmonyPatch(typeof(Pickupable), "OnCellChange")]
		public static class PickupableOnCellChangePatch
		{
			public static void Postfix(Pickupable __instance)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || __instance.gameObject == null || GroundItemLifecycleSyncer.Instance == null)
					return;
				GroundItemLifecycleSyncer.Instance.NotifyItemChanged(__instance.gameObject);
			}
		}
	}
}
