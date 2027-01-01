using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Codecs.CarriedItems;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	public static class StoragePatches
	{
		// Every Storage drop path (Drop, DropAll, DropSome, DropUnless*) funnels through the private
		// MakeWorldActive, so this catches carrier drops without depending on each caller.
		[HarmonyPatch(typeof(Storage), "MakeWorldActive")]
		public static class StorageMakeWorldActivePatch
		{
			public static void Postfix(Storage __instance, GameObject go)
			{
				using var _ = Profiler.Scope();
				if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
					return;
				if (__instance == null || go == null || !CarryStorageHelper.IsCarryStorage(__instance))
					return;
				CarryStorageHelper.NotifyDeparted(__instance, go, CarrierItemDepartureReason.Dropped, go.transform.position);
				CarryStorageHelper.MarkDirty(__instance);
			}
		}

		// A direct Remove (including Pickupable.OnCleanUp, which removes before destroying) leaves the
		// carrier; the client detaches and lets the destruction/transfer/drop path finish.
		[HarmonyPatch(typeof(Storage), nameof(Storage.Remove))]
		public static class StorageRemovePatch
		{
			public static void Postfix(Storage __instance, GameObject go)
			{
				using var _ = Profiler.Scope();

				if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession) return;
				if (__instance == null || go == null) return;
				if (!CarryStorageHelper.IsCarryStorage(__instance)) return;

				CarryStorageHelper.NotifyDeparted(__instance, go, CarrierItemDepartureReason.Unknown, go.transform.position);
				CarryStorageHelper.MarkDirty(__instance);
			}
		}

		public struct StorePopFXState
		{
			public bool Show;
			public bool Delivered;
			public int PrefabHash;
			public float Units;
			public Vector3 Position;
			public Storage OldCarryStorage;
			public int OldCarryNetId;
			public Vector3 OldCarryPosition;
		}

		// Pickupable.OnCleanUp only fires when the object is destroyed. Items that are
		// reparented into Storage (seeds into planters, eggs into incubators, live
		// critters, non-stackable items) stay alive and never trigger OnCleanUp, so
		// clients keep rendering them on the ground.
		[HarmonyPatch(typeof(Storage), nameof(Storage.Store), new System.Type[] { typeof(GameObject), typeof(bool), typeof(bool), typeof(bool), typeof(bool) })]
		public static class StorageStorePatch
		{
			public static void Prefix(Storage __instance, GameObject go, bool hide_popups, bool is_deserializing, out StorePopFXState __state)
			{
				using var _ = Profiler.Scope();
				__state = default;

				if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
					return;
				if (__instance == null || go == null)
					return;

				// Capture a transfer out of a carrier before Store mutates Pickupable.storage.
				if (SuitLockerEquipPacket.InHostCall == 0 && !Networking.Rockets.LanderDeploySyncer.HostDeploying
					&& go.TryGetComponent<Pickupable>(out var transferPickupable) && transferPickupable != null
					&& transferPickupable.storage != null && transferPickupable.storage != __instance
					&& CarryStorageHelper.IsCarryStorage(transferPickupable.storage))
				{
					__state.OldCarryStorage = transferPickupable.storage;
					__state.OldCarryNetId = go.GetExistingNetIdentity()?.NetId ?? 0;
					__state.OldCarryPosition = go.transform.GetPosition();
				}

				// Capture the popup at the same point vanilla does, before Store moves or absorbs go.
				if (hide_popups || is_deserializing || PopFXManager.Instance == null)
					return;
				if (SuitLockerEquipPacket.InHostCall > 0)
					return;
				if (!go.TryGetComponent<PrimaryElement>(out var pe) || pe == null)
					return;

				bool delivered = __instance.fxPrefix == Storage.FXPrefix.Delivered;
				Vector3 position = (delivered ? __instance.transform.GetPosition() : go.transform.GetPosition())
					+ __instance.storageFXOffset;

				__state.Show = true;
				__state.Delivered = delivered;
				__state.PrefabHash = go.PrefabID().GetHashCode();
				__state.Units = pe.Units;
				__state.Position = position;
			}

			public static void Postfix(Storage __instance, GameObject go, bool hide_popups, bool block_events, bool do_disease_transfer, bool is_deserializing, StorePopFXState __state)
			{
				using var _ = Profiler.Scope();
				try
				{
					if (__state.Show)
						ItemPopFXSync.SendStoragePopFX(__state.PrefabHash, __state.Units, __state.Delivered, __state.Position);

					if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
						return;
					if (SuitLockerEquipPacket.InHostCall > 0)
						return; // a suit moving between a locker and a dupe; SuitLockerEquipPacket covers it

					if (__state.OldCarryStorage != null && __state.OldCarryNetId != 0)
					{
						CarryStorageHelper.NotifyDeparted(__state.OldCarryStorage, __state.OldCarryNetId,
							CarrierItemDepartureReason.Transferred, __state.OldCarryPosition);
						CarryStorageHelper.MarkDirty(__state.OldCarryStorage);
					}

					if (go == null)
						return;
					if (Networking.Rockets.LanderDeploySyncer.HostDeploying)
						return; // a module's rover moving into its lander; the lander's clients move theirs (LanderDeploySyncer)

					var storageIdentity = __instance.GetNetIdentity();
					if (storageIdentity == null || storageIdentity.NetId == 0)
						return;

					if (CarryStorageHelper.IsCarryStorage(__instance))
					{
						// Content is mirrored through CarryStorageSyncer; popup FX above is already synced.
						CarryStorageHelper.MarkDirty(__instance);
						return;
					}

					// What goes into a chute comes off a rail, so clients have no item to remove (SolidConduitConsumer.ConduitUpdate).
					if (__instance.GetComponent<SolidConduitDropper>() != null)
						return;

					var identity = go.GetNetIdentity();
					var pe = go.GetComponent<PrimaryElement>();
					int itemNetId = (identity != null) ? identity.NetId : 0;

					PacketSender.SendToAllClients(new StorageItemPacket
					{
						NetId = itemNetId,
						StorageNetId = storageIdentity.NetId,
						DoDiseaseTransfer = do_disease_transfer,
						FxPrefix = Storage.FXPrefix.Delivered,
						ConsumedPrefabHash = go.PrefabID().GetHashCode(),
						ConsumedAmount = pe?.Mass ?? 0
					});
				}
				catch (System.Exception ex)
				{
					DebugConsole.LogError($"[StorageStorePatch] Exception: {ex}");
				}
			}
		}

		// SpawnStorePopFX is private in Storage; nameof cannot reference it from outside.
		[HarmonyPatch(typeof(Storage), "SpawnStorePopFX")]
		public static class StorageSpawnStorePopFXPatch
		{
			public static void Postfix(Storage __instance, GameObject go, float units)
			{
				using var _ = Profiler.Scope();
				if (__instance == null || go == null)
					return;
				ItemPopFXSync.SendStoragePopFX(__instance, go, units);
			}
		}

		// Attach the carrier storage mirror to carriers not created through the prefab patches.
		[HarmonyPatch(typeof(Storage), nameof(Storage.OnSpawn))]
		public static class StorageCarrySpawnPatch
		{
			public static void Postfix(Storage __instance)
			{
				using var scope = Profiler.Scope();
				if (__instance == null || __instance.gameObject == null)
					return;
				if (!CarryStorageHelper.IsCarryStorage(__instance))
					return;
				if (!__instance.TryGetComponent<CarryStorageSyncer>(out var existing))
					__instance.gameObject.AddOrGet<CarryStorageSyncer>();
			}
		}
	}
}
