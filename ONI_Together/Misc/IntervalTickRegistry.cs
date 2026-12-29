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
            public float Elapsed;
        }

        private sealed class Registration
        {
            public IIntervalTickable Target;
            public TimerRuntime[] Timers;
            public bool Removed;
        }

        private readonly Dictionary<IIntervalTickable, Registration> _byTarget = new Dictionary<IIntervalTickable, Registration>();
        private readonly List<Registration> _ordered = new List<Registration>();
        private readonly List<Registration> _pendingAdds = new List<Registration>();
        private readonly List<Registration> _pendingRemovals = new List<Registration>();
        private readonly System.Random _random = new System.Random();
        private bool _ticking;

        public int Count => _ordered.Count;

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
                    Elapsed = -offset,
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
            if (_ticking)
                _pendingAdds.Add(registration);
            else
                _ordered.Add(registration);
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
            _ordered.Clear();
            _pendingAdds.Clear();
            _pendingRemovals.Clear();
        }

        public void Tick(float deltaTime)
        {
            if (!(deltaTime > 0f))
                return;

            _ticking = true;
            try
            {
                int count = _ordered.Count;
                for (int i = 0; i < count; i++)
                {
                    var registration = _ordered[i];
                    if (registration.Removed)
                        continue;

                    var target = registration.Target;
                    if (target is UnityEngine.Object unityTarget && unityTarget == null)
                    {
                        Remove(registration);
                        continue;
                    }

                    if (target is Behaviour behaviour && !behaviour.isActiveAndEnabled)
                        continue;

                    var timers = registration.Timers;
                    for (int j = 0; j < timers.Length; j++)
                    {
                        ref var timer = ref timers[j];
                        timer.Elapsed += deltaTime;
                        if (timer.Elapsed < timer.Interval)
                            continue;

                        timer.Elapsed = 0f;
                        try
                        {
                            timer.Callback();
                        }
                        catch (Exception ex)
                        {
                            DebugConsole.LogException(ex);
                        }

                        if (registration.Removed)
                            break;
                    }
                }
            }
            finally
            {
                _ticking = false;
                FlushPending();
            }
        }

        private void Remove(Registration registration)
        {
            if (registration.Removed)
                return;
            registration.Removed = true;

            if (_byTarget.TryGetValue(registration.Target, out var existing) && ReferenceEquals(existing, registration))
                _byTarget.Remove(registration.Target);

            if (_ticking)
                _pendingRemovals.Add(registration);
            else
                _ordered.Remove(registration);
        }

        private void FlushPending()
        {
            if (_pendingRemovals.Count > 0)
            {
                for (int i = 0; i < _pendingRemovals.Count; i++)
                    _ordered.Remove(_pendingRemovals[i]);
                _pendingRemovals.Clear();
            }

            if (_pendingAdds.Count > 0)
            {
                for (int i = 0; i < _pendingAdds.Count; i++)
                {
                    var registration = _pendingAdds[i];
                    if (!registration.Removed)
                        _ordered.Add(registration);
                }
                _pendingAdds.Clear();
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
