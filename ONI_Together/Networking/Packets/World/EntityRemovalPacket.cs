using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.World
{
	/// <summary>
	/// Host -> clients: destroy a networked entity by NetId.
	/// Used for removals that are not tied to a pickup, such as a creature dying.
	/// </summary>
	public class EntityRemovalPacket : IPacket
	{
		public int NetId;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();
			writer.Write(NetId);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();
			NetId = reader.ReadInt32();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost || NetId == 0)
				return;

			if (!NetworkIdentityRegistry.TryGet(NetId, out var identity) || identity == null)
				return;

			Util.KDestroyGameObject(identity.gameObject);
		}
	}
}
