using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ONI_Together.Networking.Packets.World
{
    public class StatusItemsPacket : IPacket
    {
        public const int MaxEntries = 64;
        private const int PartPayloadBudgetBytes = 850;
        private const int MaxDecompressedBytes = 64 * 1024;
        private const byte CompressionNone = 0;
        private const byte CompressionDeflate = 1;

        public int DupeNetId;
        public List<StatusItemEntry> Entries = new();
        public ushort PartIndex;
        public ushort PartCount = 1;

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();
            writer.Write(DupeNetId);
            writer.Write(PartIndex);
            writer.Write(PartCount);

            byte[] raw;
            using (var ms = new MemoryStream())
            using (var entryWriter = new BinaryWriter(ms, Encoding.UTF8, true))
            {
                int count = Math.Min(Entries.Count, MaxEntries);
                entryWriter.Write(count);
                for (int i = 0; i < count; i++)
                    Entries[i].Write(entryWriter);
                entryWriter.Flush();
                raw = ms.ToArray();
            }

            byte[] payload = CompressPayload(raw, out byte flag);
            writer.Write(flag);
            writer.Write(payload.Length);
            writer.Write(payload);
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();
            DupeNetId = reader.ReadInt32();
            PartIndex = reader.ReadUInt16();
            PartCount = reader.ReadUInt16();
            byte flag = reader.ReadByte();
            int length = reader.ReadInt32();
            if (length < 0 || length > MaxDecompressedBytes)
                throw new InvalidDataException($"Invalid status item payload length: {length}");

            byte[] payload = reader.ReadBytes(length);
            byte[] raw = DecompressPayload(payload, flag);
            using var ms = new MemoryStream(raw);
            using var entryReader = new BinaryReader(ms, Encoding.UTF8, true);
            int count = entryReader.ReadInt32();
            if (count < 0 || count > MaxEntries)
                throw new InvalidDataException($"Invalid status item entry count: {count}");

            Entries = new List<StatusItemEntry>(count);
            for (int i = 0; i < count; i++)
                Entries.Add(StatusItemEntry.Read(entryReader));
        }

        public void OnDispatched()
        {
            using var _ = Profiler.Scope();
            if (!MultiplayerSession.IsClient)
                return;

            StatusItemsSyncService.ReceiveClientPacket(DupeNetId, Entries, PartIndex, PartCount);
        }

        public static List<StatusItemsPacket> BuildPackets(int netId, List<StatusItemEntry> entries)
        {
            var parts = new List<List<StatusItemEntry>>();
            if (entries == null || entries.Count == 0)
            {
                parts.Add(new List<StatusItemEntry>());
            }
            else
            {
                var current = new List<StatusItemEntry>();
                int currentBytes = 4; // entry count prefix
                for (int i = 0; i < entries.Count && i < MaxEntries; i++)
                {
                    int entryBytes = entries[i].GetSerializedSizeBytes();
                    if (current.Count > 0 && currentBytes + entryBytes > PartPayloadBudgetBytes)
                    {
                        parts.Add(current);
                        current = new List<StatusItemEntry>();
                        currentBytes = 4;
                    }
                    current.Add(entries[i]);
                    currentBytes += entryBytes;
                }
                if (current.Count > 0)
                    parts.Add(current);
            }

            var packets = new List<StatusItemsPacket>(parts.Count);
            ushort partCount = (ushort)parts.Count;
            for (int i = 0; i < parts.Count; i++)
            {
                packets.Add(new StatusItemsPacket
                {
                    DupeNetId = netId,
                    Entries = parts[i],
                    PartIndex = (ushort)i,
                    PartCount = partCount,
                });
            }
            return packets;
        }

        private static byte[] CompressPayload(byte[] raw, out byte flag)
        {
            using var ms = new MemoryStream();
            using (var deflate = new DeflateStream(ms, CompressionLevel.Fastest, true))
                deflate.Write(raw, 0, raw.Length);

            byte[] compressed = ms.ToArray();
            if (compressed.Length + 1 < raw.Length)
            {
                flag = CompressionDeflate;
                return compressed;
            }

            flag = CompressionNone;
            return raw;
        }

        private static byte[] DecompressPayload(byte[] payload, byte flag)
        {
            if (flag == CompressionNone)
                return payload;
            if (flag != CompressionDeflate)
                throw new InvalidDataException($"Unknown status item compression flag: {flag}");

            using var input = new MemoryStream(payload);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            byte[] buffer = new byte[4096];
            int total = 0;
            while (true)
            {
                int read = deflate.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                    break;
                total += read;
                if (total > MaxDecompressedBytes)
                    throw new InvalidDataException("Decompressed status item payload exceeded limit.");
                output.Write(buffer, 0, read);
            }
            return output.ToArray();
        }
    }
}
