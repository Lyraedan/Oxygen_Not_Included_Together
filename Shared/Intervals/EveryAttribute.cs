using System;

namespace Shared.Intervals
{
    /// <summary>
    /// Marks a parameterless void instance method to be invoked on an interval.
    /// Intervals default to seconds; use <see cref="IntervalUnit"/> for other units.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class EveryAttribute : Attribute
    {
        public float Seconds { get; }

        public EveryAttribute(float seconds) : this(seconds, IntervalUnit.Seconds)
        {
        }

        public EveryAttribute(float value, IntervalUnit unit)
        {
            Seconds = ConvertToSeconds(value, unit);
        }

        private static float ConvertToSeconds(float value, IntervalUnit unit)
        {
            switch (unit)
            {
                case IntervalUnit.Milliseconds:
                    return value / 1000f;
                case IntervalUnit.Minutes:
                    return value * 60f;
                case IntervalUnit.Hours:
                    return value * 3600f;
                case IntervalUnit.Seconds:
                default:
                    return value;
            }
        }
    }
}
