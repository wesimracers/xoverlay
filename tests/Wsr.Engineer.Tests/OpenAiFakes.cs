using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Wsr.Core.Net;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Tests;

/// <summary>Time that only moves when the test says so. Timers fire in their order while it moves.</summary>
internal sealed class ManualClock : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<Alarm> _alarms = [];
    private long _now;

    /// <summary>Waits end at once; the test only looks at how long they would have been.</summary>
    public bool Hurry { get; init; }
    public ConcurrentQueue<TimeSpan> Waits { get; } = new();

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Volatile.Read(ref _now);
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 23, 20, 0, 0, TimeSpan.Zero) + TimeSpan.FromTicks(GetTimestamp());

    public void Advance(double seconds)
    {
        var end = GetTimestamp() + (long)(seconds * TimeSpan.TicksPerSecond);
        while (true)
        {
            Alarm? next;
            lock (_gate)
            {
                next = _alarms.Where(alarm => alarm.Due <= end).MinBy(alarm => alarm.Due);
                if (next is null) break;
                Volatile.Write(ref _now, Math.Max(_now, next.Due));
                if (next.Period > 0) next.Due += next.Period;
                else _alarms.Remove(next);
            }
            next.Ring();
        }
        Volatile.Write(ref _now, end);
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

    private sealed class Alarm(ManualClock clock, Action ring) : ITimer
    {
        public long Due, Period;
        public Action Ring => ring;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (clock._gate)
            {
                clock._alarms.Remove(this);
                if (dueTime < TimeSpan.Zero) return true;
                (Due, Period) = (clock.GetTimestamp() + dueTime.Ticks, Math.Max(0, period.Ticks));
                clock._alarms.Add(this);
            }
            return true;
        }

        public void Dispose()
        {
            lock (clock._gate) clock._alarms.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
    }
}

internal sealed class FakeKeys(string key = "sk-test") : ICredentials
{
    public string Key { get; set; } = key;
    public ConcurrentQueue<string> RefusedKeys { get; } = new();
    public bool Has(string provider) => Key.Length > 0;
    public ValueTask<string> GetAsync(string provider, CancellationToken stop) => new(Key);

    public void Refused(string provider, string secret)
    {
        RefusedKeys.Enqueue(secret);
        Key = "renewed";
    }
}

internal sealed class FakeSpending : ISpending
{
    public ConcurrentQueue<AiUsage> All { get; } = new();
    public bool MaySpend { get; set; } = true;
    public double Seconds => All.Sum(used => used.Seconds);
    public void Add(AiUsage usage) => All.Enqueue(usage);
}

internal sealed class FakeSecrets : ISecretStore
{
    public ConcurrentDictionary<string, string> All { get; } = new();
    public bool DiskFull { get; set; }
    public bool Has(string name) => All.ContainsKey(name);
    public string? Read(string name) => All.GetValueOrDefault(name);

    public void Write(string name, string? value)
    {
        if (DiskFull) throw new IOException("There is not enough space on the disk.");
        if (value is null) All.TryRemove(name, out _);
        else All[name] = value;
    }
}

/// <summary>A web answer that arrives when the test says so.</summary>
internal sealed class SlowBody : Stream
{
    private readonly Channel<byte[]> _pieces = Channel.CreateUnbounded<byte[]>();
    private ReadOnlyMemory<byte> _rest;

    public SlowBody Add(params string[] entries)
    {
        foreach (var entry in entries) _pieces.Writer.TryWrite(Encoding.UTF8.GetBytes($"data: {entry}\n\n"));
        return this;
    }

    public void Break(IOException? why = null) => _pieces.Writer.TryComplete(why ?? new WebFault(WebFaultKind.Closed, "The answer broke off."));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_rest.IsEmpty)
        {
            if (!await _pieces.Reader.WaitToReadAsync(cancellationToken)) return 0;
            _pieces.Reader.TryRead(out var piece);
            _rest = piece;
        }
        var count = Math.Min(buffer.Length, _rest.Length);
        _rest[..count].CopyTo(buffer);
        _rest = _rest[count..];
        return count;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>GPT-Live as the research describes it. Every connection waits until the test lets it in.</summary>
internal sealed class FakeLive : IWeb
{
    private readonly Channel<FakeLine> _calling = Channel.CreateUnbounded<FakeLine>();

    /// <summary>The next connection that is asked for.</summary>
    public async Task<FakeLine> Line() => await _calling.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

    public bool NobodyCalls => _calling.Reader.Count == 0;

    public async Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop)
    {
        var line = new FakeLine { Address = address, Headers = headers };
        _calling.Writer.TryWrite(line);
        await line.LetIn.Task.WaitAsync(stop);
        return line;
    }

    public Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop) => throw new InvalidOperationException("The live voice makes no web calls.");
}

internal sealed class FakeLine : ILiveSocket
{
    private readonly Channel<LiveMessage> _arriving = Channel.CreateUnbounded<LiveMessage>();
    private readonly List<JsonElement> _commands = [];
    private readonly MemoryStream _sound = new();
    private int _asked, _arrived;

    public string Address { get; init; } = "";
    public IReadOnlyList<WebHeader> Headers { get; init; } = [];
    public TaskCompletionSource LetIn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Gone { get; private set; }
    /// <summary>The app has said goodbye or hung up.</summary>
    public bool Left => Gone || Commands is [.., var last] && last.GetProperty("type").GetString() == "session.close";
    public int CloseCode => 0;
    public string CloseReason => "";

    /// <summary>All sound that was sent to the service, silence included.</summary>
    public byte[] Sound
    {
        get { lock (_sound) return _sound.ToArray(); }
    }

    /// <summary>Length of all sound in seconds.</summary>
    public double Seconds
    {
        get { lock (_sound) return _sound.Length / 48_000.0; }
    }

    /// <summary>All commands except sound.</summary>
    public JsonElement[] Commands
    {
        get { lock (_commands) return [.. _commands]; }
    }

    public JsonElement[] Appended(string kind) => [.. Commands.Where(command => command.GetProperty("type").GetString() == $"session.{kind}.append")];

    /// <summary>Accepts the connection and starts the session, as the service does.</summary>
    public async Task<JsonElement> Open(DateTimeOffset? endsAt = null)
    {
        LetIn.TrySetResult();
        await Soon(() => Commands.Length > 0);
        var start = Commands[0];
        Assert.Equal("session.start", start.GetProperty("type").GetString());
        await Send($$$"""{"type":"session.started","event_id":"evt_1","session":{"id":"live_abc","status":"active","expires_at":{{{(endsAt ?? DateTimeOffset.UtcNow.AddYears(1)).ToUnixTimeSeconds()}}}}}""");
        return start.GetProperty("session");
    }

    public void Refuse(int status, string answer = "") => LetIn.TrySetException(new WebFault(WebFaultKind.Refused, "refused", status) { Answer = answer });

    /// <summary>The service sends something. Returns when the app has taken it in.</summary>
    public Task Send(string json) => Send(new LiveMessage(LiveMessageKind.Text, Encoding.UTF8.GetBytes(json)));

    public Task Send(LiveMessage message)
    {
        Interlocked.Increment(ref _arrived);
        _arriving.Writer.TryWrite(message);
        return Soon(() => Gone || Volatile.Read(ref _asked) > Volatile.Read(ref _arrived));
    }

    public Task Hears(string words) => Send($$"""{"type":"session.input_transcript.delta","event_id":"e","delta":{{JsonSerializer.Serialize(words)}},"start_ms":0,"end_ms":200}""");

    public Task Says(string words) => Send($$"""{"type":"session.output_transcript.delta","event_id":"e","delta":{{JsonSerializer.Serialize(words)}},"start_ms":0,"end_ms":200}""");

    public Task HandsOver(string id) => Send($$$"""{"type":"session.delegation.created","event_id":"e","offset_ms":2100,"delegation":{"id":"{{{id}}}","type":"delegation","target":"client"}}""");

    public Task Plays(byte[] sound) => Send($$"""{"type":"session.output_audio.delta","delta":"{{Convert.ToBase64String(sound)}}"}""");

    public Task Break() => Send(new LiveMessage(LiveMessageKind.Closed, default));

    /// <summary>While it is set, nothing leaves the PC: the internet is slower than the driver.</summary>
    public TaskCompletionSource? Jam { get; set; }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop)
    {
        if (Jam is { } jam) await jam.Task.WaitAsync(stop);
        ObjectDisposedException.ThrowIf(Gone, this);
        using var message = JsonDocument.Parse(data);
        if (message.RootElement.GetProperty("type").GetString() == "session.input_audio.append")
            lock (_sound) _sound.Write(message.RootElement.GetProperty("audio").GetBytesFromBase64());
        else
            lock (_commands) _commands.Add(message.RootElement.Clone());
    }

    public async ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop)
    {
        Interlocked.Increment(ref _asked);
        return await _arriving.Reader.ReadAsync(stop);
    }

    public ValueTask DisposeAsync()
    {
        Gone = true;
        return default;
    }

    public static async Task Soon(Func<bool> happened)
    {
        var since = Environment.TickCount64;
        for (var tries = 0; !happened(); tries++)
        {
            Assert.True(Environment.TickCount64 - since < 5000, "This did not happen in time.");
            if (tries < 200) await Task.Yield();
            else await Task.Delay(1);
        }
    }
}
