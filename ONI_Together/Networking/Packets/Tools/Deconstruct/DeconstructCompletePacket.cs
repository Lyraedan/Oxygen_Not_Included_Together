using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Tools.Deconstruct
{
	public class DeconstructCompletePacket : IPacket
	{
		public int Cell, ObjectLayer;
		// the object the host removed: rocket modules slide down into a freed cell, so the cell alone
		// can name another module
		public int NetId;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(Cell);
			writer.Write(ObjectLayer);
			writer.Write(NetId);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			Cell = reader.ReadInt32();
			ObjectLayer = reader.ReadInt32();
			NetId = reader.ReadInt32();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (!Grid.IsValidCell(Cell))
				return;

			GameObject go = Grid.Objects[Cell, ObjectLayer];
			if (go == null || !IsRemovedObject(go))
			{
				// the removed module stands in another cell here, or is gone already
				GameObject module = FindModuleByNetId();
				if (module == null)
				{
					if (go != null)
						DebugConsole.Log($"[DeconstructCompletePacket] cell {Cell} holds another rocket module, not the removed one - skipped");
					return;
				}
				go = module;
			}

			if (go.TryGetComponent<Deconstructable>(out var deconstructable))
			{
				if (!deconstructable.HasBeenDestroyed)
				{
					DebugConsole.Log($"[DeconstructCompletePacket] Removing deconstructed object at cell {Cell} on objectlayer {ObjectLayer} on client.");
					// Material drops are host authoritative. Running the full deconstruction
					// path again can access storage after cleanup (the coat rack crash).
					// marked as destroyed, the game's own module cleanup (ReorderableBuilding.RemoveModule)
					// drops nothing here
					deconstructable.destroyed = true;
					go.DeleteObject();
				}
			}
			else if (go.GetComponent<BuildingComplete>() != null || go.GetComponent<Constructable>() != null)
			{
				DebugConsole.Log($"[DeconstructCompletePacket] Removing destroyed building at cell {Cell} on objectlayer {ObjectLayer} on client.");
				go.DeleteObject();
			}
		}

		// Everything but a rocket module is named by its cell, as before.
		private bool IsRemovedObject(GameObject go)
		{
			if (NetId == 0 || go.GetComponent<ReorderableBuilding>() == null)
				return true;
			return !go.TryGetComponent<NetworkIdentity>(out var identity) || identity.NetId == 0 || identity.NetId == NetId;
		}

		private GameObject FindModuleByNetId()
		{
			if (NetId == 0 || !NetworkIdentityRegistry.Exists(NetId)
				|| !NetworkIdentityRegistry.TryGetGameObject(NetId, out var go))
				return null;
			return go.GetComponent<ReorderableBuilding>() != null ? go : null;
		}
	}
}
