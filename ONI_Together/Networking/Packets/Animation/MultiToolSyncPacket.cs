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
		NavType NavType = NavType.NumNavTypes;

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
			NavType = worker.TryGetComponent(out Navigator navigator) ? navigator.CurrentNavType : NavType.NumNavTypes;
		}

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(WorkerNetId);
			writer.Write(WorkableNetId);
			writer.Write(HitEffectPrefabId);
			writer.Write(Context.hash);
			writer.Write(WorkerPosition.x);
			writer.Write(WorkerPosition.y);
			writer.Write(WorkerPosition.z);
			writer.Write(TargetPoint.x);
			writer.Write(TargetPoint.y);
			writer.Write(TargetPoint.z);
			writer.Write(FacingLeft);
			writer.Write((int)NavType);
		}

		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			WorkerNetId = reader.ReadInt32();
			WorkableNetId = reader.ReadInt32();
			HitEffectPrefabId = reader.ReadString();
			Context = new HashedString(reader.ReadInt32());
			WorkerPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
			TargetPoint = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
			FacingLeft = reader.ReadBoolean();
			NavType = (NavType)reader.ReadInt32();
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			if (!NetworkIdentityRegistry.TryGetComponent<StandardWorker>(WorkerNetId, out var worker)
			|| !NetworkIdentityRegistry.TryGetComponent<Workable>(WorkableNetId, out var workable))
				return;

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
			StandardWorker_WorkingState_Packet.Aimed(worker, workable, WorkerPosition, TargetPoint, FacingLeft, NavType, () =>
			{
				worker.smi = new MultitoolController.Instance(workable, worker, Context, hitEffect);
				worker.smi.StartSM();
			});
		}
	}
}
