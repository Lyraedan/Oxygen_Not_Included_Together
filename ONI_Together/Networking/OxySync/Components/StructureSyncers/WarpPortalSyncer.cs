using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The teleporter. Clients never enter its occupied states, those need the duplicant's errand,
	// so they only show what the host sends.
	[SkipSaveFileSerialization]
	public class WarpPortalSyncer : NetworkBehaviour
	{
		internal const int Idle = 0;
		internal const int GettingOn = 1;
		internal const int Ready = 2;
		internal const int Warping = 3;
		internal const int Recharging = 4;

		[MyCmpGet]
		private WarpPortal _portal;
		[MyCmpGet]
		private KBatchedAnimController _anim;

		[SyncVar(Hook = nameof(OnPhaseChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _phase;

		// Both sides count by themselves in between.
		[SyncVar(Hook = nameof(OnProgressChanged), Epsilon = 30f, SendMode = (int)PacketSendMode.Reliable)]
		private float _progress;

		internal int Phase => _phase;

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
			_phase = ReadPhase();
			_progress = _portal.rechargeProgress;
		}

		private int ReadPhase()
		{
			var smi = _portal.warpPortalSMI;
			if (smi.IsInsideState(smi.sm.occupied.waiting))
				return Ready;
			if (smi.IsInsideState(smi.sm.occupied.warping) || smi.IsInsideState(smi.sm.do_warp))
				return Warping;
			if (smi.IsInsideState(smi.sm.occupied) || smi.IsInsideState(smi.sm.become_occupied))
				return GettingOn;
			return smi.IsInsideState(smi.sm.recharging) ? Recharging : Idle;
		}

		// False when the caller should let the game do it.
		internal bool TryRequest(bool start)
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			CallCommand(start ? nameof(CmdStart) : nameof(CmdCancel));
			return true;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdStart()
		{
			using var _ = Profiler.Scope();
			if (isServer && _portal.ReadyToWarp)
				_portal.StartWarpSequence();
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdCancel()
		{
			using var _ = Profiler.Scope();
			// Too late once the duplicant is on its way.
			if (isServer && (ReadPhase() == GettingOn || ReadPhase() == Ready))
				_portal.CancelAssignment();
		}

		private void OnPhaseChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			var smi = _portal.warpPortalSMI;
			switch (newValue)
			{
				case GettingOn:
					_anim.Play("sending_pre");
					break;
				case Ready:
					_anim.Play("sending_loop", KAnim.PlayMode.Loop);
					break;
				case Warping:
					_anim.Play("sending_pst");
					break;
				case Recharging:
					smi.GoTo(smi.sm.recharging);
					break;
				default:
					_portal.rechargeProgress = 0f;
					smi.GoTo(smi.sm.idle);
					break;
			}
			_portal.RefreshSideScreen();
		}

		private void OnProgressChanged(float oldValue, float newValue)
		{
			if (!isServer)
				_portal.rechargeProgress = newValue;
		}
	}
}
