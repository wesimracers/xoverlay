using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Threading.Channels;
using Wsr.Core.Demo;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Web;

namespace Wsr.Core.Tests;

/// <summary>The pages of the app with a race thread that only moves when a test says so.</summary>
internal sealed class WebStage : IDisposable
{
    private static readonly Lazy<OverlayContext> Shared = new(() => SampleRace.Make(DemoScript.Busy with { Field = [(DemoScript.Gtp, 6), (DemoScript.Lmp2, 4), (DemoScript.Gt3, 6)], Player = 3 }, 190));
    private readonly ConcurrentQueue<Action> _posts = new();
    private readonly CancellationTokenSource _stop = new();

    public WebStage(StreamSettings settings, OverlayContext? driver = null, params Overlay[] overlays)
    {
        Driver = driver ?? new OverlayContext(new RaceState(Knowledge.NoKnowledge.Instance));
        Pages = new WebPages(() => overlays.Length > 0 ? overlays : AllOverlays.Create(), Driver, _posts.Enqueue, () => Clock, () => true);
        Pages.Apply(settings, new LookSettings());
    }

    /// <summary>Empty = the sign on the door is off.</summary>
    public string DoorCode { get; init; } = "";
    public OverlayContext Driver { get; }
    public WebPages Pages { get; }
    public double Clock { get; private set; } = 5000;
    /// <summary>The clock of the race stands still, so two pictures of the same moment can be compared.</summary>
    public bool Still { get; init; }
    /// <summary>Memory the pages have taken on the race thread.</summary>
    public long StepBytes { get; set; }

    /// <summary>A race with three classes after one lap, the driver on track. All tests share it, so they belong into one class.</summary>
    public static OverlayContext Race()
    {
        var player = Shared.Value.Race.Frame.Player;
        (player.Driving, player.InGarage, player.GarageScreenVisible) = (true, false, false);
        return new OverlayContext(Shared.Value.Race) { Heart = Shared.Value.Heart };
    }

    /// <summary>One pass of the race thread.</summary>
    public void Tick()
    {
        Clock += 1 / 30.0;
        if (!Still) Driver.Race.Frame.Clock = Clock;
        while (_posts.TryDequeue(out var post)) post();
        var before = GC.GetAllocatedBytesForCurrentThread();
        Pages.Step();
        StepBytes += GC.GetAllocatedBytesForCurrentThread() - before;
    }

    public LocalAnswer Ask(string path, string host = "127.0.0.1:8765", string origin = "http://127.0.0.1:8765", bool live = false)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Host"] = host };
        if (live) (headers["Origin"], headers["Sec-WebSocket-Key"]) = (origin, "dGhlIHNhbXBsZSBub25jZQ==");
        var request = new LocalRequest("GET", path, new Dictionary<string, string>(), headers, IPAddress.Loopback);
        return path.StartsWith("/wall", StringComparison.Ordinal) || path.StartsWith("/door", StringComparison.Ordinal) ? Pages.AnswerHome(request, "192.168.1.20", "k7qm2", DoorCode) : Pages.AnswerHere(request);
    }

    /// <summary>Opens a page the way a browser does. It is there after the next pass of the race thread.</summary>
    public WebVisitor Open(string path)
    {
        var host = path.StartsWith("/wall", StringComparison.Ordinal) ? "192.168.1.20:8765" : "127.0.0.1:8765";
        var answer = Ask(path + "/live", host, "http://" + host, live: true);
        Assert.Equal(101, answer.Status);
        var visitor = new WebVisitor();
        visitor.Served = answer.Live!(visitor, _stop.Token);
        return visitor;
    }

    /// <summary>Lets the race thread run until the page gets a letter. How often it has to is up to the threads of the network.</summary>
    public async Task<string> LetterFor(WebVisitor visitor)
    {
        for (var started = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(started).TotalSeconds < 20; await Task.Delay(1))
        {
            Tick();
            if (visitor.Letters.TryRead(out var letter)) return letter;
        }
        throw new TimeoutException("No letter came.");
    }

    public void StopServer() => _stop.Cancel();

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}

/// <summary>An open page: takes the letters and unpacks them as a browser would.</summary>
internal sealed class WebVisitor : Stream
{
    private readonly Channel<string> _letters = Channel.CreateUnbounded<string>();

    public ChannelReader<string> Letters => _letters.Reader;
    public Task Served { get; set; } = Task.CompletedTask;

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var bytes = buffer.ToArray();
        Assert.Equal(0x81, bytes[0]);
        var (length, start) = bytes[1] switch { 126 => ((bytes[2] << 8) | bytes[3], 4), 127 => (checked((int)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(2))), 10), var small => (small, 2) };
        Assert.Equal(bytes.Length, start + length);
        _letters.Writer.TryWrite(Encoding.UTF8.GetString(bytes.AsSpan(start)));
        return default;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Nobody may read what a page sends.");
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
