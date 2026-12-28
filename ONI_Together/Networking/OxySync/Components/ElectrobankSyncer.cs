using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	[SkipSaveFileSerialization]
	public class ElectrobankSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;

		[MyCmpGet]
		private Electrobank _bank;

		// 1 kJ of 120
		[SyncVar(Hook = nameof(OnChargeChanged), Epsilon = 1000f, SendMode = (int)PacketSendMode.Reliable)]
		private float _charge;

		private float _timer;
		private bool _requested;

		public override void OnSpawn()
		{
			base.OnSpawn();
			_charge = _bank.charge;
		}

		private void Update()
		{
			if (!inSession)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			if (isServer)
			{
				_charge = _bank.charge;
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
				CallTargetRpc(player, nameof(TargetSetCharge), _bank.charge);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetSetCharge(float charge) => OnChargeChanged(0f, charge);

		private void OnChargeChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			if (!isServer && _bank != null)
				_bank.charge = newValue;
		}
	}
}
