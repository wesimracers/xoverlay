using System.Net;
using System.Text;
using Wsr.Core.Net;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class NetTests
{
    [Fact]
    public async Task A_streamed_answer_is_read_entry_by_entry()
    {
        const string text = "event: one\ndata: {\"a\":1}\n\n: a comment\n\ndata: first\ndata:second\n\ndata: [DONE]\n";
        var found = new List<StreamedEvent>();
        await foreach (var entry in EventStream.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(text)), default)) found.Add(entry);
        Assert.Equal([new("one", "{\"a\":1}"), new("", "first\nsecond"), new("", "[DONE]")], found);
    }

    [Fact]
    public async Task The_local_server_answers_pages_and_refuses_everything_else()
    {
        var stop = CancellationToken.None;
        using var server = new LocalServer(IPAddress.Loopback, 0, request => request.Path == "/garage" ? LocalAnswer.Text($"hello {request.Query["name"]}") : LocalAnswer.NotFound);
        using var web = new DotNetWeb();
        var home = $"http://127.0.0.1:{server.Port}";
        using var good = await web.SendAsync(WebCall.Get($"{home}/garage?name=J%C3%BCrgen+K"), stop);
        Assert.Equal((200, "hello Jürgen K"), (good.Status, Encoding.UTF8.GetString((await good.ReadAllAsync(stop)).Span)));
        using var missing = await web.SendAsync(WebCall.Get($"{home}/../secrets.dat"), stop);
        Assert.Equal(404, missing.Status);
        using var post = await web.SendAsync(new WebCall("POST", $"{home}/garage") { Body = new byte[] { 1 } }, stop);
        Assert.Equal(405, post.Status);
    }

    [Fact]
    public async Task An_answer_that_never_ends_is_cut_off()
    {
        var answer = FakeWeb.Reply(200, new string('x', 100_000));
        var fault = await Assert.ThrowsAsync<WebFault>(() => answer.ReadAllAsync(default, most: 50_000));
        Assert.Equal(WebFaultKind.TooLarge, fault.Kind);
    }
}
