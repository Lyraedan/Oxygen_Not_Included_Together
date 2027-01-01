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
    }
}
