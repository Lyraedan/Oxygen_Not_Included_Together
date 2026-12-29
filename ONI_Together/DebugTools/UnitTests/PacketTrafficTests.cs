using System.IO;
using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.World;
using Shared.Interfaces.Networking;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class PacketTrafficTests
    {
        private sealed class BulkTestPacket : IPacket, IBulkablePacket
        {
            public int MaxPackSize => 16;
            public uint IntervalMs => 150;
            public void Serialize(BinaryWriter writer) { }
            public void Deserialize(BinaryReader reader) { }
            public void OnDispatched() { }
        }

        [UnitTest(name: "Packet traffic resolves OxyRecon source scopes and send modes", category: "OxySync")]
        public static UnitTestResult OxyReconSourceScope()
        {
            var tracker = new PacketTrafficTracker();
            float now = Time.realtimeSinceStartup;

            using (PacketTrafficTracker.PushBehaviour(typeof(PlantLifecycleSyncer)))
            {
                tracker.RecordOutgoing(new EntityRemovalPacket { NetId = 42 }, PacketSendMode.ReliableImmediatePriority);
            }

            tracker.Tick(now + 1.1f);
            var rows = tracker.Snapshot(now + 1.2f);
            if (rows.Count != 1)
                return UnitTestResult.Fail($"Expected 1 traffic row, got {rows.Count}");

            var row = rows[0];
            if (row.SourceLabel != "OxyRecon · Plants")
                return UnitTestResult.Fail($"Wrong source label: {row.SourceLabel}");
            if (row.BehaviourLabel != nameof(PlantLifecycleSyncer))
                return UnitTestResult.Fail($"Wrong behaviour label: {row.BehaviourLabel}");
            if (row.PacketLabel != nameof(EntityRemovalPacket))
                return UnitTestResult.Fail($"Wrong packet label: {row.PacketLabel}");
            if (row.ModeLabel != "ReliableImmediatePriority")
                return UnitTestResult.Fail($"Wrong outgoing mode label: {row.ModeLabel}");
            if (row.OutTotal != 1 || row.OutPerSecond != 1)
                return UnitTestResult.Fail($"Wrong counts: total={row.OutTotal}, perSecond={row.OutPerSecond}");
            if (tracker.Describe(new EntityRemovalPacket()) != "Packet · EntityRemovalPacket")
                return UnitTestResult.Fail("Plain packet description should not inherit the source scope");

            var incomingTracker = new PacketTrafficTracker();
            incomingTracker.RecordIncoming(new EntityRemovalPacket { NetId = 42 });
            var incomingRows = incomingTracker.Snapshot(Time.realtimeSinceStartup);
            if (incomingRows.Count != 1 || incomingRows[0].ModeLabel != "Unknown")
                return UnitTestResult.Fail($"Expected incoming plain packet mode Unknown, got {(incomingRows.Count > 0 ? incomingRows[0].ModeLabel : "<none>")}");

            var bulkTracker = new PacketTrafficTracker();
            bulkTracker.RecordOutgoing(new BulkTestPacket(), PacketSendMode.Unreliable);
            var bulkRows = bulkTracker.Snapshot(Time.realtimeSinceStartup);
            if (bulkRows.Count != 1 || bulkRows[0].ModeLabel != "Bulk · 150ms")
                return UnitTestResult.Fail($"Expected bulk mode label, got {(bulkRows.Count > 0 ? bulkRows[0].ModeLabel : "<none>")}");

            return UnitTestResult.Pass("Source scopes and send modes classify correctly");
        }
    }
}
