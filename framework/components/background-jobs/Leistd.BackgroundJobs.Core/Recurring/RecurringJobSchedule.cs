using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Leistd.BackgroundJobs.Recurring;

/// <summary>周期任务的排期：把时间切成首尾相接的时段，每个时段执行一次。</summary>
/// <remarks>时段按 UTC 对齐到固定起点，不同副本与重启前后算出同一时段。</remarks>
public abstract class RecurringJobSchedule
{
    private protected RecurringJobSchedule()
    {
    }

    /// <summary>每隔固定时长执行一次，时段从 UTC 纪元起按该时长对齐。</summary>
    /// <remarks>时段开始后按任务名错开执行，见 <see cref="GetRunOffset"/>；要求准点执行时用 <see cref="DailyAt"/>。</remarks>
    /// <param name="interval">间隔，不小于 1 秒。</param>
    public static RecurringJobSchedule Every(TimeSpan interval)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, TimeSpan.FromSeconds(1));

        return new IntervalSchedule(interval);
    }

    /// <summary>每天在指定的 UTC 时刻执行一次。</summary>
    /// <param name="timeOfDayUtc">UTC 时刻。</param>
    public static RecurringJobSchedule DailyAt(TimeOnly timeOfDayUtc) => new DailySchedule(timeOfDayUtc);

    /// <summary>返回 <paramref name="now"/> 所在时段的起点。</summary>
    /// <param name="now">当前时刻。</param>
    public abstract DateTimeOffset GetSlot(DateTimeOffset now);

    /// <summary>返回 <paramref name="now"/> 之后下一时段的起点；实际执行时刻还要加上 <see cref="GetRunOffset"/>。</summary>
    /// <param name="now">当前时刻。</param>
    public abstract DateTimeOffset GetNextRun(DateTimeOffset now);

    /// <summary>返回任务在每个时段内的执行时刻相对时段起点的固定延迟，让同周期的任务不在同一刻起跑。</summary>
    /// <remarks>
    /// 只由任务名与排期决定，不同副本与重启前后一致。按间隔排期的小于间隔的一半且小于 1 分钟；按每日时刻排期的为零。
    /// </remarks>
    /// <param name="jobName">登记时的任务名。</param>
    public abstract TimeSpan GetRunOffset(string jobName);

    /// <summary>进程启动后首次执行前的最大随机延迟：按间隔排期的任务在此范围内先跑一次；按每日时刻排期的为零，只在排定时刻执行。</summary>
    public abstract TimeSpan MaxStartupJitter { get; }

    private sealed class IntervalSchedule(TimeSpan interval) : RecurringJobSchedule
    {
        public override DateTimeOffset GetSlot(DateTimeOffset now)
        {
            var utc = now.ToUniversalTime();
            return new DateTimeOffset(utc.UtcTicks - utc.UtcTicks % interval.Ticks, TimeSpan.Zero);
        }

        public override DateTimeOffset GetNextRun(DateTimeOffset now) => GetSlot(now) + interval;

        // 上限取间隔的一半：执行时刻离时段末尾太近，计时器稍晚就落进下一时段，隔一轮漏一次
        public override TimeSpan GetRunOffset(string jobName)
        {
            var spread = Math.Min(interval.TotalMilliseconds / 2, TimeSpan.FromMinutes(1).TotalMilliseconds);
            // string.GetHashCode 每个进程不同，各副本会算出不同的时刻
            var hash = BinaryPrimitives.ReadUInt32BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(jobName)));
            return TimeSpan.FromMilliseconds(Math.Floor(spread * hash / (1L << 32)));
        }

        public override TimeSpan MaxStartupJitter =>
            interval < TimeSpan.FromSeconds(30) ? interval : TimeSpan.FromSeconds(30);

        public override string ToString() => $"every {interval}";
    }

    private sealed class DailySchedule(TimeOnly timeOfDayUtc) : RecurringJobSchedule
    {
        public override DateTimeOffset GetSlot(DateTimeOffset now)
        {
            var today = TodayAt(now);
            return now.ToUniversalTime() >= today ? today : today.AddDays(-1);
        }

        public override DateTimeOffset GetNextRun(DateTimeOffset now) => GetSlot(now).AddDays(1);

        public override TimeSpan GetRunOffset(string jobName) => TimeSpan.Zero;

        public override TimeSpan MaxStartupJitter => TimeSpan.Zero;

        private DateTimeOffset TodayAt(DateTimeOffset now)
        {
            var utc = now.ToUniversalTime();
            return new DateTimeOffset(DateOnly.FromDateTime(utc.UtcDateTime), timeOfDayUtc, TimeSpan.Zero);
        }

        public override string ToString() => $"daily at {timeOfDayUtc:HH\\:mm} UTC";
    }
}
