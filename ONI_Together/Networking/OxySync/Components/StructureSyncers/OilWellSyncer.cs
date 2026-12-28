using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The gas pressure of an oil well. The water inside is left out: with it,
	// the well on clients would start to produce by itself.
	[SkipSaveFileSerialization]
	public class OilWellSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private OilWellCap _well;

		[SyncVar(Hook = nameof(OnGasChanged), Epsilon = 0.1f, SendMode = (int)PacketSendMode.Reliable)]
		private float _gas;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_gas = _well.storage.GetMassAvailable(_well.gasElement);
		}

		private void Update()
		{
			if (isServer && inSession)
				_gas = _well.storage.GetMassAvailable(_well.gasElement);
		}

		private void OnGasChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer)
				return;
			var gas = _well.storage.FindPrimaryElement(_well.gasElement);
			if (gas != null)
				gas.Mass = newValue;
			else if (newValue > 0f)
				_well.storage.AddGasChunk(_well.gasElement, newValue, _well.gasTemperature, byte.MaxValue, 0, keep_zero_mass: true);
			_well.UpdatePressurePercent();
		}
	}
}
