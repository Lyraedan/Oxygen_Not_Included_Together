using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.World;
using System.Collections;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Scripts.Creatures
{
	internal class CreatureMultiplayerInitializer : KMonoBehaviour
	{
		[MyCmpGet] NetworkIdentity identity;
		[MyCmpGet] KPrefabID kpref;

		private bool HasInit = false;
		private bool _hostSpawned = false;

		public void MarkHostSpawned()
		{
			_hostSpawned = true;
		}

		public override void OnSpawn()
		{
			using var _ = Profiler.Scope();
			base.OnSpawn();

			if (CritterSpawnGuard.ShouldRejectLocalClientSpawn(_hostSpawned))
			{
				DebugConsole.LogWarning($"[CreatureMultiplayerInitializer] Rejected client-local spawn of '{gameObject.name}'; only the host may spawn critters.");
				Util.KDestroyGameObject(gameObject);
				return;
			}

			if (MultiplayerSession.InActiveSession)
			{
				FinalizeInit();
			}
			else
			{
				StartCoroutine(WaitForSessionAndInit());
			}
		}

		IEnumerator WaitForSessionAndInit()
		{
			yield return new WaitUntil((() => MultiplayerSession.InActiveSession));
			FinalizeInit();
		}

		void FinalizeInit()
		{
			using var _ = Profiler.Scope();
			if (HasInit) return;

			var go = gameObject;
			bool isCreature = kpref?.HasTag(GameTags.Creature) ?? false;
			bool isRover = go.GetComponent<RoverModifiers>() != null;
			bool hasBrain = go.GetComponent<CreatureBrain>() != null;
			bool isRemoteWorker = go.GetComponent<RemoteWorkerSM>() != null;
			if (!isCreature && !isRover && !hasBrain && !isRemoteWorker) return;
			if (kpref?.HasTag(GameTags.BaseMinion) ?? false) return;

			if (MultiplayerSession.IsClient)
			{
				InitializeClient(go);
			}
			else
			{
				InitializeHost(go);
			}

			HasInit = true;
		}

		void InitializeHost(GameObject go)
		{
			go.AddOrGet<StatusItemsSyncer>();

			if (MultiplayerSession.IsHostInSession && Game.Instance != null && Game.Instance.isSpawned && !GameServerHardSync.IsHardSyncInProgress && !SpawnPrefabPacket.ProcessingIncoming)
			{
				SpawnUtils.BroadcastSpawn(go, go.activeSelf);
			}
		}

		void InitializeClient(GameObject go)
		{
			if (go.TryGetComponent<CreatureBrain>(out var brain)) brain.enabled = false;
			if (go.TryGetComponent<Sensors>(out var sensors)) sensors.enabled = false;
			if (go.TryGetComponent<ChoreConsumer>(out var consumer)) consumer.enabled = false;
			if (go.TryGetComponent<ChoreDriver>(out var driver)) driver.enabled = false;
			if (go.TryGetComponent<Navigator>(out var nav)) nav.enabled = false;
			if (go.TryGetComponent<RemoteWorkerSM>(out var remoteWorker)) InitializeRemoteWorker(remoteWorker);

			var statusReceiver = go.AddOrGet<ClientReceiver_StatusItems>();
			statusReceiver.recieverType = ClientReceiver_StatusItems.StatusRecieverType.CREATURE;
		}

		// It has no brain to switch off. Its state machine does the thinking and would send it back into the dock.
		private static void InitializeRemoteWorker(RemoteWorkerSM worker)
		{
			worker.smi?.StopSM("The host controls it");
			if (worker.HomeDepot != null)
				return;
			int cell = Grid.PosToCell(worker);
			var building = Grid.IsValidCell(cell) ? Grid.Objects[cell, (int)ObjectLayer.Building] : null;
			if (building != null && building.TryGetComponent<RemoteWorkerDock>(out var dock) && dock.RemoteWorker == null)
			{
				worker.HomeDepot = dock;
				dock.RemoteWorker = worker;
			}
		}
	}
}
