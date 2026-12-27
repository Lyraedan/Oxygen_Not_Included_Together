using KSerialization;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	public class SweepBotStationSyncer : RobotStorageSyncer
	{
		[MyCmpGet]
		private SweepBotStation _station;

		// The station has no reference to its bot on clients, so renames don't reach it.
		[SyncVar(Hook = nameof(OnBotNameChanged), SendMode = (int)PacketSendMode.Reliable)]
		private string _botName = string.Empty;

		protected override Storage ResolveStorage()
		{
			return _station != null ? _station.sweepStorage : null;
		}

		protected override void OnStorageRebuilt()
		{
			_station.UpdateMeter();
		}

		protected override void Update()
		{
			base.Update();
			if (isServer && inSession && _station != null)
				_botName = _station.storedName ?? string.Empty;
		}

		private void OnBotNameChanged(string oldValue, string newValue)
		{
			if (isServer || _station == null || _station.storedName == newValue)
				return;
			_station.storedName = newValue;
			_station.UpdateNameDisplay();
		}
	}
}
