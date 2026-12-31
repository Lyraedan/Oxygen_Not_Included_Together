using KSerialization;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.States;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using UnityEngine;

namespace ONI_Together.Networking.Rockets
{
	/// <summary>
	/// A base-game rocket's mission (Spacecraft), on its command module (CommandModuleConfig, RoboPilotCommandModuleConfig;
	/// base game only). The host runs the mission as the game does and keeps its state in the SyncVars below. A client
	/// decides nothing about it (those game methods are blocked there, see SpacecraftPatches): it shows the host's name,
	/// destination and clock and makes the same launch and return steps. Its clicks (launch, destination, name) go to the
	/// host as Commands.
	/// </summary>
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	[SyncPriority(230)]
	public class SpacecraftSyncer : NetworkBehaviour, IRender200ms
	{
		private const int Reliable = (int)PacketSendMode.Reliable;
		private const float ClockStep = 6f; // game seconds: 0.01 cycle, below what the starmap shows

		/// <summary>True while this client applies the host's state: the game methods it calls then are no requests.</summary>
		public static bool Applying { get; private set; }

		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private int _state;

		[SyncVar(Hook = nameof(OnHostState), SendMode = Reliable)]
		private int _destinationId = -1;

		[SyncVar(Hook = nameof(OnHostClock), SendMode = Reliable)]
		private float _duration;

		// Mission Control's boost time left, in whole clock steps (see HostCapture)
		[SyncVar(Hook = nameof(OnHostClock), SendMode = Reliable)]
		private float _boostLeft;

		[SyncVar(Hook = nameof(OnHostName), SendMode = Reliable)]
		private string _name = "";

		// the mission clock runs on the host only (Spacecraft.ProgressMission is blocked on a client)
		[SyncVar(Hook = nameof(OnHostClock), SendMode = Reliable, Epsilon = ClockStep)]
		private float _elapsed;

#pragma warning disable CS0649 // [MyCmpReq] fields are set by KMonoBehaviour
		[MyCmpReq]
		private NetworkIdentity identity;

		[MyCmpReq]
		private LaunchConditionManager conditions;

		[MyCmpReq]
		private LaunchableRocket launchable;
#pragma warning restore CS0649

		private bool askedHost, hostStateChanged;

		private Spacecraft Craft
		{
			get
			{
				if (SpacecraftManager.instance == null)
					return null;
				return SpacecraftManager.instance.GetSpacecraftFromLaunchConditionManager(conditions);
			}
		}

		private Spacecraft.MissionState HostState => (Spacecraft.MissionState)_state;

		private static bool IsUp(Spacecraft.MissionState state) => state == Spacecraft.MissionState.Launching || state == Spacecraft.MissionState.Underway;

		public override void OnSpawn()
		{
			// the identity first, so OxySync registers this behaviour under the command module's NetId
			identity.RegisterIdentity();
			base.OnSpawn();
			SyncInterval = 0.25f;
		}

		public void Render200ms(float dt)
		{
			if (!inSession)
				return;
			var craft = Craft;
			if (craft == null)
				return;
			if (isServer)
			{
				HostCapture(craft);
				return;
			}
			// SyncVars go out when they change: a rocket that appears here later (a join, a hard sync, a new rocket)
			// asks for them once
			if (!askedHost && GameClient.State == ClientState.InGame)
			{
				askedHost = true;
				CallCommand(nameof(CmdResend));
			}
			if (hostStateChanged)
				hostStateChanged = !Follow(craft);
		}

		[Command]
		private void CmdResend() => MarkAllDirty();

		// ------------------------------------------------------------------ host

		private void HostCapture(Spacecraft craft)
		{
			_state = (int)craft.state;
			if (!SpacecraftManager.instance.savedSpacecraftDestinations.TryGetValue(craft.id, out int destinationId))
				destinationId = -1;
			_destinationId = destinationId;
			_elapsed = craft.missionElapsed;
			_duration = craft.missionDuration;
			// rounded up to a clock step: it goes out once a step and when it runs out, not on every tick
			_boostLeft = Mathf.Ceil(craft.controlStationBuffTimeRemaining / ClockStep) * ClockStep;
			_name = craft.rocketName ?? "";
		}

		// ------------------------------------------------------------------ client

		private void OnHostState(int oldValue, int newValue) => hostStateChanged = true;

		private void OnHostClock(float oldValue, float newValue) => hostStateChanged = true;

		private void OnHostName(string oldName, string newName) => hostStateChanged = true;

		/// <summary>Brings this client's mission to the host's. False: a step waits for this rocket's own state machine.</summary>
		private bool Follow(Spacecraft craft)
		{
			Applying = true;
			try
			{
				if (!string.IsNullOrEmpty(_name) && craft.rocketName != _name)
					craft.SetRocketName(_name);
				var manager = SpacecraftManager.instance;
				bool sameDestination = manager.savedSpacecraftDestinations.TryGetValue(craft.id, out int destinationId) && destinationId == _destinationId;
				if (_destinationId >= 0 && !sameDestination)
				{
					var destination = StarmapSyncer.FindDestination(_destinationId);
					if (destination != null)
						manager.SetSpacecraftDestination(conditions, destination);
				}
				craft.missionElapsed = _elapsed;
				craft.missionDuration = _duration;
				craft.controlStationBuffTimeRemaining = _boostLeft;
				return Step(craft);
			}
			finally
			{
				Applying = false;
			}
		}

		private bool Step(Spacecraft craft)
		{
			if (launchable.smi == null || !launchable.smi.IsRunning())
				return false;
			var smi = launchable.smi;
			var ng = smi.sm.not_grounded;
			if (IsUp(HostState) && !IsUp(craft.state))
			{
				if (craft.state != Spacecraft.MissionState.Grounded || !smi.IsInsideState(smi.sm.grounded))
					return false; // still coming down from its last trip
				// LaunchConditionManager.Launch without its checks (the host made them); launch_pre sets the mission state
				gameObject.Trigger((int)GameHashes.DoLaunchRocket);
				RocketLog.Info($"client: rocket #{NetId} '{craft.rocketName}' launches as on the host");
				return true;
			}
			if (!IsUp(HostState) && IsUp(craft.state))
			{
				if (!smi.IsInsideState(ng.launch_loop) && !smi.IsInsideState(ng.space))
					return false; // launch_pre takes its 5 s
				// the host's mission is over: the same notification and return as Spacecraft.ProgressMission makes there
				craft.CompleteMission();
				RocketLog.Info($"client: rocket #{NetId} '{craft.rocketName}' returns as on the host");
			}
			return true;
		}

		// ------------------------------------------------------------------ client clicks

		/// <summary>The starmap's launch button (and the debug launch): LaunchConditionManager.Launch on the host.</summary>
		public void RequestLaunch(bool instant = false)
		{
			RocketLog.Info($"client: asks the host to launch rocket #{NetId}" + (instant ? " (debug)" : ""));
			CallCommand(nameof(CmdLaunch), instant);
		}

		/// <summary>As StarmapScreen.LaunchRocket: to the rocket's destination; Launch checks the rocket as for the host's click.</summary>
		[Command]
		private void CmdLaunch(bool instant)
		{
			var craft = Craft;
			SpaceDestination destination = null;
			if (craft != null)
				destination = SpacecraftManager.instance.GetSpacecraftDestination(craft.id);
			if (destination == null)
			{
				RocketLog.Warn($"host: a client asked to launch rocket #{NetId}, which has no destination here");
				return;
			}
			bool instantBefore = DebugHandler.InstantBuildMode;
			if (instant)
				DebugHandler.InstantBuildMode = true; // a client's debug launch is a cooperative cheat
			try
			{
				conditions.Launch(destination);
			}
			finally
			{
				if (instant)
					DebugHandler.InstantBuildMode = instantBefore;
			}
			RocketLog.Info($"host: ran a client's {(instant ? "debug " : "")}launch of rocket #{NetId} '{craft.rocketName}' ({craft.state})");
		}

		public void RequestDestination(int destinationId)
		{
			RocketLog.Info($"client: asks the host to send rocket #{NetId} to destination {destinationId}");
			CallCommand(nameof(CmdDestination), destinationId);
		}

		/// <summary>
		/// As a click on a planet in StarmapScreen, which sets a destination only for a grounded rocket. A client's own
		/// copy can still look grounded right after the host's launch: the mission keeps the destination it left for.
		/// </summary>
		[Command]
		private void CmdDestination(int destinationId)
		{
			var craft = Craft;
			var destination = StarmapSyncer.FindDestination(destinationId);
			if (craft == null || destination == null || craft.state != Spacecraft.MissionState.Grounded)
			{
				RocketLog.Warn($"host: a client asked for destination {destinationId} of rocket #{NetId}, which it cannot have here");
				return;
			}
			SpacecraftManager.instance.SetSpacecraftDestination(conditions, destination);
		}

		public void RequestName(string name)
		{
			RocketLog.Info($"client: asks the host to name rocket #{NetId} '{name}'");
			CallCommand(nameof(CmdName), name);
		}

		[Command]
		private void CmdName(string name)
		{
			var craft = Craft;
			if (craft != null && !string.IsNullOrEmpty(name))
				craft.SetRocketName(name);
		}
	}
}
