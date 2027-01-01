using System.Collections.Generic;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class StatusItemSyncUtilityTests
    {
        [UnitTest(name: "Status item entry comparison detects tooltip changes", category: "OxySync")]
        public static UnitTestResult EntryComparisonDetectsChanges()
        {
            var a = new List<StatusItemEntry>
            {
                new StatusItemEntry
                {
                    ItemId = "Working",
                    CategoryId = "Main",
                    DisplayName = "Working",
                    Tooltip = "Working on a task",
                },
            };
            var b = new List<StatusItemEntry>
            {
                new StatusItemEntry
                {
                    ItemId = "Working",
                    CategoryId = "Main",
                    DisplayName = "Working",
                    Tooltip = "Working on a task",
                },
            };
            if (!StatusItemSyncUtility.EntriesEqual(a, b))
                return UnitTestResult.Fail("Identical status entries were reported as different");

            b[0] = new StatusItemEntry
            {
                ItemId = "Working",
                CategoryId = "Main",
                DisplayName = "Working",
                Tooltip = "Working on something else",
            };
            if (StatusItemSyncUtility.EntriesEqual(a, b))
                return UnitTestResult.Fail("Tooltip change was not detected");

            return UnitTestResult.Pass("Status entry comparison catches dynamic tooltip changes");
        }

        [UnitTest(name: "Status items packet round-trips metadata and splits under 1000 bytes", category: "OxySync")]
        public static UnitTestResult PacketRoundTripAndSize()
        {
            var entries = new List<StatusItemEntry>();
            for (int i = 0; i < 64; i++)
            {
                entries.Add(new StatusItemEntry
                {
                    ItemId = "IdleStatus_" + i,
                    CategoryId = "Main",
                    DisplayName = "Looking for Food " + i,
                    Tooltip = new string('x', 320),
                    IconType = (byte)2,
                    NotificationType = (byte)4,
                    Flags = StatusItemEntry.FlagShowWorldIcon | StatusItemEntry.FlagShowInHoverCardOnly,
                    RenderOverlayHash = 12345,
                    StatusOverlays = 129022,
                    IconName = "custom_icon",
                });
            }

            var packets = StatusItemsPacket.BuildPackets(777, entries);
            if (packets.Count < 2)
                return UnitTestResult.Fail("Expected oversized status list to split into multiple packets");

            int rebuilt = 0;
            foreach (var packet in packets)
            {
                using var ms = new System.IO.MemoryStream();
                using (var writer = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, true))
                    packet.Serialize(writer);

                if (ms.Length + 4 > 1000)
                    return UnitTestResult.Fail($"Status packet exceeded 1000 bytes: {ms.Length + 4}");

                ms.Position = 0;
                var decoded = new StatusItemsPacket();
                using (var reader = new System.IO.BinaryReader(ms, System.Text.Encoding.UTF8, true))
                    decoded.Deserialize(reader);

                if (decoded.DupeNetId != 777 || decoded.PartCount != packets.Count || decoded.PartIndex != packet.PartIndex)
                    return UnitTestResult.Fail("Status packet part metadata mismatch");

                for (int i = 0; i < decoded.Entries.Count; i++)
                {
                    var e = decoded.Entries[i];
                    if (e.CategoryId != "Main" || e.IconName != "custom_icon"
                        || e.Flags != (StatusItemEntry.FlagShowWorldIcon | StatusItemEntry.FlagShowInHoverCardOnly)
                        || e.RenderOverlayHash != 12345 || e.StatusOverlays != 129022)
                        return UnitTestResult.Fail("Status item metadata did not round-trip");
                    rebuilt++;
                }
            }

            if (rebuilt != entries.Count)
                return UnitTestResult.Fail($"Status entries lost across parts: {rebuilt}/{entries.Count}");

            return UnitTestResult.Pass("Status packets split under the 1000-byte limit and round-trip metadata");
        }
    }
}
