using Wsr.Core.Chat;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>"Make an automatic stream button that I push and everything starts on the same settings as today": in the right order, once, and with OBS open or not.</summary>
public sealed class StreamDeskTests : WithFolder
{
    private readonly FakeWeb _web = new();
    private FakeTime _time = new() { Hurry = true };
    private readonly MemorySecrets _secrets = new();
    private readonly StreamSettings _settings = new();
    private readonly List<string> _done = [], _told = [];
    private string[] _first = [];
    private bool _runs;

    private StreamDesk Desk(string? obs = @"C:\obs\bin\64bit\obs64.exe") => new(new StreamSurroundings
    {
        Settings = () => _settings, FindObs = () => obs, ObsRuns = () => _runs, First = () => _first, StartFirst = () => _done.Add($"first {string.Join(',', _first)}"), Cover = () => _done.Add("cover"),
        StartObs = (file, arguments) =>
        {
            _done.Add($"{file} {arguments}");
            return "";
        }, Web = _web, Secrets = _secrets, Tell = _told.Add, Time = _time,
    });

    private async Task<string> Press(StreamDesk desk)
    {
        desk.Start();
        await desk.Done;
        Assert.False(desk.Works);
        Assert.Equal(desk.Says, _told[^1]);
        return desk.Says;
    }

    [Fact]
    public async Task First_the_cover_then_his_programs_and_OBS_when_the_camera_is_there()
    {
        _first = ["Streamfog", "Camera"];
        _settings.ObsWait = 8;
        Assert.StartsWith("OBS starts and goes live", await Press(Desk()), StringComparison.Ordinal);
        Assert.Equal(["cover", "first Streamfog,Camera", @"C:\obs\bin\64bit\obs64.exe --startstreaming --minimize-to-tray"], _done);
        Assert.Equal([TimeSpan.FromSeconds(8)], _time.Waits);
    }

    [Fact]
    public async Task His_own_OBS_counts_and_without_one_he_is_told()
    {
        Assert.Contains("OBS was not found", await Press(Desk(obs: null)), StringComparison.Ordinal);
        Assert.DoesNotContain(_done, static what => what.Contains("--startstreaming", StringComparison.Ordinal));
        _settings.ObsPath = Path.Combine(_folder, "obs64.exe");
        // It is not there any more: the installed one counts again.
        Assert.Equal(@"C:\obs\bin\64bit\obs64.exe", Desk().Obs);
        File.WriteAllText(_settings.ObsPath, "");
        await Press(Desk());
        Assert.StartsWith(_settings.ObsPath, _done[^1], StringComparison.Ordinal);
    }

    /// <summary>A second OBS would only ask whether it shall start twice.</summary>
    [Theory]
    [InlineData("", false, "OBS is open already, so press Start Streaming there. Or close it, and press again.")]
    [InlineData("127.0.0.1:4455", false, "OBS goes live.")]
    [InlineData("127.0.0.1:4455", true, "You are live already.")]
    public async Task An_OBS_that_is_open_is_asked_and_never_started_again(string address, bool isLive, string says)
    {
        (_runs, _settings.ObsAddress, _time) = (true, address, new FakeTime());
        if (address.Length > 0)
        {
            var obs = _web.Live("ws://127.0.0.1:4455");
            obs.Arrive("""{"op":0,"d":{"rpcVersion":1}}""");
            obs.Arrive("""{"op":2,"d":{}}""");
            obs.Arrive("""{"op":7,"d":{"requestId":"1","requestStatus":{"result":true},"responseData":{"outputActive":LIVE}}}""".Replace("LIVE", isLive ? "true" : "false", StringComparison.Ordinal));
            obs.Arrive("""{"op":7,"d":{"requestId":"2","requestStatus":{"result":true}}}""");
        }
        Assert.Equal(says, await Press(Desk()));
        Assert.DoesNotContain(_done, static what => what.Contains("obs64", StringComparison.Ordinal));
    }

    [Fact]
    public void The_page_starts_it_and_leads_to_the_programs_that_come_first()
    {
        var app = new StandInApp { Extras = { new StandInPhones() } };
        var stage = new Stage(app, [new StreamPage(), new ScriptsPage()], 1180, 4000);
        Assert.True(stage.Shows("Not found. Choose the file obs64.exe."));
        stage.Click("Start my stream");
        Assert.Equal(new AppCommand(CommandKind.StartStream), Assert.Single(app.Commands));
        stage.File = @"D:\obs\obs64.exe";
        stage.ClickBeside("OBS Studio", 900);
        stage.Click("Open Scripts");
        Assert.Contains("Scripts", stage.Read(), StringComparison.Ordinal);
    }
}
