using System;
using Shared.Services;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class TickServiceTests
    {
        private sealed class TickTarget
        {
            public int Count;
            public Action<TickTarget> OnTick;
        }

        [UnitTest(name: "Tick service fires after interval and resets timer", category: "Intervals")]
        public static UnitTestResult FiresAfterIntervalAndResets()
        {
            var service = new TickService<TickTarget>(0.5f, t => t.Count++);
            var target = new TickTarget();
            service.Register(target);

            if (service.Tick(0.25f))
                return UnitTestResult.Fail("Tick fired before the interval elapsed");
            if (target.Count != 0)
                return UnitTestResult.Fail($"Target fired early: {target.Count}");

            if (!service.Tick(0.25f))
                return UnitTestResult.Fail("Tick did not report firing at the interval");
            if (target.Count != 1)
                return UnitTestResult.Fail($"Expected one tick, got {target.Count}");

            service.Tick(0.5f);
            if (target.Count != 2)
                return UnitTestResult.Fail($"Expected second tick after a fresh interval, got {target.Count}");

            return UnitTestResult.Pass("Tick service accumulates time and resets after firing");
        }

        [UnitTest(name: "Tick service does not burst after a long frame", category: "Intervals")]
        public static UnitTestResult LongFrameDoesNotBurst()
        {
            var service = new TickService<TickTarget>(0.5f, t => t.Count++);
            var target = new TickTarget();
            service.Register(target);

            service.Tick(5f);
            if (target.Count != 1)
                return UnitTestResult.Fail($"Long frame fired {target.Count} times, expected 1");

            if (service.Tick(0.49f) || target.Count != 1)
                return UnitTestResult.Fail("Timer fired before a fresh interval elapsed");

            service.Tick(0.01f);
            if (target.Count != 2)
                return UnitTestResult.Fail($"Expected second tick after fresh interval, got {target.Count}");

            return UnitTestResult.Pass("Long frames reset the timer instead of catching up");
        }

        [UnitTest(name: "Tick service ignores duplicates and stops unregistered targets", category: "Intervals")]
        public static UnitTestResult DuplicateAndUnregister()
        {
            var service = new TickService<TickTarget>(1f, t => t.Count++);
            var target = new TickTarget();
            service.Register(target);
            service.Register(target);

            service.Tick(1f);
            if (target.Count != 1)
                return UnitTestResult.Fail($"Duplicate registration fired {target.Count} times");
            if (service.Count != 1)
                return UnitTestResult.Fail($"Expected count 1, got {service.Count}");

            service.Unregister(target);
            service.Tick(1f);
            if (target.Count != 1)
                return UnitTestResult.Fail("Unregistered target still fired");
            if (service.Count != 0)
                return UnitTestResult.Fail($"Expected count 0 after unregister, got {service.Count}");

            return UnitTestResult.Pass("Duplicate registration is ignored and unregister stops ticking");
        }

        [UnitTest(name: "Tick service defers changes made during a tick", category: "Intervals")]
        public static UnitTestResult MutationDuringTick()
        {
            var service = new TickService<TickTarget>(1f, t =>
            {
                if (t.OnTick != null)
                    t.OnTick(t);
                else
                    t.Count++;
            });
            var first = new TickTarget();
            var added = new TickTarget();
            var removed = new TickTarget();
            first.OnTick = _ =>
            {
                first.Count++;
                service.Register(added);
                service.Unregister(removed);
            };
            service.Register(first);
            service.Register(removed);

            service.Tick(1f);
            if (first.Count != 1 || added.Count != 0 || removed.Count != 0)
                return UnitTestResult.Fail(
                    $"Unexpected first tick counts: first={first.Count}, added={added.Count}, removed={removed.Count}");

            service.Tick(1f);
            if (first.Count != 2 || added.Count != 1 || removed.Count != 0)
                return UnitTestResult.Fail(
                    $"Unexpected second tick counts: first={first.Count}, added={added.Count}, removed={removed.Count}");

            return UnitTestResult.Pass("Register/unregister during tick is deferred safely");
        }

        [UnitTest(name: "Tick service reset and clear behavior", category: "Intervals")]
        public static UnitTestResult ResetAndClear()
        {
            var service = new TickService<TickTarget>(0.5f, t => t.Count++);
            var target = new TickTarget();
            service.Register(target);

            service.Tick(0.4f);
            service.ResetTimer();
            if (service.Tick(0.4f) || target.Count != 0)
                return UnitTestResult.Fail("ResetTimer did not clear accumulated time");

            service.Tick(0.1f);
            if (target.Count != 1)
                return UnitTestResult.Fail("Timer did not fire after reset interval");

            service.Clear();
            service.Tick(1f);
            if (service.Count != 0 || target.Count != 1)
                return UnitTestResult.Fail("Clear did not empty the service");

            return UnitTestResult.Pass("ResetTimer and Clear behave correctly");
        }
    }
}
