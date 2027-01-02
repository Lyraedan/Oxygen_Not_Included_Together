using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;

namespace ONI_Together.Networking.OxySync.Components
{
	// The power output a steam turbine shows.
	[SkipSaveFileSerialization]
	public class TurbineSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private SteamTurbine _turbine;

		[SyncVar(Epsilon = 5f, SendMode = (int)PacketSendMode.Reliable)]
		private float _wattage;

		private void Update()
		{
			if (isServer && inSession)
				_wattage = _turbine.CurrentWattage;
		}

		// The game reads the meter and the status text from this accumulator.
		internal void Show(float dt) => Game.Instance.accumulators.Accumulate(_turbine.accumulator, _wattage * dt);
	}
}
