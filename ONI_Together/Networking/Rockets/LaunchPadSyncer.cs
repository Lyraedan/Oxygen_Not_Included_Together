using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using ONI_Together.Patches.World.Buildings;
using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// A launch pad's OxySync behaviour: a new rocket starts on the pad, before there is a rocket to carry
	/// the call, and the pad's name is the host's (each peer gives a new pad a random one).
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(150)]
	public class LaunchPadSyncer : NetworkBehaviour
	{
		[SyncVar(Hook = nameof(OnHostName), SendMode = (int)PacketSendMode.Reliable)]
		private string _name = "";

		private UserNameable nameable;
		private bool askedHost;

		public override void OnSpawn()
		{
			nameable = GetComponent<UserNameable>();
			// the identity first, so OxySync registers this behaviour under the pad's NetId
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
		}

		private void Update()
		{
			if (nameable == null || !inSession)
				return;
			if (isServer)
				_name = nameable.savedName;
			else if (!askedHost && GameClient.State == ClientState.InGame)
			{
				// a pad built during play: the host sent its name before this pad was here
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		private void OnHostName(string oldName, string newName)
		{
			if (nameable == null || string.IsNullOrEmpty(newName) || nameable.savedName == newName)
				return;
			UserNameablePatch.ApplyPacketName(nameable, newName);
			RocketLog.Detail($"client: pad {RocketLog.Describe(gameObject)} is '{newName}' as on the host");
		}

		// ---- new rocket: host -> clients ----

		public void SendNewRocket(RocketModuleOp op)
		{
			RocketLog.Info($"host sends {op}");
			CallClientRpc(nameof(RpcNewRocket), op.Def, op.Materials, op.Instant, op.NewNetId, op.CraftNetId, op.CraftName, op.GroupId);
		}

		[ClientRpc]
		private void RpcNewRocket(string def, string[] materials, bool instant, int newNetId, int craftNetId, string craftName, string groupId)
		{
			RocketModuleOps.ApplyOnClient(new RocketModuleOp
			{
				Kind = RocketModuleOpKind.NewRocket,
				TargetNetId = NetId,
				Def = def,
				Materials = materials,
				Instant = instant,
				NewNetId = newNetId,
				CraftNetId = craftNetId,
				CraftName = craftName,
				GroupId = groupId,
			}, gameObject);
		}

		// ---- new rocket: client -> host (the pad's side screen on a client) ----

		public void RequestNewRocket(string def, string[] materials, string facade)
		{
			CallCommand(nameof(CmdNewRocket), def, materials, facade);
		}

		[Command]
		private void CmdNewRocket(string def, string[] materials, string facade)
		{
			RocketModuleOps.RunRequestOnHost(RocketModuleOpKind.NewRocket, gameObject, def, materials, facade);
		}
	}
}
