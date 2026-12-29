using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Repair progress and venting of the geothermal heat pump. What it holds comes from StorageSyncer.
	[SkipSaveFileSerialization]
	public class GeothermalControllerSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private GeothermalController _controller;

		[SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _state;

		[SyncVar(Hook = nameof(OnVentingChanged), SendMode = (int)PacketSendMode.Reliable)]
		private bool _venting;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_state = (int)_controller.state;
		}

		private void Update()
		{
			if (!isServer || !inSession || _controller == null)
				return;
			_state = (int)_controller.state;
			_venting = _controller.smi.IsInsideState(_controller.smi.sm.online.venting);
		}

		internal void RequestPress() => CallCommand(nameof(CmdPress), _state);

		internal void RequestRepaired() => CallCommand(nameof(CmdRepaired));

		// The state the player saw, so two players can't start and cancel the repair with the same click.
		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdPress(int state)
		{
			if (isServer && _controller != null && (int)_controller.state == state)
				((ISidescreenButtonControl)_controller.smi).OnSidescreenButtonPressed();
		}

		// What the popup does when it closes. The host shouldn't have to close it for somebody else.
		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRepaired()
		{
			if (!isServer || _controller == null || _controller.state != GeothermalController.ProgressState.NOTIFY_REPAIRED)
				return;
			SaveGame.Instance.ColonyAchievementTracker.GeothermalControllerRepaired = true;
			_controller.smi.GoTo(_controller.smi.sm.offline.repaired);
		}

		private void OnVentingChanged(bool oldValue, bool newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || !newValue || _controller == null)
				return;
			var smi = _controller.smi;
			_controller.state = GeothermalController.ProgressState.COMPLETE;
			if (!smi.IsInsideState(smi.sm.online.venting))
				smi.GoTo(smi.sm.online.venting);
		}

		private void OnStateChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _controller == null || (int)_controller.state == newValue)
				return;
			var smi = _controller.smi;
			var offline = smi.sm.offline;
			_controller.state = (GeothermalController.ProgressState)newValue;
			switch (_controller.state)
			{
				case GeothermalController.ProgressState.NOT_STARTED:
					// This state drops what is inside, and the host already sent that as items.
					_controller.storage.ConsumeAllIgnoringDisease();
					smi.GoTo(offline.initial);
					break;
				case GeothermalController.ProgressState.FETCHING_STEEL:
					smi.GoTo(offline.fetchSteel);
					break;
				case GeothermalController.ProgressState.RECONNECTING_PIPES:
					smi.GoTo(offline.reconnectPipes);
					break;
				case GeothermalController.ProgressState.NOTIFY_REPAIRED:
					smi.GoTo(offline.notifyRepaired);
					break;
				case GeothermalController.ProgressState.REPAIRED:
					smi.GoTo(offline.filling);
					break;
				case GeothermalController.ProgressState.AT_CAPACITY:
					smi.GoTo(offline.filled);
					break;
				case GeothermalController.ProgressState.COMPLETE:
					smi.GoTo(smi.sm.online);
					break;
			}
		}
	}
}
