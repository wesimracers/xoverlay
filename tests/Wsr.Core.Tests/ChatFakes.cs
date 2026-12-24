using System.Collections.Concurrent;
using System.Text;
using System.Threading.Channels;
using Wsr.Core.Chat;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>A clock that stands still until a test moves it, so that hours pass in milliseconds.</summary>
internal sealed class FakeTime : TimeProvider
{
    private readonly List<Alarm> _alarms = [];
    private DateTimeOffset _now = new(2026, 12, 24, 18, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => GetUtcNow().Ticks;
    public double Seconds => GetTimestamp() / (double)TimestampFrequency;

    /// <summary>Timers that are running now.</summary>
    public int Running
    {
        get
        {
            lock (_alarms) return _alarms.Count(alarm => alarm.Due < DateTimeOffset.MaxValue);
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
        var alarm = new Alarm(this, callback, state);
        alarm.Change(dueTime, period);
        lock (_alarms) _alarms.Add(alarm);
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
                if (next is not null) next.Due = DateTimeOffset.MaxValue;
            }
            if (next is null) return;
            next.Ring();
        }
    }

    /// <summary>
    /// Lets others work until something is true, and time pass in small steps. With <paramref name="step"/> 0 the clock stands
    /// still: right for everything that must happen at once, and exact on a busy machine.
    /// </summary>
    public async Task Until(Func<bool> condition, double step = 0.1, int most = 3000)
    {
        for (var i = 0; i < most; i++)
        {
            if (condition()) return;
            // First without moving the clock: most things only need another thread to run.
            if (i % 3 == 2) Advance(step);
            await Task.Delay(i < 30 ? 0 : 1);
            if (i < 30) await Task.Yield();
        }
        Assert.Fail("It never happened.");
    }

    private sealed class Alarm(FakeTime time, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset Due = DateTimeOffset.MaxValue;

        public void Ring() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (time._alarms) Due = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : time._now + dueTime;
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

internal sealed class MemorySecrets : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _kept = new();

    public Action<string>? BeforeWrite { get; set; }
    public Action<string>? BeforeRead { get; set; }

    public bool Has(string name) => _kept.ContainsKey(name);

    public string? Read(string name)
    {
        BeforeRead?.Invoke(name);
        return _kept.GetValueOrDefault(name);
    }

    public void Write(string name, string? value)
    {
        BeforeWrite?.Invoke(name);
        if (value is null) _kept.TryRemove(name, out _);
        else _kept[name] = value;
    }
}

/// <summary>Writes down what a service reports.</summary>
internal sealed class Reports : IChatSink
{
    private readonly ConcurrentQueue<string> _all = new();
    private volatile string _state = "";

    public ConcurrentQueue<ChatMessage> Messages { get; } = new();
    public IReadOnlyList<ChatRoom> Places { get; private set; } = [];
    /// <summary>"Good: Connected to ..."</summary>
    public string State => _state;
    public IReadOnlyCollection<string> All => _all;

    public void Add(ChatMessage raw)
    {
        Messages.Enqueue(raw);
        _all.Enqueue($"{raw.Author}: {raw.Text}");
    }

    public void Change(string id, string newText) => _all.Enqueue($"change {id} {newText}");

    public void Remove(string id) => _all.Enqueue($"remove {id}");

    public void RemoveAuthor(string authorId) => _all.Enqueue($"remove author {authorId}");

    public void Clear() => _all.Enqueue("clear");

    public void Rooms(IReadOnlyList<ChatRoom> rooms) => Places = rooms;

    public void Tell(Health health, string text) => _state = $"{health}: {text}";
}

internal sealed class FakeVoice : IChatVoice
{
    public ConcurrentQueue<string> Said { get; } = new();
    /// <summary>What happens when it speaks. By default it is done at once.</summary>
    public Func<CancellationToken, Task<bool>> Speaks { get; set; } = _ => Task.FromResult(true);

    public Task<bool> SayAsync(string text, CancellationToken stop)
    {
        Said.Enqueue(text);
        return Speaks(stop);
    }
}

/// <summary>Ears that understand what the test tells them.</summary>
internal sealed class FakeEars(string understood) : IChatEars
{
    public int Open { get; private set; }

    public Task<IChatRecording> ListenAsync(CancellationToken stop)
    {
        Open++;
        return Task.FromResult<IChatRecording>(new Recording(this, understood));
    }

    private sealed class Recording(FakeEars ears, string understood) : IChatRecording
    {
        public Task<string> FinishAsync(CancellationToken stop) => Task.FromResult(understood);

        public ValueTask DisposeAsync()
        {
            ears.Open--;
            return default;
        }
    }
}

/// <summary>An answer that arrives bit by bit.</summary>
internal sealed class SlowBody : Stream
{
    private readonly Channel<byte[]> _parts = Channel.CreateUnbounded<byte[]>();

    public void Add(string part) => Add(Encoding.UTF8.GetBytes(part));

    public void Add(byte[] part) => _parts.Writer.TryWrite(part);

    public void End(Exception? broken = null) => _parts.Writer.Complete(broken);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!await _parts.Reader.WaitToReadAsync(cancellationToken) || !_parts.Reader.TryRead(out var part)) return 0;
        part.CopyTo(buffer);
        return part.Length;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
