using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The orbital cargo module's buttons: the host drops the pods (<see cref="PayloadSyncer"/> brings them), so a
	/// client's Deploy and Auto-deploy go to the host, which checks them as the side screen does. Its cargo is
	/// RocketModuleStorageSyncer's, so the client's Deploy button is enabled when the host's would be.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(140)]
	public class OrbitalDeploySyncer : NetworkBehaviour, ISim1000ms
	{
		[SyncVar(Hook = nameof(OnHostAutoDeploy), SendMode = (int)PacketSendMode.Reliable)]
		private bool _autoDeploy;

		private bool askedHost;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the module's NetId (not 0, shared with others)
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
		}

		// made from the module's Def in KPrefabID.OnPrefabInit, before this behaviour is added (RocketModuleCluster.OnSpawn)
		private OrbitalDeployCargoModule.StatesInstance Module => gameObject.GetSMI<OrbitalDeployCargoModule.StatesInstance>();

		public void Sim1000ms(float dt)
		{
			if (!inSession)
				return;
			if (isServer)
			{
				_autoDeploy = Module.AutoDeploy;
				return;
			}
			// SyncVars go out when they change: a client that came in later (a join, a hard sync) asks once
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		public void RequestDeploy() => CallCommand(nameof(CmdDeploy));

		[Command]
		private void CmdDeploy()
		{
			var module = Module;
			if (!module.CanEmptyCargo())
			{
				RocketLog.Info($"host: orbital cargo module #{NetId} has nothing to deploy here, as a client asked");
				return;
			}
			RocketLog.Info($"host: orbital cargo module #{NetId} deploys, as a client asked");
			module.EmptyCargo();
		}

		public void RequestAutoDeploy(bool on) => CallCommand(nameof(CmdAutoDeploy), on);

		[Command]
		private void CmdAutoDeploy(bool on)
		{
			Module.AutoDeploy = on;
			_autoDeploy = on;
		}

		private void OnHostAutoDeploy(bool oldValue, bool newValue)
		{
			// the field: the setter on a client asks the host
			Module.autoDeploy = newValue;
		}
	}
}
