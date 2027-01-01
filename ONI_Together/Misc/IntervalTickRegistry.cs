using System;
using System.Collections.Generic;
using System.Reflection;
using ONI_Together.DebugTools;
using Shared.Intervals;
using UnityEngine;

namespace ONI_Together.Misc
{
    /// <summary>
    /// Owns interval method timing for registered <see cref="IIntervalTickable"/> instances.
    /// Reflection only runs when a type is first seen; ticking is allocation-free.
    /// </summary>
    internal sealed class IntervalTickRegistry
    {
        private const BindingFlags MethodFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const float DueEpsilon = 1e-5f;
        private static readonly Dictionary<Type, TimerBinding[]> BindingsByType = new Dictionary<Type, TimerBinding[]>();

        private struct TimerBinding
        {
            public MethodInfo Method;
            public float Interval;
            public float OffsetMin;
            public float OffsetMax;
        }

        private struct TimerRuntime
        {
            public System.Action Callback;
            public float Interval;
            public float NextDue;
        }

        private sealed class Registration
        {
            public IIntervalTickable Target;
            public TimerRuntime[] Timers;
            public bool Removed;
        }

        private struct HeapEntry
        {
            public float NextDue;
            public Registration Registration;
            public int TimerIndex;
        }

        private readonly Dictionary<IIntervalTickable, Registration> _byTarget = new Dictionary<IIntervalTickable, Registration>();
        private readonly List<HeapEntry> _heap = new List<HeapEntry>();
        private readonly List<Registration> _pendingAdds = new List<Registration>();
        private readonly System.Random _random = new System.Random();
        private float _now;
        private int _liveTimers;
        private int _registrationCount;
        private bool _ticking;

        public int Count => _registrationCount;

        public void Register(IIntervalTickable target)
        {
            if (target == null || _byTarget.ContainsKey(target))
                return;

            var bindings = GetBindings(target.GetType());
            if (bindings.Length == 0)
                return;

            var timers = new TimerRuntime[bindings.Length];
            int timerCount = 0;
            for (int i = 0; i < bindings.Length; i++)
            {
                System.Action callback;
                try
                {
                    callback = (System.Action)Delegate.CreateDelegate(typeof(System.Action), target, bindings[i].Method);
                }
                catch (Exception ex)
                {
                    DebugConsole.LogWarning($"[IntervalTick] Failed to bind {target.GetType().Name}.{bindings[i].Method.Name}: {ex.Message}");
                    continue;
                }

                float offset = ResolveOffset(bindings[i]);
                timers[timerCount++] = new TimerRuntime
                {
                    Callback = callback,
                    Interval = bindings[i].Interval,
                    NextDue = _now + bindings[i].Interval + offset,
                };
            }

            if (timerCount == 0)
                return;
            if (timerCount != timers.Length)
                Array.Resize(ref timers, timerCount);

            var registration = new Registration
            {
                Target = target,
                Timers = timers,
            };
            _byTarget[target] = registration;
            _registrationCount++;
            _liveTimers += timers.Length;
            if (_ticking)
                _pendingAdds.Add(registration);
            else
                PushRegistration(registration);
        }

        public void Unregister(IIntervalTickable target)
        {
            if (target == null)
                return;
            if (!_byTarget.TryGetValue(target, out var registration))
                return;
            Remove(registration);
        }

        public void Clear()
        {
            _byTarget.Clear();
            _heap.Clear();
            _pendingAdds.Clear();
            _now = 0f;
            _liveTimers = 0;
            _registrationCount = 0;
        }

        public void Tick(float deltaTime)
        {
            if (!(deltaTime > 0f))
                return;

            _now += deltaTime;
            _ticking = true;
            try
            {
                while (_heap.Count > 0)
                {
                    var entry = _heap[0];
                    var registration = entry.Registration;
                    if (registration == null || registration.Removed)
                    {
                        PopHeap();
                        continue;
                    }
                    if (entry.NextDue > _now + DueEpsilon)
                        break;

                    PopHeap();
                    if (entry.TimerIndex < 0 || entry.TimerIndex >= registration.Timers.Length)
                        continue;

                    ref var timer = ref registration.Timers[entry.TimerIndex];
                    var target = registration.Target;
                    if (target is UnityEngine.Object unityTarget && unityTarget == null)
                    {
                        Remove(registration);
                        continue;
                    }

                    if (target is Behaviour behaviour && !behaviour.isActiveAndEnabled)
                    {
                        timer.NextDue = _now + timer.Interval;
                        PushHeap(new HeapEntry
                        {
                            NextDue = timer.NextDue,
                            Registration = registration,
                            TimerIndex = entry.TimerIndex,
                        });
                        continue;
                    }

                    timer.NextDue = _now + timer.Interval;
                    try
                    {
                        timer.Callback();
                    }
                    catch (Exception ex)
                    {
                        DebugConsole.LogException(ex);
                    }

                    if (!registration.Removed)
                    {
                        PushHeap(new HeapEntry
                        {
                            NextDue = timer.NextDue,
                            Registration = registration,
                            TimerIndex = entry.TimerIndex,
                        });
                    }
                }
            }
            finally
            {
                _ticking = false;
                FlushPending();
                CompactIfNeeded();
            }
        }

        private void Remove(Registration registration)
        {
            if (registration.Removed)
                return;
            registration.Removed = true;

            if (_byTarget.TryGetValue(registration.Target, out var existing) && ReferenceEquals(existing, registration))
                _byTarget.Remove(registration.Target);

            _registrationCount--;
            _liveTimers -= registration.Timers.Length;
        }

        private void FlushPending()
        {
            if (_pendingAdds.Count == 0)
                return;

            for (int i = 0; i < _pendingAdds.Count; i++)
            {
                var registration = _pendingAdds[i];
                if (!registration.Removed)
                    PushRegistration(registration);
            }
            _pendingAdds.Clear();
        }

        private void PushRegistration(Registration registration)
        {
            for (int i = 0; i < registration.Timers.Length; i++)
            {
                var timer = registration.Timers[i];
                PushHeap(new HeapEntry
                {
                    NextDue = timer.NextDue,
                    Registration = registration,
                    TimerIndex = i,
                });
            }
        }

        private void PushHeap(HeapEntry entry)
        {
            int index = _heap.Count;
            _heap.Add(entry);
            while (index > 0)
            {
                int parent = (index - 1) / 2;
                if (_heap[parent].NextDue <= entry.NextDue)
                    break;
                _heap[index] = _heap[parent];
                index = parent;
            }
            _heap[index] = entry;
        }

        private void PopHeap()
        {
            int last = _heap.Count - 1;
            _heap[0] = _heap[last];
            _heap.RemoveAt(last);
            if (_heap.Count == 0)
                return;

            var entry = _heap[0];
            int index = 0;
            while (true)
            {
                int left = index * 2 + 1;
                if (left >= _heap.Count)
                    break;

                int right = left + 1;
                int child = right < _heap.Count && _heap[right].NextDue < _heap[left].NextDue
                    ? right
                    : left;
                if (_heap[child].NextDue >= entry.NextDue)
                    break;

                _heap[index] = _heap[child];
                index = child;
            }
            _heap[index] = entry;
        }

        private void CompactIfNeeded()
        {
            if (_heap.Count <= _liveTimers * 4 + 256)
                return;

            _heap.Clear();
            foreach (var registration in _byTarget.Values)
            {
                if (!registration.Removed)
                    PushRegistration(registration);
            }
        }

        private static TimerBinding[] GetBindings(Type type)
        {
            if (BindingsByType.TryGetValue(type, out var cached))
                return cached;

            var list = new List<TimerBinding>();
            foreach (var method in type.GetMethods(MethodFlags))
            {
                var attribute = method.GetCustomAttribute<EveryAttribute>(inherit: true);
                if (attribute == null)
                    continue;
                if (Validate(type, method, attribute))
                    AddBinding(list, method, attribute);
            }

            // GetMethods omits private methods declared on base types.
            for (var baseType = type.BaseType; baseType != null; baseType = baseType.BaseType)
            {
                foreach (var method in baseType.GetMethods(MethodFlags | BindingFlags.DeclaredOnly))
                {
                    if (!method.IsPrivate)
                        continue;
                    var attribute = method.GetCustomAttribute<EveryAttribute>(inherit: false);
                    if (attribute == null)
                        continue;
                    if (Validate(type, method, attribute))
                        AddBinding(list, method, attribute);
                }
            }

            var bindings = list.ToArray();
            if (bindings.Length == 0)
                DebugConsole.LogWarning($"[IntervalTick] {type.Name} implements IIntervalTickable but has no valid [Every] methods.");

            BindingsByType[type] = bindings;
            return bindings;
        }

        private float ResolveOffset(TimerBinding binding)
        {
            if (binding.OffsetMax <= binding.OffsetMin)
                return binding.OffsetMin;
            return binding.OffsetMin + (float)(_random.NextDouble() * (binding.OffsetMax - binding.OffsetMin));
        }

        private static void AddBinding(List<TimerBinding> list, MethodInfo method, EveryAttribute attribute)
        {
            list.Add(new TimerBinding
            {
                Method = method,
                Interval = attribute.Seconds,
                OffsetMin = attribute.OffsetMinSeconds,
                OffsetMax = attribute.OffsetMaxSeconds,
            });
        }

        private static bool Validate(Type type, MethodInfo method, EveryAttribute attribute)
        {
            bool validInterval = attribute.Seconds > 0f
                && !float.IsNaN(attribute.Seconds)
                && !float.IsInfinity(attribute.Seconds);
            bool validOffset = attribute.OffsetMinSeconds >= 0f
                && attribute.OffsetMaxSeconds >= attribute.OffsetMinSeconds
                && !float.IsNaN(attribute.OffsetMinSeconds)
                && !float.IsNaN(attribute.OffsetMaxSeconds)
                && !float.IsInfinity(attribute.OffsetMinSeconds)
                && !float.IsInfinity(attribute.OffsetMaxSeconds);
            bool valid = method.ReturnType == typeof(void)
                && method.GetParameters().Length == 0
                && !method.IsAbstract
                && !method.IsStatic
                && !method.IsGenericMethodDefinition
                && !method.ContainsGenericParameters
                && validInterval
                && validOffset;

            if (!valid)
            {
                DebugConsole.LogWarning($"[IntervalTick] Ignoring {type.Name}.{method.Name}: [Every] methods must be parameterless void instance methods with a positive interval and a valid non-negative offset range.");
            }

            return valid;
        }
    }
}
