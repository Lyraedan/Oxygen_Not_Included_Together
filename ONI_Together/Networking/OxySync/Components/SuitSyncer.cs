using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// Fuel of jet suits, battery of lead suits and the durability of all suits.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class SuitSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private JetSuitTank _jet;
		[MyCmpGet]
		private LeadSuitTank _lead;
		[MyCmpGet]
		private Durability _durability;

		[SyncVar(Hook = nameof(OnFuelChanged), Epsilon = 2f, SendMode = (int)PacketSendMode.Reliable)]
		private float _fuel;

		[SyncVar(Hook = nameof(OnBatteryChanged), Epsilon = 0.02f, SendMode = (int)PacketSendMode.Reliable)]
		private float _battery;

		[SyncVar(Hook = nameof(OnDurabilityChanged), Epsilon = 0.001f, SendMode = (int)PacketSendMode.Reliable)]
		private float _durabilityLeft;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
			ReadState();
		}

		private void Update()
		{
			if (isServer && inSession)
				ReadState();
		}

		private void ReadState()
		{
			if (_jet != null)
				_fuel = _jet.amount;
			if (_lead != null)
				_battery = _lead.batteryCharge;
			// Without the time it is being worn, both sides add that themselves.
			if (_durability != null)
				_durabilityLeft = _durability.durability;
		}

		private void OnFuelChanged(float oldValue, float newValue)
		{
			if (!isServer && _jet != null)
				_jet.amount = newValue;
		}

		private void OnBatteryChanged(float oldValue, float newValue)
		{
			if (!isServer && _lead != null)
				_lead.batteryCharge = newValue;
		}

		private void OnDurabilityChanged(float oldValue, float newValue)
		{
			if (!isServer && _durability != null)
				_durability.durability = newValue;
		}
	}
}
