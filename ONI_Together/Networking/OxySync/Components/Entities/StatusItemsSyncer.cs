using Database;
using Klei.AI;
using KSerialization;
using ONI_Together.Misc;
using ONI_Together.Networking.OxySync.Attributes;
using ONI_Together.Networking.Packets.World;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ONI_Together.Networking.OxySync.Components
{
    [SkipSaveFileSerialization]
    [SyncPriority(0)]
    [EventDrivenSync]
    public class StatusItemsSyncer : NetworkBehaviour, IIntervalTickable
    {
        private static readonly int StatusBlobHash = nameof(_statusBlob).GetHashCode();

        public enum StatusRecieverType
        {
            DUPLICANT,
            CREATURE,
            MISC,
            BUILDING,
            ROBOT
        }

        public StatusRecieverType recieverType = StatusRecieverType.MISC;

        [MyCmpGet]
        private KSelectable _selectable;

        [SyncVar(Hook = nameof(OnStatusItemsChanged), SendMode = (int)PacketSendMode.ReliableImmediate)]
        private byte[] _statusBlob;

        [Every(0.5f)]
        private void SyncStatusOnInterval()
        {
            using var _ = Profiler.Scope();

            if (!isServer || !inSession)
                return;

            if (_selectable == null)
                return;

            // Off-screen chunk entities receive a reliable full snapshot when a
            // player subscribes, so do not continually rebuild status strings.
            if (InterestGroup != -1 && InterestGroupManager.GetPlayersInGroup(InterestGroup).Count == 0)
                return;

            byte[] next = Encode(_selectable.GetStatusItemGroup());
            if (!Utils.ByteArraysEqual(_statusBlob, next))
            {
                _statusBlob = next;
                MarkSyncVarAsDirty(StatusBlobHash);
            }
        }

        private void OnStatusItemsChanged(byte[] oldValue, byte[] newValue)
        {
			if (_selectable == null || _selectable.IsNullOrDestroyed() || newValue == null)
                return;

            Apply(Decode(newValue));
        }

        internal static byte[] Encode(StatusItemGroup group)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

            var entries = new List<StatusItemGroup.Entry>();
            if (group != null)
            {
                foreach (var entry in group)
                {
                    if (entry.item == null)
                        continue;
                    entries.Add(entry);
                    if (entries.Count >= StatusItemsPacket.MaxEntries)
                        break;
                }
            }

            writer.Write((byte)entries.Count);
            foreach (var entry in entries)
            {
                writer.Write(entry.item.Id ?? string.Empty);
                writer.Write(entry.category?.Id ?? string.Empty);
                writer.Write(entry.GetName() ?? string.Empty);
                writer.Write(entry.item.GetTooltip(entry.data) ?? string.Empty);
            }

            return stream.ToArray();
        }

        internal static List<StatusItemEntry> Decode(byte[] blob)
        {
            var result = new List<StatusItemEntry>();
            if (blob == null || blob.Length == 0)
                return result;

            try
            {
                using var stream = new MemoryStream(blob, false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                int count = Math.Min((int)reader.ReadByte(), StatusItemsPacket.MaxEntries);
                for (int i = 0; i < count; i++)
                {
                    result.Add(new StatusItemEntry
                    {
                        ItemId = reader.ReadString(),
                        CategoryId = reader.ReadString(),
                        DisplayName = reader.ReadString(),
                        Tooltip = reader.ReadString(),
                    });
                }
            }
            catch (EndOfStreamException)
            {
                result.Clear();
            }

            return result;
        }

        private void Apply(List<StatusItemEntry> entries)
        {
            using var _ = Profiler.Scope();

            var group = _selectable.GetStatusItemGroup();
            if (group == null)
                return;

            var existing = new List<StatusItemGroup.Entry>();
            foreach (var entry in group)
                existing.Add(entry);

            var reused = new bool[existing.Count];
            foreach (var entry in entries)
            {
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

        private StatusItem BuildSyncedItem(StatusItemEntry entry)
        {
            if (string.IsNullOrEmpty(entry.ItemId))
                return null;

            StatusItem original = ResolveOriginal(entry.ItemId);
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

        private StatusItem ResolveOriginal(string itemId)
        {
            StatusItem preferred = recieverType switch
            {
                StatusRecieverType.DUPLICANT => Db.Get().DuplicantStatusItems.TryGet(itemId),
                StatusRecieverType.CREATURE => Db.Get().CreatureStatusItems.TryGet(itemId),
                StatusRecieverType.BUILDING => Db.Get().BuildingStatusItems.TryGet(itemId),
                StatusRecieverType.ROBOT => Db.Get().RobotStatusItems.TryGet(itemId),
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
            return string.IsNullOrEmpty(id) ? null : Db.Get().StatusItemCategories.TryGet(id);
        }
    }
}
