using Shared.Intervals;
using Shared.Profiling;
using UnityEngine;

namespace ONI_Together.Misc
{
    /// <summary>
    /// Drives registered <see cref="IIntervalTickable"/> instances from a persistent component.
    /// </summary>
    internal sealed class IntervalTickScheduler : MonoBehaviour
    {
        private static IntervalTickScheduler _instance;
        private static readonly IntervalTickRegistry Registry = new IntervalTickRegistry();

        public static void Register(IIntervalTickable target)
        {
            Registry.Register(target);
        }

        public static void Unregister(IIntervalTickable target)
        {
            Registry.Unregister(target);
        }

        private void Update()
        {
            using var _ = Profiler.Scope();
            Registry.Tick(Time.unscaledDeltaTime);
        }

        private void OnDestroy()
        {
            if (_instance == this)
                _instance = null;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(this);
                return;
            }
            _instance = this;
        }
    }
}
