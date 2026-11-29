using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Klei;
using ONI_Together.DebugTools;
using ONI_Together.Misc;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.OxySync.Components;
using ONI_Together.Networking.Packets.Architecture;
using ONI_Together.Networking.Packets.World;
using ONI_Together.Scripts.Creatures;
using ONI_Together.Scripts.Duplicants;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.Transport.Relay
{
	public static class RelayLiveSwitch
	{
		private sealed class Critter
		{
			public Tag Prefab;
			public byte[] Data;
		}

		internal static bool Failed { get; private set; }

		internal static IEnumerator BecomeHost()
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var critters = new List<Critter>();
			Failed = false;

			foreach (MinionMultiplayerInitializer minion in UnityEngine.Object.FindObjectsByType<MinionMultiplayerInitializer>(FindObjectsSortMode.None))
				Guard(minion.name, () => MinionToHost(minion.gameObject));

			KSerialization.Manager.Clear();
			foreach (CreatureMultiplayerInitializer creature in UnityEngine.Object.FindObjectsByType<CreatureMultiplayerInitializer>(FindObjectsSortMode.None))
				Guard(creature.name, () =>
				{
					if (Take(creature.gameObject) is { } critter)
						critters.Add(critter);
				});

			byte[] directory = Directory();
			yield return null;
			KSerialization.Manager.DeserializeDirectory(new FastReader(directory));

			foreach (Critter critter in critters)
				Guard(critter.Prefab.Name, () => 
				{
					if (SaveLoadRoot.Load(critter.Prefab, new FastReader(critter.Data)) == null)
						throw new InvalidOperationException("the critter could not be loaded again");
				});

			DebugConsole.Log($"[RelayLive] Became the host with {critters.Count} critters in {watch.ElapsedMilliseconds} ms.");
		}

		internal static void BecomeClient()
		{
			using var _ = Profiler.Scope();

			var watch = System.Diagnostics.Stopwatch.StartNew();
			foreach (MinionMultiplayerInitializer minion in UnityEngine.Object.FindObjectsByType<MinionMultiplayerInitializer>(FindObjectsSortMode.None))
				Guard(minion.name, () => MinionToClient(minion.gameObject));
			foreach (CreatureMultiplayerInitializer creature in UnityEngine.Object.FindObjectsByType<CreatureMultiplayerInitializer>(FindObjectsSortMode.None))
				Guard(creature.name, () => creature.SwitchToClient());
			DebugConsole.Log($"[RelayLive] Became a client in {watch.ElapsedMilliseconds} ms.");
		}

		internal static void SendItems()
		{
			var packet = new LiveItemsPacket();
			var loose = new List<GameObject>();
			foreach (Pickupable item in LiveItemsPacket.Items())
			{
				packet.NetIds.Add(item.GetNetIdentity().NetId);
				if (item.storage == null && item.gameObject.activeInHierarchy)
					loose.Add(item.gameObject);
			}
			PacketSender.SendToAllClients(packet);
			foreach (GameObject item in loose)
				Guard(item.name, () => SpawnUtils.BroadcastResourceSpawn(item));
		}

		private static byte[] Directory()
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream))
				KSerialization.Manager.SerializeDirectory(writer);
			return stream.ToArray();
		}

		private static void Guard(string what, System.Action action)
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				Failed = true;
				DebugConsole.LogWarning($"[RelayLive] {what}: {ex}");
			}
		}

		private static void MinionToHost(GameObject go)
		{
			if (!go.TryGetComponent<KPrefabID>(out var id) || !id.HasTag(GameTags.BaseMinion))
				return;

			if (go.TryGetComponent<ClientReceiver_ChoreErrands>(out var errands))
				UnityEngine.Object.Destroy(errands);
			if (go.TryGetComponent<StandardWorker>(out var worker))
				worker.StopWork();
			id.RemoveTag(GameTags.PerformingWorkRequest);
			id.RemoveTag(GameTags.PreventChoreInterruption);
			SetEnabled(go, true);
			if (go.TryGetComponent<MinionBrain>(out var brain))
			{
				brain.Resume("RelayLive");
				brain.Reset("RelayLive");
			}

			if (go.TryGetComponent<Navigator>(out var navigator))
			{
				navigator.Stop(false, false);
				navigator.SetCurrentNavType(navigator.CurrentNavType);
			}

			if (go.TryGetComponent<DuplicantStateSender>(out var sender))
				sender.enabled = true;
			else
				go.AddOrGet<DuplicantStateSender>();
			go.AddOrGet<DuplicantChoreBroadcaster>().enabled = true;
			go.AddOrGet<StatusItemsSyncer>();
		}

		private static void MinionToClient(GameObject go)
		{
			if (!go.TryGetComponent<KPrefabID>(out var id) || !id.HasTag(GameTags.BaseMinion))
				return;

			if (go.TryGetComponent<ChoreDriver>(out var driver))
				driver.StopChore();
			if (go.TryGetComponent<Navigator>(out var navigator))
				navigator.Stop(false, false);
			SetEnabled(go, false);
			if (go.TryGetComponent<DuplicantStateSender>(out var sender))
				sender.enabled = false;
			go.AddOrGet<ClientReceiver_ChoreErrands>();
			go.AddOrGet<StatusItemsSyncer>().recieverType = StatusItemsSyncer.StatusRecieverType.DUPLICANT;
		}

		private static void SetEnabled(GameObject go, bool on)
		{
			if (go.TryGetComponent<Sensors>(out var sensors)) sensors.enabled = on;
			if (go.TryGetComponent<ChoreConsumer>(out var consumer)) consumer.enabled = on;
			if (go.TryGetComponent<ChoreDriver>(out var driver)) driver.enabled = on;
			if (go.TryGetComponent<MinionBrain>(out var brain)) brain.enabled = on;
		}

		private static Critter Take(GameObject go)
		{
			if (!go.TryGetComponent<KPrefabID>(out var id) || id.HasTag(GameTags.BaseMinion) || !go.TryGetComponent<CreatureBrain>(out _)
				|| id.HasTag(GameTags.Stored) || !go.TryGetComponent<SaveLoadRoot>(out var root))
				return null;

			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream))
				root.Save(writer);
			var critter = new Critter { Prefab = id.PrefabTag, Data = stream.ToArray() };
			Util.KDestroyGameObject(go);
			return critter;
		}
	}
}
