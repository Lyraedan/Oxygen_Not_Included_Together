using KSerialization;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// The bonus a duplicant gives to a generator or a plant (Tinkerable.OnCompleteWork).
	[SkipSaveFileSerialization]
	public class TinkerSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		// Game speed and rounding move the end a little all the time.
		private const float Tolerance = 5f;

		[MyCmpGet]
		private Tinkerable _tinkerable;
		[MyCmpGet]
		private Klei.AI.Effects _effects;

		// Game time when the bonus ends, 0 without one. So nothing is sent while it runs down.
		[SyncVar(Hook = nameof(OnEndChanged), SendMode = (int)PacketSendMode.Reliable)]
		private float _end;

		private float _timer;

		public override void OnSpawn()
		{
			base.OnSpawn();
			// Hooks only run on a change, so start from what the save says.
			_end = ReadEnd();
		}

		private float ReadEnd()
		{
			var bonus = _effects != null ? _effects.Get(_tinkerable.addedEffect) : null;
			return bonus != null ? GameClock.Instance.GetTime() + bonus.timeRemaining : 0f;
		}

		private void Update()
		{
			if (!isServer || !inSession || _effects == null || GameClock.Instance == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			using var _ = Profiler.Scope();
			float end = ReadEnd();
			if ((end == 0f) != (_end == 0f) || Mathf.Abs(end - _end) > Tolerance)
				_end = end;
		}

		private void OnEndChanged(float oldValue, float newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _effects == null || GameClock.Instance == null)
				return;
			float remaining = newValue - GameClock.Instance.GetTime();
			if (newValue == 0f || remaining <= 0f)
				_effects.Remove(_tinkerable.addedEffect);
			else
				(_effects.Get(_tinkerable.addedEffect) ?? _effects.Add(_tinkerable.addedEffect, true)).timeRemaining = remaining;
			_tinkerable.UpdateVisual();
		}
	}
}
