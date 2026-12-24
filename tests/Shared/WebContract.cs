using System.IO.Compression;
using System.Net.WebSockets;
using System.Text;
using Wsr.Core.Net;

namespace Wsr.Tests;

/// <summary>What every <see cref="IWeb"/> must do. The app's WinHTTP and the tests' .NET run through the same list, so a part that was tested with one works with the other.</summary>
public abstract class WebContract : IDisposable
{
    private const string Chunked = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n", Plain = "HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n";
    private readonly CancellationTokenSource _limit = new(TimeSpan.FromSeconds(30));

    protected IWeb Web => field ??= Make(LiveSocket.Patience);

    protected abstract IWeb Make(TimeSpan livePatience);

    /// <summary>Ends a test that hangs.</summary>
    protected CancellationToken Limit => _limit.Token;

    public void Dispose()
    {
        (Web as IDisposable)?.Dispose();
        _limit.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task A_question_and_its_answer_arrive_complete()
    {
        using var server = new TestServer(async visitor =>
        {
            var body = await visitor.ReadBodyAsync();
            var text = $"{visitor.Head.Split(' ')[0]} {visitor.Path} | {visitor.Header("Authorization")} | {visitor.Header("Content-Type")} | {body}";
            await visitor.WriteAsync($"HTTP/1.1 200 OK\r\nX-Left: 7\r\nContent-Length: {Encoding.UTF8.GetByteCount(text)}\r\nConnection: close\r\n\r\n{text}");
        });
        var call = new WebCall("POST", server.Address("http") + "/v1/ask?lang=pt%20BR") { Headers = [new("Authorization", "Bearer abc-123")], Body = Encoding.UTF8.GetBytes("{\"Conceição\":1}") };
        using var answer = await Web.SendAsync(call, Limit);
        Assert.True(answer.Good);
        Assert.Equal("7", answer.Header("x-left"));
        Assert.Equal("POST /v1/ask?lang=pt%20BR | Bearer abc-123 | application/json | {\"Conceição\":1}", await TextOf(answer));
    }

    [Theory]
    [InlineData(Chunked)]
    [InlineData(Plain)]
    public async Task An_answer_is_read_piece_by_piece_while_it_arrives(string head)
    {
        var heard = new SemaphoreSlim(0);
        using var server = new TestServer(async visitor =>
        {
            await visitor.WriteAsync(head);
            foreach (var word in (string[])["Box", "this", "lap"])
            {
                await SayAsync(visitor, head, word);
                // The next word is only said when the last one was heard: an answer held back until the end would hang here.
                await heard.WaitAsync(Limit);
            }
            if (head == Chunked) await SayAsync(visitor, head, "");
        });
        using var answer = await Web.SendAsync(WebCall.Get(server.Address("http")), Limit);
        var buffer = new byte[100];
        var words = new List<string>();
        while (await answer.Body.ReadAsync(buffer, Limit) is > 0 and var read)
        {
            words.Add(Encoding.UTF8.GetString(buffer, 0, read));
            heard.Release();
        }
        Assert.Equal(["Box", "this", "lap"], words);
    }

    [Theory]
    [InlineData(429, "Retry-After: 30")]
    [InlineData(302, "Location: http://127.0.0.1:9/elsewhere")]
    public async Task An_error_or_a_redirect_is_an_answer_and_no_fault(int status, string header)
    {
        using var server = new TestServer(visitor => visitor.WriteAsync($"HTTP/1.1 {status} Later\r\n{header}\r\nSet-Cookie: a=b\r\nContent-Length: 4\r\nConnection: close\r\n\r\nwait"));
        using var answer = await Web.SendAsync(WebCall.Get(server.Address("http")), Limit);
        Assert.Equal((status, false), (answer.Status, answer.Good));
        Assert.Equal(header, $"{header.Split(':')[0]}: {answer.Header(header.Split(':')[0])}");
        Assert.Equal("wait", await TextOf(answer));
    }

    [Fact]
    public async Task A_compressed_answer_comes_out_readable()
    {
        var text = string.Concat(Enumerable.Repeat("fuel for twelve laps. ", 2000));
        using var server = new TestServer(async visitor =>
        {
            var gzip = visitor.Header("Accept-Encoding").Contains("gzip", StringComparison.Ordinal);
            using var packed = new MemoryStream();
            using (var zip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true)) zip.Write(Encoding.UTF8.GetBytes(text));
            var body = gzip ? packed.ToArray() : Encoding.UTF8.GetBytes(text);
            await visitor.WriteAsync($"HTTP/1.1 200 OK\r\n{(gzip ? "Content-Encoding: gzip\r\n" : "")}Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
            await visitor.WriteAsync(body);
        });
        using var answer = await Web.SendAsync(WebCall.Get(server.Address("http")), Limit);
        Assert.Equal(text, await TextOf(answer));
    }

    [Theory]
    [InlineData(Chunked)]
    [InlineData(Plain)]
    public async Task Silence_is_a_timeout_before_the_answer_and_in_the_middle_of_it(string head)
    {
        using var server = new TestServer(async visitor =>
        {
            if (visitor.Path == "/half")
            {
                await visitor.WriteAsync(head);
                await SayAsync(visitor, head, "half");
            }
            await visitor.UntilGoneAsync();
        });
        await Fault(WebFaultKind.Timeout, () => Web.SendAsync(WebCall.Get(server.Address("http")) with { Patience = TimeSpan.FromMilliseconds(100) }, Limit));
        // Long enough for the beginning to arrive on a busy PC.
        using var answer = await Web.SendAsync(WebCall.Get(server.Address("http") + "/half") with { Patience = TimeSpan.FromMilliseconds(700) }, Limit);
        await Fault(WebFaultKind.Timeout, () => TextOf(answer));
    }

    [Theory]
    [InlineData(Chunked)]
    [InlineData(Plain)]
    public async Task A_stop_ends_a_call_at_once_before_the_answer_and_in_the_middle_of_it(string head)
    {
        SemaphoreSlim asked = new(0), gone = new(0);
        using var server = new TestServer(async visitor =>
        {
            if (visitor.Path == "/half")
            {
                await visitor.WriteAsync(head);
                await SayAsync(visitor, head, "half");
            }
            asked.Release();
            try
            {
                await visitor.UntilGoneAsync();
            }
            finally
            {
                gone.Release();
            }
        });
        using (var stop = new CancellationTokenSource())
        {
            var asking = Web.SendAsync(WebCall.Get(server.Address("http")), stop.Token);
            await asked.WaitAsync(Limit);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
            await gone.WaitAsync(Limit);
        }
        using (var stop = new CancellationTokenSource())
        {
            using var answer = await Web.SendAsync(WebCall.Get(server.Address("http") + "/half"), stop.Token);
            var reading = answer.ReadAllAsync(stop.Token);
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
            await gone.WaitAsync(Limit);
        }
    }

    [Fact]
    public async Task Leaving_an_answer_unread_hangs_up()
    {
        var gone = new TaskCompletionSource();
        using var server = new TestServer(async visitor =>
        {
            await visitor.WriteAsync(Plain + "one");
            try
            {
                await visitor.UntilGoneAsync();
            }
            finally
            {
                gone.SetResult();
            }
        });
        var answer = await Web.SendAsync(WebCall.Get(server.Address("http")), Limit);
        answer.Dispose();
        await gone.Task.WaitAsync(Limit);
    }

    [Fact]
    public async Task The_next_call_goes_through_the_same_connection()
    {
        var visitors = 0;
        using var server = new TestServer(async visitor =>
        {
            visitors++;
            do
                await visitor.WriteAsync("HTTP/1.1 200 OK\r\n" + (visitor.Path == "/pieces" ? "Transfer-Encoding: chunked\r\n\r\n2\r\nok\r\n0\r\n\r\n" : "Content-Length: 2\r\n\r\nok"));
            while (await visitor.ReadHeadAsync());
        });
        foreach (var path in (string[])["/", "/pieces", "/"])
        {
            using (var answer = await Web.SendAsync(WebCall.Get(server.Address("http") + path), Limit)) Assert.Equal("ok", await TextOf(answer));
            // Windows takes a connection back a moment after it was let go.
            await Task.Delay(50);
        }
        Assert.Equal(1, visitors);
    }

    [Fact]
    public async Task A_question_after_a_long_silence_works_although_the_server_has_closed_the_connection()
    {
        using var server = new TestServer(async visitor =>
        {
            var question = await visitor.ReadBodyAsync();
            await visitor.WriteAsync($"HTTP/1.1 200 OK\r\nContent-Length: {question.Length}\r\n\r\n{question}");
        });
        foreach (var question in (string[])["gap?", "fuel?", "tyres?"])
        {
            using (var answer = await Web.SendAsync(new WebCall("POST", server.Address("http")) { Body = Encoding.UTF8.GetBytes(question) }, Limit)) Assert.Equal(question, await TextOf(answer));
            await Task.Delay(50);
        }
    }

    [Theory]
    [InlineData("Content-Length: 1000\r\n\r\nonly this", false)]
    [InlineData("Content-Length: 1000\r\n\r\nonly this", true)]
    [InlineData("Transfer-Encoding: chunked\r\n\r\n9\r\nonly this\r\n", false)]
    public async Task An_answer_that_breaks_off_is_a_fault_and_not_a_short_answer(string beginning, bool plugPulled)
    {
        using var server = new TestServer(async visitor =>
        {
            await visitor.WriteAsync("HTTP/1.1 200 OK\r\n" + beginning);
            if (plugPulled) visitor.PullPlug();
        });
        var fault = await Assert.ThrowsAsync<WebFault>(async () =>
        {
            using var answer = await Web.SendAsync(WebCall.Get(server.Address("http")), Limit);
            await TextOf(answer);
        });
        // With the plug pulled, Windows may drop even the beginning of the answer.
        Assert.True(fault.Kind is WebFaultKind.Closed || (plugPulled && fault.Kind == WebFaultKind.NoConnection), $"{fault.Kind} {fault.Message}");
    }

    [Fact]
    public async Task Nobody_there_is_no_connection()
    {
        var closed = new TestServer(_ => Task.CompletedTask);
        var address = closed.Address("http");
        closed.Dispose();
        await Fault(WebFaultKind.NoConnection, () => Web.SendAsync(WebCall.Get(address), Limit));
        await Fault(WebFaultKind.NoConnection, () => Web.SendAsync(WebCall.Get("http://no-such-place.invalid/"), Limit));
        await Fault(WebFaultKind.NoConnection, () => Web.ConnectAsync(address.Replace("http", "ws", StringComparison.Ordinal), [], Limit));
    }

    [Fact]
    public async Task A_server_that_hangs_up_without_a_word_is_no_connection()
    {
        using var server = new TestServer(_ => Task.CompletedTask);
        await Fault(WebFaultKind.NoConnection, () => Web.SendAsync(WebCall.Get(server.Address("http")), Limit));
    }

    [Fact]
    public async Task A_certificate_nobody_vouches_for_is_told_apart()
    {
        using var server = new TestServer(visitor => visitor.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n"), secure: true);
        await Fault(WebFaultKind.Certificate, () => Web.SendAsync(WebCall.Get(server.Address("https")), Limit));
        await Fault(WebFaultKind.Certificate, () => Web.ConnectAsync(server.Address("wss"), [], Limit));
    }

    [Theory]
    [InlineData("sk-abc\r\nX-Evil: 1")]
    [InlineData("sk-ábc")]
    public async Task A_key_with_letters_that_do_not_belong_there_never_leaves(string key)
    {
        var asked = 0;
        using var server = new TestServer(visitor =>
        {
            asked++;
            return visitor.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\n\r\n");
        });
        await Fault(WebFaultKind.Other, () => Web.SendAsync(WebCall.Get(server.Address("http"), new WebHeader("Authorization", key)), Limit));
        await Fault(WebFaultKind.Other, () => Web.ConnectAsync(server.Address("ws"), [new("Authorization", key)], Limit));
        await Fault(WebFaultKind.Other, () => Web.SendAsync(WebCall.Get("not an address"), Limit));
        Assert.Equal(0, asked);
    }

    private static Task SayAsync(TestVisitor visitor, string head, string word) => visitor.WriteAsync(head == Chunked ? $"{word.Length:x}\r\n{word}\r\n" : word);

    // ---- live connections ----

    /// <summary>Sends every message back in pieces of at most 1000 bytes.</summary>
    private static async Task Echo(TestVisitor visitor)
    {
        using var live = await visitor.AcceptLiveAsync();
        var buffer = new byte[1000];
        while (await live.ReceiveAsync(buffer, default) is { MessageType: not WebSocketMessageType.Close } part) await live.SendAsync(buffer.AsMemory(0, part.Count), part.MessageType, part.EndOfMessage, default);
        await live.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", default);
    }

    [Fact]
    public async Task Live_messages_leave_in_the_order_of_the_calls_and_come_back_whole()
    {
        using var server = new TestServer(Echo);
        await using var live = await Web.ConnectAsync(server.Address("ws"), [new("Authorization", "Bearer abc")], Limit);
        var sending = new List<Task>();
        for (var i = 0; i < 100; i++)
        {
            // The buffer is used again at once, as the microphone does it, and nobody waits for the message to be gone.
            var buffer = Encoding.UTF8.GetBytes($"message {i}");
            sending.Add(live.SendAsync(buffer, binary: i % 2 == 1, Limit).AsTask());
            buffer.AsSpan().Clear();
        }
        for (var i = 0; i < 100; i++)
        {
            var (kind, data) = await live.ReceiveAsync(Limit);
            Assert.Equal((i % 2 == 1 ? LiveMessageKind.Binary : LiveMessageKind.Text, $"message {i}"), (kind, Encoding.UTF8.GetString(data.Span)));
        }
        await Task.WhenAll(sending);
    }

    [Fact]
    public async Task A_long_live_message_arrives_as_one_even_when_it_came_in_pieces()
    {
        using var server = new TestServer(Echo);
        await using var live = await Web.ConnectAsync(server.Address("ws"), [], Limit);
        var sound = new byte[200_000];
        Random.Shared.NextBytes(sound);
        await live.SendAsync(sound, binary: true, Limit);
        await live.SendAsync("after"u8.ToArray(), binary: false, Limit);
        Assert.True((await live.ReceiveAsync(Limit)).Data.Span.SequenceEqual(sound));
        Assert.Equal("after", Encoding.UTF8.GetString((await live.ReceiveAsync(Limit)).Data.Span));
    }

    [Theory]
    [InlineData(4001, "session expired, até logo")]
    [InlineData(0, "")]
    public async Task A_live_connection_tells_why_the_other_side_closed_it(int code, string reason)
    {
        using var server = new TestServer(async visitor =>
        {
            using var live = await visitor.AcceptLiveAsync();
            await live.CloseAsync(code == 0 ? WebSocketCloseStatus.Empty : (WebSocketCloseStatus)code, code == 0 ? null : reason, default);
        });
        await using var live = await Web.ConnectAsync(server.Address("ws"), [], Limit);
        Assert.Equal(LiveMessageKind.Closed, (await live.ReceiveAsync(Limit)).Kind);
        Assert.Equal((code, reason), (live.CloseCode, live.CloseReason));
        Assert.Equal(LiveMessageKind.Closed, (await live.ReceiveAsync(Limit)).Kind);
    }

    [Fact]
    public async Task A_lost_live_connection_counts_as_closed_without_a_reason()
    {
        using var server = new TestServer(async visitor =>
        {
            using var live = await visitor.AcceptLiveAsync();
            visitor.PullPlug();
        });
        await using var live = await Web.ConnectAsync(server.Address("ws"), [], Limit);
        Assert.Equal(LiveMessageKind.Closed, (await live.ReceiveAsync(Limit)).Kind);
        Assert.Equal((0, ""), (live.CloseCode, live.CloseReason));
        await Fault(WebFaultKind.Closed, async () =>
        {
            while (true) await live.SendAsync(new byte[1000], binary: true, Limit);
        });
    }

    [Fact]
    public async Task A_refused_live_connection_tells_the_status()
    {
        using var server = new TestServer(visitor => visitor.WriteAsync("HTTP/1.1 401 No\r\nContent-Length: 2\r\nConnection: close\r\n\r\nno"));
        var fault = await Fault(WebFaultKind.Refused, () => Web.ConnectAsync(server.Address("ws"), [], Limit));
        Assert.Equal(401, fault.Status);
    }

    [Fact]
    public async Task A_live_connection_nobody_answers_is_tried_once_more_and_then_given_up()
    {
        int late = 0, never = 0;
        // Longer than a first connection can take on a busy PC.
        var web = Make(TimeSpan.FromSeconds(1.5));
        using var end = web as IDisposable;
        using var second = new TestServer(visitor => Interlocked.Increment(ref late) == 2 ? Echo(visitor) : visitor.UntilGoneAsync());
        using var silent = new TestServer(visitor =>
        {
            Interlocked.Increment(ref never);
            return visitor.UntilGoneAsync();
        });
        var fault = Fault(WebFaultKind.Timeout, () => web.ConnectAsync(silent.Address("ws"), [], Limit));
        await using (var live = await web.ConnectAsync(second.Address("ws"), [], Limit))
        {
            await live.SendAsync("at last"u8.ToArray(), binary: false, Limit);
            Assert.Equal("at last", Encoding.UTF8.GetString((await live.ReceiveAsync(Limit)).Data.Span));
        }
        await fault;
        Assert.Equal((2, 2), (late, never));
    }

    [Fact]
    public async Task A_stopped_wait_loses_neither_the_connection_nor_a_message()
    {
        using var server = new TestServer(Echo);
        await using var live = await Web.ConnectAsync(server.Address("ws"), [], Limit);
        using (var stop = new CancellationTokenSource(50))
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await live.ReceiveAsync(stop.Token));
        await live.SendAsync("still here"u8.ToArray(), binary: false, Limit);
        Assert.Equal("still here", Encoding.UTF8.GetString((await live.ReceiveAsync(Limit)).Data.Span));
    }

    [Fact]
    public async Task Hanging_up_ends_a_waiting_reader_and_tells_the_other_side()
    {
        var ended = new TaskCompletionSource<WebSocketCloseStatus?>();
        using var server = new TestServer(async visitor =>
        {
            using var live = await visitor.AcceptLiveAsync();
            var end = await live.ReceiveAsync(new byte[100], default);
            ended.SetResult(end.CloseStatus);
            await live.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", default);
        });
        var live = await Web.ConnectAsync(server.Address("ws"), [], Limit);
        var waiting = live.ReceiveAsync(Limit).AsTask();
        await Task.Delay(20);
        await live.DisposeAsync();
        Assert.Equal(LiveMessageKind.Closed, (await waiting).Kind);
        Assert.Equal(WebSocketCloseStatus.NormalClosure, await ended.Task.WaitAsync(Limit));
        await Fault(WebFaultKind.Closed, async () => await live.SendAsync(new byte[1], binary: true, Limit));
    }

    [Fact]
    public async Task Dropping_a_live_connection_says_no_goodbye()
    {
        var goodbye = new TaskCompletionSource<bool>();
        using var server = new TestServer(async visitor =>
        {
            using var live = await visitor.AcceptLiveAsync();
            try
            {
                goodbye.SetResult((await live.ReceiveAsync(new byte[100], default)).MessageType == WebSocketMessageType.Close);
            }
            catch (WebSocketException)
            {
                goodbye.SetResult(false);
            }
        });
        var live = await Web.ConnectAsync(server.Address("ws"), [], Limit);
        await live.DropAsync();
        Assert.False(await goodbye.Task.WaitAsync(Limit));
        Assert.Equal(LiveMessageKind.Closed, (await live.ReceiveAsync(Limit)).Kind);
    }

    private async Task<string> TextOf(WebAnswer answer) => Encoding.UTF8.GetString((await answer.ReadAllAsync(Limit)).Span);

    private static async Task<WebFault> Fault(WebFaultKind kind, Func<Task> action)
    {
        var fault = await Assert.ThrowsAsync<WebFault>(action);
        Assert.True(fault.Kind == kind, $"expected {kind}, found {fault.Kind}: {fault.Message}");
        return fault;
    }
}
