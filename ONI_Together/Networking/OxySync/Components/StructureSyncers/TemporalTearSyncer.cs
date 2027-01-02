using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The building that opens the temporal tear.
	[SkipSaveFileSerialization]
	public class TemporalTearSyncer : NetworkBehaviour
	{
		private const int Charging = 0;
		private const int Ready = 1;
		private const int Opening = 2;

		private TemporalTearOpener.Instance _instance;
		private TemporalTearOpener.Instance Smi => _instance ??= gameObject.GetSMI<TemporalTearOpener.Instance>();

		[SyncVar(Hook = nameof(OnConsumedChanged), Epsilon = 10f, SendMode = (int)PacketSendMode.Reliable)]
		private float _consumed;

		[SyncVar(Hook = nameof(OnPhaseChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _phase;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			ReadState();
		}

		private void Update()
		{
			if (isServer && inSession)
				ReadState();
		}

		private void ReadState()
		{
			if (Smi == null || !Smi.IsRunning())
				return;
			_consumed = Smi.m_particlesConsumed;
			_phase = ReadPhase();
		}

		private int ReadPhase()
		{
			if (Smi.IsInsideState(Smi.sm.ready))
				return Ready;
			if (Smi.IsInsideState(Smi.sm.opening_tear_beam_pre) || Smi.IsInsideState(Smi.sm.opening_tear_beam) || Smi.IsInsideState(Smi.sm.opening_tear_finish))
				return Opening;
			return Charging;
		}

		internal void RequestFire() => CallCommand(nameof(CmdFire));

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdFire()
		{
			using var _ = Profiler.Scope();
			// The endgame button only worked for one player. What the hell were we all doing instead of fixing this shit?
			if (isServer && Smi != null && Smi.SidescreenButtonInteractable())
				Smi.FireTemporalTearOpener(Smi);
		}

		private void OnConsumedChanged(float oldValue, float newValue)
		{
			if (isServer || Smi == null)
				return;
			Smi.m_particlesConsumed = newValue;
			Smi.UpdateMeter();
		}

		private void OnPhaseChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || Smi == null || ReadPhase() == newValue)
				return;
			if (newValue == Ready)
				Smi.GoTo(Smi.sm.ready);
			else if (newValue == Opening)
				Smi.GoTo(Smi.sm.opening_tear_beam_pre);
			else
				Smi.GoTo(Smi.sm.check_requirements);
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy)
				details.Refresh(gameObject);
		}
	}
}
