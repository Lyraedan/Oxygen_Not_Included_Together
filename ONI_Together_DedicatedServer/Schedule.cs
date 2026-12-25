using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ONI_Together_DedicatedServer
{
    internal sealed class Schedule
    {
        // The start scripts, Docker and systemd start the server again after this exit code
        public const int RestartExitCode = 75;
        private static readonly int[] WarnMinutes = { 10, 5, 1 };

        private string _times = string.Empty;
        private DateTime _restart = DateTime.MaxValue;
        private int _warned = int.MaxValue;

        public static bool TryParse(string text, out string[] times)
        {
            var parsed = new SortedSet<string>(StringComparer.Ordinal);
            times = Array.Empty<string>();
            foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!TimeOnly.TryParseExact(part, new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || parsed.Count >= 24)
                    return false;
                parsed.Add(time.ToString("HH:mm", CultureInfo.InvariantCulture));
            }
            times = parsed.ToArray();
            return true;
        }

        public static DateTime Next(IEnumerable<string> times, DateTime now) =>
            times.Select(t => now.Date + TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan())
                .Select(t => t > now ? t : t.AddDays(1)).DefaultIfEmpty(DateTime.MaxValue).Min();

        // Returns the minutes players should be warned about, 0 when it is time, null if there is nothing to do
        public int? Check(string[] times, DateTime now)
        {
            string key = string.Join(",", times);
            if (key != _times)
            {
                _times = key;
                _restart = Next(times, now);
                _warned = int.MaxValue;
            }
            if (_restart == DateTime.MaxValue)
                return null;

            double left = (_restart - now).TotalMinutes;
            if (left <= 0)
            {
                // A PC that slept through the time restarts at the next one
                bool due = left > -5;
                _restart = Next(times, now);
                _warned = int.MaxValue;
                return due ? 0 : null;
            }

            int warn = WarnMinutes.Where(m => left <= m && m < _warned).DefaultIfEmpty(0).Min();
            if (warn == 0)
                return null;
            _warned = warn;
            return left > warn - 0.5 ? warn : null;
        }
    }
}
