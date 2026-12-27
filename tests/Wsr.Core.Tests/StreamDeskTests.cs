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
    private IReadOnlyList<ViewerPicture> _pictures = [new("standings", "Standings", 400, 300), new("relative", "Relative", 300, 150), new("map", "Map", 260, 260)];
    private ObsSetup _setup = ObsSetup.Unknown;

    private StreamDesk Desk(string? obs = @"C:\obs\bin\64bit\obs64.exe") => new(new StreamSurroundings
    {
        Settings = () => _settings, Own = _folder, FindObs = () => obs, ObsRuns = () => _runs, ReadSetup = () => _setup, First = () => _first, StartFirst = () => _done.Add($"first {string.Join(',', _first)}"), Cover = () => _done.Add("cover"),
        StartObs = (file, arguments) =>
        {
            _done.Add($"{file} {arguments}");
            return "";
        }, Web = _web, Secrets = _secrets, Tell = _told.Add, Time = _time, Pictures = () => Task.FromResult(_pictures),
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

    /// <summary>As it is on his PC: the last time OBS ran with a profile that only records the last seconds, and the stream is set up in the other one.</summary>
    [Fact]
    public async Task It_goes_live_with_the_profile_that_can_stream_and_starts_OBS_as_his_own_link_does()
    {
        Profile("Replay_Monitor_3", "[General]\r\nName=Replay Monitor 3\r\n", null, 1);
        Profile("Untitled", "[Twitch]\r\nName=not this\r\nToken=abc\r\n[General]\r\nName=Untitled\r\n", """{"settings":{"key":"live_1"},"type":"rtmp_common"}""", 90);
        Profile("Empty", "[General]\r\nName=Empty\r\n", "{}", 0);
        File.WriteAllText(Path.Combine(_folder, "user.ini"), "[General]\r\nProfile=wrong\r\n[Basic]\r\nProfile=Replay Monitor 3\r\nSceneCollection=Untitled\r\n");
        _setup = ObsSetup.Read(_folder, "--use-fake-ui-for-media-stream --startreplaybuffer --profile \"Replay Monitor 3\" --load=C:\\x");
        Assert.Equal(("Replay Monitor 3", "--use-fake-ui-for-media-stream", 3), (_setup.Last, _setup.Words, _setup.Profiles.Count));
        // Nothing of a key or a login is in what was read.
        Assert.DoesNotContain("live_1", _setup.ToString() + string.Join(',', _setup.Profiles), StringComparison.Ordinal);
        Assert.Equal("OBS starts and goes live with the profile Untitled, with the scene it had the last time.", await Press(Desk()));
        Assert.Equal(@"C:\obs\bin\64bit\obs64.exe --use-fake-ui-for-media-stream --profile ""Untitled"" --startstreaming --minimize-to-tray", _done[^1]);

        // The one of the last time counts when it can stream, and before all the one that he has chosen.
        Profile("Replay_Monitor_3", "[General]\r\nName=Replay Monitor 3\r\n", """{"type":"rtmp_custom"}""", 1);
        _setup = ObsSetup.Read(_folder);
        Assert.Equal("Replay Monitor 3", _setup.For("")!.Name);
        Assert.Equal("Untitled", _setup.For("Untitled")!.Name);
        Assert.Equal("Replay Monitor 3", _setup.For("gone")!.Name);
        _setup = new ObsSetup([new ObsProfile("Records", false, default)], "Records", "");
        Assert.Contains("no stream set up yet", await Press(Desk()), StringComparison.Ordinal);

        void Profile(string folder, string about, string? service, int daysAgo)
        {
            var place = Directory.CreateDirectory(Path.Combine(_folder, "basic", "profiles", folder)).FullName;
            File.WriteAllText(Path.Combine(place, "basic.ini"), about);
            File.SetLastWriteTimeUtc(Path.Combine(place, "basic.ini"), DateTime.UtcNow.AddDays(-daysAgo));
            if (service is not null) File.WriteAllText(Path.Combine(place, "service.json"), service);
        }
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

    private static string Scene(int number) => """{"op":7,"d":{"requestId":"NUMBER","requestStatus":{"result":true},"responseData":{"sceneName":"Racing","currentProgramSceneName":"Racing"}}}""".Replace("NUMBER", $"{number}", StringComparison.Ordinal);
    private static string Video(int number) => """{"op":7,"d":{"requestId":"NUMBER","requestStatus":{"result":true},"responseData":{"baseWidth":1920,"baseHeight":1080,"outputWidth":1920,"outputHeight":1080}}}""".Replace("NUMBER", $"{number}", StringComparison.Ordinal);

    private static string Items(int number, int width, int height, string cut = "0") => """
        {"op":7,"d":{"requestId":"NUMBER","requestStatus":{"result":true},"responseData":{"sceneItems":[
          {"sceneItemId":4,"sourceName":"Camera","inputKind":"dshow_input","sceneItemTransform":{"sourceWidth":1920,"sourceHeight":1080}},
          {"sceneItemId":7,"sourceName":"The game","inputKind":"game_capture","sceneItemTransform":{"sourceWidth":WIDE,"sourceHeight":HIGH,"positionX":0,"positionY":270,"scaleX":0.1860465,"scaleY":0.1860465,
            "rotation":0,"cropLeft":CUT,"cropTop":0,"cropRight":CUT,"cropBottom":0,"boundsType":"OBS_BOUNDS_NONE","boundsWidth":1,"boundsHeight":1,"alignment":5,"boundsAlignment":0}},
          {"sceneItemId":9,"sourceName":"Overlays","inputKind":"browser_source","sceneItemTransform":{"sourceWidth":1920,"sourceHeight":1080}}]}}}
        """.Replace("NUMBER", $"{number}", StringComparison.Ordinal).Replace("WIDE", $"{width}", StringComparison.Ordinal).Replace("HIGH", $"{height}", StringComparison.Ordinal).Replace("CUT", cut, StringComparison.Ordinal);

    private FakeSocket OpenObs()
    {
        var obs = _web.Live("ws://127.0.0.1:4455");
        obs.Arrive("""{"op":0,"d":{"rpcVersion":1}}""");
        obs.Arrive("""{"op":2,"d":{}}""");
        return obs;
    }

    private static string Done(int number) => """{"op":7,"d":{"requestId":"NUMBER","requestStatus":{"result":true}}}""".Replace("NUMBER", $"{number}", StringComparison.Ordinal);

    /// <summary>What we said to OBS, without the greeting.</summary>
    private static async Task<List<string>> Said(FakeSocket obs, int count)
    {
        var said = new List<string>();
        await obs.Sent();
        for (var i = 0; i < count; i++) said.Add(await obs.Sent());
        return said;
    }

    /// <summary>His words: "I have 3+1 monitors, the racing game plays in triple monitors, if that is stream it is awful, so I must be able to define the area".</summary>
    [Fact]
    public async Task Viewers_get_the_middle_one_of_three_monitors_and_all_of_it_comes_back_as_it_stood()
    {
        (_runs, _settings.ObsAddress, _settings.Part, _time) = (true, "127.0.0.1:4455", FilmPart.Middle, new FakeTime());
        var obs = OpenObs();
        // Is it live already? No.
        foreach (var answer in (string[])[Done(1), Scene(2), Items(3, 10320, 1440), Video(4), Done(5), Done(6)]) obs.Arrive(answer);
        Assert.Equal("OBS goes live. Viewers see the middle third of \"The game\" now.", await Press(Desk()));
        var said = await Said(obs, 6);
        Assert.Contains("\"requestType\":\"GetSceneItemList\"", said[2], StringComparison.Ordinal);
        Assert.Contains("\"requestData\":{\"sceneName\":\"Racing\"}", said[2], StringComparison.Ordinal);
        Assert.Contains("\"requestType\":\"SetSceneItemTransform\"", said[4], StringComparison.Ordinal);
        Assert.Contains("""
            "requestData":{"sceneName":"Racing","sceneItemId":7,"sceneItemTransform":{"positionX":0,"positionY":0,"rotation":0,"alignment":5,"cropLeft":3440,"cropTop":0,"cropRight":3440,"cropBottom":0,"boundsType":"OBS_BOUNDS_SCALE_INNER","boundsAlignment":0,"boundsWidth":1920,"boundsHeight":1080}}
            """.Trim(), said[4], StringComparison.Ordinal);
        Assert.Contains("\"requestType\":\"StartStream\"", said[5], StringComparison.Ordinal);

        // A second cut does not forget how it stood at the very beginning.
        (_settings.Part, _settings.PartX, _settings.PartY) = (FilmPart.Own, 4200, 180);
        obs = OpenObs();
        foreach (var answer in (string[])[Scene(1), Items(2, 10320, 1440, cut: "3440"), Video(3), Done(4)]) obs.Arrive(answer);
        var desk = Desk();
        desk.SetPart();
        await desk.Done;
        Assert.Equal("Viewers see 1920 x 1080 of \"The game\" now.", desk.Says);
        Assert.Contains("\"cropLeft\":4200,\"cropTop\":180,\"cropRight\":4200,\"cropBottom\":180,", (await Said(obs, 4))[3], StringComparison.Ordinal);

        _settings.Part = FilmPart.Whole;
        obs = OpenObs();
        obs.Arrive(Done(1));
        desk.SetPart();
        await desk.Done;
        Assert.Equal("Viewers see all of \"The game\" again, as it stood in OBS before.", desk.Says);
        Assert.Contains("""
            "requestData":{"sceneName":"Racing","sceneItemId":7,"sceneItemTransform":{"positionX":0,"positionY":270,"rotation":0,"scaleX":0.1860465,"scaleY":0.1860465,"cropLeft":0,"cropTop":0,"cropRight":0,"cropBottom":0,"boundsWidth":1,"boundsHeight":1,"alignment":5,"boundsAlignment":0,"boundsType":"OBS_BOUNDS_NONE"}}
            """.Trim(), (await Said(obs, 1))[0], StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_folder, "obs-part.json")));
        // From then on the app has nothing to say to OBS about it.
        desk.SetPart();
        await desk.Done;
        Assert.Equal("OBS shows the game as you have set it up there.", desk.Says);
    }

    [Theory]
    [InlineData("", 10320, "To show viewers only a part of your screens the app has to talk to OBS: page Chat, Marks in your stream, OBS Studio.")]
    [InlineData("127.0.0.1:4455", 0, "\"The game\" shows no picture yet. Start the game, then press \"Set it in OBS now\" on the page Stream and phone.")]
    public async Task What_stands_in_the_way_of_the_part_is_said(string address, int width, string says)
    {
        (_runs, _settings.ObsAddress, _settings.Part, _time) = (true, address, FilmPart.Middle, new FakeTime());
        if (address.Length > 0)
        {
            var obs = OpenObs();
            foreach (var answer in (string[])[Scene(1), Items(2, width, 1440)]) obs.Arrive(answer);
        }
        var desk = Desk();
        desk.SetPart();
        await desk.Done;
        Assert.Equal(says, desk.Says);
        Assert.False(File.Exists(Path.Combine(_folder, "obs-part.json")));
    }

    private static string Answer(int number, string data) => $$$"""{"op":7,"d":{"requestId":"{{{number}}}","requestStatus":{"result":true},"responseData":{{{data}}}}}""";

    /// <summary>His words: "they must have a different window similar to my face or garage, as I can move them around, so I can have a set that shows only to me and another set that is on the stream".</summary>
    [Fact]
    public async Task The_overlays_for_viewers_come_into_the_scene_below_the_cover_and_those_he_has_placed_stay()
    {
        (_runs, _settings.ObsAddress, _time) = (true, "127.0.0.1:4455", new FakeTime());
        var obs = OpenObs();
        foreach (var answer in (string[])[Scene(1), Video(2), Answer(3, """{"inputs":[{"inputName":"Browser"},{"inputName":"My table"}]}"""),
            Answer(4, """{"inputSettings":{"url":"http://127.0.0.1:8765/garage-cover"}}"""), Answer(5, """{"inputSettings":{"url":"http://127.0.0.1:8765/overlay/standings"}}"""),
            Answer(6, """{"sceneItems":[{"sceneItemId":1,"sceneItemIndex":0,"sourceName":"The game"},{"sceneItemId":2,"sceneItemIndex":1,"sourceName":"My table"},{"sceneItemId":3,"sceneItemIndex":2,"sourceName":"Browser"}]}"""),
            Answer(7, """{"sceneItemId":11}"""), Done(8), Done(9), Answer(10, """{"sceneItemId":12}"""), Done(11), Done(12)]) obs.Arrive(answer);
        var desk = Desk();
        desk.AddOverlays();
        await desk.Done;
        Assert.Equal("In the scene \"Racing\" now: Relative and Map. Move and pull them in OBS like your camera. Those that were there already stay as you have put them.", desk.Says);
        var said = await Said(obs, 12);
        Assert.Contains("\"requestType\":\"CreateInput\"", said[6], StringComparison.Ordinal);
        Assert.Contains("""
            "requestData":{"sceneName":"Racing","inputName":"wesimracers Relative","inputKind":"browser_source","inputSettings":{"url":"http://127.0.0.1:8765/overlay/relative","width":450,"height":225,"fps_custom":true,"fps":30,"shutdown":false,"css":""}}
            """.Trim(), said[6], StringComparison.Ordinal);
        // In the lower right corner, and below the cover, which goes up with every one.
        Assert.Contains("\"sceneItemId\":11,\"sceneItemTransform\":{\"alignment\":5,\"positionX\":1450,\"positionY\":835}", said[7], StringComparison.Ordinal);
        Assert.Contains("\"sceneItemId\":11,\"sceneItemIndex\":2}", said[8], StringComparison.Ordinal);
        Assert.Contains("\"sceneItemId\":12,\"sceneItemIndex\":3}", said[11], StringComparison.Ordinal);
        Assert.DoesNotContain(said, static what => what.Contains("My table\",\"sceneItem", StringComparison.Ordinal) || what.Contains("Remove", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "127.0.0.1:4455", "OBS is not running. Start it, choose the scene of your stream and press again.")]
    [InlineData(true, "", "For this the app has to talk to OBS: page Chat, Marks in your stream, OBS Studio.")]
    public async Task What_stands_in_the_way_of_the_overlays_is_said(bool runs, string address, string says)
    {
        (_runs, _settings.ObsAddress) = (runs, address);
        var desk = Desk();
        desk.AddOverlays();
        await desk.Done;
        Assert.Equal(says, desk.Says);
    }

    [Fact]
    public void No_overlay_for_viewers_gets_larger_than_a_good_part_of_the_picture()
    {
        Assert.Equal((806, 81), ObsOverlays.SizeOf(new("info", "Info", 1000, 100), 1920, 1080));
        Assert.Equal((324, 648), ObsOverlays.SizeOf(new("standings", "Standings", 400, 800), 1920, 1080));
        Assert.Equal((900, 450), ObsOverlays.SizeOf(new("relative", "Relative", 300, 150), 3840, 2160));
    }

    [Fact]
    public void The_page_keeps_his_own_overlays_to_himself_and_puts_the_others_into_OBS()
    {
        var app = new StandInApp { Extras = { new StandInPhones() } };
        var stage = new Stage(app, [new StreamPage()], 1180, 4000);
        stage.Click("Keep my own overlays off the stream");
        Assert.True(app.Settings.Stream.OnlyMine);
        Assert.False(stage.Shows("Put them in"));
        stage.Click("Overlays in OBS");
        stage.Click("Put them in");
        Assert.Equal(1, app.Service<IStreamDesk>() is StandInStream stream ? stream.OverlaysAdded : -1);
    }

    [Fact]
    public void The_page_offers_the_part_for_viewers()
    {
        var app = new StandInApp { Extras = { new StandInPhones() } };
        var stage = new Stage(app, [new StreamPage(), new ScriptsPage()], 1180, 4000);
        Assert.False(stage.Shows("Set it in OBS now"));
        stage.Click("All of it").Click("The middle third");
        Assert.Equal(FilmPart.Middle, app.Settings.Stream.Part);
        Assert.True(stage.Shows("For this the app has to talk to OBS: page Chat, Marks in your stream, OBS Studio."), stage.Read());
        app.Settings.Stream.ObsAddress = "127.0.0.1:4455";
        stage.Click("Set it in OBS now");
        Assert.Equal(1, app.Service<IStreamDesk>() is StandInStream stream ? stream.PartsSet : -1);
        stage.Click("The middle third").Click("A part of my own");
        Assert.True(stage.Shows("Viewers: from the left") && stage.Shows("In dots of the picture that the source has in OBS."), stage.Read());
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
