using System.IO;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Packets
{
	/// <summary>
	/// Client-to-host acknowledgement of applied SyncVar revisions. Several fields can be
	/// acknowledged in one packet; the host uses them to stop resending repaired values.
	/// </summary>
	public class SyncAckPacket : IPacket
	{
		public ulong SenderId;
		public int Count;
		public int[] NetIds;
		public int[] BehaviourIds;
		public int[] FieldHashes;
		public uint[] Revisions;

		public SyncAckPacket()
		{
			NetIds = System.Array.Empty<int>();
			BehaviourIds = System.Array.Empty<int>();
			FieldHashes = System.Array.Empty<int>();
			Revisions = System.Array.Empty<uint>();
		}

		public void Serialize(BinaryWriter writer)
		{
			writer.Write(SenderId);
			writer.Write(Count);
			for (int i = 0; i < Count; i++)
			{
				writer.Write(NetIds[i]);
				writer.Write(BehaviourIds[i]);
				writer.Write(FieldHashes[i]);
				writer.Write(Revisions[i]);
			}
		}

		public void Deserialize(BinaryReader reader)
		{
			SenderId = reader.ReadUInt64();
			Count = reader.ReadInt32();
			NetIds = new int[Count];
			BehaviourIds = new int[Count];
			FieldHashes = new int[Count];
			Revisions = new uint[Count];
			for (int i = 0; i < Count; i++)
			{
				NetIds[i] = reader.ReadInt32();
				BehaviourIds[i] = reader.ReadInt32();
				FieldHashes[i] = reader.ReadInt32();
				Revisions[i] = reader.ReadUInt32();
			}
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (!MultiplayerSession.IsHost) return;
			if (!MultiplayerSession.ConnectedPlayers.ContainsKey(SenderId)) return;

			OxySyncManager.RecordAcks(SenderId, this);
		}
	}
}
