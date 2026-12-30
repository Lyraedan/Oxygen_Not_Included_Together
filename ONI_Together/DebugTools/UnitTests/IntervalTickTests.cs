using System;
using ONI_Together.Misc;
using Shared.Intervals;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class IntervalTickTests
	{
		private sealed class MultiTimerTarget : IIntervalTickable
		{
			public int FastCount;
			public int SlowCount;
			public int MillisecondCount;
			public int MinuteCount;

			[Every(1f)]
			private void Fast() => FastCount++;

			[Every(5f)]
			private void Slow() => SlowCount++;

			[Every(250, IntervalUnit.Milliseconds)]
			private void Millisecond() => MillisecondCount++;

			[Every(2, IntervalUnit.Minutes)]
			private void Minute() => MinuteCount++;
		}

		private sealed class InvalidTarget : IIntervalTickable
		{
			public int Count;

			[Every(1f)]
			private void Good() => Count++;

			[Every(1f)]
			private void BadParameters(int value) => Count += 100;

			[Every(1f)]
			private int BadReturn() => Count += 100;

			[Every(0f)]
			private void ZeroInterval() => Count += 100;

			[Every(1f, -0.1f)]
			private void NegativeOffset() => Count += 100;

			[Every(1f, 2f, 1f)]
			private void InvertedOffsetRange() => Count += 100;
		}

		private sealed class OffsetTarget : IIntervalTickable
		{
			public int Count;

			[Every(1f, 0.5f)]
			private void Tick() => Count++;
		}

		private sealed class OffsetRangeTarget : IIntervalTickable
		{
			public int Count;

			[Every(1f, 0.25f, 0.75f)]
			private void Tick() => Count++;
		}

		private sealed class SelfUnregisteringTarget : IIntervalTickable
		{
			public IntervalTickRegistry Registry;
			public int Count;

			[Every(1f)]
			private void Tick()
			{
				Count++;
				Registry.Unregister(this);
			}
		}

		private sealed class SpawnedTarget : IIntervalTickable
		{
			public int Count;

			[Every(1f)]
			private void Tick() => Count++;
		}

		private sealed class SpawningTarget : IIntervalTickable
		{
			public IntervalTickRegistry Registry;
			public SpawnedTarget Spawned;
			public int Count;

			[Every(1f)]
			private void Tick()
			{
				Count++;
				Registry.Register(Spawned);
			}
		}

		[UnitTest(name: "Interval ticks: units convert to seconds", category: "Intervals")]
		public static UnitTestResult UnitsConvertToSeconds()
		{
			if (!Mathf.Approximately(new EveryAttribute(2f).Seconds, 2f))
				return UnitTestResult.Fail("Default unit should be seconds");
			if (!Mathf.Approximately(new EveryAttribute(500f, IntervalUnit.Milliseconds).Seconds, 0.5f))
				return UnitTestResult.Fail("Milliseconds conversion failed");
			if (!Mathf.Approximately(new EveryAttribute(2f, IntervalUnit.Minutes).Seconds, 120f))
				return UnitTestResult.Fail("Minutes conversion failed");
			if (!Mathf.Approximately(new EveryAttribute(1f, IntervalUnit.Hours).Seconds, 3600f))
				return UnitTestResult.Fail("Hours conversion failed");

			var offsetUnit = new EveryAttribute(500f, IntervalUnit.Milliseconds, 100f, 300f);
			if (!Mathf.Approximately(offsetUnit.OffsetMinSeconds, 0.1f) || !Mathf.Approximately(offsetUnit.OffsetMaxSeconds, 0.3f))
				return UnitTestResult.Fail("Offset units conversion failed");

			return UnitTestResult.Pass("Interval units convert to seconds");
		}

		[UnitTest(name: "Interval ticks: offset delays only the first tick", category: "Intervals")]
		public static UnitTestResult OffsetDelaysFirstTickOnly()
		{
			var registry = new IntervalTickRegistry();
			var target = new OffsetTarget();
			registry.Register(target);

			registry.Tick(1.49f);
			if (target.Count != 0)
				return UnitTestResult.Fail($"Timer fired before interval plus offset: {target.Count}");

			registry.Tick(0.02f);
			if (target.Count != 1)
				return UnitTestResult.Fail($"Expected first fire after offset, got {target.Count}");

			registry.Tick(0.5f);
			if (target.Count != 1)
				return UnitTestResult.Fail("Timer fired before completing the next interval");
			registry.Tick(0.5f);
			if (target.Count != 2)
				return UnitTestResult.Fail($"Expected second fire after a full interval, got {target.Count}");

			return UnitTestResult.Pass("Offset delays the first tick and subsequent intervals run normally");
		}

		[UnitTest(name: "Interval ticks: offset range stays within bounds", category: "Intervals")]
		public static UnitTestResult OffsetRangeStaysWithinBounds()
		{
			var registry = new IntervalTickRegistry();
			var target = new OffsetRangeTarget();
			registry.Register(target);

			registry.Tick(1.24f);
			if (target.Count != 0)
				return UnitTestResult.Fail("Timer fired before the minimum offset elapsed");

			registry.Tick(0.52f);
			if (target.Count != 1)
				return UnitTestResult.Fail("Timer did not fire after the maximum offset elapsed");

			return UnitTestResult.Pass("Random offset fires within interval + min/max offset bounds");
		}

		[UnitTest(name: "Interval ticks: multiple intervals fire independently", category: "Intervals")]
		public static UnitTestResult MultipleIntervalsFireIndependently()
		{
			var registry = new IntervalTickRegistry();
			var target = new MultiTimerTarget();
			registry.Register(target);

			// 20 x 0.25s = 5s exactly
			for (int i = 0; i < 20; i++)
				registry.Tick(0.25f);

			if (target.FastCount != 5)
				return UnitTestResult.Fail($"Expected 5 fast ticks, got {target.FastCount}");
			if (target.MillisecondCount != 20)
				return UnitTestResult.Fail($"Expected 20 millisecond ticks, got {target.MillisecondCount}");
			if (target.SlowCount != 1)
				return UnitTestResult.Fail($"Expected 1 slow tick, got {target.SlowCount}");
			if (target.MinuteCount != 0)
				return UnitTestResult.Fail($"Expected 0 minute ticks, got {target.MinuteCount}");

			return UnitTestResult.Pass("Multiple intervals on one target fire independently");
		}

		[UnitTest(name: "Interval ticks: reset does not catch up after a long frame", category: "Intervals")]
		public static UnitTestResult LongFrameDoesNotBurst()
		{
			var registry = new IntervalTickRegistry();
			var target = new MultiTimerTarget();
			registry.Register(target);

			registry.Tick(3.5f);
			if (target.FastCount != 1)
				return UnitTestResult.Fail($"Expected one fire after long frame, got {target.FastCount}");

			registry.Tick(0.5f);
			if (target.FastCount != 1)
				return UnitTestResult.Fail("Timer fired before completing a fresh interval");
			registry.Tick(0.5f);
			if (target.FastCount != 2)
				return UnitTestResult.Fail($"Expected second fire after another full interval, got {target.FastCount}");

			return UnitTestResult.Pass("Timers reset elapsed time on fire instead of bursting");
		}

		[UnitTest(name: "Interval ticks: duplicate registration and unregister", category: "Intervals")]
		public static UnitTestResult DuplicateAndUnregister()
		{
			var registry = new IntervalTickRegistry();
			var target = new MultiTimerTarget();
			registry.Register(target);
			registry.Register(target);

			registry.Tick(1f);
			if (target.FastCount != 1)
				return UnitTestResult.Fail($"Duplicate registration fired twice: {target.FastCount}");

			registry.Unregister(target);
			registry.Tick(5f);
			if (target.FastCount != 1)
				return UnitTestResult.Fail("Unregistered target still ticked");

			return UnitTestResult.Pass("Duplicate registration is ignored and unregister stops ticking");
		}

		[UnitTest(name: "Interval ticks: invalid attributed methods are skipped", category: "Intervals")]
		public static UnitTestResult InvalidMethodsSkipped()
		{
			var registry = new IntervalTickRegistry();
			var target = new InvalidTarget();
			registry.Register(target);

			registry.Tick(1f);
			if (target.Count != 1)
				return UnitTestResult.Fail($"Expected only the valid method to run, got count {target.Count}");

			return UnitTestResult.Pass("Invalid [Every] methods are ignored");
		}

		[UnitTest(name: "Interval ticks: unregister and register during tick", category: "Intervals")]
		public static UnitTestResult MutationDuringTick()
		{
			var registry = new IntervalTickRegistry();
			var selfRemoving = new SelfUnregisteringTarget { Registry = registry };
			registry.Register(selfRemoving);

			registry.Tick(1f);
			registry.Tick(1f);
			if (selfRemoving.Count != 1)
				return UnitTestResult.Fail($"Self-unregistering target ticked {selfRemoving.Count} times");

			var spawned = new SpawnedTarget();
			var spawner = new SpawningTarget { Registry = registry, Spawned = spawned };
			registry.Register(spawner);

			registry.Tick(1f);
			if (spawner.Count != 1 || spawned.Count != 0)
				return UnitTestResult.Fail($"Unexpected first tick counts: spawner={spawner.Count}, spawned={spawned.Count}");

			registry.Tick(1f);
			if (spawner.Count != 2 || spawned.Count != 1)
				return UnitTestResult.Fail($"Unexpected second tick counts: spawner={spawner.Count}, spawned={spawned.Count}");

			return UnitTestResult.Pass("Register/unregister during tick is deferred safely");
		}
	}
}
