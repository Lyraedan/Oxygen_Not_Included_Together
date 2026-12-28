using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Things in ruins that a dupe opens after a click. A click on a client goes to the host,
	// the host sends whether it is ordered and whether it is done.
	// SkipSaveFileSerialization isn't inherited, every class below needs its own.
	public abstract class RuinSyncer : NetworkBehaviour
	{
		protected const int Ordered = 1;
		protected const int Done = 2;

		[SyncVar(Hook = nameof(OnStateChanged), SendMode = (int)PacketSendMode.Reliable)]
		protected int _state;

		protected abstract int ReadState();
		// The game's own click.
		protected abstract void Press();
		// Clients only. Must not spawn anything, that comes from the host.
		protected abstract void ShowState(int state);

		public override void OnSpawn()
		{
			base.OnSpawn();
			// Hooks only run on a change, so start from what the save says.
			_state = ReadState();
		}

		private void Update()
		{
			if (isServer && inSession)
				_state = ReadState();
		}

		public void RequestPress()
		{
			CallCommand(nameof(CmdSetOrdered), (ReadState() & Ordered) == 0);
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		protected void CmdSetOrdered(bool ordered)
		{
			using var _ = Profiler.Scope();
			// Two players may click at the same time.
			if (!isServer || ((ReadState() & Ordered) != 0) == ordered)
				return;
			Press();
			RefreshDetails();
		}

		protected void OnStateChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || ReadState() == newValue)
				return;
			ShowState(newValue);
			RefreshDetails();
		}

		private void RefreshDetails()
		{
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy && !Utils.IsEditingInputField())
				details.Refresh(gameObject);
		}
	}

	[SkipSaveFileSerialization]
	public class SetLockerSyncer : RuinSyncer
	{
		[MyCmpGet]
		private SetLocker _locker;

		protected override int ReadState() => (_locker.chore != null ? Ordered : 0) | (_locker.used ? Done : 0);

		protected override void Press()
		{
			if (!_locker.used)
				_locker.OnSidescreenButtonPressed();
		}

		protected override void ShowState(int state)
		{
			if ((state & Ordered) != 0)
				_locker.ActivateChore();
			else
				_locker.CancelChore();

			if ((state & Done) != 0 && !_locker.used)
			{
				_locker.used = true;
				// Not through "open", that one drops the contents.
				_locker.smi.GoTo(_locker.smi.sm.off);
			}
		}
	}

	[SkipSaveFileSerialization]
	public class CryoTankSyncer : RuinSyncer
	{
		[MyCmpGet]
		private CryoTank _tank;

		protected override int ReadState() =>
			(_tank.chore != null ? Ordered : 0) | (_tank.smi.IsInsideState(_tank.smi.sm.closed) ? 0 : Done);

		protected override void Press()
		{
			if (_tank.HasDefrostedFriend())
				_tank.OnSidescreenButtonPressed();
		}

		protected override void ShowState(int state)
		{
			if ((state & Ordered) != 0)
				_tank.ActivateChore();
			else
				_tank.CancelActivateChore();

			if ((state & Done) != 0 && _tank.smi.IsInsideState(_tank.smi.sm.closed))
			{
				// Not through "open", that one makes a new dupe.
				_tank.smi.GoTo(_tank.smi.sm.off);
				if (_tank.TryGetComponent<Demolishable>(out var demolishable))
					demolishable.allowDemolition = true;
			}
		}
	}

	[SkipSaveFileSerialization]
	public class SealedDoorSyncer : RuinSyncer
	{
		[MyCmpGet]
		private Door _door;
		[MyCmpGet]
		private Unsealable _unsealable;

		private Door.Controller.Instance Controller => _door.controller;

		protected override int ReadState()
		{
			if (Controller == null)
				return 0;
			return (Controller.IsInsideState(Controller.sm.Sealed.awaiting_unlock) ? Ordered : 0) | (_unsealable.unsealed ? Done : 0);
		}

		protected override void Press()
		{
			if (_door.isSealed && !_unsealable.unsealed)
				_door.OrderUnseal();
		}

		protected override void ShowState(int state)
		{
			if (Controller == null)
				return;
			if ((state & Done) != 0)
			{
				if (_unsealable.unsealed)
					return;
				_unsealable.unsealed = true;
				if (TryGetComponent<Deconstructable>(out var deconstructable))
					deconstructable.allowDeconstruction = true;
				Controller.GoTo(Controller.sm.Sealed.chore_pst);
			}
			else if ((state & Ordered) != 0)
			{
				Controller.GoTo(Controller.sm.Sealed.awaiting_unlock);
			}
			else
			{
				Controller.GoTo(Controller.sm.Sealed.closed);
			}
		}
	}

	[SkipSaveFileSerialization]
	public class GravitasLockerSyncer : RuinSyncer
	{
		private const int Emptied = 4;

		private GravitasLocker.Instance _smi;
		private GravitasLocker.Instance Smi => _smi ??= gameObject.GetSMI<GravitasLocker.Instance>();

		protected override int ReadState()
		{
			var smi = Smi;
			if (smi == null)
				return 0;
			return (smi.WorkOrderGiven ? Ordered : 0) | (smi.IsOpen ? Done : 0) | (smi.sm.WasEmptied.Get(smi) ? Emptied : 0);
		}

		protected override void Press() => Smi?.OnSidescreenButtonPressed();

		protected override void ShowState(int state)
		{
			var smi = Smi;
			if (smi == null)
				return;
			// First, an open locker drops its contents when it isn't marked as emptied.
			if ((state & (Emptied | Done)) != 0)
				smi.sm.WasEmptied.Set(true, smi);
			smi.sm.WorkOrderGiven.Set((state & Ordered) != 0, smi);
			smi.sm.IsOpen.Set((state & Done) != 0, smi);
			smi.UpdateContentPreviewSymbols();
		}
	}

	[SkipSaveFileSerialization]
	public class TechUnlockSyncer : RuinSyncer
	{
		private POITechItemUnlocks.Instance _smi;
		private POITechItemUnlocks.Instance Smi => _smi ??= gameObject.GetSMI<POITechItemUnlocks.Instance>();

		protected override int ReadState()
		{
			var smi = Smi;
			return smi == null ? 0 : (smi.unlockChore != null ? Ordered : 0) | (smi.sm.isUnlocked.Get(smi) ? Done : 0);
		}

		protected override void Press()
		{
			if (Smi != null && Smi.SidescreenButtonInteractable())
				Smi.OnSidescreenButtonPressed();
		}

		protected override void ShowState(int state)
		{
			var smi = Smi;
			if (smi == null)
				return;
			bool ordered = (state & Ordered) != 0;
			if (ordered != (smi.unlockChore != null))
			{
				smi.sm.pendingChore.Set(ordered, smi);
				if (ordered)
					smi.CreateChore();
				else
					smi.CancelChore();
			}
			// The unlocked technology itself comes with the research sync.
			if ((state & Done) != 0)
				smi.sm.isUnlocked.Set(true, smi);
		}
	}
}
