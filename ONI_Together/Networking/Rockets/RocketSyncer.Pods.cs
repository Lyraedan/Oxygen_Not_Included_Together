using ONI_Together.Networking.Components;
using Shared.OxySync.Attributes;
using System.Collections.Generic;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The escape pods of a habitat destroyed in space (WorldContainer.SpacePodAllDupes, from
	/// ClusterManager.DestoryRocketInteriorWorld when the door is cleaned up at the end of the frame). The host's pods
	/// are the ones: a client gets each pod's dupe, NetId, start and destination before the self-destruct itself and
	/// makes them then. The pods are not there on a client yet, so they come in one RPC on the rocket; after that
	/// each pod has its own <see cref="DupeLanderSyncer"/>.
	/// </summary>
	public partial class RocketSyncer
	{
		// host: the interior's dupes by instance id while the game puts them in pods (a stored dupe keeps it)
		private Dictionary<int, int> podding;
		private AxialI podSource;
		private SimHashes podElement;
		private bool selfDestructWaitsForPods;

		/// <summary>
		/// The host's rocket blew itself up (CraftModuleInterface.CompleteSelfDestruct). A habitat's interior is taken
		/// down when its door is cleaned up at the end of this frame: the clients get the pods first.
		/// </summary>
		public void HostSelfDestructed()
		{
			if (craft.ModuleInterface.GetInteriorWorld() != null)
				selfDestructWaitsForPods = true;
			else
				SendSelfDestructed();
		}

		/// <summary>The host's interior is about to put its dupes in pods.</summary>
		public void HostPodsBegin(WorldContainer interior, AxialI source, SimHashes element)
		{
			podding = new Dictionary<int, int>();
			podSource = source;
			podElement = element;
			foreach (var minion in global::Components.MinionIdentities.GetWorldItems(interior.id))
			{
				if (minion != null && minion.TryGetComponent<KPrefabID>(out var prefabId))
					podding[prefabId.InstanceID] = minion.GetNetId();
			}
		}

		/// <summary>The host's interior is down: its pods (if it was in space) go to the clients, then the self-destruct.</summary>
		public void HostInteriorDestroyed()
		{
			if (podding != null)
			{
				var pods = new List<int>();
				foreach (var storage in global::Components.MinionStorages.Items)
				{
					if (storage == null || !storage.TryGetComponent<DupeLanderSyncer>(out _))
						continue;
					foreach (var info in storage.GetStoredMinionInfo())
					{
						var stored = info.serializedMinion?.Get();
						if (stored == null || !podding.TryGetValue(stored.InstanceID, out int minionNetId))
							continue;
						// the pod spawns a frame later: its NetId is needed now
						storage.gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
						int podNetId = storage.GetNetId();
						var destination = storage.GetComponent<ClusterDestinationSelector>().GetDestination();
						pods.AddRange(new[] { minionNetId, podNetId, destination.r, destination.q });
						RocketLog.Info($"host: rocket #{NetId} '{craft.Name}' puts #{minionNetId} in pod #{podNetId}, {podSource} to {destination}");
					}
				}
				podding = null;
				if (pods.Count > 0)
					CallClientRpc(nameof(RpcPods), podSource.r, podSource.q, (int)podElement, pods.ToArray());
			}
			if (selfDestructWaitsForPods)
			{
				selfDestructWaitsForPods = false;
				SendSelfDestructed();
			}
		}

		/// <summary>
		/// The host's pods, four ints each (dupe NetId, pod NetId, destination r, q): WorldContainer.SpacePodAllDupes
		/// for each, with the host's pod NetId, start and destination. A dupe that is not in the interior here goes
		/// in too; one the host did not put in a pod stays. The interior makes no pods here (see EscapePodPatches).
		/// </summary>
		[ClientRpc]
		private void RpcPods(int sourceR, int sourceQ, int element, int[] pods)
		{
			var source = new AxialI(sourceR, sourceQ);
			for (int i = 0; i + 3 < pods.Length; i += 4)
			{
				int minionNetId = pods[i], podNetId = pods[i + 1];
				var destination = new AxialI(pods[i + 2], pods[i + 3]);
				if (!NetworkIdentityRegistry.TryGetComponent<MinionIdentity>(minionNetId, out var minion))
				{
					RocketLog.Warn($"client: rocket #{NetId} has no dupe #{minionNetId} here for the host's pod #{podNetId}");
					continue;
				}
				var pod = Util.KInstantiate(Assets.GetPrefab("EscapePod"), new Vector3(-1f, -1f, 0f));
				pod.GetComponent<PrimaryElement>().SetElement((SimHashes)element);
				pod.SetActive(true);
				pod.AddOrGet<NetworkIdentity>().OverrideNetId(podNetId);
				pod.GetComponent<MinionStorage>().SerializeMinion(minion.gameObject);
				var lander = pod.GetSMI<TravellingCargoLander.StatesInstance>();
				lander.StartSM();
				lander.Travel(source, destination);
				RocketLog.Info($"client: rocket #{NetId} '{craft.Name}' puts #{minionNetId} in pod #{podNetId}, {source} to {destination}, as on the host");
			}
		}
	}
}
