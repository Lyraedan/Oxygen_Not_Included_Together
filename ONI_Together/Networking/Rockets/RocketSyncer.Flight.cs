using Shared.OxySync.Attributes;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// Rocket flight. The host flies the rocket as the game does and keeps its state in the SyncVars below.
	/// A client decides nothing about a flight (those game methods are blocked there, see RocketFlightPatches):
	/// it takes the host's fields, makes the same launch and landing steps, then burns fuel as many times as
	/// the host did. Its clicks (launch, destination, pad, round trip) go to the host as Commands.
	/// </summary>
	public partial class RocketSyncer
	{
		private const int Reliable = (int)PacketSendMode.Reliable;
		private const int NoCrew = 255;
		private const float CaptureInterval = 0.25f;
		private const float RetryInterval = 1f;
		private const float RetryWarnAfter = 30f;
		private const float RetryGiveUpAfter = 120f;
		private const int MaxBurnsAtOnce = 20;

		// Reliable: these change rarely, and a lost value would not be sent again.
		// _padNetId: CurrentPad on the ground and while landing. _crewRequest: PassengerRocketModule.RequestCrewState.
		// _phaseSeq, _burnCount: RocketCounters.
		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private int _status, _locationQ, _locationR, _padNetId, _destinationQ, _destinationR, _prevDestinationQ, _prevDestinationR,
			_prevPadNetId, _crewRequest = NoCrew, _phaseSeq, _burnCount;

		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private bool _launchRequested, _repeat, _harvesting;

		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private float _speed, _movePotential, _buff;

		/// <summary>RocketClusterDestinationSelector.m_launchPad as (world id, launch pad NetId) pairs.</summary>
		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private int[] _pads = new int[0];

		// host
		private float nextCapture;
		private bool captured;

		// client
		private bool hostStateChanged, hasHostState;
		private float waitingSince = -1f, nextRetry;
		private string waitingReason;
		private bool waitingWarned;
		private readonly HashSet<string> warnedOnce = new();

		private Clustercraft.CraftStatus HostStatus => (Clustercraft.CraftStatus)_status;
		private AxialI HostLocation => new AxialI(_locationR, _locationQ);
		private bool HostUp => IsUp(HostStatus);

		private static bool IsUp(Clustercraft.CraftStatus status)
			=> status == Clustercraft.CraftStatus.Launching || status == Clustercraft.CraftStatus.InFlight;

		private static string Hex(AxialI a) => $"({a.q},{a.r})";

		/// <summary>Speed getter on a client: the host's speed, so the progress bar moves as there.</summary>
		public static bool TryHostSpeed(Clustercraft craft, out float speed)
		{
			speed = 0f;
			if (!craft.TryGetComponent<RocketSyncer>(out var syncer) || !syncer.hasHostState)
				return false;
			speed = syncer._speed;
			return true;
		}

		// ------------------------------------------------------------------ host

		private void HostCapture()
		{
			float now = Time.unscaledTime;
			if (now < nextCapture)
				return;
			nextCapture = now + CaptureInterval;
			var cmi = craft.ModuleInterface;
			if (cmi == null)
				return;

			var status = craft.Status;
			var location = craft.Location;
			// the progress inside a hex changes all the time: it goes out with a new hex only
			if (!captured || location.q != _locationQ || location.r != _locationR)
				_movePotential = craft.m_clusterTraveler != null ? craft.m_clusterTraveler.m_movePotential : 0f;
			_status = (int)status;
			_locationQ = location.q;
			_locationR = location.r;
			_launchRequested = craft.LaunchRequested;
			_speed = craft.Speed;
			_padNetId = NetIdOf(status == Clustercraft.CraftStatus.Grounded || status == Clustercraft.CraftStatus.Landing ? cmi.CurrentPad : null);
			// the buff counts down: only its start, a refill and its end
			float buff = craft.controlStationBuffTimeRemaining;
			if ((buff > 0f) != (_buff > 0f) || buff > _buff + 1f)
				_buff = buff;
			var passengers = cmi.GetPassengerModule();
			_crewRequest = passengers != null ? (int)passengers.PassengersRequested : NoCrew;
			if (TryGetComponent<RocketCounters>(out var counters))
			{
				_phaseSeq = counters.PhaseSeq;
				_burnCount = counters.BurnCount;
			}
			var sel = cmi.GetClusterDestinationSelector();
			if (sel != null)
			{
				var destination = sel.GetDestination();
				_destinationQ = destination.q;
				_destinationR = destination.r;
				_repeat = sel.Repeat;
				var pads = Pads(sel);
				if (!pads.SequenceEqual(_pads))
					_pads = pads;
				_prevDestinationQ = sel.m_prevDestination.q;
				_prevDestinationR = sel.m_prevDestination.r;
				_prevPadNetId = NetIdOf(sel.m_prevLaunchPad?.Get());
				_harvesting = sel.isHarvesting;
			}
			captured = true;
		}

		private static int[] Pads(RocketClusterDestinationSelector sel)
		{
			var pads = new List<int>();
			if (sel.m_launchPad != null)
			{
				foreach (var kv in sel.m_launchPad.OrderBy(p => p.Key))
				{
					var pad = kv.Value?.Get();
					if (pad == null)
						continue;
					pads.Add(kv.Key);
					pads.Add(pad.GetNetId());
				}
			}
			return pads.ToArray();
		}

		private static int NetIdOf(MonoBehaviour c) => c != null ? c.GetNetId() : 0;

		// ------------------------------------------------------------------ client

		private void OnHostState(object oldValue, object newValue) => hostStateChanged = true;

		private void ClientFollow()
		{
			float now = Time.unscaledTime;
			bool doorAsked = interiorWake && hasHostState;
			if (hostStateChanged)
			{
				hostStateChanged = false;
				hasHostState = true;
			}
			else if (!doorAsked && (waitingSince < 0f || now < nextRetry))
				return;
			interiorWake = false;
			// a door without its interior is a state the game's screens do not expect: looked at more often
			bool doorWaits = interiorAsked && now - interiorAskedAt < InteriorWaitForNew;
			nextRetry = now + (doorWaits ? InteriorRetryInterval : RetryInterval);

			string why = Follow();
			if (why == null)
			{
				if (waitingSince >= 0f)
					RocketLog.Info($"client: rocket #{NetId} follows the host again after {now - waitingSince:0.0} s");
				waitingSince = -1f;
				return;
			}
			if (waitingSince < 0f)
			{
				waitingSince = now;
				waitingWarned = false;
				RocketLog.Info($"client: rocket #{NetId} waits to follow the host: {why}");
			}
			waitingReason = why;
			float age = now - waitingSince;
			if (age > RetryGiveUpAfter)
			{
				waitingSince = -1f;
				RocketLog.Warn($"client: rocket #{NetId} stops trying to follow the host after {age:0} s ({waitingReason}); a hard sync puts it right");
			}
			else if (age > RetryWarnAfter && !waitingWarned)
			{
				waitingWarned = true;
				RocketLog.Warn($"client: rocket #{NetId} still cannot follow the host after {age:0} s: {waitingReason}");
			}
		}

		/// <summary>Brings this client's rocket to the host's state. Null: done; otherwise why a step has to wait.</summary>
		private string Follow()
		{
			string why = null;
			RocketFlight.Applying = true;
			try
			{
				ApplyFields();
				string interior = FollowInterior();
				if (Steps(ref why))
				{
					FollowLocation();
					CatchUpBurns();
				}
				why ??= interior;
			}
			catch (System.Exception e)
			{
				why = null; // a step that throws would throw again
				RocketLog.Warn($"client: rocket #{NetId} ({HostStatus}, phase {_phaseSeq}) threw: {e}");
			}
			finally
			{
				RocketFlight.Applying = false;
			}
			return why;
		}

		private void ApplyFields()
		{
			var cmi = craft.ModuleInterface;
			var sel = cmi.GetClusterDestinationSelector();
			if (sel != null)
			{
				var destination = new AxialI(_destinationR, _destinationQ);
				bool destChanged = sel.m_destination != destination;
				sel.m_destination = destination;
				bool padsChanged = SetPads(sel);
				sel.m_repeat = _repeat;
				sel.m_prevDestination = new AxialI(_prevDestinationR, _prevDestinationQ);
				sel.m_prevLaunchPad ??= new Ref<LaunchPad>();
				sel.m_prevLaunchPad.Set(FindPad(_prevPadNetId));
				sel.isHarvesting = _harvesting;
				if (destChanged || padsChanged)
				{
					// path line, traveler, robo-pilot data banks and the status read it from this event
					cmi.TriggerEventOnCraftAndRocket(GameHashes.ClusterDestinationChanged, null);
					RocketLog.Info($"client: rocket #{NetId} destination {Hex(destination)}{(padsChanged ? ", pads " + string.Join(" ", _pads) : "")}");
				}
			}
			if (craft.LaunchRequested != _launchRequested)
				craft.LaunchRequested = _launchRequested; // the setter tells the side screen and the status
			var passengers = cmi.GetPassengerModule();
			if (passengers != null && _crewRequest != NoCrew && (int)passengers.passengersRequested != _crewRequest)
			{
				passengers.passengersRequested = (PassengerRocketModule.RequestCrewState)_crewRequest; // its orders are the host's (RefreshOrders is blocked here)
				RocketLog.Info($"client: rocket #{NetId} crew call {passengers.passengersRequested}");
			}
			craft.controlStationBuffTimeRemaining = _buff;
			var traveler = craft.m_clusterTraveler;
			if (traveler != null && craft.Location == HostLocation)
				traveler.m_movePotential = _movePotential;
		}

		private bool SetPads(RocketClusterDestinationSelector sel)
		{
			var want = new Dictionary<int, LaunchPad>();
			for (int i = 0; i + 1 < _pads.Length; i += 2)
			{
				var pad = FindPad(_pads[i + 1]);
				if (pad != null)
					want[_pads[i]] = pad;
				else
					WarnOnce($"pad:{_pads[i + 1]}", $"client: launch pad #{_pads[i + 1]} of rocket #{NetId} is not here");
			}
			sel.m_launchPad ??= new Dictionary<int, Ref<LaunchPad>>();
			bool same = sel.m_launchPad.Count == want.Count
				&& want.All(kv => sel.m_launchPad.TryGetValue(kv.Key, out var r) && r != null && r.Get() == kv.Value);
			if (same)
				return false;
			sel.m_launchPad.Clear();
			foreach (var kv in want)
				sel.m_launchPad[kv.Key] = new Ref<LaunchPad>(kv.Value);
			return true;
		}

		/// <summary>
		/// The launch and landing steps that bring this client's rocket into the host's phase. PhaseSeq
		/// says whether the host is ahead; which steps are due follows from the two statuses, so a rocket
		/// from an old save (counters at 0 while in flight) is handled too. Missed whole trips are not
		/// replayed: the rocket goes the shortest way into the host's phase.
		/// </summary>
		private bool Steps(ref string why)
		{
			if (!TryGetComponent<RocketCounters>(out var counters) || counters.PhaseSeq >= _phaseSeq)
				return true;
			bool clientUp = IsUp(craft.Status);
			int from = counters.PhaseSeq;
			if (!clientUp && HostUp)
			{
				if (!Launch(ref why))
					return false;
			}
			else if (clientUp && !HostUp)
			{
				if (!Land(ref why))
					return false;
			}
			else if (!clientUp)
			{
				// both on the ground: the host flew somewhere since
				if (NetIdOf(craft.ModuleInterface.CurrentPad) != _padNetId)
				{
					if (!Launch(ref why))
						return false;
					if (!Land(ref why))
					{
						counters.PhaseSeq = from + 1; // launched: the landing waits
						return false;
					}
				}
			}
			// both in the air: the host landed and launched again, nothing to do here
			int skipped = _phaseSeq - counters.PhaseSeq;
			if (skipped != 0)
				RocketLog.Warn($"client: rocket #{NetId} was {_phaseSeq - from} steps behind the host and made {counters.PhaseSeq - from}; it skips the other {skipped}");
			counters.PhaseSeq = _phaseSeq;
			return true;
		}

		private bool Launch(ref string why)
		{
			var cmi = craft.ModuleInterface;
			if (!StateMachines(out var sms, ref why) || !DoorsPaired(ref why))
				return false;
			if (craft.Status == Clustercraft.CraftStatus.Landing)
				Touchdown(sms); // the host's landing has ended, here it still runs
			if (cmi.CurrentPad == null)
			{
				why = "it stands on no launch pad here";
				return false;
			}
			// Clustercraft.Launch without its checks (the host made them) and without its fuel burn and step (they come below)
			craft.SetCraftStatus(Clustercraft.CraftStatus.Launching);
			cmi.DoLaunch();
			craft.UpdateStatusItem();
			RocketLog.Info($"client: rocket #{NetId} '{craft.Name}' launches as on the host");
			return true;
		}

		private bool Land(ref string why)
		{
			var pad = FindPad(_padNetId);
			if (pad == null)
			{
				why = _padNetId == 0 ? "the host sent no launch pad" : $"launch pad #{_padNetId} is not here";
				return false;
			}
			// free as CanLandAtPad sees it: only a rocket on the ground or landing takes a pad
			var landed = pad.LandedRocket;
			if (landed != null && landed.CraftInterface != craft.ModuleInterface)
			{
				why = $"launch pad #{_padNetId} still has rocket '{landed.CraftInterface.GetComponent<Clustercraft>()?.Name}' here";
				return false;
			}
			if (!StateMachines(out var sms, ref why) || !DoorsPaired(ref why))
				return false;
			GoToSpace(sms); // the host's launch has ended, here it still runs
			var padLocation = ClusterUtil.GetMyWorldLocation(pad);
			if (craft.Location != padLocation)
				Hop(padLocation, 0f);
			// Clustercraft.Land(pad, false) without its check and fuel burn
			craft.m_location = padLocation;
			craft.SetCraftStatus(Clustercraft.CraftStatus.Landing);
			craft.ModuleInterface.DoLand(pad);
			craft.UpdateStatusItem();
			RocketLog.Info($"client: rocket #{NetId} '{craft.Name}' lands on pad #{_padNetId} as on the host");
			return true;
		}

		/// <summary>In flight: the host's hex.</summary>
		private void FollowLocation()
		{
			if (craft.Location == HostLocation)
				return;
			if (IsUp(craft.Status) && HostUp)
			{
				Hop(HostLocation, _movePotential);
				RocketLog.Detail($"client: rocket #{NetId} at {Hex(HostLocation)}");
			}
			else
				WarnOnce($"loc:{Hex(HostLocation)}", $"client: rocket #{NetId} is at {Hex(craft.Location)} ({craft.Status}), on the host at {Hex(HostLocation)} ({HostStatus})");
		}

		/// <summary>ClusterTraveler.AdvancePathOneStep to a given hex, without fuel.</summary>
		private void Hop(AxialI hex, float movePotential)
		{
			var t = craft.m_clusterTraveler;
			if (t == null)
			{
				craft.Location = hex;
				return;
			}
			if (t.m_cachedPath != null && t.m_cachedPath.Count > 0 && t.m_cachedPath[0] == hex)
				t.m_cachedPath.RemoveAt(0);
			else
				t.m_cachedPath = null; // the path is made again from the new hex
			if (t.revealsFogOfWarAsItTravels)
				t.ForceRevealLocation(hex);
			craft.Location = hex;
			t.UpdateAnimationTags();
			t.m_movePotential = movePotential;
		}

		private void CatchUpBurns()
		{
			if (!TryGetComponent<RocketCounters>(out var counters))
				return;
			int behind = _burnCount - counters.BurnCount;
			if (behind <= 0)
			{
				if (behind < 0)
					WarnOnce($"burn:{_burnCount}", $"client: rocket #{NetId} burned fuel {-behind} times more than the host");
				return;
			}
			if (behind > MaxBurnsAtOnce)
			{
				RocketLog.Warn($"client: rocket #{NetId} is {behind} fuel burns behind the host; it burns {MaxBurnsAtOnce} and takes the host's count");
				behind = MaxBurnsAtOnce;
			}
			for (int i = 0; i < behind; i++)
				craft.BurnFuelForTravel();
			counters.BurnCount = _burnCount;
			RocketLog.Detail($"client: rocket #{NetId} burned fuel {behind} time(s), count {_burnCount}");
		}

		private bool StateMachines(out List<LaunchableRocketCluster.StatesInstance> sms, ref string why)
		{
			sms = new List<LaunchableRocketCluster.StatesInstance>();
			foreach (var r in craft.ModuleInterface.ClusterModules)
			{
				var m = r?.Get();
				var smi = m != null ? m.GetSMI<LaunchableRocketCluster.StatesInstance>() : null;
				if (smi == null)
					continue;
				if (!smi.IsRunning())
				{
					why = $"the state machine of {m.PrefabID()} is not running yet";
					return false;
				}
				sms.Add(smi);
			}
			if (sms.Count == 0)
			{
				why = "it has no launchable module here";
				return false;
			}
			return true;
		}

		private bool DoorsPaired(ref string why)
		{
			foreach (var r in craft.ModuleInterface.ClusterModules)
			{
				var m = r?.Get();
				if (m != null && m.TryGetComponent<ClustercraftExteriorDoor>(out var door) && !door.HasTargetWorld())
				{
					why = "its interior is not made here yet";
					return false;
				}
			}
			return true;
		}

		private static void GoToSpace(List<LaunchableRocketCluster.StatesInstance> sms)
		{
			foreach (var smi in sms)
			{
				var ng = smi.sm.not_grounded;
				if (smi.IsInsideState(ng.launch_setup) || smi.IsInsideState(ng.launch_loop) || smi.IsInsideState(ng.launch_pst))
					smi.GoTo(ng.space);
			}
		}

		/// <summary>The host's pad is free for a new rocket: one that still takes off from it here goes to space now.</summary>
		public static void LeavePad(LaunchPad pad)
		{
			var rocket = Of(pad.LandedRocket);
			string why = null;
			if (rocket != null && rocket.craft.Status == Clustercraft.CraftStatus.Launching && rocket.StateMachines(out var sms, ref why))
				GoToSpace(sms);
		}

		private static void Touchdown(List<LaunchableRocketCluster.StatesInstance> sms)
		{
			foreach (var smi in sms)
			{
				var ng = smi.sm.not_grounded;
				if (smi.IsInsideState(ng.landing_setup) || smi.IsInsideState(ng.landing_loop))
					smi.GoTo(ng.land);
			}
		}

		// ------------------------------------------------------------------ calls

		/// <summary>A flight click on a client (see <see cref="RocketFlightRequest"/>).</summary>
		public void RequestFlight(RocketFlightRequest kind, AxialI hex, int padNetId, bool flag)
		{
			CallCommand(nameof(CmdFlight), (int)kind, hex.q, hex.r, padNetId, flag);
		}

		[Command]
		private void CmdFlight(int kind, int q, int r, int padNetId, bool flag)
		{
			RocketFlight.RunRequestOnHost(craft, (RocketFlightRequest)kind, new AxialI(r, q), padNetId, flag);
		}

		/// <summary>
		/// The host's rocket blew itself up (CraftModuleInterface.CompleteSelfDestruct; sent by HostSelfDestructed,
		/// after the pods of a habitat). Its modules in space have no valid cell, so no deconstruct packet reaches
		/// the clients: a client removes the rocket here. The debris come from the host as spawns.
		/// </summary>
		public void SendSelfDestructed() => CallClientRpc(nameof(RpcSelfDestructed));

		[ClientRpc]
		private void RpcSelfDestructed()
		{
			RocketLog.Info($"client: rocket #{NetId} '{craft.Name}' self-destructed on the host, removed here");
			RemoveRocketHere();
		}

		private void RemoveRocketHere()
		{
			// a rocket that has not left the ground here yet: its modules must not drop their materials
			foreach (var module in craft.ModuleInterface.ClusterModules)
			{
				if (module?.Get() != null && module.Get().TryGetComponent<Deconstructable>(out var deconstructable))
					deconstructable.destroyed = true;
			}
			craft.DestroyCraftAndModules();
		}

		/// <summary>The host's rocket flew into the open Temporal Tear.</summary>
		public void SendEnteredTear() => CallClientRpc(nameof(RpcEnteredTear));

		/// <summary>What TemporalTear.ConsumeCraft did on the host: the crew goes with the rocket.</summary>
		[ClientRpc]
		private void RpcEnteredTear()
		{
			RocketLog.Info($"client: rocket #{NetId} '{craft.Name}' went into the Temporal Tear on the host, removed here");
			var interior = craft.ModuleInterface.GetInteriorWorld();
			if (interior != null)
			{
				// before the rocket: a crew still here when its interior goes would get escape pods
				foreach (var dupe in global::Components.MinionIdentities.GetWorldItems(interior.id))
					Util.KDestroyGameObject(dupe.gameObject);
			}
			RemoveRocketHere();

			var tear = ClusterManager.Instance.GetClusterPOIManager().GetTemporalTear();
			tear.m_hasConsumedCraft = true;
			tear.Open(); // it is open on the host, or it would not have taken the rocket
		}

		/// <summary>A change of this rocket's crew group on the host.</summary>
		public void SendCrew(int minionNetId, bool add) => CallClientRpc(nameof(RpcCrew), minionNetId, add);

		[ClientRpc]
		private void RpcCrew(int minionNetId, bool add) => RocketCrew.OnHostCrew(craft, minionNetId, add);

		public void RequestCrew(int minionNetId, bool allowed) => CallCommand(nameof(CmdCrew), minionNetId, allowed);

		[Command]
		private void CmdCrew(int minionNetId, bool allowed) => RocketCrew.RunRequestOnHost(craft, minionNetId, allowed);

		/// <summary>The "restrict when grounded" setting of a control station inside this rocket.</summary>
		public void SendRestriction(int stationNetId, bool restrict) => CallClientRpc(nameof(RpcRestriction), stationNetId, restrict);

		[ClientRpc]
		private void RpcRestriction(int stationNetId, bool restrict) => RocketFlight.OnHostRestriction(stationNetId, restrict);

		public void RequestRestriction(int stationNetId, bool restrict) => CallCommand(nameof(CmdRestriction), stationNetId, restrict);

		[Command]
		private void CmdRestriction(int stationNetId, bool restrict) => RocketFlight.RunRestrictionOnHost(stationNetId, restrict);

		private static LaunchPad FindPad(int netId)
			=> netId != 0 && NetworkIdentityRegistry.TryGetComponent<LaunchPad>(netId, out var pad) ? pad : null;

		private void WarnOnce(string key, string message)
		{
			if (warnedOnce.Add(key))
				RocketLog.Warn(message);
		}
	}
}
