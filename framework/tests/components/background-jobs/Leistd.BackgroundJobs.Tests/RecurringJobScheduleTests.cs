using Leistd.BackgroundJobs.Recurring;
using Xunit;

namespace Leistd.BackgroundJobs.Tests;

/// <summary>排期把时间切成按 UTC 对齐的时段：不同副本、重启前后算出的是同一个时段。</summary>
/// <remarks>
/// 时段若相对进程启动时间计算，两个副本的"同一时段"就对不上，集群水位比对失效，任务会在每个副本各跑一遍。
/// </remarks>
public class RecurringJobScheduleTests
{
    private static DateTimeOffset At(string value) => DateTimeOffset.Parse(value, null, System.Globalization.DateTimeStyles.AssumeUniversal);

    [Theory]
    [InlineData("2026-09-20T10:07:30Z", "2026-09-20T10:05:00Z", "2026-09-20T10:10:00Z")]
    [InlineData("2026-09-20T10:05:00Z", "2026-09-20T10:05:00Z", "2026-09-20T10:10:00Z")]
    [InlineData("2026-09-20T18:07:30+08:00", "2026-09-20T10:05:00Z", "2026-09-20T10:10:00Z")]
    public void An_interval_schedule_aligns_slots_to_the_utc_epoch(string now, string slot, string next)
    {
        var schedule = RecurringJobSchedule.Every(TimeSpan.FromMinutes(5));

        Assert.Equal(At(slot), schedule.GetSlot(At(now)));
        Assert.Equal(At(next), schedule.GetNextRun(At(now)));
    }

    [Theory]
    [InlineData("2026-09-20T17:59:59Z", "2026-09-19T18:00:00Z", "2026-09-20T18:00:00Z")]
    [InlineData("2026-09-20T18:00:00Z", "2026-09-20T18:00:00Z", "2026-09-21T18:00:00Z")]
    [InlineData("2026-09-20T23:30:00Z", "2026-09-20T18:00:00Z", "2026-09-21T18:00:00Z")]
    public void A_daily_schedule_slots_run_from_one_time_of_day_to_the_next(string now, string slot, string next)
    {
        var schedule = RecurringJobSchedule.DailyAt(new TimeOnly(18, 0));

        Assert.Equal(At(slot), schedule.GetSlot(At(now)));
        Assert.Equal(At(next), schedule.GetNextRun(At(now)));
    }

    [Fact]
    public void A_sub_second_interval_is_rejected()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => RecurringJobSchedule.Every(TimeSpan.FromMilliseconds(500)));
        Assert.Equal("interval", exception.ParamName);
    }

    [Fact]
    public void A_one_second_interval_is_accepted()
    {
        var schedule = RecurringJobSchedule.Every(TimeSpan.FromSeconds(1));

        Assert.Equal(At("2026-09-20T10:07:31Z"), schedule.GetNextRun(At("2026-09-20T10:07:30.500Z")));
    }

    // 写死期望值：换算法或改用进程随机的哈希都会让滚动发布期间新旧副本算出不同时刻
    [Theory]
    [InlineData("orders.sweep", 60, 25_065)]
    [InlineData("orders.sweep", 3600, 50_130)]
    [InlineData("reports.refresh", 60, 17_487)]
    public void An_interval_schedule_offsets_each_job_by_its_name(string jobName, int intervalSeconds, int offsetMilliseconds)
        => Assert.Equal(
            TimeSpan.FromMilliseconds(offsetMilliseconds),
            RecurringJobSchedule.Every(TimeSpan.FromSeconds(intervalSeconds)).GetRunOffset(jobName));

    [Theory]
    [InlineData(1, 500)]
    [InlineData(60, 30_000)]
    [InlineData(86_400, 60_000)]
    public void Run_offsets_spread_jobs_within_half_the_interval_and_one_minute(int intervalSeconds, int limitMilliseconds)
    {
        var schedule = RecurringJobSchedule.Every(TimeSpan.FromSeconds(intervalSeconds));
        var offsets = Enumerable.Range(0, 200).Select(i => schedule.GetRunOffset($"job-{i}").TotalMilliseconds).ToList();

        Assert.All(offsets, offset => Assert.InRange(offset, 0, limitMilliseconds - 1));
        // 四等分后每一段都有任务，不是挤在一头
        Assert.Equal(4, offsets.Select(offset => (int)(offset * 4 / limitMilliseconds)).Distinct().Count());
    }

    [Fact]
    public void A_daily_schedule_has_no_run_offset()
        => Assert.Equal(TimeSpan.Zero, RecurringJobSchedule.DailyAt(new TimeOnly(18, 0)).GetRunOffset("orders.sweep"));
}
