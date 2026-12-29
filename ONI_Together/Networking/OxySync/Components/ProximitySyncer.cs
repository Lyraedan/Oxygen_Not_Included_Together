using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// "Enable proximity" in the priorities screen. One setting for the whole colony.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class ProximitySyncer : NetworkBehaviour, IIntervalTickable
	{
		private const int Unknown = 0;
		private const int Off = 1;
		private const int On = 2;
		private const float HeartbeatInterval = 5f;

		private static readonly int StateHash = nameof(_state).GetHashCode();

		public static ProximitySyncer Instance { get; private set; }

		[SyncVar(SendMode = (int)PacketSendMode.Reliable)]
		private int _state = Unknown;

		public override void OnSpawn()
		{
			NetId = nameof(ProximitySyncer).GetHashCode();
			base.OnSpawn();
			SyncInterval = 0.1f;
			Instance = this;
		}

		public override void OnCleanUp()
		{
			if (Instance == this)
				Instance = null;
			base.OnCleanUp();
		}

		// For players who were loading when it changed.
		[Every(HeartbeatInterval)]
		private void HeartbeatOnInterval()
		{
			if (isServer && inSession && _state != Unknown)
				MarkSyncVarAsDirty(StateHash);
		}

		private void Update()
		{
			if (!inSession)
			{
				// The next colony has its own setting.
				_state = Unknown;
				return;
			}
			if (Game.Instance == null)
				return;

			if (isServer)
				_state = Game.Instance.advancedPersonalPriorities ? On : Off;
			else if (_state != Unknown && Game.Instance.advancedPersonalPriorities != (_state == On))
				Apply(_state == On);
		}

		internal void RequestToggle()
		{
			if (Game.Instance != null)
				CallCommand(nameof(CmdSet), !Game.Instance.advancedPersonalPriorities);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSet(bool enabled)
		{
			using var _ = Profiler.Scope();
			if (isServer && Game.Instance != null)
				Apply(enabled);
		}

		private static void Apply(bool enabled)
		{
			Game.Instance.advancedPersonalPriorities = enabled;
			var screen = ManagementMenu.Instance != null ? ManagementMenu.Instance.jobsScreen : null;
			if (screen != null && screen.toggleAdvancedModeButton != null)
				screen.toggleAdvancedModeButton.fgImage.gameObject.SetActive(enabled);
		}
	}
}
