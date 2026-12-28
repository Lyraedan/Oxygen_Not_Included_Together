using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The option selected in a building's side screen. Clients ask the host to change it.
	[SkipSaveFileSerialization]
	public abstract class OptionSyncer : NetworkBehaviour
	{
		// Hash of the option's tag, 0 for none
		[SyncVar(Hook = nameof(OnOptionChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _option;

		internal bool IsApplying { get; private set; }

		protected abstract int Current { get; }
		protected abstract bool IsOption(int option);
		protected abstract void Select(int option);
		// The host drops the old contents, so clients only delete theirs.
		protected abstract void DeleteOldContents(int option);

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			// Hooks only run on a change, so start from what the save says.
			_option = Current;
		}

		private void Update()
		{
			if (isServer && inSession)
				_option = Current;
		}

		// False when the caller should let the game select it.
		internal static bool TryRequest(OptionSyncer syncer, int option)
		{
			if (!MultiplayerSession.InActiveSession || !MultiplayerSession.IsClient || syncer == null || syncer.IsApplying)
				return false;
			syncer.CallCommand(nameof(CmdSelect), option);
			return true;
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSelect(int option)
		{
			using var _ = Profiler.Scope();
			if (!isServer || Current == option || !IsOption(option))
				return;
			Select(option);
			RefreshDetails();
		}

		protected void OnOptionChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || Current == newValue || !IsOption(newValue))
				return;

			IsApplying = true;
			try
			{
				DeleteOldContents(newValue);
				Select(newValue);
			}
			finally
			{
				IsApplying = false;
			}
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
	public class WaterCoolerSyncer : OptionSyncer
	{
		[MyCmpGet]
		private WaterCooler _cooler;

		protected override int Current => _cooler.ChosenBeverage.GetHashCode();

		protected override bool IsOption(int option) => Find(option).IsValid;

		protected override void Select(int option)
		{
			_cooler.ChosenBeverage = Find(option);
			// Usually set when it starts dispensing, but the new drink may already be in here.
			_cooler.smi.StartMeter();
		}

		protected override void DeleteOldContents(int option)
		{
			var beverage = Find(option);
			var storage = _cooler.storage;
			for (int i = storage.items.Count - 1; i >= 0; i--)
			{
				var item = storage.items[i];
				if (item != null && item.PrefabID() != beverage)
					storage.ConsumeIgnoringDisease(item);
			}
			// Set without the property, which would drop the new drink again.
			_cooler.chosenBeverage = beverage;
			if (TryGetComponent<ManualDeliveryKG>(out var delivery))
				delivery.RequestedItemTag = beverage;
		}

		private static Tag Find(int option)
		{
			foreach (var beverage in WaterCoolerConfig.BEVERAGE_CHOICE_OPTIONS)
				if (beverage.first.GetHashCode() == option)
					return beverage.first;
			return Tag.Invalid;
		}
	}

	[SkipSaveFileSerialization]
	public class SpiceGrinderSyncer : OptionSyncer
	{
		[MyCmpGet]
		private SpiceGrinderWorkable _workable;

		// Not SelectedOption: copying settings changes that one before the spice is really selected.
		protected override int Current => _workable.Grinder.spiceHash;

		protected override bool IsOption(int option) => SpiceGrinder.SettingOptions.ContainsKey(new Tag(option));

		protected override void Select(int option)
		{
			_workable.Grinder.OnOptionSelected(SpiceGrinder.SettingOptions[new Tag(option)]);
		}

		protected override void DeleteOldContents(int option) => _workable.Grinder.seedStorage.ConsumeAllIgnoringDisease();
	}
}
