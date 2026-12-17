using System;
using System.Diagnostics;
using ONI_Together.DebugTools;
using UnityEngine;

namespace ONI_Together.Networking.Transport.Relay
{
	public static class RelayBenchmark
	{
		private const int Rounds = 8;
		private const double RoundMs = 8;

		private static int _score;

		private const string HardwareKey = "ONI_Together.RelayHardware";
		private const string ScoreKey = "ONI_Together.RelayScore";

		public static int Score
		{
			get
			{
				if (_score == 0)
					_score = BestKnown(Measure());
				return _score;
			}
		}

		private static int BestKnown(int measured)
		{
			if (TestHarness.Enabled && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ONI_TOGETHER_TEST_SCORE")))
				return measured;

			string hardware = $"{SystemInfo.processorType}|{SystemInfo.systemMemorySize}";
			int known = UnityEngine.PlayerPrefs.GetString(HardwareKey, string.Empty) == hardware ? UnityEngine.PlayerPrefs.GetInt(ScoreKey, 0) : 0;
			if (known >= measured)
				return known;

			UnityEngine.PlayerPrefs.SetString(HardwareKey, hardware);
			UnityEngine.PlayerPrefs.SetInt(ScoreKey, measured);
			return measured;
		}

		private static int Measure()
		{
			string fixedScore = TestHarness.Enabled ? Environment.GetEnvironmentVariable("ONI_TOGETHER_TEST_SCORE") : null;
			if (int.TryParse(fixedScore, out int value) && value > 0)
				return value;

			var memory = new int[1 << 20];
			for (int i = 0; i < memory.Length; i++)
				memory[i] = (int)(((long)i * 7921 + 1) & (memory.Length - 1));

			double best = 0;
			for (int round = 0; round < Rounds; round++)
			{
				var watch = Stopwatch.StartNew();
				long steps = 0;
				int at = round;
				float heat = 1f;
				while (watch.Elapsed.TotalMilliseconds < RoundMs)
				{
					for (int i = 0; i < 2000; i++)
					{
						at = memory[at];
						heat = heat * 0.999f + at * 0.0001f;
						if ((at & 3) == 1)
							heat += 0.5f;
					}
					steps += 2000;
				}
				if (float.IsNaN(heat))
					steps = 0;
				best = Math.Max(best, steps / watch.Elapsed.TotalMilliseconds);
			}

			if (SystemInfo.systemMemorySize < 8000)
				best *= 0.5;
			if (SystemInfo.processorCount < 4)
				best *= 0.7;

			int score = Math.Max(1, (int)(best / 10));
			DebugConsole.Log($"[Relay] Performance score: {score} ({SystemInfo.processorType}, {SystemInfo.processorCount} threads, {SystemInfo.systemMemorySize} MB)");
			return score;
		}
	}
}
