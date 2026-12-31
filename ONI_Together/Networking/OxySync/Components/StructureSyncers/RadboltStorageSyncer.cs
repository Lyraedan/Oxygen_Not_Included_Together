using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	// The radbolts stored in a building.
	[SkipSaveFileSerialization]
	[SyncPriority(0)]
	public class RadboltStorageSyncer : NetworkBehaviour
	{
		[MyCmpGet]
		private HighEnergyParticleStorage _storage;

		[SyncVar(Hook = nameof(OnAmountChanged), Epsilon = 0.5f, SendMode = (int)PacketSendMode.Reliable)]
		private float _amount;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_amount = _storage.Particles;
		}

		private void Update()
		{
			if (isServer && inSession)
				_amount = _storage.Particles;
		}

		private void OnAmountChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			// Tells the building and its automation port about it, too.
			if (!isServer && _storage != null)
				_storage.DeltaParticles(newValue - _storage.Particles);
		}
	}
}
