using KSerialization;
using Shared.Intervals;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	public class ElectrobankSyncer : NetworkBehaviour, IIntervalTickable
	{
		private const float CheckInterval = 1f;

		[MyCmpGet]
		private Electrobank _bank;

		// 1 kJ of 120
		[SyncVar(Hook = nameof(OnChargeChanged), Epsilon = 1000f, SendMode = (int)PacketSendMode.Reliable)]
		private float _charge;

		// Damage from water. The host decides when one breaks or blows up.
		[SyncVar(Hook = nameof(OnHealthChanged), Epsilon = 0.05f, SendMode = (int)PacketSendMode.Reliable)]
		private float _health;

		private bool _requested;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_charge = _bank.charge;
			_health = _bank.currentHealth;
		}

		[Every(CheckInterval)]
		private void CheckOnInterval()
		{
			if (!inSession)
				return;

			if (isServer)
			{
				_charge = _bank.charge;
				_health = _bank.currentHealth;
			}
			else if (!_requested && NetId != 0)
			{
				// Clients get a new, full copy whenever one is dropped.
				_requested = true;
				CallCommand(nameof(CmdRequestCharge), MultiplayerSession.LocalUserID);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestCharge(ulong player)
		{
			if (isServer)
				CallTargetRpc(player, nameof(TargetSetCharge), _bank.charge, _bank is SelfChargingElectrobank bank ? bank.lifetimeRemaining : 0f);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetSetCharge(float charge, float lifetime)
		{
			OnChargeChanged(0f, charge);
			// It runs down at the same speed for everybody, so once is enough.
			if (!isServer && lifetime > 0f && _bank is SelfChargingElectrobank bank)
				bank.lifetimeRemaining = lifetime;
		}

		private void OnHealthChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _bank == null)
				return;
			// Also shows the sparks and the health bar.
			if (newValue < _bank.currentHealth)
				_bank.Damage(_bank.currentHealth - newValue);
			_bank.currentHealth = newValue;
		}

		private void OnChargeChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			if (!isServer && _bank != null)
				_bank.charge = newValue;
		}
	}
}
