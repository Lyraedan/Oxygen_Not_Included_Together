using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The interplanetary launcher's destination, radbolts and launch mass as the host has them. A client's starmap pick,
	/// Clear button and slider go to the host, which checks them as the game's UI does.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(140)]
	public class RailGunSyncer : NetworkBehaviour, ISim200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;
		private const int NoHex = int.MinValue;

		// the host's destination; a client takes it in its tick, once both have come
		[SyncVar(SendMode = Reliable)]
		private int _destR = NoHex, _destQ = NoHex;

		// -1 until the host's value comes: a client does not empty its radbolts to the default 0
		[SyncVar(SendMode = Reliable)]
		private float _particles = -1f;

		[SyncVar(Hook = nameof(OnHostLaunchMass), SendMode = Reliable)]
		private float _launchMass;

		[MyCmpGet] private RailGun gun;
		[MyCmpGet] private ClusterDestinationSelector selector;
		[MyCmpGet] private HighEnergyParticleStorage particles;
		private bool askedHost;

		/// <summary>True while this client takes the host's destination: SetDestination then is no request.</summary>
		public bool Applying { get; private set; }

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the launcher's NetId
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
		}

		public void Sim200ms(float dt)
		{
			if (!inSession)
				return;
			if (isServer)
			{
				var destination = selector.GetDestination();
				_destR = destination.r;
				_destQ = destination.q;
				_particles = particles.Particles;
				_launchMass = gun.launchMass;
				return;
			}
			// SyncVars go out when they change: a client that came in later (a join, a hard sync) asks once
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			FollowDestination();
			RocketModuleStorageSyncer.FollowParticles(particles, _particles);
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		private void FollowDestination()
		{
			if (_destR == NoHex || _destQ == NoHex)
				return;
			var destination = new AxialI(_destR, _destQ);
			if (selector.GetDestination() == destination)
				return;
			Applying = true;
			selector.SetDestination(destination);
			Applying = false;
		}

		/// <summary>A client's starmap pick or Clear button (ClusterDestinationSelector.SetDestination).</summary>
		public void RequestDestination(AxialI hex) => CallCommand(nameof(CmdSetDestination), hex.r, hex.q);

		[Command]
		private void CmdSetDestination(int r, int q)
		{
			// as ClusterMapScreen.SelectHex (a path from the launcher's world) and the Clear button (that world itself)
			var hex = new AxialI(r, q);
			var home = gameObject.GetMyWorldLocation();
			if (!ClusterGrid.Instance.IsValidCell(hex) || (hex != home && ClusterGrid.Instance.GetPath(home, hex, selector) == null))
			{
				RocketLog.Warn($"host: a client asked for destination ({hex.q},{hex.r}) of launcher #{NetId}, which it cannot have here");
				return;
			}
			selector.SetDestination(hex);
		}

		/// <summary>A client's launch mass (RailGunSideScreen).</summary>
		public void RequestLaunchMass(float mass) => CallCommand(nameof(CmdSetLaunchMass), mass);

		[Command]
		private void CmdSetLaunchMass(float mass)
		{
			if (float.IsNaN(mass))
				return;
			gun.launchMass = Mathf.Clamp(mass, gun.MinLaunchMass, gun.MaxLaunchMass);
			gun.Trigger((int)GameHashes.RailGunLaunchMassChanged);
		}

		private void OnHostLaunchMass(float oldValue, float newValue)
		{
			// as RailGunSideScreen sets it
			gun.launchMass = newValue;
			gun.Trigger((int)GameHashes.RailGunLaunchMassChanged);
		}
	}
}
