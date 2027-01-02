using Shared.Profiling;
using System.IO;
using UnityEngine;

namespace ONI_Together.Networking.Packets.World
{
    public struct StatusItemEntry
    {
        public const ushort FlagAllowMultiples = 1 << 0;
        public const ushort FlagShowWorldIcon = 1 << 1;
        public const ushort FlagShowInHoverCardOnly = 1 << 2;

        public string ItemId;
        public string CategoryId;
        public string DisplayName;
        public string Tooltip;
        public byte IconType;
        public byte NotificationType;
        public ushort Flags;
        public int RenderOverlayHash;
        public int StatusOverlays;
        public string IconName;
        public bool HasOwner;
        public ulong OwnerId;
        public Color OwnerColor;

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();
            Write(writer);
        }

        public static StatusItemEntry Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();
            return Read(reader);
        }

        public void Write(BinaryWriter writer)
        {
            writer.Write(ItemId ?? string.Empty);
            writer.Write(CategoryId ?? string.Empty);
            writer.Write(DisplayName ?? string.Empty);
            writer.Write(Tooltip ?? string.Empty);
            writer.Write(IconType);
            writer.Write(NotificationType);
            writer.Write(Flags);
            writer.Write(RenderOverlayHash);
            writer.Write(StatusOverlays);
            writer.Write(IconName ?? string.Empty);
            writer.Write(HasOwner);
            writer.Write(OwnerId);
            writer.Write(OwnerColor.r);
            writer.Write(OwnerColor.g);
            writer.Write(OwnerColor.b);
            writer.Write(OwnerColor.a);
        }

        public static StatusItemEntry Read(BinaryReader reader)
        {
            return new StatusItemEntry
            {
                ItemId = reader.ReadString(),
                CategoryId = reader.ReadString(),
                DisplayName = reader.ReadString(),
                Tooltip = reader.ReadString(),
                IconType = reader.ReadByte(),
                NotificationType = reader.ReadByte(),
                Flags = reader.ReadUInt16(),
                RenderOverlayHash = reader.ReadInt32(),
                StatusOverlays = reader.ReadInt32(),
                IconName = reader.ReadString(),
                HasOwner = reader.ReadBoolean(),
                OwnerId = reader.ReadUInt64(),
                OwnerColor = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            };
        }

        public int GetSerializedSizeBytes()
        {
            return StringSize(ItemId)
                + StringSize(CategoryId)
                + StringSize(DisplayName)
                + StringSize(Tooltip)
                + 1 + 1 + 2 + 4 + 4
                + StringSize(IconName)
                + 1 + 8 + 16;
        }

        private static int StringSize(string value)
        {
            if (string.IsNullOrEmpty(value))
                return 1; // BinaryWriter length prefix 0
            int byteCount = System.Text.Encoding.UTF8.GetByteCount(value);
            int prefix = byteCount < 128 ? 1 : byteCount < 16384 ? 2 : byteCount < 2097152 ? 3 : 4;
            return prefix + byteCount;
        }
    }
}
