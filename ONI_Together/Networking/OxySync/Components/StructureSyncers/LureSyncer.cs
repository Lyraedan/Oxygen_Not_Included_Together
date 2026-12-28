using KSerialization;
using ONI_Together.Misc;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The selected bait of an airborne critter lure. Its contents come through StorageSyncer.
	[SkipSaveFileSerialization]
	public class LureSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private CreatureLure _lure;

		[SyncVar(Hook = nameof(OnBaitChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _bait;

		internal bool IsApplying { get; private set; }

		private int CurrentBait => _lure.activeBaitSetting.IsValid ? _lure.activeBaitSetting.GetHashCode() : 0;

		public override void OnSpawn()
		{
			base.OnSpawn();
			SyncInterval = 0.1f;
			// Hooks only run on a change, so start from what the save says.
			_bait = CurrentBait;
		}

		private void Update()
		{
			if (isServer && inSession)
				_bait = CurrentBait;
		}

		internal void RequestBait(Tag bait) => CallCommand(nameof(CmdSetBait), bait.IsValid ? bait.GetHashCode() : 0);

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdSetBait(int bait)
		{
			using var _ = Profiler.Scope();
			var tag = FindBait(bait);
			if (!isServer || CurrentBait == bait || (bait != 0 && !tag.IsValid))
				return;
			_lure.ChangeBaitSetting(tag);
			RefreshDetails();
		}

		private void OnBaitChanged(int oldValue, int newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || CurrentBait == newValue)
				return;

			var bait = FindBait(newValue);
			// The host drops the old bait. The new one may already be in here.
			for (int i = _lure.baitStorage.items.Count - 1; i >= 0; i--)
			{
				var item = _lure.baitStorage.items[i];
				if (item != null && item.PrefabID() != bait)
					_lure.baitStorage.ConsumeIgnoringDisease(item);
			}

			IsApplying = true;
			try
			{
				// Set first, or the game would drop the contents here as well.
				_lure.activeBaitSetting = bait;
				_lure.ChangeBaitSetting(bait);
				_lure.OnStorageChange();
			}
			finally
			{
				IsApplying = false;
			}
			RefreshDetails();
		}

		private Tag FindBait(int hash)
		{
			foreach (var bait in _lure.baitTypes)
				if (bait.GetHashCode() == hash)
					return bait;
			return Tag.Invalid;
		}

		private void RefreshDetails()
		{
			var details = DetailsScreen.Instance;
			if (details != null && details.target == gameObject && details.gameObject.activeInHierarchy && !Utils.IsEditingInputField())
				details.Refresh(gameObject);
		}
	}
}
