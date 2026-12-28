using System;
using System.Collections.Generic;
using System.IO;
using KSerialization;
using Klei.AI;
using Shared.OxySync;
using Shared.OxySync.Attributes;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Networking.OxySync.Components
{
	// The remaining time of effects. Which effects a duplicant has comes from ToggleEffectPacket.
	[SkipSaveFileSerialization]
	[FixedInterestGroup]
	public class EffectTimeSyncer : NetworkBehaviour
	{
		private const float CheckInterval = 1f;
		// Both sides count down by themselves, so only real differences are sent.
		private const float Tolerance = 3f;

		[MyCmpGet]
		private Effects _effects;

		[SyncVar(Hook = nameof(OnTimesChanged), SendMode = (int)PacketSendMode.Reliable)]
		private byte[] _times = Array.Empty<byte>();

		// What clients should count right now
		private readonly Dictionary<int, float> _expected = new Dictionary<int, float>();
		private float _checkedAt;
		private float _timer;

		public override void OnSpawn()
		{
			base.OnSpawn();
			InterestGroup = -1;
		}

		private void Update()
		{
			if (!isServer || !inSession || _effects == null)
				return;
			_timer += Time.unscaledDeltaTime;
			if (_timer < CheckInterval)
				return;
			_timer = 0f;

			float now = GameClock.Instance.GetTime();
			bool drifted = HasDrifted(now - _checkedAt);
			_checkedAt = now;
			_expected.Clear();
			foreach (var effect in _effects.effectsThatExpire)
				_expected[effect.effect.IdHash.HashValue] = effect.timeRemaining;
			if (drifted)
				_times = Encode(_expected);
		}

		private bool HasDrifted(float elapsed)
		{
			foreach (var effect in _effects.effectsThatExpire)
			{
				// New and renewed effects start with their full time on clients, too.
				if (effect.effect.duration - effect.timeRemaining <= Tolerance + elapsed)
					continue;
				if (!_expected.TryGetValue(effect.effect.IdHash.HashValue, out float last) || Mathf.Abs(effect.timeRemaining - (last - elapsed)) > Tolerance)
					return true;
			}
			return false;
		}

		private void OnTimesChanged(byte[] oldValue, byte[] newValue)
		{
			using var _ = Profiler.Scope();
			if (isServer || _effects == null || !TryDecode(newValue, out var times))
				return;
			foreach (var effect in _effects.effectsThatExpire)
				if (times.TryGetValue(effect.effect.IdHash.HashValue, out float remaining))
					effect.timeRemaining = remaining;
		}

		internal static byte[] Encode(Dictionary<int, float> times)
		{
			using var stream = new MemoryStream(times.Count * 8);
			using var writer = new BinaryWriter(stream);
			foreach (var time in times)
			{
				writer.Write(time.Key);
				writer.Write(time.Value);
			}
			writer.Flush();
			return stream.ToArray();
		}

		internal static bool TryDecode(byte[] blob, out Dictionary<int, float> times)
		{
			times = new Dictionary<int, float>();
			if (blob == null || blob.Length % 8 != 0)
				return false;
			for (int i = 0; i < blob.Length; i += 8)
				times[BitConverter.ToInt32(blob, i)] = BitConverter.ToSingle(blob, i + 4);
			return true;
		}
	}
}
