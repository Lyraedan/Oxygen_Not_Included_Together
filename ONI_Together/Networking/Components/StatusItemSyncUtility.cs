using Database;
using Klei.AI;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Networking.Orders;
using System.Collections.Generic;
using System.Text;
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

        private const int MaxItemIdBytes = 96;
        private const int MaxCategoryIdBytes = 48;
        private const int MaxDisplayNameBytes = 160;
        private const int MaxTooltipBytes = 320;
        private const int MaxIconNameBytes = 64;

        public static void CollectEntries(StatusItemGroup group, List<StatusItemEntry> result)
        {
            result.Clear();
            if (group == null)
                return;

            foreach (var entry in group)
            {
                if (entry.item == null)
                    continue;
                var statusItem = entry.item;
                ushort flags = 0;
                if (statusItem.allowMultiples)
                    flags |= StatusItemEntry.FlagAllowMultiples;
                if (statusItem.showShowWorldIcon)
                    flags |= StatusItemEntry.FlagShowWorldIcon;
                if (statusItem.showInHoverCardOnly)
                    flags |= StatusItemEntry.FlagShowInHoverCardOnly;

                PlanningStatusOwners.TryGetSavedEntry(group.gameObject, statusItem.Id, out ulong ownerId, out Color ownerColor);

                result.Add(new StatusItemEntry
                {
                    ItemId = TruncateUtf8(statusItem.Id, MaxItemIdBytes),
                    CategoryId = TruncateUtf8(entry.category?.Id, MaxCategoryIdBytes),
                    DisplayName = TruncateUtf8(entry.GetName(), MaxDisplayNameBytes),
                    Tooltip = TruncateUtf8(statusItem.GetTooltip(entry.data), MaxTooltipBytes),
                    IconType = (byte)statusItem.iconType,
                    NotificationType = (byte)statusItem.notificationType,
                    Flags = flags,
                    RenderOverlayHash = statusItem.render_overlay.hash,
                    StatusOverlays = statusItem.status_overlays,
                    IconName = TruncateUtf8(statusItem.iconName, MaxIconNameBytes),
                    HasOwner = ownerId != 0,
                    OwnerId = ownerId,
                    OwnerColor = ownerColor,
                });
                if (result.Count >= StatusItemsPacket.MaxEntries)
                    break;
            }
        }

        private static string TruncateUtf8(string value, int maxBytes)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            if (Encoding.UTF8.GetByteCount(value) <= maxBytes)
                return value;

            int bytes = 0;
            int end = 0;
            while (end < value.Length)
            {
                int charLen = char.IsHighSurrogate(value[end]) && end + 1 < value.Length ? 2 : 1;
                int charBytes = Encoding.UTF8.GetByteCount(value, end, charLen);
                if (bytes + charBytes > maxBytes)
                    break;
                bytes += charBytes;
                end += charLen;
            }
            return end > 0 ? value.Substring(0, end) : string.Empty;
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
                    || a[i].Tooltip != b[i].Tooltip
                    || a[i].IconType != b[i].IconType
                    || a[i].NotificationType != b[i].NotificationType
                    || a[i].Flags != b[i].Flags
                    || a[i].RenderOverlayHash != b[i].RenderOverlayHash
                    || a[i].StatusOverlays != b[i].StatusOverlays
                    || a[i].IconName != b[i].IconName
                    || a[i].HasOwner != b[i].HasOwner
                    || a[i].OwnerId != b[i].OwnerId
                    || a[i].OwnerColor != b[i].OwnerColor)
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

            var existing = new List<StatusItemGroup.Entry>();
            foreach (var entry in group)
                existing.Add(entry);

            var reused = new bool[existing.Count];
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var syncedItem = BuildSyncedItem(entry);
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

            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    PlanningStatusOwners.ApplyAuthoritative(selectable.gameObject, entry.ItemId, entry.HasOwner, entry.OwnerId, entry.OwnerColor);
                }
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

        private static StatusItem BuildSyncedItem(StatusItemEntry entry)
        {
            if (string.IsNullOrEmpty(entry.ItemId))
                return null;

            bool allowMultiples = (entry.Flags & StatusItemEntry.FlagAllowMultiples) != 0;
            bool showWorldIcon = (entry.Flags & StatusItemEntry.FlagShowWorldIcon) != 0;
            bool showInHoverCardOnly = (entry.Flags & StatusItemEntry.FlagShowInHoverCardOnly) != 0;

            var item = new StatusItem(
                "ONIT_Sync_" + entry.ItemId,
                entry.DisplayName ?? string.Empty,
                entry.Tooltip ?? string.Empty,
                entry.IconName ?? string.Empty,
                (StatusItem.IconType)entry.IconType,
                (NotificationType)entry.NotificationType,
                allowMultiples,
                new HashedString(entry.RenderOverlayHash),
                entry.StatusOverlays,
                showWorldIcon
            );
            item.showInHoverCardOnly = showInHoverCardOnly;
            return item;
        }

        private static StatusItemCategory ResolveCategory(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return Db.Get().StatusItemCategories.TryGet(id);
        }
    }
}
