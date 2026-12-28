using System.IO;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.OxySync;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Packets
{
    public class SyncVarPacket : IPacket
    {
        public int NetId;
        public int BehaviourId;
        public int FieldHash;
        public Variant Value;
        public long Timestamp;
        public uint Revision;

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(NetId);
            writer.Write(BehaviourId);
            writer.Write(FieldHash);
            Value.Write(writer);
            writer.Write(Timestamp);
            writer.Write(Revision);
        }

        public void Deserialize(BinaryReader reader)
        {
            NetId = reader.ReadInt32();
            BehaviourId = reader.ReadInt32();
            FieldHash = reader.ReadInt32();
            Value = Variant.Read(reader);
            Timestamp = reader.ReadInt64();
            Revision = reader.ReadUInt32();
        }

        public void OnDispatched()
        {
            using var _ = Profiler.Scope();

            if (MultiplayerSession.IsHost) return;

            if (!SyncBehaviourResolver.TryResolve(NetId, BehaviourId, out var behaviour))
                return;

            if (!OxySyncManager.TryAcceptSyncVar(NetId, BehaviourId, FieldHash, Revision))
                return;

            behaviour.RefreshSyncVars();
            int fieldCount = behaviour.SyncVarCount;
            for (int i = 0; i < fieldCount; i++)
            {
                var field = behaviour.GetSyncVar(i);
                if (field.Hash == FieldHash)
                {
                    var obj = VariantHelper.VariantToObject(Value, field.FieldType);
                    behaviour.ApplySyncVar(FieldHash, obj, Timestamp);
                    return;
                }
            }
        }

    }
}