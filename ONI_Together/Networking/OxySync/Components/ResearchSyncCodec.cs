using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ONI_Together.Networking.OxySync.Components
{
    internal sealed class ResearchStateSnapshot
    {
        public string ActiveTechId = string.Empty;
        public List<string> QueueTechIds = new List<string>();
        public List<string> CompletedTechIds = new List<string>();
        public Dictionary<string, List<string>> UnlockedPoiTechIds = new Dictionary<string, List<string>>();
        public bool UseGlobalPointInventory;
    }

    internal sealed class ResearchTechProgress
    {
        public string TechId = string.Empty;
        public Dictionary<string, float> Points = new Dictionary<string, float>();
    }

    internal sealed class ResearchProgressSnapshot
    {
        public Dictionary<string, float> GlobalPoints = new Dictionary<string, float>();
        public List<ResearchTechProgress> TechProgress = new List<ResearchTechProgress>();
    }

    internal static class ResearchSyncCodec
    {
        private const byte CurrentVersion = 1;
        private const int MaxEntryCount = 100000;

        public static byte[] EncodeState(ResearchStateSnapshot snapshot)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

            writer.Write(CurrentVersion);
            writer.Write(snapshot?.ActiveTechId ?? string.Empty);

            var queue = snapshot?.QueueTechIds ?? new List<string>();
            writer.Write(queue.Count);
            for (int i = 0; i < queue.Count; i++)
                writer.Write(queue[i] ?? string.Empty);

            var completed = new List<string>(snapshot?.CompletedTechIds ?? new List<string>());
            completed.Sort(StringComparer.Ordinal);
            writer.Write(completed.Count);
            for (int i = 0; i < completed.Count; i++)
                writer.Write(completed[i] ?? string.Empty);

            var poiMap = snapshot?.UnlockedPoiTechIds ?? new Dictionary<string, List<string>>();
            var poiTechIds = new List<string>(poiMap.Keys);
            poiTechIds.Sort(StringComparer.Ordinal);
            writer.Write(poiTechIds.Count);
            for (int i = 0; i < poiTechIds.Count; i++)
            {
                string techId = poiTechIds[i];
                var poiIds = new List<string>(poiMap[techId] ?? new List<string>());
                poiIds.Sort(StringComparer.Ordinal);
                writer.Write(techId ?? string.Empty);
                writer.Write(poiIds.Count);
                for (int j = 0; j < poiIds.Count; j++)
                    writer.Write(poiIds[j] ?? string.Empty);
            }

            writer.Write(snapshot?.UseGlobalPointInventory ?? false);
            return stream.ToArray();
        }

        public static bool TryDecodeState(byte[] data, out ResearchStateSnapshot snapshot)
        {
            snapshot = null;
            if (data == null || data.Length == 0)
                return false;

            try
            {
                using var stream = new MemoryStream(data, false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);

                if (reader.ReadByte() != CurrentVersion)
                    return false;

                var result = new ResearchStateSnapshot
                {
                    ActiveTechId = reader.ReadString(),
                };

                int queueCount = ReadCount(reader);
                if (queueCount < 0)
                    return false;
                for (int i = 0; i < queueCount; i++)
                    result.QueueTechIds.Add(reader.ReadString());

                int completedCount = ReadCount(reader);
                if (completedCount < 0)
                    return false;
                for (int i = 0; i < completedCount; i++)
                    result.CompletedTechIds.Add(reader.ReadString());

                int poiTechCount = ReadCount(reader);
                if (poiTechCount < 0)
                    return false;
                for (int i = 0; i < poiTechCount; i++)
                {
                    string techId = reader.ReadString();
                    int poiCount = ReadCount(reader);
                    if (poiCount < 0)
                        return false;
                    var poiIds = new List<string>(poiCount);
                    for (int j = 0; j < poiCount; j++)
                        poiIds.Add(reader.ReadString());
                    result.UnlockedPoiTechIds[techId] = poiIds;
                }

                result.UseGlobalPointInventory = reader.ReadBoolean();

                snapshot = result;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static byte[] EncodeProgress(ResearchProgressSnapshot snapshot)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);

            writer.Write(CurrentVersion);
            WritePoints(writer, snapshot?.GlobalPoints);

            var techProgress = snapshot?.TechProgress ?? new List<ResearchTechProgress>();
            var sorted = new List<ResearchTechProgress>(techProgress);
            sorted.Sort((a, b) => StringComparer.Ordinal.Compare(a?.TechId ?? string.Empty, b?.TechId ?? string.Empty));
            writer.Write(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                var entry = sorted[i];
                writer.Write(entry?.TechId ?? string.Empty);
                WritePoints(writer, entry?.Points);
            }

            return stream.ToArray();
        }

        public static bool TryDecodeProgress(byte[] data, out ResearchProgressSnapshot snapshot)
        {
            snapshot = null;
            if (data == null || data.Length == 0)
                return false;

            try
            {
                using var stream = new MemoryStream(data, false);
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);

                if (reader.ReadByte() != CurrentVersion)
                    return false;

                var result = new ResearchProgressSnapshot();
                if (!ReadPoints(reader, result.GlobalPoints))
                    return false;

                int techCount = ReadCount(reader);
                if (techCount < 0)
                    return false;
                for (int i = 0; i < techCount; i++)
                {
                    var entry = new ResearchTechProgress
                    {
                        TechId = reader.ReadString(),
                    };
                    if (!ReadPoints(reader, entry.Points))
                        return false;
                    result.TechProgress.Add(entry);
                }

                snapshot = result;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void WritePoints(BinaryWriter writer, Dictionary<string, float> points)
        {
            var source = points ?? new Dictionary<string, float>();
            var keys = new List<string>(source.Keys);
            keys.Sort(StringComparer.Ordinal);
            writer.Write(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                writer.Write(keys[i] ?? string.Empty);
                writer.Write(source[keys[i]]);
            }
        }

        private static bool ReadPoints(BinaryReader reader, Dictionary<string, float> target)
        {
            int count = ReadCount(reader);
            if (count < 0)
                return false;
            for (int i = 0; i < count; i++)
                target[reader.ReadString()] = reader.ReadSingle();
            return true;
        }

        private static int ReadCount(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            return count < 0 || count > MaxEntryCount ? -1 : count;
        }
    }
}
