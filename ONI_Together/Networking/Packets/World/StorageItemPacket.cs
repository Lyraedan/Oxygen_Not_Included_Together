using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using System.Collections.Generic;
using System.IO;
using Shared.Profiling;
using UnityEngine;
using static Storage;
using Klei;
using Shared.Interfaces.Networking;
using System.ComponentModel;

namespace ONI_Together.Networking.Packets.World
{
    /// <summary>
    /// Modified version of GroundItemPickedUpPacket
    /// </summary>
    public class StorageItemPacket : IPacket, IBulkablePacket
    {
        private static readonly HashSet<int> PendingPickupNetIds = [];

        public int NetId;
        public int StorageNetId;
        public FXPrefix FxPrefix;
        public bool DoDiseaseTransfer;

        public int ConsumedPrefabHash;
        public float ConsumedAmount; // Mass / Units

        public int MaxPackSize => 500;

        public uint IntervalMs => 250;

        public static bool TryConsumePending(int netId)
        {
            using var _ = Profiler.Scope();
            return PendingPickupNetIds.Remove(netId);
        }

        public static void ClearPending()
        {
            using var _ = Profiler.Scope();
            int n = PendingPickupNetIds.Count;
            PendingPickupNetIds.Clear();
            DebugConsole.Log($"[PendingPickup] cleared count={n}");
        }

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();
            writer.Write(NetId);
            writer.Write(StorageNetId);
            writer.Write((int)FxPrefix);
            writer.Write(DoDiseaseTransfer);

            writer.Write(ConsumedPrefabHash);
            writer.Write(ConsumedAmount);
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();
            NetId = reader.ReadInt32();
            StorageNetId = reader.ReadInt32();
            FxPrefix = (FXPrefix)reader.ReadInt32();
            DoDiseaseTransfer = reader.ReadBoolean();

            ConsumedPrefabHash = reader.ReadInt32();
            ConsumedAmount = reader.ReadSingle();
        }

        public void OnDispatched()
        {
            using var _ = Profiler.Scope();

            // FX Only
            if (NetId == 0)
            {
                if (!NetworkIdentityRegistry.TryGetComponent<Storage>(StorageNetId, out var container))
                    return;

                if (PopFXManager.Instance != null && ConsumedPrefabHash != 0)
                {
                    DisplayFX(null, container); // FX Only
                }
                return;
            }

            if (!NetworkIdentityRegistry.TryGetComponent<Pickupable>(NetId, out var pickupable))
            {
                PendingPickupNetIds.Add(NetId);
                DebugConsole.LogWarning($"[StoreItemPacket] Pickupable NetId {NetId} not yet registered; queued pending removal");
                return;
            }

            bool hasBaggable = pickupable.TryGetComponent<Baggable>(out var baggable);
            bool isLivingCritter = pickupable.TryGetComponent<CreatureBrain>(out var brain) || hasBaggable;

            if (!NetworkIdentityRegistry.TryGetComponent<Storage>(StorageNetId, out var storage))
            {
                DebugConsole.LogWarning($"[StoreItemPacket] No storage found with NetID: {StorageNetId}");
                if (!isLivingCritter)
                    Util.KDestroyGameObject(pickupable.gameObject); // Still destroy non-critter pickupables
                return;
            }

            DisplayFX(pickupable.gameObject, storage);

            // Living critters (e.g. wrangled hatchlings delivered to a Critter Drop-Off or trap)
            // must NEVER be destroyed on clients: the host re-releases the same GameObject without
            // re-spawning it, so destroying it here makes the critter vanish permanently on clients.
            if (isLivingCritter)
            {
                if (storage.TryGetComponent<CreatureDeliveryPoint>(out var deliveryPoint))
                {
                    pickupable.gameObject.SetActive(true);
                    pickupable.transform.SetPosition(storage.transform.position);
                    if (pickupable.TryGetComponent<KCollider2D>(out var collider))
                        collider.MarkDirty(force: true);
                    if (hasBaggable && baggable != null)
                        baggable.SetVisible(true);
                }
                else
                {
                    if (hasBaggable && baggable != null)
                        baggable.SetVisible(false);
                    pickupable.gameObject.SetActive(false);
                }
                return;
            }

            // A suit locker keeps its suit on the client too: a dupe takes it out again later
            // (SuitLockerEquipPacket), so it has to be there.
            if (storage.GetComponent<SuitLocker>() != null && pickupable.GetComponent<Equippable>() != null)
            {
                storage.Store(pickupable.gameObject, true);
                return;
            }

            HandleDiseaseTransfer(pickupable.gameObject, storage);
            Util.KDestroyGameObject(pickupable.gameObject);
        }

        public void DisplayFX(GameObject pickupable, Storage storage)
        {
            Tag prefabTag = new Tag(ConsumedPrefabHash);
            GameObject prefab = Assets.GetPrefab(prefabTag);
            if (prefab != null)
            {
                LocString locString;
                Sprite sprite;
                if (FxPrefix == FXPrefix.Delivered)
                {
                    // Added too storage
                    locString = global::STRINGS.UI.DELIVERED;
                    sprite = PopFXManager.Instance.sprite_Plus;
                }
                else
                {
                    // Taken from storage
                    locString = global::STRINGS.UI.PICKEDUP;
                    sprite = PopFXManager.Instance.sprite_Negative;
                }

                float amount = Mathf.Max(0f, ConsumedAmount);
                if (pickupable != null)
                {
                    PrimaryElement component = pickupable.GetComponent<PrimaryElement>();
                    if (component != null)
                        amount = Assets.IsTagCountable(prefabTag) ? component.Units : component.Mass;
                }

                string text = Assets.IsTagCountable(prefabTag)
                    ? string.Format(locString, Mathf.Max(1, Mathf.RoundToInt(amount)), prefab.GetProperName())
                    : string.Format(locString, GameUtil.GetFormattedMass(amount), prefab.GetProperName());

                PopFXManager.Instance.SpawnFX(
                    Def.GetUISprite(prefab).first, sprite,
                    text, storage.transform, Vector3.zero);
            }
        }

        public void HandleDiseaseTransfer(GameObject go, Storage storage)
        {
            if(!DoDiseaseTransfer) return;
            if (go == null || storage == null) return;

            PrimaryElement primaryElement = storage.primaryElement;
            // Match Storage.TransferDiseaseWithObject: some storages have no primary element.
            if (primaryElement == null) return;
            PrimaryElement component = go.GetComponent<PrimaryElement>();
            if(!(component == null))
            {
                SimUtil.DiseaseInfo invalid = SimUtil.DiseaseInfo.Invalid;
                invalid.idx = component.DiseaseIdx;
                invalid.count = (int)((float)component.DiseaseCount * 0.05f);
                SimUtil.DiseaseInfo invalid2 = SimUtil.DiseaseInfo.Invalid;
                invalid2.idx = primaryElement.DiseaseIdx;
                invalid2.count = (int)((float)primaryElement.DiseaseCount * 0.05f);
                component.ModifyDiseaseCount(-invalid.count, "Storage.TransferDiseaseWithObject");
                primaryElement.ModifyDiseaseCount(-invalid2.count, "Storage.TransferDiseaseWithObject");
                if (invalid.count > 0)
                {
                    primaryElement.AddDisease(invalid.idx, invalid.count, "Storage.TransferDiseaseWithObject");
                }

                if (invalid2.count > 0)
                {
                    component.AddDisease(invalid2.idx, invalid2.count, "Storage.TransferDiseaseWithObject");
                }
            }
        }
    }
}
