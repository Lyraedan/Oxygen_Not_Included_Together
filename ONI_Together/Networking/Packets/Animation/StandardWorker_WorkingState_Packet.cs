using HarmonyLib;
using ONI_Together.DebugTools;
using ONI_Together.Networking.Components;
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
			TimeStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
			if (startedWorking)
			{
				WorkableNetId = workable.GetNetId();
				WorkableType = workable.GetType().AssemblyQualifiedName;
			}
		}

		int WorkerNetId, WorkableNetId;
		string WorkableType;
		bool StartingToWork;
		long TimeStamp;

		public void Serialize(BinaryWriter writer)
		{
			using var _ = Profiler.Scope();

			writer.Write(WorkerNetId);
			writer.Write(StartingToWork);
			writer.Write(TimeStamp);
			if (StartingToWork)
			{
				writer.Write(WorkableNetId);
				writer.Write(WorkableType);
			}
		}
		public void Deserialize(BinaryReader reader)
		{
			using var _ = Profiler.Scope();

			WorkerNetId = reader.ReadInt32();
			StartingToWork = reader.ReadBoolean();
			TimeStamp = reader.ReadInt64();
			if (StartingToWork)
			{
				WorkableNetId = reader.ReadInt32();
				WorkableType = reader.ReadString();
			}
		}

		public void OnDispatched()
		{
			using var _ = Profiler.Scope();

			if (MultiplayerSession.IsHost)
				return;

			NetworkIdentityRegistry.TryGetComponent<Shared.OxySync.NetworkTransform>(WorkerNetId, out var clock);
			ClientPlayback.Run(WorkerNetId, TimeStamp, clock, Dispatch);
		}

		private void Dispatch()
		{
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

			var targetWorkableCmp = workableGO.GetComponent(workableType);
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
				worker.StartWork(new(workable));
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

		private StandardWorker_WorkingState_Packet Clone()
		{
			return new StandardWorker_WorkingState_Packet
			{
				WorkerNetId = WorkerNetId,
				WorkableNetId = WorkableNetId,
				WorkableType = WorkableType,
				StartingToWork = StartingToWork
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
