using HarmonyLib;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.CarriedItems;
using ONI_Together.Networking.OxySync.Components;
using Shared.Profiling;
using UnityEngine;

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
				if (__instance == null)
					return;
				if (MultiplayerSession.IsHost && MultiplayerSession.InActiveSession
					&& __instance.storage != null && CarryStorageHelper.IsCarryStorage(__instance.storage))
				{
					CarryStorageHelper.NotifyDeparted(__instance.storage, __instance.gameObject,
						CarrierItemDepartureReason.Destroyed, __instance.transform.position);
					CarryStorageHelper.MarkDirty(__instance.storage);
				}
				if (GroundItemLifecycleSyncer.Instance == null)
					return;
				GroundItemLifecycleSyncer.Instance.NotifyItemRemoved(__instance.gameObject);
			}
		}

		// Ground-item absorption is a host-side simulation result. A client that merges
		// locally deletes one NetId, so the next snapshot spawns it again in a loop.
		[HarmonyPatch(typeof(Pickupable), nameof(Pickupable.TryAbsorb))]
		public static class PickupableTryAbsorbPatch
		{
			public static bool Prefix(bool allow_cross_storage)
			{
				using var _ = Profiler.Scope();
				if (CarryStorageItemApplier.IsApplying)
					return false;
				return !MultiplayerSession.IsClient || allow_cross_storage;
			}

			public static void Postfix(Pickupable other, bool __result)
			{
				using var _ = Profiler.Scope();
				if (!__result || other == null || other.gameObject == null)
					return;
				if (!MultiplayerSession.IsHost || GroundItemLifecycleSyncer.Instance == null)
					return;
				// Broadcast the absorbed NetId removal now. Deferred destruction may run
				// after other ground-item notifications have already unregistered it.
				GroundItemLifecycleSyncer.Instance.NotifyItemRemoved(other.gameObject);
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

		// A falling item is no ground item, and one that lands in the cell it fell into gets no OnCellChange
		// after its gravity is gone, so without this it would never be announced.
		[HarmonyPatch(typeof(FallerComponents), nameof(FallerComponents.RemoveGravity))]
		public static class FallerComponentsRemoveGravityPatch
		{
			public static void Postfix(Transform transform)
			{
				using var _ = Profiler.Scope();
				if (transform == null || GroundItemLifecycleSyncer.Instance == null)
					return;
				GroundItemLifecycleSyncer.Instance.NotifyItemChanged(transform.gameObject);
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
