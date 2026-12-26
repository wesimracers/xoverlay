using Wsr.Core.Chat;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>His pulse through the public address of a widget of Pulsoid: the way that Overlay Manager went, for a strap that something else holds.</summary>
public sealed class ChatPulseTests : IDisposable
{
    private const string Id = "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d", Ask = "https://pulsoid.net/v1/api/public/rpc", Pulse = "wss://ramiel.pulsoid.net/listen/";
    private readonly FakeWeb _web = new();
    private readonly FakeTime _time = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<HeartRate> _shown = [];
    private readonly List<string> _told = [];

    public void Dispose() => _stop.Dispose();

    private string State => _told.LastOrDefault() ?? "";

    private Task Watch() => Pulsoid.WatchAsync(_web, Id, _shown.Add, (health, text) => _told.Add($"{health}: {text}"), _time, _stop.Token);

    /// <summary>The next time somebody asks for the widget, its pulse is at this address.</summary>
    private FakeSocket Prepare(string at)
    {
        _web.On(Ask, 200, $$"""{"jsonrpc":"2.0","id":"1","result":{"id":"{{Id}}","ramielUrl":"{{Pulse}}{{at}}?response_mode=legacy_json"} }""");
        return _web.Live(Pulse + at);
    }

    private async Task End(Task run)
    {
        await _stop.CancelAsync();
        await run;
    }

    [Theory]
    [InlineData("https://pulsoid.net/widget/view/" + Id, Id)]
    [InlineData("https://pulsoid.net/widget/view/" + Id + "?background=none", Id)]
    [InlineData("pulsoid.net/widget/view/" + Id + "/", Id)]
    [InlineData("https://pulsoid.net/widget/view/my_own-name", "my_own-name")]
    [InlineData("https://pulsoid.net/ui/configuration/" + Id + "/edit", Id)]
    [InlineData(Id, Id)]
    [InlineData("https://pulsoid.net/", "")]
    [InlineData("https://pulsoid.net/widget/view/", "")]
    [InlineData("my heart", "")]
    [InlineData("", "")]
    public void The_widget_is_found_in_whatever_he_copies(string pasted, string id) => Assert.Equal(id, Pulsoid.WidgetIn(pasted));

    /// <summary>What the real service sends today, what it sent before, and the bare number of some widgets.</summary>
    [Fact]
    public async Task The_pulse_of_a_widget_arrives_in_every_way_it_is_sent()
    {
        var line = Prepare("abc");
        var run = Watch();
        await _time.Until(() => State.StartsWith("Waiting: Waiting for your heart rate. Is the strap on", StringComparison.Ordinal), step: 0);
        var call = _web.Calls.Single();
        Assert.Equal(("POST", "application/json", new WebHeader("x-rpc-method", "getWidget")), (call.Method, call.ContentType, call.Headers.Single()));
        Assert.Equal($$$"""{"jsonrpc":"2.0","method":"getWidget","params":{"widgetId":"{{{Id}}}"},"id":"1"}""", FakeWeb.BodyOf(call));
        foreach (var frame in (string[])["""{"timestamp":1798215300123,"data":{"heartRate":77}}""", "{}", """{"data":{"heartRate":0}}""", """{"data":{"heartRate":"?"}}""", "hello", "300",
            """{"measured_at":1798215301123,"data":{"heart_rate":78}}""", "79"]) line.Arrive(frame);
        await _time.Until(() => _shown.Count == 3, step: 0);
        Assert.Equal([77, 78, 79], _shown.Select(rate => rate.Beats));
        Assert.Equal("Good: Connected through Pulsoid.", State);
        await End(run);
        Assert.Equal(HeartRate.None, _shown[^1]);
        // Whoever has the address sees his pulse, so no sentence may name it.
        Assert.DoesNotContain(_told, text => text.Contains(Id, StringComparison.Ordinal) || text.Contains("abc", StringComparison.Ordinal));
    }

    /// <summary>As the real service answers for an id that nobody has. Asking again would change nothing.</summary>
    [Theory]
    [InlineData("""{"jsonrpc":"2.0","error":{"code":-33404,"message":"EntityNotFound","data":{"reason":"EntityNotFound for id 0"}},"id":"1"}""", "Attention: This address is wrong: Pulsoid knows no such widget. Please copy it there once more.")]
    [InlineData("""{"jsonrpc":"2.0","result":{"id":"0"},"id":"1"}""", "Attention: This widget of Pulsoid brings no heart rate. Please take the address of another one.")]
    public async Task A_wrong_address_is_said_in_plain_words_and_not_tried_again(string answer, string said)
    {
        _web.On(Ask, 200, answer);
        await Watch();
        Assert.Equal(said, State);
        Assert.Single(_web.Calls);
    }

    [Theory]
    [InlineData(503, "try later")]
    [InlineData(200, """{"jsonrpc":"2.0","error":{"code":-32603,"message":"Internal error"},"id":"1"}""")]
    public async Task A_service_in_trouble_is_no_wrong_address(int status, string answer)
    {
        _web.On(Ask, status, answer);
        var line = Prepare("abc");
        var run = Watch();
        await _time.Until(() => State == "Waiting: No connection to Pulsoid. It is tried again by itself.", step: 0);
        line.Arrive("""{"data":{"heartRate":77}}""");
        await _time.Until(() => _shown.Count == 1);
        await End(run);
    }

    /// <summary>A break of a few seconds is nothing he must see while he drives: the last number stays until it is too old.</summary>
    [Fact]
    public async Task When_the_line_breaks_the_pulse_comes_back_by_itself()
    {
        var first = Prepare("first");
        var run = Watch();
        first.Arrive("""{"data":{"heartRate":140}}""");
        await _time.Until(() => _shown.Count == 1, step: 0);
        // The address of the pulse has changed in the meantime.
        var second = Prepare("second");
        first.Close(1006);
        second.Arrive("""{"data":{"heartRate":141}}""");
        await _time.Until(() => _shown.Count == 2);
        Assert.Equal([140, 141], _shown.Select(rate => rate.Beats));
        Assert.Equal("Good: Connected through Pulsoid.", State);
        Assert.True(first.Disposed);
        await End(run);
    }

    /// <summary>The strap lies beside the PC for an hour. He reads why no number comes, and never that the connection is broken: it is not.</summary>
    [Fact]
    public async Task A_silent_strap_is_said_once_and_is_no_broken_connection()
    {
        var line = Prepare("0");
        var run = Watch();
        line.Arrive("""{"data":{"heartRate":77}}""");
        await _time.Until(() => _shown.Count == 1, step: 0);
        _time.Advance(29);
        Assert.Single(_shown);
        _time.Advance(2);
        Assert.Equal([new HeartRate(77, _shown[0].Clock), HeartRate.None], _shown);
        const string silent = "Waiting: No heart rate arrives. Is the strap on, and the app Pulsoid open on your phone?";
        // Assert.Equal(silent, State);  // 261226-112429 CLA
        // removed  261226-112429 CLA
        // The number goes first, the words follow on their own thread.
        await _time.Until(() => State == silent, step: 0);
        var told = _told.Count;
        for (var i = 1; i <= 12; i++)
        {
            var next = Prepare($"{i}");
            var before = line;
            _time.Advance(300);
            await _time.Until(() => before.Disposed, step: 0);
            await _time.Until(() => next.Address.Length > 0);
            line = next;
        }
        Assert.Equal((told, silent), (_told.Count, State));
        line.Arrive("""{"data":{"heartRate":81}}""");
        await _time.Until(() => _shown.Count == 3, step: 0);
        // Assert.Equal("Good: Connected through Pulsoid.", State);  // 261226-112429 CLA
        await _time.Until(() => State == "Good: Connected through Pulsoid.", step: 0);  // 261226-112429 CLA
        // From now on a break is news again.
        line.Close(1006);
        await _time.Until(() => State.Contains("No connection", StringComparison.Ordinal), step: 0);
        await End(run);
    }
}
