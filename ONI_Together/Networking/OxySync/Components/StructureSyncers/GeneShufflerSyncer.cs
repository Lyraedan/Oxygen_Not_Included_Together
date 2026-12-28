using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	public class GeneShufflerSyncer : NetworkBehaviour
	{
		private const int Idle = 0;
		private const int Working = 1;
		private const int Complete = 2;
		private const int Consumed = 3;

		[MyCmpGet]
		private GeneShuffler _shuffler;

		[SyncVar(Hook = nameof(OnPhaseChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _phase;

		[SyncVar(Hook = nameof(OnRechargeChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _recharge;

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
			_recharge = _shuffler.RechargeRequested;
		}

		private int ReadPhase()
		{
			if (_shuffler.WorkComplete)
				return Complete;
			if (_shuffler.IsWorking)
				return Working;
			return _shuffler.IsConsumed ? Consumed : Idle;
		}

		// The one button of the side screen. False when the caller should let the game do it.
		internal bool TryRequestClick()
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient)
				return false;
			CallCommand(nameof(CmdClick), _phase, !_recharge);
			return true;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdClick(int phase, bool recharge)
		{
			using var _ = Profiler.Scope();
			// It may have changed since the click.
			if (!isServer || ReadPhase() != phase)
				return;
			if (phase == Complete)
				_shuffler.SetWorkTime(0f);
			else if (phase == Consumed)
				_shuffler.RequestRecharge(recharge);
			_shuffler.RefreshSideScreen();
		}

		private void OnPhaseChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			// After the button the host is still working for a moment, that needs no new start here.
			if (isServer || ReadPhase() == newValue || (oldValue == Complete && newValue == Working))
				return;
			var smi = _shuffler.geneShufflerSMI;
			_shuffler.SetConsumed(newValue == Consumed);
			switch (newValue)
			{
				case Working:
					smi.GoTo(smi.sm.working.pre);
					break;
				case Complete:
					smi.GoTo(smi.sm.working.complete);
					break;
				case Consumed:
					smi.GoTo(smi.sm.consumed);
					break;
				default:
					// Plays the recharge animation first when it was consumed.
					if (oldValue != Consumed)
						smi.GoTo(smi.sm.idle);
					break;
			}
			_shuffler.RefreshSideScreen();
		}

		private void OnRechargeChanged(bool oldValue, bool newValue)
		{
			if (isServer || _shuffler.RechargeRequested == newValue)
				return;
			_shuffler.RequestRecharge(newValue);
			_shuffler.RefreshSideScreen();
		}
	}
}
