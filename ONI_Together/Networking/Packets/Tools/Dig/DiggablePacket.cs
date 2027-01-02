using ONI_Together.Misc;
using ONI_Together.Networking.Orders;
using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Tools.Dig
{
    public class DiggablePacket : IPacket
    {
        /// <summary>
        /// Gets a value indicating whether incoming messages are currently being processed.
        /// Use in patches to prevent recursion when applying tool changes.
        /// </summary>
        public static bool ProcessingIncoming { get; private set; }

        private int             Cell;
        private int             AnimationDelay;
        private PrioritySetting Priority;

        public bool  HasOwner   { get; set; }
        public ulong OwnerId    { get; set; }
        public Color OwnerColor { get; set; } = Color.white;

        public DiggablePacket()
        {
        }

        public DiggablePacket(int cell, int animationDelay)
        {
            using var _ = Profiler.Scope();

            Cell           = cell;
            AnimationDelay = animationDelay;
        }

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();

            if (ToolMenu.Instance?.PriorityScreen != null)
                Priority = ToolMenu.Instance.PriorityScreen.GetLastSelectedPriority();

            writer.Write(Cell);
            writer.Write(AnimationDelay);
            writer.Write((int)Priority.priority_class);
            writer.Write(Priority.priority_value);
            writer.Write(HasOwner);
            writer.Write(OwnerId);
            writer.Write(OwnerColor);
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();

            Cell           = reader.ReadInt32();
            AnimationDelay = reader.ReadInt32();
            Priority       = new PrioritySetting((PriorityScreen.PriorityClass)reader.ReadInt32(), reader.ReadInt32());
            HasOwner       = reader.ReadBoolean();
            OwnerId        = reader.ReadUInt64();
            OwnerColor     = reader.ReadColor();
        }

        public void OnDispatched()
        {
            using var _ = Profiler.Scope();

            GameObject existing = Grid.IsValidCell(Cell) ? Grid.Objects[Cell, 7] : null;
            GameObject game_object;
            ProcessingIncoming = true;
            try
            {
                game_object = DigTool.PlaceDig(Cell, AnimationDelay);
            }
            finally
            {
                ProcessingIncoming = false;
            }

            Prioritizable prioritizable = game_object?.GetComponent<Prioritizable>();
            prioritizable?.SetMasterPriority(Priority);

            if (HasOwner && game_object != null && game_object != existing)
                PlanningOrderOwnership.Attach(game_object, OwnerId, OwnerColor, onlyIfMissing: true);
        }
    }
}
