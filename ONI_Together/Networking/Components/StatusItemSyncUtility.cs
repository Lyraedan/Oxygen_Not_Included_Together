using Database;
using Klei.AI;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.Components
{
    /// <summary>
    /// Shared status-item encode/compare/apply helpers used by the central status
    /// service and packet receiver (no per-object component required).
    /// </summary>
    internal static class StatusItemSyncUtility
    {
        public enum ReceiverType
        {
            DUPLICANT,
            CREATURE,
            MISC,
            BUILDING,
            ROBOT
        }

        public static ReceiverType ResolveReceiverType(GameObject go)
        {
            if (go == null)
                return ReceiverType.MISC;
            if (go.GetComponent<RoverModifiers>() != null)
                return ReceiverType.ROBOT;
            var prefabId = go.GetComponent<KPrefabID>();
            if (prefabId != null && prefabId.HasTag(GameTags.BaseMinion))
                return ReceiverType.DUPLICANT;
            if (prefabId != null && prefabId.HasTag(GameTags.Creature))
                return ReceiverType.CREATURE;
            if (go.GetComponent<Building>() != null)
                return ReceiverType.BUILDING;
            return ReceiverType.MISC;
        }

        public static void CollectEntries(StatusItemGroup group, List<StatusItemEntry> result)
        {
            result.Clear();
            if (group == null)
                return;

            foreach (var entry in group)
            {
                if (entry.item == null)
                    continue;
                result.Add(new StatusItemEntry
                {
                    ItemId = entry.item.Id ?? string.Empty,
                    CategoryId = entry.category?.Id ?? string.Empty,
                    DisplayName = entry.GetName() ?? string.Empty,
                    Tooltip = entry.item.GetTooltip(entry.data) ?? string.Empty,
                });
                if (result.Count >= StatusItemsPacket.MaxEntries)
                    break;
            }
        }

        public static bool EntriesEqual(List<StatusItemEntry> a, List<StatusItemEntry> b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].ItemId != b[i].ItemId
                    || a[i].CategoryId != b[i].CategoryId
                    || a[i].DisplayName != b[i].DisplayName
                    || a[i].Tooltip != b[i].Tooltip)
                    return false;
            }
            return true;
        }

        public static void CopyEntries(List<StatusItemEntry> source, List<StatusItemEntry> destination)
        {
            destination.Clear();
            if (source == null) return;
            for (int i = 0; i < source.Count; i++)
                destination.Add(source[i]);
        }

        public static void Apply(KSelectable selectable, List<StatusItemEntry> entries)
        {
            if (selectable == null)
                return;

            var group = selectable.GetStatusItemGroup();
            if (group == null)
                return;

            var receiverType = ResolveReceiverType(selectable.gameObject);
            var existing = new List<StatusItemGroup.Entry>();
            foreach (var entry in group)
                existing.Add(entry);

            var reused = new bool[existing.Count];
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var syncedItem = BuildSyncedItem(receiverType, entry);
                    if (syncedItem == null)
                        continue;

                    var category = ResolveCategory(entry.CategoryId);
                    string categoryId = entry.CategoryId ?? string.Empty;
                    int match = FindMatch(existing, reused, syncedItem.Id, categoryId);
                    if (match >= 0)
                    {
                        reused[match] = true;
                        var current = existing[match];
                        if (current.item != null && current.item.Name == syncedItem.Name)
                        {
                            // Dynamic tooltip text (e.g. gas exposure countdown) changes often.
                            // Update in place so the status item is not removed and re-added each sync.
                            UpdateSyncedItem(current.item, syncedItem);
                        }
                        else
                        {
                            // A visible name change (Minor -> Major) needs the UI entry rebuilt.
                            group.RemoveStatusItem(current.id, immediate: true);
                            group.AddStatusItem(syncedItem, null, category);
                        }
                    }
                    else
                    {
                        group.AddStatusItem(syncedItem, null, category);
                    }
                }
            }

            for (int i = 0; i < existing.Count; i++)
            {
                if (!reused[i])
                    group.RemoveStatusItem(existing[i].id, immediate: true);
            }
        }

        private static int FindMatch(List<StatusItemGroup.Entry> existing, bool[] reused, string itemId, string categoryId)
        {
            for (int i = 0; i < existing.Count; i++)
            {
                if (reused[i])
                    continue;

                var entry = existing[i];
                if (entry.item == null || entry.item.Id != itemId)
                    continue;
                if ((entry.category?.Id ?? string.Empty) != categoryId)
                    continue;

                return i;
            }
            return -1;
        }

        private static void UpdateSyncedItem(StatusItem target, StatusItem source)
        {
            target.Name = source.Name;
            target.tooltipText = source.tooltipText;
            target.notificationText = source.notificationText;
            target.notificationTooltipText = source.notificationTooltipText;
            target.notificationType = source.notificationType;
            target.iconType = source.iconType;
            target.iconName = source.iconName;
            target.sprite = source.sprite;
            target.allowMultiples = source.allowMultiples;
            target.render_overlay = source.render_overlay;
            target.status_overlays = source.status_overlays;
            target.showInHoverCardOnly = source.showInHoverCardOnly;
        }

        private static StatusItem BuildSyncedItem(ReceiverType receiverType, StatusItemEntry entry)
        {
            if (string.IsNullOrEmpty(entry.ItemId))
                return null;

            StatusItem original = ResolveOriginal(receiverType, entry.ItemId);
            if (original != null)
            {
                var item = new StatusItem(
                    "ONIT_Sync_" + entry.ItemId,
                    entry.DisplayName ?? original.Name,
                    entry.Tooltip ?? original.tooltipText,
                    original.iconName,
                    original.iconType,
                    original.notificationType,
                    original.allowMultiples,
                    original.render_overlay,
                    original.status_overlays,
                    original.showShowWorldIcon
                );
                item.sprite = original.sprite;
                item.showInHoverCardOnly = original.showInHoverCardOnly;
                return item;
            }

            var effect = Db.Get().effects.TryGet(entry.ItemId);
            return effect != null ? BuildFromEffect(entry, effect) : null;
        }

        private static StatusItem ResolveOriginal(ReceiverType receiverType, string itemId)
        {
            StatusItem preferred = receiverType switch
            {
                ReceiverType.DUPLICANT => Db.Get().DuplicantStatusItems.TryGet(itemId),
                ReceiverType.CREATURE => Db.Get().CreatureStatusItems.TryGet(itemId),
                ReceiverType.BUILDING => Db.Get().BuildingStatusItems.TryGet(itemId),
                ReceiverType.ROBOT => Db.Get().RobotStatusItems.TryGet(itemId),
                _ => Db.Get().MiscStatusItems.TryGet(itemId),
            };

            return preferred
                ?? Db.Get().MiscStatusItems.TryGet(itemId)
                ?? Db.Get().BuildingStatusItems.TryGet(itemId)
                ?? Db.Get().CreatureStatusItems.TryGet(itemId)
                ?? Db.Get().DuplicantStatusItems.TryGet(itemId)
                ?? Db.Get().RobotStatusItems.TryGet(itemId);
        }

        private static StatusItem BuildFromEffect(StatusItemEntry entry, Effect effect)
        {
            var iconType = effect.isBad ? StatusItem.IconType.Exclamation : StatusItem.IconType.Info;
            var notificationType = effect.isBad ? NotificationType.Bad : NotificationType.Neutral;
            string iconName = effect.isBad ? "status_item_exclamation" : "dash";

            if (!effect.customIcon.IsNullOrWhiteSpace())
            {
                iconType = StatusItem.IconType.Custom;
                iconName = effect.customIcon;
            }

            return new StatusItem(
                "ONIT_Sync_" + entry.ItemId,
                entry.DisplayName ?? effect.Name,
                entry.Tooltip ?? effect.description,
                iconName,
                iconType,
                notificationType,
                false,
                OverlayModes.None.ID,
                2,
                false
            );
        }

        private static StatusItemCategory ResolveCategory(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return Db.Get().StatusItemCategories.TryGet(id);
        }
    }
}
