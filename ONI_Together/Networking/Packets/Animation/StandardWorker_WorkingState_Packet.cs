using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Packets.Architecture;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Shared.Profiling;
using UnityEngine;
using static RancherChore;

namespace ONI_Together.Networking.Packets.Animation
{
	internal class StandardWorker_WorkingState_Packet : IPacket
	{
		public StandardWorker_WorkingState_Packet() { }

		public StandardWorker_WorkingState_Packet(StandardWorker worker, Workable workable, bool startedWorking)
		{
			using var _ = Profiler.Scope();

			WorkerNetId = worker.GetNetId();
			StartingToWork = startedWorking;
			if (startedWorking)
			{
				WorkableNetId = workable.GetNetId();
				WorkableType = workable.GetType().AssemblyQualifiedName;
				WorkableIndex = System.Array.IndexOf(workable.GetComponents(workable.GetType()), workable);
				WorkerPosition = worker.transform.GetPosition();
				TargetPoint = workable.GetTargetPoint();
				FacingLeft = worker.TryGetComponent(out Facing facing) && facing.GetFacing();
				NavType = worker.TryGetComponent(out Navigator navigator) && navigator.CurrentNavType != NavType.NumNavTypes ? navigator.CurrentNavType : NavType.Floor;
				Anims = (worker.smi as MultitoolController.Instance)?.anims;
			}
		}

		int WorkerNetId, WorkableNetId;
		string WorkableType;

		// Which of several workables of that type, a building often has more than one Storage (input, output, building material)
		// and only the one delivered to uses the multitool
		int WorkableIndex;
		bool StartingToWork;

		// Where the duplicant stands, faces and how it moves (floor, ladder, pole...) on the host when it starts working
		Vector3 WorkerPosition, TargetPoint;
		bool FacingLeft;
		NavType NavType = NavType.Floor;

		string[] Anims;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(WorkerNetId);
			writer.Write(StartingToWork);
			if (StartingToWork)
			{
				writer.Write(WorkableNetId);
				writer.Write(WorkableType);
				writer.Write(WorkableIndex);
				writer.Write(WorkerPosition);
				writer.Write(TargetPoint);
				writer.Write(FacingLeft);
				writer.Write((int)NavType);
				WriteAnims(writer, Anims);
			}
		}
		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			WorkerNetId = reader.ReadInt32();
			StartingToWork = reader.ReadBoolean();
			if (StartingToWork)
			{
				WorkableNetId = reader.ReadInt32();
				WorkableType = reader.ReadString();
				WorkableIndex = reader.ReadInt32();
				WorkerPosition = reader.ReadVector3();
				TargetPoint = reader.ReadVector3();
				FacingLeft = reader.ReadBoolean();
				NavType = (NavType)reader.ReadInt32();
				Anims = ReadAnims(reader);
			}
		}

		internal static void WriteAnims(BinaryWriter writer, string[] anims)
		{
			writer.Write(anims?.Length ?? 0);
			if (anims != null)
				foreach (var anim in anims)
					writer.Write(anim);
		}

		internal static string[] ReadAnims(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			if (count == 0)
				return null;
			var anims = new string[count];
			for (int i = 0; i < count; i++)
				anims[i] = reader.ReadString();
			return anims;
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			if (TryApply())
				return;

			if (StartingToWork && Game.Instance != null)
			{
				Game.Instance.StartCoroutine(RetryStartWork(Clone()));
			}
		}

		private bool TryApply(bool logFailure = false)
		{
			using var _ = Profiler.Scope();

			if (!NetworkIdentityRegistry.TryGetComponent<StandardWorker>(WorkerNetId, out var worker))
			{
				if (logFailure)
				{
					DebugConsole.LogWarning($"[StandardWorker_WorkingState_Packet] Could not find worker {WorkerNetId}");
				}
				return false;
			}

			GameObject workableGO = null;
			if (!StartingToWork)
			{
				// A multitool from MultiToolSyncPacket runs without StartWork, so an idle worker would keep showing it
				if (worker.state == StandardWorker.State.Idle && worker.smi is MultitoolController.Instance multitool)
				{
					multitool.StopSM("work stopped on the host");
					worker.smi = null;
				}
				worker.StopWork();
				return true;
			}

			if (!NetworkIdentityRegistry.TryGetComponent<Workable>(WorkableNetId, out var protoWorkable))
			{
				if (logFailure)
				{
					DebugConsole.LogWarning($"[StandardWorker_WorkingState_Packet] Could not resolve workable {WorkableNetId} for worker {worker.name}");
				}
				return false;
			}

			workableGO = protoWorkable.gameObject;

			var workableType = AccessTools.TypeByName(WorkableType);
			if (workableType == null)
			{
				if (logFailure)
				{
					DebugConsole.LogWarning("Could not find workable type " + WorkableType);
				}
				return false;
			}

			var candidates = workableGO.GetComponents(workableType);
			var targetWorkableCmp = candidates.Length == 0 ? null : candidates[Mathf.Clamp(WorkableIndex, 0, candidates.Length - 1)];
			if (targetWorkableCmp == null || targetWorkableCmp is not Workable workable)
			{
				if (logFailure)
				{
					DebugConsole.LogWarning("Could not find workable of type " + WorkableType + " on " + workableGO.GetProperName());
				}
				return false;
			}

			if (!worker.isSpawned || !workable.isSpawned)
			{
				if (logFailure)
				{
					DebugConsole.LogWarning($"[StandardWorker_WorkingState_Packet] Workable {WorkableType} for worker {worker.name} is not spawned yet");
				}
				return false;
			}

			if (workable is Diggable diggable && diggable.originalDigElement == null)
			{
				if (logFailure)
				{
					DebugConsole.LogWarning($"[StandardWorker_WorkingState_Packet] Diggable at cell {Grid.PosToCell(workableGO)} has no originalDigElement (OnSpawn has not run)");
				}
				return false;
			}

			try
			{
				if (!worker.state.Equals(StandardWorker.State.Idle))
				{
					worker.StopWork();
				}
				StartWorkAimed(worker, workable);
			}
			catch (System.Exception ex)
			{
				if (logFailure)
				{
					DebugConsole.LogWarning($"[StandardWorker_WorkingState_Packet] StartWork failed for {worker.name} on {workableGO.name}: {ex.GetType().Name}");
				}
				return false;
			}

			return true;
		}

		// The game picks the multitool's angle once, in StartWork, from where the duplicant stands at that moment.
		// On a client the duplicant is still interpolating towards the host's spot, so it would aim from the wrong place
		// for the whole job. The angle also depends on how it moves (from a ladder or pole it uses other animations),
		// which reaches the client later too. Aim from the host's position, facing and way of moving, then let the interpolation finish the walk.
		private void StartWorkAimed(StandardWorker worker, Workable workable) =>
			Aimed(worker, workable, WorkerPosition, TargetPoint, FacingLeft, NavType, Anims, () => worker.StartWork(new(workable)));

		// The angle comes from the way from the duplicant to the target. A target that moves, like an item on the floor,
		// can lie somewhere else on the client, so the duplicant is put where it has the host's way to the client's target.
		// Only for this one call and back before anything else runs: a plain transform write, not SetPosition, so no cell
		// change is reported and OxySyncEntityPositionHandler keeps driving the shown position as before.
		internal static void Aimed(StandardWorker worker, Workable workable, Vector3 hostWorker, Vector3 hostTarget, bool facingLeft, NavType navType, string[] hostAnims, System.Action start)
		{
			Transform transform = worker.transform;
			Vector3 shown = transform.position;
			if (worker.TryGetComponent(out Facing facing))
				facing.SetFacing(facingLeft);
			if (worker.TryGetComponent(out Navigator navigator))
				navigator.SetCurrentNavType(navType);
			transform.position = workable.GetTargetPoint() - hostTarget + hostWorker;
			ForcedAnims = hostAnims;
			try
			{
				start();
			}
			finally
			{
				ForcedAnims = null;
				transform.position = shown;
			}
		}

		internal static string[] ForcedAnims;

		[HarmonyPatch]
		static class MultitoolController_Instance_Patch
		{
			static System.Reflection.MethodBase TargetMethod() =>
				AccessTools.FirstConstructor(typeof(MultitoolController.Instance), c => c.GetParameters().Length > 0);

			static void Postfix(MultitoolController.Instance __instance)
			{
				if (ForcedAnims != null && __instance.anims != null && ForcedAnims.Length == __instance.anims.Length)
					__instance.anims = ForcedAnims;
			}
		}

		private StandardWorker_WorkingState_Packet Clone()
		{
			return new StandardWorker_WorkingState_Packet
			{
				WorkerNetId = WorkerNetId,
				WorkableNetId = WorkableNetId,
				WorkableType = WorkableType,
				WorkableIndex = WorkableIndex,
				StartingToWork = StartingToWork,
				WorkerPosition = WorkerPosition,
				TargetPoint = TargetPoint,
				FacingLeft = FacingLeft,
				NavType = NavType,
				Anims = Anims
			};
		}

		private static IEnumerator RetryStartWork(StandardWorker_WorkingState_Packet packet)
		{
			for (int attempt = 0; attempt < 10; attempt++)
			{
				yield return null;

				if (!MultiplayerSession.InActiveSession || MultiplayerSession.IsHost)
					yield break;

				if (packet.TryApply(logFailure: attempt == 9))
					yield break;
			}
		}
	}
}
