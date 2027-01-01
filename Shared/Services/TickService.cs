using System;
using System.Collections.Generic;

namespace Shared.Services
{
    /// <summary>
    /// Central batched interval ticker for many registered targets. Callers drive it with
    /// <see cref="Tick"/>; the service accumulates time and invokes a single callback for
    /// each registered target when its interval elapses.
    /// </summary>
    public sealed class TickService<T> where T : class
    {
        private readonly Action<T> _onTick;
        private readonly List<T> _targets = new List<T>();
        private readonly Dictionary<T, int> _indices = new Dictionary<T, int>();
        private readonly HashSet<T> _registered = new HashSet<T>();
        private readonly List<T> _pendingAdds = new List<T>();
        private readonly List<T> _pendingRemovals = new List<T>();
        private readonly HashSet<T> _pendingRemovalSet = new HashSet<T>();
        private float _intervalSeconds;
        private float _accumulator;
        private bool _ticking;

        public TickService(float intervalSeconds, Action<T> onTick)
        {
            if (!(intervalSeconds > 0f) || float.IsNaN(intervalSeconds) || float.IsInfinity(intervalSeconds))
                throw new ArgumentOutOfRangeException(nameof(intervalSeconds), "Interval must be a positive finite number.");
            _onTick = onTick ?? throw new ArgumentNullException(nameof(onTick));
            _intervalSeconds = intervalSeconds;
        }

        public float IntervalSeconds
        {
            get => _intervalSeconds;
            set
            {
                if (!(value > 0f) || float.IsNaN(value) || float.IsInfinity(value))
                    throw new ArgumentOutOfRangeException(nameof(value), "Interval must be a positive finite number.");
                _intervalSeconds = value;
            }
        }

        public int Count => _targets.Count;

        public void Register(T target)
        {
            if (target == null || !_registered.Add(target))
                return;

            if (_ticking)
            {
                _pendingAdds.Add(target);
                return;
            }

            _indices[target] = _targets.Count;
            _targets.Add(target);
        }

        public void Unregister(T target)
        {
            if (target == null || !_registered.Remove(target))
                return;

            if (_ticking)
            {
                if (_indices.ContainsKey(target) && _pendingRemovalSet.Add(target))
                    _pendingRemovals.Add(target);
                return;
            }

            RemoveNow(target);
        }

        public void Clear()
        {
            _targets.Clear();
            _indices.Clear();
            _registered.Clear();
            _pendingAdds.Clear();
            _pendingRemovals.Clear();
            _pendingRemovalSet.Clear();
            _accumulator = 0f;
        }

        public void ResetTimer()
        {
            _accumulator = 0f;
        }

        public bool Tick(float deltaTime)
        {
            if (!(deltaTime > 0f))
                return false;

            _accumulator += deltaTime;
            if (_accumulator < _intervalSeconds)
                return false;
            _accumulator = 0f;

            _ticking = true;
            try
            {
                int count = _targets.Count;
                for (int i = 0; i < count; i++)
                {
                    var target = _targets[i];
                    if (target == null)
                        continue;
                    if (_pendingRemovalSet.Count > 0 && _pendingRemovalSet.Contains(target))
                        continue;
                    _onTick(target);
                }
            }
            finally
            {
                _ticking = false;
                FlushPending();
            }
            return true;
        }

        private void RemoveNow(T target)
        {
            if (!_indices.TryGetValue(target, out int index))
                return;

            int last = _targets.Count - 1;
            if (index != last)
            {
                var moved = _targets[last];
                _targets[index] = moved;
                _indices[moved] = index;
            }
            _targets.RemoveAt(last);
            _indices.Remove(target);
        }

        private void FlushPending()
        {
            if (_pendingRemovals.Count > 0)
            {
                for (int i = 0; i < _pendingRemovals.Count; i++)
                    RemoveNow(_pendingRemovals[i]);
                _pendingRemovals.Clear();
                _pendingRemovalSet.Clear();
            }

            if (_pendingAdds.Count > 0)
            {
                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    var target = _pendingAdds[i];
                    if (!_registered.Contains(target) || _indices.ContainsKey(target))
                        continue;
                    _indices[target] = _targets.Count;
                    _targets.Add(target);
                }
                _pendingAdds.Clear();
            }
        }
    }
}
