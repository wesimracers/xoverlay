using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Core.Web;

namespace Wsr.Core.Tests;

/// <summary>Switching the pages on and off while real browsers and other programs are around. Our addresses are 127.0.0.1 and 127.0.0.2.</summary>
public sealed class WebHostTests : IDisposable
{
    private readonly DotNetWeb _web = new();
    private readonly Secrets _secrets = new();
    private readonly int _port = FreePort();
    private readonly WebHost _host;
    private volatile string _home = "127.0.0.2";

    public WebHostTests() => _host = NewHost();

    private string Cover => $"http://127.0.0.1:{_port}/garage-cover";

    [Fact]
    public async Task After_fifty_quick_changes_only_the_last_one_counts()
    {
        for (var i = 0; i < 50; i++)
        {
            Switch(cover: i % 2 == 0, page: i % 3 == 0, phone: i % 5 == 0);
            if (i % 7 == 0) await Task.Delay(3);
        }
        Switch(cover: true);
        await Until(async () => _host.PhoneAddress.Length == 0 && await Ask(Cover) == 200);
        Assert.Equal((true, ""), (_host.On, _host.Problem));
        Switch();
        await Until(async () => await Ask(Cover) == Nobody);
        Assert.Equal((false, "", 0), (_host.On, _host.Problem, _host.Open));
    }

    [Fact]
    public async Task A_port_that_another_program_uses_is_reported_and_taken_as_soon_as_it_is_free()
    {
        using var other = new TcpListener(IPAddress.Loopback, _port);
        other.Start();
        Switch(cover: true);
        await Until(() => _host.Problem.Contains("Another program", StringComparison.Ordinal));
        Assert.True(_host.ObsIsCutOff);
        other.Stop();
        await Until(async () => await Ask(Cover) == 200);
        Assert.Equal("", _host.Problem);
    }

    [Fact]
    public async Task A_new_code_shuts_out_the_old_phone_and_is_kept_for_the_next_evening()
    {
        Switch(phone: true);
        await Until(() => _host.PhoneAddress.Length > 0);
        var first = _host.PhoneAddress;
        Assert.Matches("^http://127\\.0\\.0\\.2:\\d+/wall/[2-9a-z]{10}$", first);
        Assert.Equal((200, Nobody), (await Ask(first), await Ask(Cover)));
        _host.NewPhoneCode();
        await Until(async () => _host.PhoneAddress != first && await Ask(_host.PhoneAddress) == 200);
        Assert.Equal(404, await Ask(first));
        using var tomorrow = NewHost();
        var second = _host.PhoneAddress;
        _host.Dispose();
        tomorrow.Apply(Settings(phone: true));
        await Until(() => tomorrow.PhoneAddress == second);
    }

    [Fact]
    public async Task Without_a_network_only_the_pit_wall_waits()
    {
        _home = "";
        Switch(cover: true, phone: true);
        await Until(() => _host.Problem.Length > 0);
        Assert.Equal((200, false, ""), (await Ask(Cover), _host.ObsIsCutOff, _host.PhoneAddress));
        _home = "127.0.0.2";
        await Until(async () => _host.PhoneAddress.Length > 0 && await Ask(_host.PhoneAddress) == 200);
        Assert.Equal("", _host.Problem);
    }

    [Fact]
    public async Task Switching_the_cover_off_reaches_the_page_before_the_server_stops()
    {
        Switch(cover: true);
        await Until(async () => await Ask(Cover) == 200);
        await using var page = await _web.ConnectAsync($"ws://127.0.0.1:{_port}/garage-cover/live", [new("Origin", $"http://127.0.0.1:{_port}")], default);
        await Until(() => _host.Open == 1);
        Switch();
        var last = "";
        while (await page.ReceiveAsync(default) is { Kind: not LiveMessageKind.Closed } letter) last = Encoding.UTF8.GetString(letter.Data.Span);
        Assert.Equal("""{"off":true}""", last);
    }

    [Fact]
    public async Task The_sign_on_the_door_works_alone_and_a_new_code_for_it_leaves_the_pit_wall_alone()
    {
        Switch(door: true);
        await Until(() => _host.DoorAddress.Length > 0);
        var first = _host.DoorAddress;
        Assert.Matches("^http://127\\.0\\.0\\.2:\\d+/door/[2-9a-z]{10}$", first);
        Assert.Equal((200, "", true), (await Ask(first), _host.PhoneAddress, _host.On));
        Switch(phone: true, door: true);
        await Until(() => _host.PhoneAddress.Length > 0);
        Assert.NotEqual(first[^10..], _host.PhoneAddress[^10..]);
        _host.NewDoorCode();
        await Until(async () => _host.DoorAddress != first && await Ask(first) == 404);
        Assert.Equal((200, 200), (await Ask(_host.DoorAddress), await Ask(_host.PhoneAddress)));
        var (wall, door) = (_host.PhoneAddress, _host.DoorAddress);
        Switch(door: true);
        await Until(async () => _host.PhoneAddress.Length == 0 && await Ask(wall) == 404);
        Assert.Equal(200, await Ask(door));
    }

    [Fact]
    public async Task A_pit_wall_that_is_switched_off_lets_its_phones_go_while_the_sign_on_the_door_stays()
    {
        Switch(phone: true, door: true);
        await Until(() => _host.DoorAddress.Length > 0);
        await using var phone = await _web.ConnectAsync($"{_host.PhoneAddress.Replace("http", "ws", StringComparison.Ordinal)}/live", [new("Origin", $"http://127.0.0.2:{_port}")], default);
        await Until(() => _host.Open == 1);
        Switch(door: true);
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (await phone.ReceiveAsync(patience.Token) is { Kind: not LiveMessageKind.Closed }) { }
        await Until(async () => await Ask(_host.DoorAddress) == 200);
    }

    // ---- helpers ----

    private const int Nobody = -1;

    /// <summary>With a race thread that nobody needs here: what it is asked to do waits for ever.</summary>
    private WebHost NewHost()
    {
        var driver = new OverlayContext(new(Knowledge.NoKnowledge.Instance));
        var waiting = new ConcurrentQueue<Action>();
        return new(() => new WebPages(AllOverlays.Create, driver, waiting.Enqueue, () => 0, () => false), () => _home.Length == 0 ? null : IPAddress.Parse(_home), _secrets) { TryAgainMs = 50 };
    }

    private void Switch(bool cover = false, bool page = false, bool phone = false, bool door = false) => _host.Apply(Settings(cover, page, phone, door));

    private AppSettings Settings(bool cover = false, bool page = false, bool phone = false, bool door = false) => new() { Stream = { GarageCover = cover, Page = { On = page }, Phone = { On = phone }, Door = door, Port = _port } };

    private async Task<int> Ask(string address)
    {
        try
        {
            using var answer = await _web.SendAsync(WebCall.Get(address), default);
            return answer.Status;
        }
        catch (WebFault)
        {
            return Nobody;
        }
    }

    private static Task Until(Func<bool> done) => Until(() => Task.FromResult(done()));

    private static async Task Until(Func<Task<bool>> done)
    {
        for (var tries = 0; !await done(); tries++)
        {
            Assert.True(tries < 1000, "It did not happen in time.");
            await Task.Delay(10);
        }
    }

    /// <summary>Below the numbers that the system gives to other connections, so that none of them takes it before we do.</summary>
    private static int FreePort()
    {
        while (true)
        {
            var port = Random.Shared.Next(20_000, 30_000);
            using var trial = new TcpListener(IPAddress.Loopback, port);
            try
            {
                trial.Start();
                return port;
            }
            catch (SocketException)
            {
            }
        }
    }

    public void Dispose()
    {
        _host.Dispose();
        _web.Dispose();
    }

    private sealed class Secrets : ISecretStore
    {
        private readonly ConcurrentDictionary<string, string> _all = new();

        public bool Has(string name) => _all.ContainsKey(name);

        public string? Read(string name) => _all.GetValueOrDefault(name);

        public void Write(string name, string? value) => _all[name] = value ?? "";
    }
}
