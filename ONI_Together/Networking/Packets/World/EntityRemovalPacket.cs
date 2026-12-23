using ONI_Together.Networking.OxySync.Components.Tools;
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

			var go = identity.gameObject;
			if (go == null)
				return;

			// Move-to placers also own the local "marked for move" state on the moved
			// object. Cancel through CancellableMove so Movable.ClearMove runs and the
			// vanilla OnCancel path destroys the placer, instead of bare destroying it.
			if (go.TryGetComponent<CancellableMove>(out var cancellableMove))
			{
				bool previous = MoveToLocationToolSyncer.IsApplyingRemoteMove;
				MoveToLocationToolSyncer.IsApplyingRemoteMove = true;
				try
				{
					cancellableMove.CancelAll();
				}
				finally
				{
					MoveToLocationToolSyncer.IsApplyingRemoteMove = previous;
				}
				return;
			}

			Util.KDestroyGameObject(go);
		}
	}
}
