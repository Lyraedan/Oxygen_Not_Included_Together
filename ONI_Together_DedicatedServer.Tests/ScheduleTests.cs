using System;
using System.IO;
using System.Linq;
using ONI_Together_DedicatedServer;
using ONI_Together_DedicatedServer.ONI;
using Xunit;

public class ScheduleTests
{
    private static readonly DateTime Day = new(2026, 12, 1);

    [Fact]
    public void It_warns_three_times_restarts_once_and_waits_for_the_next_day()
    {
        var schedule = new Schedule();
        string[] times = { "04:00" };
        var seen = Enumerable.Range(0, 24 * 60 * 12)
            .Select(i => Day.AddHours(3).AddSeconds(5 * i))
            .Select(now => (now, result: schedule.Check(times, now)))
            .Where(x => x.result != null).ToList();
        Assert.Equal(new int?[] { 10, 5, 1, 0 }, seen.Select(x => x.result));
        Assert.Equal(Day.AddHours(4), seen[^1].now);
        Assert.Equal(10, schedule.Check(times, Day.AddDays(1).AddHours(3).AddMinutes(50)));
    }

    [Fact]
    public void A_server_that_starts_again_in_the_same_minute_does_not_restart_again()
    {
        var schedule = new Schedule();
        Assert.Null(schedule.Check(new[] { "04:00" }, Day.AddHours(4).AddSeconds(20)));
        Assert.Null(schedule.Check(new[] { "04:00" }, Day.AddHours(4).AddSeconds(50)));
    }

    [Fact]
    public void A_missed_time_is_skipped_and_no_times_do_nothing()
    {
        var schedule = new Schedule();
        Assert.Null(schedule.Check(new[] { "04:00" }, Day.AddHours(3)));
        Assert.Null(schedule.Check(new[] { "04:00" }, Day.AddHours(6)));
        Assert.Null(schedule.Check(Array.Empty<string>(), Day.AddHours(6)));
    }

    [Theory]
    [InlineData("", true, "")]
    [InlineData("16:00, 4:00,16:00", true, "04:00,16:00")]
    [InlineData("24:00", false, "")]
    [InlineData("4", false, "")]
    public void Times_are_read_strictly(string text, bool ok, string expected)
    {
        Assert.Equal(ok, Schedule.TryParse(text, out var times));
        Assert.Equal(expected, string.Join(",", times));
    }

    [Fact]
    public void Scheduled_backups_keep_the_interval_skip_the_same_save_and_drop_old_ones()
    {
        string root = Path.Combine(Path.GetTempPath(), "oni-schedule-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SaveStore(root);
            var hour = TimeSpan.FromHours(1);
            var keep = TimeSpan.FromDays(2);
            var now = DateTime.UtcNow;
            Assert.True(store.KeepScheduled(new byte[] { 1 }, now.AddDays(-3), hour, keep));
            Assert.True(store.KeepScheduled(new byte[] { 2 }, now.AddHours(-2), hour, keep));
            Assert.False(store.KeepScheduled(new byte[] { 2 }, now, hour, keep));
            Assert.True(store.KeepScheduled(new byte[] { 3 }, now, hour, keep));
            Assert.False(store.KeepScheduled(new byte[] { 4 }, now.AddMinutes(30), hour, keep));
            Assert.Equal(new[] { 2, 3 }, store.ListBackups().Select(b => (int)store.ReadBackup(b.name)![0]).OrderBy(b => b));
            Assert.All(store.ListBackups(), b => Assert.StartsWith("backups/timed-", b.name));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
