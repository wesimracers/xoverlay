using System.Collections.Concurrent;

namespace Wsr.Tests;

/// <summary>A clock that stands still until a test moves it, so that hours pass in milliseconds. Timers ring in their order while it moves.</summary>
/// <param name="running">How many seconds the PC has been running when the test begins.</param>
internal sealed class FakeTime(double running = 3600) : TimeProvider
{
    private static readonly DateTimeOffset _start = new(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);
    private readonly List<Alarm> _alarms = [];
    private DateTimeOffset _now = _start;

    /// <summary>Waits end at once; the test only looks at how long they would have been.</summary>
    public bool Hurry { get; init; }
    public ConcurrentQueue<TimeSpan> Waits { get; } = new();

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => (GetUtcNow() - _start + TimeSpan.FromSeconds(running)).Ticks;
    public double Seconds => GetTimestamp() / (double)TimestampFrequency;

    /// <summary>Timers that are running now.</summary>
    public int Running
    {
        get
        {
            lock (_alarms) return _alarms.Count;
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_alarms) return _now;
    }

    public void Set(DateTimeOffset now)
    {
        lock (_alarms) _now = now;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var alarm = new Alarm(this, () => callback(state));
        if (Hurry && dueTime >= TimeSpan.Zero)
        {
            Waits.Enqueue(dueTime);
            _ = Task.Run(alarm.Ring);
        }
        else alarm.Change(dueTime, period);
        return alarm;
    }

    public void Advance(double seconds)
    {
        var end = GetUtcNow().AddSeconds(seconds);
        while (true)
        {
            Alarm? next;
            lock (_alarms)
            {
                next = _alarms.Where(alarm => alarm.Due <= end).MinBy(alarm => alarm.Due);
                _now = next is null ? end : next.Due > _now ? next.Due : _now;
                if (next is null) return;
                if (next.Period > TimeSpan.Zero) next.Due += next.Period;
                else _alarms.Remove(next);
            }
            next.Ring();
        }
    }

    /// <summary>
    /// Lets others work until something is true, and time pass in small steps. With <paramref name="step"/> 0 the clock stands
    /// still: right for everything that must happen at once, and exact on a busy machine.
    /// </summary>
    public async Task Until(Func<bool> condition, double step = 0.1, int most = 3000)
    {
        // While our clock stands still, waiting longer changes nothing but the chance of a starved thread.
        var started = Environment.TickCount64;
        for (var i = 0; i < most || (step == 0 && Environment.TickCount64 - started < 20_000); i++)
        {
            if (condition()) return;
            // First without moving the clock: most things only need another thread to run.
            if (i % 3 == 2) Advance(step);
            await Task.Delay(i < 30 ? 0 : 1);
            if (i < 30) await Task.Yield();
        }
        Assert.Fail("It never happened.");
    }

    private sealed class Alarm(FakeTime time, Action ring) : ITimer
    {
        public DateTimeOffset Due;
        public TimeSpan Period;
        public Action Ring => ring;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time._alarms)
            {
                time._alarms.Remove(this);
                if (dueTime < TimeSpan.Zero) return true;
                (Due, Period) = (time._now + dueTime, period);
                time._alarms.Add(this);
            }
            return true;
        }

        public void Dispose()
        {
            lock (time._alarms) time._alarms.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}
