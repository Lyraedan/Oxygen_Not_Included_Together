using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	public enum RocketFlightRequest
	{
		Launch = 1,         // the launch button; flag: the client's debug instant launch
		CancelLaunch = 2,   // the launch button while a launch is requested
		Destination = 3,    // ClusterDestinationSelector.SetDestination (cluster map, clear button)
		DestinationPad = 4, // RocketClusterDestinationSelector.SetDestinationPad (pad drop-down, "land here")
		Repeat = 5,         // RocketClusterDestinationSelector.Repeat (round trip button)
		CrewBoard = 6,      // SummonCrewSideScreen: call the crew to board / release it
		SelfDestruct = 7,   // SelfDestructButtonSideScreen, after its warning
		EnterTear = 8,      // TemporalTearSideScreen: the rocket flies into the open Temporal Tear
	}

	/// <summary>
	/// A client's flight clicks, run on the host. The state itself travels in <see cref="RocketSyncer"/>.
	/// </summary>
	internal static class RocketFlight
	{
		/// <summary>True while this client applies the host's state: the game methods it calls then are no requests.</summary>
		public static bool Applying { get; set; }

		/// <summary>True while a client's launch button runs: its launch and cancel calls become requests to the host.</summary>
		public static bool FromLaunchButton;

		/// <summary>A flight click on a client: the rocket's syncer takes it to the host.</summary>
		public static void Request(Clustercraft craft, RocketFlightRequest kind, AxialI hex = default, LaunchPad pad = null, bool flag = false)
		{
			if (craft == null || !craft.TryGetComponent<RocketSyncer>(out var syncer))
				return;
			int padNetId = pad != null ? pad.GetNetId() : 0;
			RocketLog.Info($"client: asks the host to {kind} rocket #{syncer.NetId} '{craft.Name}'"
				+ (kind == RocketFlightRequest.Destination ? $" to ({hex.q},{hex.r})" : "")
				+ (kind == RocketFlightRequest.DestinationPad ? $" to pad #{padNetId}" : "")
				+ (kind == RocketFlightRequest.Launch && flag ? " (debug)" : "")
				+ (kind == RocketFlightRequest.Repeat || kind == RocketFlightRequest.CrewBoard ? " " + flag : ""));
			syncer.RequestFlight(kind, hex, padNetId, flag);
		}

		public static void RunRequestOnHost(Clustercraft craft, RocketFlightRequest what, AxialI hex, int padNetId, bool flag)
		{
			var cmi = craft.ModuleInterface;
			var sel = cmi.GetClusterDestinationSelector();
			string rocket = $"rocket #{craft.GetNetId()} '{craft.Name}'";
			bool ran = true;
			switch (what)
			{
				case RocketFlightRequest.Launch:
					if (flag)
						ran = LaunchInstantlyOnHost(craft, rocket);
					else
						cmi.TriggerLaunch(false); // as the launch button
					break;
				case RocketFlightRequest.CancelLaunch:
					cmi.CancelLaunch();
					break;
				case RocketFlightRequest.Destination:
					if (sel == null || !ClusterGrid.Instance.IsValidCell(hex)
						|| (sel.requireAsteroidDestination && ClusterUtil.GetAsteroidWorldIdAtLocation(hex) == -1))
					{
						RocketLog.Warn($"host: a client asked for destination ({hex.q},{hex.r}) of {rocket}, which it cannot have here");
						return;
					}
					sel.SetDestination(hex);
					break;
				case RocketFlightRequest.DestinationPad:
					LaunchPad pad = null;
					if (padNetId != 0 && !NetworkIdentityRegistry.TryGetComponent(padNetId, out pad))
					{
						RocketLog.Warn($"host: a client asked for launch pad #{padNetId} of {rocket}, which is not here");
						return;
					}
					if (sel == null || (pad != null && !ClusterGrid.Instance.IsInRange(ClusterUtil.GetMyWorldLocation(pad), sel.GetDestination(), 1)))
					{
						RocketLog.Warn($"host: a client asked for launch pad #{padNetId}, which is not at the destination of {rocket}");
						return;
					}
					sel.SetDestinationPad(pad);
					break;
				case RocketFlightRequest.Repeat:
					if (sel == null)
						return;
					sel.Repeat = flag;
					break;
				case RocketFlightRequest.CrewBoard:
					var passengers = cmi.GetPassengerModule();
					if (passengers == null)
					{
						RocketLog.Warn($"host: a client asked to call the crew of {rocket}, which has no passenger module");
						return;
					}
					passengers.RequestCrewBoard(flag ? PassengerRocketModule.RequestCrewState.Request : PassengerRocketModule.RequestCrewState.Release);
					break;
				case RocketFlightRequest.SelfDestruct:
					// the button is there only for a rocket in space (SelfDestructButtonSideScreen.IsValidForTarget), and
					// CompleteSelfDestruct asserts it; the host's rocket may have started to land since the client clicked
					if (!cmi.HasTag(GameTags.RocketInSpace))
					{
						RocketLog.Info($"host: a client asked to self-destruct {rocket}, which is not in space here, request dropped");
						return;
					}
					cmi.Trigger((int)GameHashes.RocketSelfDestructRequested, null); // as the side screen does
					break;
				case RocketFlightRequest.EnterTear:
					var tearManager = ClusterManager.Instance != null ? ClusterManager.Instance.GetComponent<ClusterPOIManager>() : null;
					var tear = tearManager != null ? tearManager.GetTemporalTear() : null;
					if (tear == null)
					{
						RocketLog.Warn($"host: a client asked to fly {rocket} into the Temporal Tear, which is not here");
						return;
					}
					tear.ConsumeCraft(craft); // as the side screen does; the game checks the tear and the rocket itself
					break;
				default:
					RocketLog.Warn($"host: unknown rocket request {(int)what} from a client");
					return;
			}
			if (ran)
				RocketLog.Info($"host: ran a client's request to {what} {rocket}");
		}

		/// <summary>A client's debug launch: any client may ask; the host runs the game's debug launch for it.</summary>
		private static bool LaunchInstantlyOnHost(Clustercraft craft, string rocket)
		{
			if (craft.HasTag(GameTags.RocketNotOnGround) || craft.ModuleInterface.GetClusterDestinationSelector().IsAtDestination())
			{
				RocketLog.Warn($"host: a client's debug launch of {rocket} is not possible here (not on the ground or at its destination)");
				return false;
			}
			bool instantBefore = DebugHandler.InstantBuildMode;
			DebugHandler.InstantBuildMode = true;
			try
			{
				// as Clustercraft.RequestLaunch's debug branch, without its fall-through setting LaunchRequested again
				craft.Launch(false);
			}
			finally
			{
				DebugHandler.InstantBuildMode = instantBefore;
			}
			RocketLog.Info($"host: ran a client's debug launch of {rocket} as a cooperative cheat");
			return true;
		}

		// ------------------------------------------------------------------ control station restriction

		/// <summary>True while this client applies the host's restriction setting.</summary>
		public static bool ApplyingRestriction { get; private set; }

		/// <summary>The syncer of the rocket a control station stands in.</summary>
		private static RocketSyncer SyncerOf(RocketControlStation station)
		{
			var interior = station != null ? station.GetMyWorld() : null;
			return interior != null ? interior.GetComponent<RocketSyncer>() : null;
		}

		/// <summary>Prefix of RocketControlStation.RestrictWhenGrounded's setter: a client's click is a request.</summary>
		public static bool ClientMaySetRestriction(RocketControlStation station, bool value)
		{
			if (!MultiplayerSession.IsClient || ApplyingRestriction)
				return true;
			var syncer = SyncerOf(station);
			if (syncer == null)
				return true;
			RocketLog.Info($"client: asks the host to set the control station #{station.GetNetId()} restriction to {value}");
			syncer.RequestRestriction(station.GetNetId(), value);
			return false;
		}

		/// <summary>Postfix of the setter on the host: every client takes it.</summary>
		public static void OnHostRestrictionSet(RocketControlStation station, bool value)
		{
			if (!MultiplayerSession.IsHostInSession)
				return;
			SyncerOf(station)?.SendRestriction(station.GetNetId(), value);
		}

		public static void RunRestrictionOnHost(int stationNetId, bool restrict)
		{
			if (!NetworkIdentityRegistry.TryGetComponent<RocketControlStation>(stationNetId, out var station))
			{
				RocketLog.Warn($"host: a client asked for the restriction of control station #{stationNetId}, which is not here");
				return;
			}
			station.RestrictWhenGrounded = restrict;
		}

		public static void OnHostRestriction(int stationNetId, bool restrict)
		{
			if (!NetworkIdentityRegistry.TryGetComponent<RocketControlStation>(stationNetId, out var station))
			{
				RocketLog.Warn($"client: control station #{stationNetId} is not here, restriction {restrict} not applied");
				return;
			}
			if (station.RestrictWhenGrounded == restrict)
				return;
			ApplyingRestriction = true;
			try
			{
				station.RestrictWhenGrounded = restrict;
			}
			finally
			{
				ApplyingRestriction = false;
			}
			RocketLog.Info($"client: control station #{stationNetId} restriction {restrict} as on the host");
		}
	}
}
