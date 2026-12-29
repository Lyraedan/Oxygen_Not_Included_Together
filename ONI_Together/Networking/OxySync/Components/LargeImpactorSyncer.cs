using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// Health of the large asteroid. Flight and impact follow the clock, which is the same for everyone,
	// but only the host's missiles do damage. So the host blew it up and everybody else got flattened. Great job, us.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class LargeImpactorSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		private const int NoAsteroid = -1;

		[SyncVar(Hook = nameof(OnHealthChanged), SendMode = (int)PacketSendMode.Reliable)]
		private int _health = NoAsteroid;

		private float _timer;
		private bool _requested;

		public override void OnSpawn()
		{
			NetId = nameof(LargeImpactorSyncer).GetHashCode();
			base.OnSpawn();
			InterestGroup = -1;
		}

		private void Update()
		{
			if (!inSession)
			{
				_health = NoAsteroid;
				_requested = false;
				return;
			}
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval || Game.Instance == null)
				return;
			_timer = 0f;

			using var _ = Profiler.Scope();
			if (isServer)
			{
				_health = TryGetStatus(out var status) ? status.Health : NoAsteroid;
			}
			else if (!_requested)
			{
				_requested = true;
				CallCommand(nameof(CmdRequestHealth), MultiplayerSession.LocalUserID);
			}
			else
			{
				// The asteroid may show up here a moment later than the number.
				Apply(_health);
			}
		}

		[Command(SendMode = (int)PacketSendMode.Reliable)]
		private void CmdRequestHealth(ulong player)
		{
			if (isServer)
				CallTargetRpc(player, nameof(TargetSetHealth), _health);
		}

		[TargetRpc(SendMode = (int)PacketSendMode.Reliable)]
		private void TargetSetHealth(int health)
		{
			_health = health;
			Apply(health);
		}

		private void OnHealthChanged(int oldValue, int newValue) => Apply(newValue);

		private void Apply(int health)
		{
			if (isServer || health == NoAsteroid || !TryGetStatus(out var status) || status.Health == health)
				return;
			status.DealDamage(status.Health - health);
		}

		private static bool TryGetStatus(out LargeImpactorStatus.Instance status)
		{
			status = null;
			if (GameplayEventManager.Instance == null)
				return false;
			var gameplayEvent = GameplayEventManager.Instance.GetGameplayEventInstance(Db.Get().GameplayEvents.LargeImpactor.IdHash);
			if (gameplayEvent?.smi is LargeImpactorEvent.StatesInstance smi && smi.impactorInstance != null)
				status = smi.impactorInstance.GetSMI<LargeImpactorStatus.Instance>();
			return status != null;
		}
	}
}
