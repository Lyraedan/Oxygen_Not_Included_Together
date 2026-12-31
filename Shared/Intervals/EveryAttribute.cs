using System;

namespace Shared.Intervals
{
    /// <summary>
    /// Marks a parameterless void instance method to be invoked on an interval.
    /// Intervals default to seconds; use <see cref="IntervalUnit"/> for other units.
    /// The optional offset is an extra initial delay before the first interval elapses;
    /// when a min/max range is supplied, each registration picks a random delay in that range.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class EveryAttribute : Attribute
    {
        public float Seconds { get; }
        public float OffsetMinSeconds { get; }
        public float OffsetMaxSeconds { get; }

        public EveryAttribute(float seconds) : this(seconds, IntervalUnit.Seconds, 0f, 0f)
        {
        }

        public EveryAttribute(float seconds, float offsetSeconds) : this(seconds, IntervalUnit.Seconds, offsetSeconds, offsetSeconds)
        {
        }

        public EveryAttribute(float seconds, float offsetMinSeconds, float offsetMaxSeconds) : this(seconds, IntervalUnit.Seconds, offsetMinSeconds, offsetMaxSeconds)
        {
        }

        public EveryAttribute(float value, IntervalUnit unit) : this(value, unit, 0f, 0f)
        {
        }

        public EveryAttribute(float value, IntervalUnit unit, float offsetValue) : this(value, unit, offsetValue, offsetValue)
        {
        }

        public EveryAttribute(float value, IntervalUnit unit, float offsetMinValue, float offsetMaxValue)
        {
            Seconds = ConvertToSeconds(value, unit);
            OffsetMinSeconds = ConvertToSeconds(offsetMinValue, unit);
            OffsetMaxSeconds = ConvertToSeconds(offsetMaxValue, unit);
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
