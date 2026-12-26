using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.DuplicantActions;
using ONI_Together.Networking.Packets.World;
using Shared.Profiling;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Patches.World
{
	public static class StoragePatches
	{
        // The storage a worker carries pickups in (Pickupable.OnCompleteWork): dupes, rovers, Flydos.
        private static bool IsCarryStorage(Storage storage)
        {
            if (storage.TryGetComponent<MinionBrain>(out _))
                return true;
            return IsWorkerStorage(storage);
        }

        private static bool IsWorkerStorage(Storage storage)
        {
            return storage.TryGetComponent<StandardWorker>(out var worker) && worker.GetComponent<Storage>() == storage;
        }

        // A carrier dropped the item: clients put their copy down at the carrier, as on delivery. A client that never
        // had it (a stack split by Take is stored before it spawns) gets it from the spawn.
        private static void SendDropped(Storage carrier, GameObject go)
        {
            if (go == null || !go.activeInHierarchy || !go.TryGetComponent<Pickupable>(out var pickupable) || pickupable.storage != null)
                return;

            var carrierIdentity = carrier.GetNetIdentity();
            if (carrierIdentity != null && carrierIdentity.NetId != 0 && go.TryGetComponent<NetworkIdentity>(out var item) && item.NetId != 0)
            {
                PacketSender.SendToAllClients(new DuplicantCarryItemPacket
                {
                    NetId = carrierIdentity.NetId,
                    PickupableNetId = item.NetId,
                    IsCarrying = false
                });
            }
        }

        // Storage.Drop and DropAll skip Storage.Remove, so a carrier's drop needs its own put-down.
        [HarmonyPatch(typeof(Storage), nameof(Storage.Drop), typeof(GameObject), typeof(bool))]
        public static class StorageDropPatch
        {
            public static void Prefix(Storage __instance, GameObject go, out bool __state)
            {
                using var _ = Profiler.Scope();
                __state = MultiplayerSession.IsHost && MultiplayerSession.InActiveSession && go != null
                    && SuitLockerEquipPacket.InHostCall == 0 && IsWorkerStorage(__instance) && __instance.items.Contains(go);
            }

            public static void Postfix(Storage __instance, GameObject go, bool __state)
            {
                if (__state)
                    SendDropped(__instance, go);
            }
        }

        [HarmonyPatch(typeof(Storage), nameof(Storage.DropAll), typeof(Vector3), typeof(bool), typeof(bool), typeof(Vector3), typeof(bool), typeof(List<GameObject>))]
        public static class StorageDropAllPatch
        {
            public static void Prefix(Storage __instance, out List<GameObject> __state)
            {
                using var _ = Profiler.Scope();
                __state = null;
                if (MultiplayerSession.IsHost && MultiplayerSession.InActiveSession && __instance.items.Count > 0
                    && SuitLockerEquipPacket.InHostCall == 0 && IsWorkerStorage(__instance))
                    __state = new List<GameObject>(__instance.items);
            }

            public static void Postfix(Storage __instance, List<GameObject> __state)
            {
                if (__state == null)
                    return;
                foreach (var go in __state)
                    if (go != null && !__instance.items.Contains(go))
                        SendDropped(__instance, go);
            }
        }

        [HarmonyPatch(typeof(Storage), nameof(Storage.Remove))]
        public static class StorageRemovePatch
        {
            public static void Postfix(Storage __instance, GameObject go)
            {
                using var _ = Profiler.Scope();

                if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession) return;
                if (__instance == null || go == null) return;

                var storageIdentity = __instance.GetNetIdentity();
                if (storageIdentity == null || storageIdentity.NetId == 0) return;
                
                // If this is a carrier's storage, notify clients to remove the carried item visual.
                // Storage.Remove has no vanilla popup; storage popups are synced from Store/SpawnStorePopFX.
                if (IsCarryStorage(__instance))
                {
                    var goIdentity = go.GetNetIdentity();
                    int removedItemNetId = (goIdentity != null) ? goIdentity.NetId : 0;
                    PacketSender.SendToAllClients(new DuplicantCarryItemPacket
                    {
                        NetId = storageIdentity.NetId,
                        PickupableNetId = removedItemNetId,
                        IsCarrying = false
                    });
                }
            }
        }

        // Edible.StopConsuming is called when a dupe finishes eating food.
        // The food GameObject is destroyed directly, bypassing Storage.Remove,
        // so we need a separate patch to clean up the carried item proxy.
        // However, I believe doing it in StartConsuming makes sense since they are removing it from their back
        [HarmonyPatch(typeof(Edible), nameof(Edible.StartConsuming))]
        public static class EdibleStopConsumingPatch
        {
            public static void Postfix(Edible __instance)
            {
                using var _ = Profiler.Scope();

                if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession) return;
                if (__instance == null || __instance.worker == null) return;

                var dupeStorage = __instance.worker.GetComponent<Storage>();
                if (dupeStorage == null) return;

                var storageIdentity = dupeStorage.GetNetIdentity();
                if (storageIdentity == null || storageIdentity.NetId == 0) return;

                var goIdentity = __instance.gameObject.GetNetIdentity();
                int consumedItemNetId = (goIdentity != null) ? goIdentity.NetId : 0;
                PacketSender.SendToAllClients(new DuplicantCarryItemPacket
                {
                    NetId = storageIdentity.NetId,
                    PickupableNetId = consumedItemNetId,
                    IsCarrying = false
                });
            }
        }

        public struct StorePopFXState
        {
            public bool Show;
            public bool Delivered;
            public int PrefabHash;
            public float Units;
            public Vector3 Position;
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

                // Capture the popup at the same point vanilla does, before Store moves or absorbs go.
                if (!MultiplayerSession.IsHost || !MultiplayerSession.InActiveSession)
                    return;
                if (hide_popups || is_deserializing || __instance == null || go == null)
                    return;
                if (SuitLockerEquipPacket.InHostCall > 0)
                    return;
                if (PopFXManager.Instance == null)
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
                    if (go == null)
                        return;
                    if (SuitLockerEquipPacket.InHostCall > 0)
                        return; // a suit moving between a locker and a dupe; SuitLockerEquipPacket covers it
                    if (Networking.Rockets.LanderDeploySyncer.HostDeploying)
                        return; // a module's rover moving into its lander; the lander's clients move theirs (LanderDeploySyncer)

                    var storageIdentity = __instance.GetNetIdentity();
                    if (storageIdentity == null || storageIdentity.NetId == 0)
                        return;

                    var identity = go.GetNetIdentity();
                    var pe = go.GetComponent<PrimaryElement>();
                    int itemNetId = (identity != null) ? identity.NetId : 0;
                    
                    // If this is a carrier's storage, notify clients to show the item on their back
                    // Works even for container-origin items that may lack a NetworkIdentity
                    if (IsCarryStorage(__instance))
                    {
                        var itemAnimCtrl = go.GetComponentInChildren<KBatchedAnimController>();
                        var animFile = itemAnimCtrl?.AnimFiles?[0]?.name;
                        if (animFile != null)
                        {
                            PacketSender.SendToAllClients(new DuplicantCarryItemPacket
                            {
                                NetId = storageIdentity.NetId,
                                PickupableNetId = itemNetId,
                                AnimFileName = animFile,
                                ItemPrefabHash = go.PrefabID().GetHashCode(),
                                IsCarrying = true
                            });
                        }
                    }
                    else
                    {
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
    }
}
