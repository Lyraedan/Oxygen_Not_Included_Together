using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// One rocket's OxySync behaviour, on the Clustercraft (ClustercraftConfig.CreatePrefab). The host sends
	/// what it does with the rocket's modules and its flight state; a client sends its side-screen clicks.
	/// A rocket is in every player's interest: it is seen from the starmap and flies between asteroids.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(240)]
	public partial class RocketSyncer : NetworkBehaviour
	{
		private Clustercraft craft;
		private bool askedHost;

		/// <summary>The syncer of the rocket this module (built or under construction) belongs to.</summary>
		public static RocketSyncer Of(Component module)
		{
			if (module == null || !module.TryGetComponent<RocketModuleCluster>(out var cluster) || cluster.CraftInterface == null)
				return null;
			return cluster.CraftInterface.GetComponent<RocketSyncer>();
		}

		public override void OnSpawn()
		{
			craft = GetComponent<Clustercraft>();
			// the identity first, so OxySync registers this behaviour under the rocket's NetId
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
			SyncInterval = 0.25f;
		}

		/// <summary>
		/// A rocket made this frame: KMonoBehaviour spawns it in Start, a frame later, and until then OxySync
		/// knows no behaviour on it. The next call for this rocket can leave (or come in) this very frame.
		/// </summary>
		public static void SpawnNow(CraftModuleInterface newRocket)
		{
			if (newRocket != null && newRocket.TryGetComponent<RocketSyncer>(out var syncer))
				syncer.Spawn();
		}

		private void Update()
		{
			if (craft == null || !inSession)
				return;
			if (isServer)
			{
				CaptureInterior(); // every frame: a client's habitat door waits for these
				HostCapture();
				return;
			}
			// SyncVars go out when they change: a rocket that appears here later (a join, a hard sync, a new
			// rocket) asks for them once
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			ClientFollow();
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		// ---- modules: host -> clients ----

		public void SendModuleOp(RocketModuleOp op)
		{
			RocketLog.Info($"host sends {op}");
			CallClientRpc(nameof(RpcModuleOp), (int)op.Kind, op.TargetNetId, op.Def, op.Materials, op.Instant, op.NewNetId, op.GroupId);
		}

		[ClientRpc]
		private void RpcModuleOp(int kind, int targetNetId, string def, string[] materials, bool instant, int newNetId, string groupId)
		{
			var op = new RocketModuleOp
			{
				Kind = (RocketModuleOpKind)kind,
				TargetNetId = targetNetId,
				Def = def,
				Materials = materials,
				Instant = instant,
				NewNetId = newNetId,
				GroupId = groupId,
			};
			if (NetworkIdentityRegistry.TryGetGameObject(targetNetId, out var target))
				RocketModuleOps.ApplyOnClient(op, target);
			else
				RocketLog.Warn($"client: {op.Kind} target #{targetNetId} not found here, skipped (this client is out of step until a hard sync)");
		}

		/// <summary>A module finished from its ghost.</summary>
		public void SendModuleBuilt(int cell, string prefabId, int netId, string groupId, string[] materials, float temperature, string facade)
		{
			CallClientRpc(nameof(RpcModuleBuilt), cell, prefabId, netId, groupId, materials, temperature, facade);
		}

		[ClientRpc]
		private void RpcModuleBuilt(int cell, string prefabId, int netId, string groupId, string[] materials, float temperature, string facade)
		{
			RocketModuleOps.ApplyModuleBuilt(craft, new RocketModuleBuilt
			{
				Cell = cell,
				Def = prefabId,
				NetId = netId,
				GroupId = groupId,
				Materials = materials,
				Temperature = temperature,
				Facade = facade,
			});
		}

		/// <summary>A module that is gone on the host: deconstructed, melted, deleted.</summary>
		public void SendModuleRemoved(int netId) => CallClientRpc(nameof(RpcModuleRemoved), netId);

		[ClientRpc]
		private void RpcModuleRemoved(int netId) => RocketModuleOps.ApplyModuleRemoved(netId);

		/// <summary>Deconstruct, cancel deconstruct, cancel build: the host's goes to the clients, a client's to the host.</summary>
		public void SendModuleOrder(int netId, RocketModuleOrder order)
		{
			if (isServer)
				CallClientRpc(nameof(RpcModuleOrder), netId, (int)order);
			else
				CallCommand(nameof(CmdModuleOrder), netId, (int)order);
		}

		[ClientRpc]
		private void RpcModuleOrder(int netId, int order) => RocketModuleOps.ApplyModuleOrder(netId, (RocketModuleOrder)order);

		[Command]
		private void CmdModuleOrder(int netId, int order) => RocketModuleOps.ApplyModuleOrder(netId, (RocketModuleOrder)order);

		// ---- modules: client -> host (the rocket side screens on a client) ----

		public void RequestModuleOp(RocketModuleOpKind kind, int targetNetId, string def, string[] materials, string facade)
		{
			CallCommand(nameof(CmdModuleOp), (int)kind, targetNetId, def, materials, facade);
		}

		[Command]
		private void CmdModuleOp(int kind, int targetNetId, string def, string[] materials, string facade)
		{
			if (NetworkIdentityRegistry.TryGetGameObject(targetNetId, out var target) && Of(target.transform) == this)
				RocketModuleOps.RunRequestOnHost((RocketModuleOpKind)kind, target, def, materials, facade);
			else
				RocketLog.Warn($"host: a client asked {(RocketModuleOpKind)kind} on #{targetNetId}, which is not a module of rocket #{NetId}; request dropped");
		}
	}
}
