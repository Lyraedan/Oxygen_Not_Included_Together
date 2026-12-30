using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// The OxySync behaviour of a lander that brings a dupe down (CargoDropperMinion): an escape pod (EscapePodConfig) or
	/// the Pioneer module's lander (PioneerLanderConfig). A client's dupe comes out when the host's does and gets the
	/// host's NetId before the host's packets about it come; until then a client's lander waits just above the ground.
	/// A habitat destroyed in space puts its dupes in pods, and a client makes the host's (see <see cref="RocketSyncer"/>,
	/// RpcPods); each peer picks a random landing cell for a pod, so the host's is a SyncVar. A Pioneer lander lands where
	/// its player put it (see <see cref="LanderDeploySyncer"/>).
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(150)]
	public class DupeLanderSyncer : NetworkBehaviour, ISim200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;
		private const float HoldOffset = 0.01f;

		[SyncVar(SendMode = Reliable)]
		private int _landCell = -1;

		// the NetId of the dupe the host took out, for a client that missed the RPC (a join, a hard sync)
		[SyncVar(SendMode = Reliable)]
		private int _released;

		/// <summary>The host's lander that is letting its dupe out (CargoDropperMinion.JettisonCargo), or null.</summary>
		public static DupeLanderSyncer Releasing;

		[MyCmpGet] private MinionStorage storage;
		private bool askedHost, releasingHere;
		private int releaseNetId;

		/// <summary>A client's lander lets its dupe out only when the host's does.</summary>
		public bool ClientMayRelease => releasingHere;

		private bool HoldsDupe => storage != null && storage.GetStoredMinionInfo().Count > 0;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the lander's NetId
			gameObject.AddOrGet<NetworkIdentity>().RegisterIdentity();
			base.OnSpawn();
			SyncInterval = 0.25f;
		}

		public void Sim200ms(float dt)
		{
			if (!inSession || isServer)
				return;
			// a Pioneer lander in its module waits for its deploy (LanderDeploySyncer)
			if (GameClient.State != ClientState.InGame || gameObject.HasTag(GameTags.Stored))
				return;
			// SyncVars go out when they change: a lander that appears here later (a join, a hard sync) asks for them once
			if (!askedHost)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
				return;
			}
			// the host's dupe is out and this lander still holds its copy: it missed the RPC, or got its dupe only later
			// (a client that came in while the host's dupe walked to its Pioneer lander)
			if (_released != 0 && _landCell >= 0 && HoldsDupe)
				Release(_released);
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		/// <summary>
		/// Every tick of a pod's landing (TravellingCargoLander.StatesInstance.LandingUpdate). StartLand picks a random
		/// cell on each peer: the host's is the one. A client's pod that still holds its dupe does not touch down.
		/// </summary>
		public void OnLandingTick(TravellingCargoLander.StatesInstance pod)
		{
			if (isServer)
			{
				_landCell = Grid.PosToCell(gameObject);
				return;
			}
			FollowLanding(pod);
			if (pod.flightAnimOffset < HoldOffset && HoldsDupe)
			{
				pod.flightAnimOffset = HoldOffset;
				pod.ResetAnimPosition();
			}
		}

		/// <summary>
		/// Every tick of a Pioneer lander's landing (CargoLander.StatesInstance.LandingUpdate), on the cell its player
		/// chose. A client's lander that still holds its dupe does not touch down.
		/// </summary>
		public void OnLandingTick(CargoLander.StatesInstance lander)
		{
			if (isServer || lander.flightAnimOffset >= HoldOffset || !HoldsDupe)
				return;
			lander.flightAnimOffset = HoldOffset;
			lander.ResetAnimPosition();
		}

		private void FollowLanding(TravellingCargoLander.StatesInstance pod)
		{
			if (_landCell < 0 || Grid.PosToCell(gameObject) == _landCell)
				return;
			transform.SetPosition(Grid.CellToPosCBC(_landCell, pod.animController.sceneLayer));
			RocketLog.Detail($"client: pod #{NetId} lands at the host's cell {_landCell}");
		}

		/// <summary>
		/// The host's lander lets its dupe out (MinionStorage.CopyMinion, called by CargoDropperMinion.JettisonCargo):
		/// the new dupe exists and its state is about to be copied in, which sends packets about it.
		/// </summary>
		public void HostReleases(MinionIdentity minion)
		{
			int minionNetId = minion.GetNetId(), cell = Grid.PosToCell(gameObject);
			_released = minionNetId;
			_landCell = cell;
			RocketLog.Info($"host: lander {name} #{NetId} lets out {minion.name} #{minionNetId} at cell {cell}");
			CallClientRpc(nameof(RpcReleased), minionNetId, cell);
		}

		[ClientRpc]
		private void RpcReleased(int minionNetId, int landCell)
		{
			_landCell = landCell;
			Release(minionNetId);
		}

		/// <summary>A client's lander lets its dupe out (MinionStorage.CopyMinion): it takes the host's NetId before its state is copied in.</summary>
		public void ClientReleases(MinionIdentity minion) => minion.gameObject.AddOrGet<NetworkIdentity>().OverrideNetId(releaseNetId);

		private void Release(int minionNetId)
		{
			var dropper = gameObject.GetSMI<CargoDropperMinion.StatesInstance>();
			if (!HoldsDupe || dropper == null)
				return;
			CatchUp();
			releasingHere = true;
			releaseNetId = minionNetId;
			try
			{
				dropper.JettisonCargo();
			}
			finally
			{
				releasingHere = false;
				releaseNetId = 0;
			}
			var minion = dropper.escapingMinion;
			if (minion == null || minion.GetNetId() != minionNetId)
			{
				RocketLog.Warn($"client: lander {name} #{NetId} let out no dupe as the host's #{minionNetId}");
				return;
			}
			RocketLog.Info($"client: lander {name} #{NetId} lets out {minion.name} as #{minionNetId} at cell {Grid.PosToCell(gameObject)}, as on the host");
		}

		/// <summary>A lander that is behind the host's when the host's lets its dupe out lands now (a pod on the host's cell).</summary>
		private void CatchUp()
		{
			var pod = gameObject.GetSMI<TravellingCargoLander.StatesInstance>();
			if (pod != null)
			{
				if (pod.IsInsideState(pod.sm.travel))
				{
					// at its destination, as ClusterTraveler puts it on arrival (which starts the landing); then the landing
					GetComponent<ClusterGridEntity>().Location = GetComponent<ClusterDestinationSelector>().GetDestination();
					if (pod.IsInsideState(pod.sm.travel))
						pod.GoTo(pod.sm.travel.transferWorlds);
				}
				if (pod.IsInsideState(pod.sm.landing.landing))
				{
					FollowLanding(pod);
					pod.flightAnimOffset = 0f; // touches down on its next tick
				}
			}
			var lander = gameObject.GetSMI<CargoLander.StatesInstance>();
			if (lander != null && lander.IsInsideState(lander.sm.landing))
				lander.flightAnimOffset = 0f; // touches down on its next tick
		}
	}
}
