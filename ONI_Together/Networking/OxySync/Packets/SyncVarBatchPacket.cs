using System.Collections.Generic;
using System.IO;
using ONI_Together.Misc;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.OxySync;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Packets
{
    public class SyncVarBatchPacket : IPacket
    {
        public int NetId;
        public int BehaviourId;
        public int Count;
        public int[] FieldHashes;
        public Variant[] Values;
        public uint[] Revisions;
        public long Timestamp;

        public SyncVarBatchPacket()
        {
            FieldHashes = System.Array.Empty<int>();
            Values = System.Array.Empty<Variant>();
            Revisions = System.Array.Empty<uint>();
        }

        public SyncVarBatchPacket(int netId, int behaviourId, List<(int Hash, Variant Value)> updates)
        {
            NetId = netId;
            BehaviourId = behaviourId;
            Count = updates.Count;
            FieldHashes = new int[updates.Count];
            Values = new Variant[updates.Count];
            Revisions = new uint[updates.Count];
            for (int i = 0; i < updates.Count; i++)
            {
                FieldHashes[i] = updates[i].Hash;
                Values[i] = updates[i].Value;
            }
        }

        public void Serialize(BinaryWriter writer)
        {
            writer.Write(NetId);
            writer.Write(BehaviourId);
            writer.Write(Timestamp);
            writer.Write(Count);
            for (int i = 0; i < Count; i++)
            {
                writer.Write(FieldHashes[i]);
                Values[i].Write(writer);
                writer.Write(Revisions[i]);
            }
        }

        public void Deserialize(BinaryReader reader)
        {
            NetId = reader.ReadInt32();
            BehaviourId = reader.ReadInt32();
            Timestamp = reader.ReadInt64();
            Count = reader.ReadInt32();
            FieldHashes = new int[Count];
            Values = new Variant[Count];
            Revisions = new uint[Count];
            for (int i = 0; i < Count; i++)
            {
                FieldHashes[i] = reader.ReadInt32();
                Values[i] = Variant.Read(reader);
                Revisions[i] = reader.ReadUInt32();
            }
        }

        public void OnDispatched()
        {
            using var _ = Profiler.Scope();

            if (MultiplayerSession.IsHost) return;

            if (!SyncBehaviourResolver.TryResolve(NetId, BehaviourId, out var behaviour))
                return;

            behaviour.RefreshSyncVars();
            int fieldCount = behaviour.SyncVarCount;
            for (int i = 0; i < Count; i++)
            {
                int hash = FieldHashes[i];
                if (!OxySyncManager.TryAcceptSyncVar(NetId, BehaviourId, hash, Revisions[i]))
                    continue;

                var val = Values[i];

                for (int j = 0; j < fieldCount; j++)
                {
                    var field = behaviour.GetSyncVar(j);
                    if (field.Hash == hash)
                    {
                        var obj = VariantHelper.VariantToObject(val, field.FieldType);
                        behaviour.ApplySyncVar(hash, obj, Timestamp);
                        break;
                    }
                }
            }
        }
    }
}