using System.Diagnostics;
using System.Text;
using Wsr.App.Net;
using Wsr.Core.Net;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The app's own web client under the same tests as the stand-in of the other parts, see EdgesDotNetWebTests.</summary>
public sealed class EdgesWebTests : WebContract
{
    protected override IWeb Make(TimeSpan livePatience) => new WinHttpWeb { LivePatience = livePatience };

    [Fact]
    public async Task Who_refuses_a_live_connection_is_heard_out()
    {
        const string reason = """{"error":{"code":"insufficient_quota"}}""";
        using var server = new TestServer(visitor => visitor.WriteAsync($"HTTP/1.1 429 Too Many Requests\r\nContent-Length: {reason.Length}\r\nConnection: close\r\n\r\n{reason}"));
        var refused = await Assert.ThrowsAsync<WebFault>(() => Web.ConnectAsync(server.Address("ws"), [], Limit));
        Assert.Equal((429, reason), (refused.Status, refused.Answer));
        using var silent = new TestServer(async visitor =>
        {
            await visitor.WriteAsync("HTTP/1.1 503 Busy\r\nContent-Length: 50\r\n\r\n");
            await visitor.UntilGoneAsync();
        });
        Assert.Equal((503, ""), await Assert.ThrowsAsync<WebFault>(() => Web.ConnectAsync(silent.Address("ws"), [], Limit)) is var other ? (other.Status, other.Answer) : default);
    }

    /// <summary>
    /// By itself Windows signs in, with the name of the driver's account and a proof of his password, wherever on this PC somebody asks for it. The
    /// ports of LMU and OBS can be held by a program of another user as long as those two do not run.
    /// </summary>
    [Theory]
    [InlineData("http")]
    [InlineData("ws")]
    public async Task Nobody_gets_the_Windows_login_of_the_driver(string scheme)
    {
        var logins = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var server = new TestServer(async visitor =>
        {
            do
            {
                logins.Enqueue(visitor.Header("Authorization"));
                await visitor.WriteAsync("HTTP/1.1 401 Who are you\r\nWWW-Authenticate: NTLM\r\nContent-Length: 0\r\n\r\n");
            }
            while (await visitor.ReadHeadAsync());
        });
        if (scheme == "http")
            using (var answer = await Web.SendAsync(WebCall.Get(server.Address(scheme)), Limit)) Assert.Equal(401, answer.Status);
        else Assert.Equal(401, (await Assert.ThrowsAsync<WebFault>(() => Web.ConnectAsync(server.Address(scheme), [], Limit))).Status);
        Assert.All(logins, login => Assert.Equal("", login));
        Assert.NotEmpty(logins);
    }
}

/// <summary>Counts the memory of the whole process, so nothing else may run.</summary>
[Collection(Alone.Name)]
public sealed class EdgesWebMemoryTests : IDisposable
{
    private readonly WinHttpWeb _web = new() { LivePatience = LiveSocket.Patience };
    private readonly CancellationTokenSource _limit = new(TimeSpan.FromSeconds(200));

    private CancellationToken Limit => _limit.Token;

    public void Dispose()
    {
        _web.Dispose();
        _limit.Dispose();
    }

    [Theory]
    [InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public async Task Probe_of_one_kind(int kind)
    {
        using var server = new TestServer(async visitor =>
        {
            if (visitor.Header("Upgrade").Length > 0)
            {
                using var live = await visitor.AcceptLiveAsync();
                await live.ReceiveAsync(new byte[100], default);
                await live.ReceiveAsync(new byte[100], default);
                return;
            }
            await visitor.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n");
            await visitor.WriteAsync(new byte[20_000]);
        });
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Call(kind)));
        await Task.Delay(2000);
        var before = GC.GetTotalMemory(forceFullCollection: true);
        var text = $"PROBE kind {kind}: open {Wsr.App.Net.WinHttpHandle.Open} live {Wsr.App.Net.WinHttpHandle.LiveOpen}";
        for (var round = 0; round < 5; round++) await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Call(kind)));
        foreach (var wait in new[] { 0.1, 1, 3, 10, 20 })
        {
            await Task.Delay(TimeSpan.FromSeconds(wait));
            text += $" | after {wait} s: {(GC.GetTotalMemory(forceFullCollection: true) - before) / 1024} KB, open {Wsr.App.Net.WinHttpHandle.Open} live {Wsr.App.Net.WinHttpHandle.LiveOpen}";
        }
        Console.WriteLine(text);
        File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("PROBE_OUT") ?? ".", "probe-web.txt"), text + "\r\n");

        async Task Call(int number)
        {
            using var stop = new CancellationTokenSource();
            switch (number)
            {
                case 0:
                    using (var whole = await _web.SendAsync(WebCall.Get(server.Address("http")), Limit)) Assert.Equal(20_000, (await whole.ReadAllAsync(Limit)).Length);
                    break;
                case 1:
                    using (await _web.SendAsync(WebCall.Get(server.Address("http")), Limit)) break;
                case 2:
                    stop.CancelAfter(number % 3);
                    try
                    {
                        using var stopped = await _web.SendAsync(WebCall.Get(server.Address("http")), stop.Token);
                        await stopped.ReadAllAsync(stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // At another moment every time.
                    }
                    break;
                default:
                    var watch = Stopwatch.StartNew();
                    await using (var live = await _web.ConnectAsync(server.Address("ws"), [], Limit))
                    {
                        // Otherwise the second try would hide that the first one got stuck.
                        Assert.True(watch.Elapsed < LiveSocket.Patience, $"opened after {watch.Elapsed}");
                        await live.SendAsync(Encoding.ASCII.GetBytes("hello"), binary: false, Limit);
                    }
                    break;
            }
        }
    }

    [Fact]
    public async Task Two_hundred_calls_of_every_kind_leave_nothing_behind()
    {
        using var server = new TestServer(async visitor =>
        {
            if (visitor.Header("Upgrade").Length > 0)
            {
                using var live = await visitor.AcceptLiveAsync();
                await live.ReceiveAsync(new byte[100], default);
                // Hanging up at once would sometimes be quicker than Windows' report that the message has left.
                await live.ReceiveAsync(new byte[100], default);
                return;
            }
            await visitor.WriteAsync("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n");
            await visitor.WriteAsync(new byte[20_000]);
        });
        await Task.WhenAll(Enumerable.Range(0, 20).Select(Call));
        var before = GC.GetTotalMemory(forceFullCollection: true);
        for (var round = 0; round < 10; round++) await Task.WhenAll(Enumerable.Range(0, 20).Select(Call));
        // Windows reports the end of a handle a moment after it was closed, on a busy machine seconds later. Each one that stayed would hold at least 8 KB.
        for (var wait = 0; wait < 500 && GC.GetTotalMemory(forceFullCollection: true) - before > 250_000; wait++) await Task.Delay(20);
        Assert.InRange(GC.GetTotalMemory(forceFullCollection: true) - before, long.MinValue, 250_000);

        async Task Call(int number)
        {
            using var stop = new CancellationTokenSource();
            switch (number % 4)
            {
                case 0:
                    using (var whole = await _web.SendAsync(WebCall.Get(server.Address("http")), Limit)) Assert.Equal(20_000, (await whole.ReadAllAsync(Limit)).Length);
                    break;
                case 1:
                    using (await _web.SendAsync(WebCall.Get(server.Address("http")), Limit)) break;
                case 2:
                    stop.CancelAfter(number % 3);
                    try
                    {
                        using var stopped = await _web.SendAsync(WebCall.Get(server.Address("http")), stop.Token);
                        await stopped.ReadAllAsync(stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // At another moment every time.
                    }
                    break;
                default:
                    var watch = Stopwatch.StartNew();
                    await using (var live = await _web.ConnectAsync(server.Address("ws"), [], Limit))
                    {
                        // Otherwise the second try would hide that the first one got stuck.
                        Assert.True(watch.Elapsed < LiveSocket.Patience, $"opened after {watch.Elapsed}");
                        await live.SendAsync(Encoding.ASCII.GetBytes("hello"), binary: false, Limit);
                    }
                    break;
            }
        }
    }
}
