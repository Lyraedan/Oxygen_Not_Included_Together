using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using System.IO;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Packets.Animation
{
	// Shows the multitool of work a client does not mirror with StartWork, like picking things up from the floor:
	// StartWork on a Pickupable crashes on a client, which does not run the fetch chore.
	internal class MultiToolSyncPacket : IPacket
	{
		int WorkerNetId, WorkableNetId;
		string HitEffectPrefabId;
		HashedString Context;
		Vector3 WorkerPosition, TargetPoint;
		bool FacingLeft;
		NavType NavType = NavType.Floor;
		string[] Anims;

		public MultiToolSyncPacket() { }
		public MultiToolSyncPacket(StandardWorker worker, MultitoolController.Instance smi)
		{
			using var _ = Profiler.Scope();

			WorkerNetId = worker.GetNetId();
			WorkableNetId = smi.workable?.GetNetId() ?? 0;
			HitEffectPrefabId = smi.hitEffectPrefab != null ? smi.hitEffectPrefab.PrefabID().ToString() : string.Empty;
			Context = worker.GetComponent<AnimEventHandler>().context;
			WorkerPosition = worker.transform.GetPosition();
			TargetPoint = smi.workable != null ? smi.workable.GetTargetPoint() : WorkerPosition;
			FacingLeft = worker.TryGetComponent(out Facing facing) && facing.GetFacing();
			NavType = worker.TryGetComponent(out Navigator navigator) && navigator.CurrentNavType != NavType.NumNavTypes ? navigator.CurrentNavType : NavType.Floor;
			Anims = smi.anims;
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(WorkerNetId);
			writer.Write(WorkableNetId);
			writer.Write(HitEffectPrefabId);
			writer.Write(Context.hash);
			writer.Write(WorkerPosition);
			writer.Write(TargetPoint);
			writer.Write(FacingLeft);
			writer.Write((int)NavType);
			StandardWorker_WorkingState_Packet.WriteAnims(writer, Anims);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			WorkerNetId = reader.ReadInt32();
			WorkableNetId = reader.ReadInt32();
			HitEffectPrefabId = reader.ReadString();
			Context = new HashedString(reader.ReadInt32());
			WorkerPosition = reader.ReadVector3();
			TargetPoint = reader.ReadVector3();
			FacingLeft = reader.ReadBoolean();
			NavType = (NavType)reader.ReadInt32();
			Anims = StandardWorker_WorkingState_Packet.ReadAnims(reader);
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			if (!NetworkIdentityRegistry.TryGetComponent<StandardWorker>(WorkerNetId, out var worker))
				return;

			if (!NetworkIdentityRegistry.TryGetComponent<Workable>(WorkableNetId, out var workable))
			{
				int cell = Grid.PosToCell(TargetPoint);
				if (!Grid.IsValidCell(cell))
					return;
				GameObject item = Grid.Objects[cell, (int)ObjectLayer.Pickupables];
				GameObject building = Grid.Objects[cell, (int)ObjectLayer.Building];
				workable = item != null && item.TryGetComponent(out Pickupable pickupable) ? pickupable
					: building != null ? building.GetComponent<Workable>() : null;
				if (workable == null)
					return;
			}

			GameObject hitEffect = null;
			if (HitEffectPrefabId.Length > 0)
			{
				hitEffect = Assets.TryGetPrefab(HitEffectPrefabId);
				if (hitEffect == null)
				{
					DebugConsole.LogWarning("[MultiToolSyncPacket] " + HitEffectPrefabId + " was not found");
					return;
				}
			}

			worker.smi?.StopSM("multitool sync");
			StandardWorker_WorkingState_Packet.Aimed(worker, workable, WorkerPosition, TargetPoint, FacingLeft, NavType, Anims, () =>
			{
				worker.smi = new MultitoolController.Instance(workable, worker, Context, hitEffect);
				worker.smi.StartSM();
			});
		}
	}
}
