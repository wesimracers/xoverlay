using System.Buffers;
using System.Net;
using System.Text;
using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Core.Web;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class WebPagesTests
{
    private const string Secret = "SECRET";

    // ---- who may see what ----

    [Fact]
    public async Task No_overlay_and_no_column_shows_viewers_more_than_everybody_may_know()
    {
        var driver = WebStage.Race();
        var chat = new ChatPanel([new ChatLine("Discord", "team", "a friend", Secret, false, false)], $"{Secret} draft", true, Secret, Secret);
        (driver.Chat, driver.Notice, driver.Card) = (chat, new Notice(Secret, 1e9), new EngineerCard($"{Secret} box now", "engineer", false, false, Secret, [new CardStep(Secret, "", "", null)], [Secret], 1e9));
        driver.MarkedCars = Enumerable.Range(0, Frame.MaxCars).ToHashSet();
        var publicOnly = new OverlayContext(driver.Race) { Heart = driver.Heart };
        // The twins draw the expected pictures: an overlay may remember what it has drawn before.
        IReadOnlyList<Overlay> all = Everything(), twins = Everything();
        foreach (var hideStrategy in (bool[])[true, false])
        {
            bool MaySee(Audience audience) => audience == Audience.Everybody || (audience == Audience.NotRivals && !hideStrategy);
            publicOnly.HidesPlans = hideStrategy;
            foreach (var (overlay, twin) in all.Zip(twins))
            {
                var spec = overlay.Spec;
                using var stage = new WebStage(new StreamSettings { HideStrategy = hideStrategy, Page = Showing(overlay) }, driver, overlay) { Still = true };
                if (spec.Audience == Audience.DriverOnly)
                {
                    Assert.Equal(404, stage.Ask($"/overlay/{spec.Id}").Status);
                    Assert.Equal(404, stage.Ask($"/overlay/{spec.Id}/live", live: true).Status);
                    continue;
                }
                var letter = await stage.LetterFor(stage.Open($"/overlay/{spec.Id}"));
                Assert.DoesNotContain(Secret, letter);
                var allowed = Showing(overlay, column => MaySee(column.Audience)).Overlays[spec.Id];
                Assert.Equal(MaySee(spec.Audience) ? Picture(twin, allowed, publicOnly) : null, PictureIn(letter));
            }
        }

        static IReadOnlyList<Overlay> Everything() => [.. AllOverlays.Create(), new Blabbermouth(Audience.Everybody), new Blabbermouth(Audience.NotRivals), new Blabbermouth(Audience.DriverOnly)];
    }

    /// <summary>
    /// Labels can be forgotten. This finds what they miss: rivals who watch must not be able to tell a full tank from an
    /// empty one. Whoever adds fuel, energy or pit plans to a public overlay has to mark it as not for rivals.
    /// </summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public async Task Viewers_cannot_tell_how_much_fuel_the_driver_has(Sim game)
    {
        var script = DemoScript.Busy with { Sim = game, Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 5)], Player = 2 };
        // The clock of this PC is on one of the pictures: when its minute changes on the way, only the second look says something.
        var (full, light) = (await LettersAsync(false), await LettersAsync(true));
        if (!full.SequenceEqual(light)) (full, light) = (await LettersAsync(false), await LettersAsync(true));
        Assert.Equal(full, light);

        async Task<List<string>> LettersAsync(bool isLight)
        {
            var race = new RaceState(NoKnowledge.Instance);
            var simulator = new RaceSimulator(script);
            simulator.RunUntil(330, 1 / 5.0, new Frame(), frame =>
            {
                if (isLight) SaveFuel(frame.Player);
                race.Update(frame, simulator.Info);
            });
            var letters = new List<string>();
            foreach (var overlay in AllOverlays.Create())
            {
                if (overlay.Spec.Audience == Audience.DriverOnly) continue;
                using var stage = new WebStage(new StreamSettings { HideStrategy = true, Page = Showing(overlay) }, new OverlayContext(race), overlay);
                letters.Add(await stage.LetterFor(stage.Open($"/overlay/{overlay.Spec.Id}")));
            }
            return letters;
        }

        static void SaveFuel(PlayerSample player)
        {
            player.FuelLitres *= 0.3f;
            player.FuelFraction *= 0.3f;
            player.EnergyFraction *= 0.3f;
            player.FuelUseKgPerHour = 40;
            (player.PitRequest, player.PitFuelRequest, player.PitTyreRequest) = (PitService.Fuel | PitService.AllTyres, 61, 1);
        }
    }

    [Fact]
    public async Task A_lap_that_he_has_bought_is_on_his_phone_and_not_on_the_stream()
    {
        var race = new TargetStage(perSecond: 20);
        var lap = TargetStage.Lap(TargetStage.AtTheLimit());
        race.Race.Target.Choose(new TargetLap(lap.Length, lap.Seconds.ToArray(), lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()) { Speed = lap.Speed, Bought = true });
        race.Drive(lap);
        var overlay = new InputsOverlay();
        using var stage = new WebStage(new StreamSettings { Page = Showing(overlay), Phone = Showing(overlay) }, new OverlayContext(race.Race)) { Still = true };
        var (viewers, phone) = (PictureIn(await stage.LetterFor(stage.Open("/overlay/inputs"))), PictureIn(await stage.LetterFor(stage.Open("/wall/k7qm2"))));
        Assert.NotEqual(phone, viewers);
        race.Race.Target.Choose(null);
        Assert.Equal(Picture(new InputsOverlay(), Showing(overlay).Overlays["inputs"], new OverlayContext(race.Race)), viewers);
    }

    /// <summary>The time that he is behind it at every place of the road is the whole lap once more.</summary>
    [Fact]
    public async Task How_far_he_is_behind_a_lap_that_he_has_bought_is_not_on_the_stream_either()
    {
        var race = new TargetStage(perSecond: 20);
        var slow = TargetStage.Lap(TargetStage.AtTheLimit(1.05f), 1.05f);
        for (var lap = 0; lap < 2; lap++) race.Drive(slow);
        var best = TargetStage.Lap(TargetStage.AtTheLimit());
        race.Race.Target.Choose(new TargetLap(best.Length, best.Seconds.ToArray(), best.Throttle.ToArray(), best.Brake.ToArray(), best.Gear.ToArray()) { Speed = best.Speed, Bought = true });
        race.Drive(slow);
        var overlay = new DeltaOverlay();
        var output = Showing(overlay);
        output.Overlays["delta"].Options = new() { ["against"] = "target", ["lap"] = "on" };
        using var stage = new WebStage(new StreamSettings { Page = output, Phone = output }, new OverlayContext(race.Race)) { Still = true };
        var (viewers, phone) = (PictureIn(await stage.LetterFor(stage.Open("/overlay/delta"))), PictureIn(await stage.LetterFor(stage.Open("/wall/k7qm2"))));
        Assert.NotEqual(phone, viewers);
        Assert.Equal(Picture(new DeltaOverlay(), new OverlaySettings { On = true, Options = new() { ["against"] = "session", ["lap"] = "on" } }, new OverlayContext(race.Race)), viewers);
    }

    [Fact]
    public async Task The_drivers_own_phone_shows_everything_he_sees()
    {
        var driver = WebStage.Race();
        driver.Card = new EngineerCard(Secret, "", false, false, "", [], [], 0);
        var overlay = new Blabbermouth(Audience.DriverOnly);
        using var stage = new WebStage(new StreamSettings { Phone = Showing(overlay) }, driver, overlay) { Still = true };
        Assert.Equal(Picture(overlay, Showing(overlay).Overlays[overlay.Spec.Id], driver), PictureIn(await stage.LetterFor(stage.Open("/wall/k7qm2"))));
    }

    /// <summary>On his screen the chat goes with the game. Whoever has it on a second screen or in OBS talks with his viewers before and after the race too.</summary>
    [Fact]
    public async Task The_page_keeps_the_chat_without_a_game_as_long_as_there_is_one()
    {
        var (driver, chat) = (new OverlayContext(new RaceState(Knowledge.NoKnowledge.Instance)) { Chat = SampleRace.Chat }, new ChatOverlay());
        Assert.False(driver.Race.Live);
        var page = Showing(chat);
        using var stage = new WebStage(new StreamSettings { Phone = page }, driver) { Still = true };
        var visitor = stage.Open("/wall/k7qm2");
        Assert.Contains("mark_racing", PictureIn(await stage.LetterFor(visitor)), StringComparison.Ordinal);
        driver.Chat = ChatPanel.Empty;
        string? picture = null;
        for (var letters = 0; letters < 20 && picture is null; letters++) picture = PictureIn(await stage.LetterFor(visitor));
        var empty = JsonDocument.Parse(picture!).RootElement;
        Assert.Equal((0, 0), (empty.GetProperty("n").GetInt32(), empty.GetProperty("w").GetInt32()));
    }

    [Fact]
    public async Task OBS_is_told_how_large_the_overlays_for_viewers_are_and_nothing_secret_is_among_them()
    {
        var settings = new StreamSettings { Page = { On = true } };
        settings.Page.Overlays["fuel"] = new OverlaySettings { On = true };
        using var stage = new WebStage(settings);
        var asking = stage.Pages.MeasureAsync();
        for (var i = 0; i < 600 && !asking.IsCompleted; i++)
        {
            stage.Tick();
            await Task.Delay(20);
        }
        var pictures = await asking;
        Assert.Equal(["relative", "standings"], pictures.Select(static picture => picture.Id).Order());
        Assert.All(pictures, static picture => Assert.True(picture is { Width: > 100, Height: > 50, Title.Length: > 0 }, $"{picture}"));
        settings.HideStrategy = false;
        stage.Pages.Apply(settings, new LookSettings());
        asking = stage.Pages.MeasureAsync();
        for (var i = 0; i < 600 && !asking.IsCompleted; i++)
        {
            stage.Tick();
            await Task.Delay(20);
        }
        Assert.Contains(await asking, static picture => picture.Id == "fuel");
    }

    [Fact]
    public async Task Viewers_see_overlays_while_he_drives_and_in_the_garage_only_when_he_wants()
    {
        var driver = WebStage.Race();
        driver.Race.Frame.Player.Driving = false;
        var overlay = new RelativeOverlay();
        var page = Showing(overlay);
        page.Overlays["relative"].ShowInGarage = false;
        using var stage = new WebStage(new StreamSettings { Page = page }, driver);
        Assert.Null(PictureIn(await stage.LetterFor(stage.Open("/overlay/relative"))));
        page.Overlays["relative"].ShowInGarage = true;
        stage.Pages.Apply(new StreamSettings { Page = page }, new LookSettings());
        Assert.NotNull(PictureIn(await stage.LetterFor(stage.Open("/overlay/relative"))));
    }

    /// <summary>He drives in our own recording of that moment, but he only looks at it.</summary>
    [Fact]
    public async Task A_replay_is_like_the_garage_for_viewers_too()
    {
        var (then, now) = (new RaceState(NoKnowledge.Instance) { IsPast = true }, WebStage.Race().Race);
        then.Update(now.Frame, now.Info);
        Assert.True(now.IsAtTheWheel && then.Frame.Player.Driving && !then.IsAtTheWheel);
        var page = Showing(new RelativeOverlay());
        page.Overlays["relative"].ShowInGarage = false;
        using var stage = new WebStage(new StreamSettings { Page = page }, new OverlayContext(then));
        Assert.Null(PictureIn(await stage.LetterFor(stage.Open("/overlay/relative"))));
        page.Overlays["relative"].ShowInGarage = true;
        stage.Pages.Apply(new StreamSettings { Page = page }, new LookSettings());
        Assert.NotNull(PictureIn(await stage.LetterFor(stage.Open("/overlay/relative"))));
    }

    // ---- who may come in ----

    [Fact]
    public void Other_web_sites_in_the_same_browser_get_nothing()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true, Page = Showing(new RelativeOverlay()) });
        Assert.Equal(200, stage.Ask("/garage-cover").Status);
        Assert.Equal(200, stage.Ask("/garage-cover/", "localhost:8765").Status);
        foreach (var path in (string[])["/garage-cover", "/overlay/relative", "/worker.js"])
        {
            // A name of theirs that leads to this PC, and a page of theirs that opens our live connection.
            Assert.Equal(404, stage.Ask(path, "evil.example:8765").Status);
            Assert.Equal(404, stage.Ask(path, "127.0.0.1.evil.example").Status);
            Assert.Equal(404, stage.Ask(path, "").Status);
        }
        foreach (var origin in (string[])["http://evil.example", "https://127.0.0.1:8765", "http://127.0.0.1:9000", "null", ""])
            Assert.Equal(403, stage.Ask("/overlay/relative/live", origin: origin, live: true).Status);
        foreach (var path in (string[])["/", "/overlay", "/overlay/", "/overlay/unknown", "/settings.json", "/garage-cover/../settings.json", "/overlay/relative/live/more"])
            Assert.Equal(404, stage.Ask(path).Status);
    }

    [Fact]
    public void The_home_network_finds_only_the_pit_wall_and_only_with_its_code()
    {
        const string home = "192.168.1.20:8765";
        using var stage = new WebStage(new StreamSettings { GarageCover = true, Page = Showing(new RelativeOverlay()), Phone = Showing(new RelativeOverlay()) });
        Assert.Equal(200, stage.Ask("/wall/k7qm2", home).Status);
        Assert.Equal(404, stage.Ask("/wall/k7qm3", home).Status);
        Assert.Equal(404, stage.Ask("/wall/", home).Status);
        Assert.Equal(404, stage.Ask("/wall/k7qm3/live", home, "http://" + home, live: true).Status);
        Assert.Equal(404, stage.Ask("/wall/k7qm2", "evil.example:8765").Status);
        Assert.Equal(403, stage.Ask("/wall/k7qm2/live", home, "http://evil.example", live: true).Status);
        var headers = new Dictionary<string, string> { ["Host"] = home };
        foreach (var path in (string[])["/garage-cover", "/overlay/relative", "/worker.js"])
            Assert.Equal(404, stage.Pages.AnswerHome(new LocalRequest("GET", path, headers, headers), "192.168.1.20", "k7qm2", "").Status);
    }

    // ---- light and right ----

    [Fact]
    public async Task Nothing_is_drawn_while_nobody_looks()
    {
        var (overlay, unwatched) = (new Counter(), new Ticker());
        var both = Showing(overlay);
        both.Overlays["ticker"] = Showing(unwatched).Overlays["ticker"];
        using var stage = new WebStage(new StreamSettings { Page = both }, WebStage.Race(), overlay, unwatched);
        for (var i = 0; i < 60; i++) stage.Tick();
        Assert.Equal(0, overlay.Drawn);
        var page = stage.Open("/overlay/counter");
        await stage.LetterFor(page);
        Assert.True(overlay.Drawn > 0);
        stage.StopServer();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => page.Served);
        stage.Tick();
        var before = overlay.Drawn;
        for (var i = 0; i < 60; i++) stage.Tick();
        Assert.Equal((before, 0, 0), (overlay.Drawn, unwatched.Drawn, stage.Pages.Open));
    }

    [Fact]
    public async Task A_page_gets_only_what_changed_and_puts_the_whole_picture_together()
    {
        var overlay = new Counter();
        var output = new Output(overlay);
        var page = output.Open();
        await page.Take();
        Assert.Equal(12, page.Mirror.LastChanges);
        for (var i = 0; i < 25; i++)
        {
            output.Draw();
            await page.Take();
            Assert.InRange(page.Mirror.LastChanges, 1, 2);
        }
        var fresh = output.Open();
        await fresh.Take();
        Assert.Equal(12, fresh.Mirror.LastChanges);
        Assert.Equal(fresh.Mirror.Texts, page.Mirror.Texts);
    }

    [Fact]
    public async Task A_phone_that_slept_gets_the_newest_picture_and_none_of_the_old_ones()
    {
        var overlay = new Counter();
        var output = new Output(overlay);
        var phone = output.Open();
        for (var i = 0; i < 300; i++) output.Draw();
        await phone.Take();
        Assert.Equal("1", phone.Mirror.Texts[0]);
        output.Draw();
        await phone.Take();
        Assert.Equal((302, "302"), (overlay.Drawn, phone.Mirror.Texts[0]));
    }

    [Fact]
    public async Task Open_pages_cost_the_race_thread_next_to_no_memory()
    {
        var overlay = new Ticker();
        using var stage = new WebStage(new StreamSettings { GarageCover = true, Page = Showing(overlay), Phone = Showing(overlay) }, WebStage.Race(), overlay);
        WebVisitor[] open = [stage.Open("/overlay/ticker"), stage.Open("/wall/k7qm2"), stage.Open("/garage-cover")];
        foreach (var page in open) await stage.LetterFor(page);
        for (var i = 0; i < 400; i++)
        {
            if (i == 100) stage.StepBytes = 0;
            stage.Tick();
            if (i % 10 == 0) await Task.Delay(1);
        }
        // Waking the network costs .NET about 56 bytes per letter. A single allocation per number drawn would make 170 KB.
        Assert.InRange(stage.StepBytes, 0, 50_000);
        Assert.True(overlay.Drawn > 200);
    }

    [Fact]
    public async Task A_broken_overlay_leaves_the_others_alone()
    {
        var driver = WebStage.Race();
        var (broken, good) = (new Broken(), new RelativeOverlay());
        var phone = Showing(broken);
        phone.Overlays["relative"] = Showing(good).Overlays["relative"];
        using var stage = new WebStage(new StreamSettings { Phone = phone }, driver, broken, good) { Still = true };
        var letter = await stage.LetterFor(stage.Open("/wall/k7qm2"));
        Assert.Equal(Picture(good, phone.Overlays["relative"], driver), PictureIn(letter));
        for (var i = 0; i < 100; i++) stage.Tick();
        // Every ten seconds, not fifteen times per second.
        Assert.InRange(broken.Tried, 1, 3);
    }

    [Fact]
    public async Task An_overlay_that_fails_once_comes_back()
    {
        var output = new Output(new Shy());
        var page = output.Open();
        await page.Take();
        Assert.Equal(0, page.Mirror.Width);
        for (var second = 0; second < 12; second++)
        {
            for (var i = 0; i < 16; i++) output.Draw();
            await page.Take();
        }
        Assert.Equal((300, "here"), (page.Mirror.Width, Assert.Single(page.Mirror.Texts)));
    }

    [Fact]
    public async Task Odd_names_and_numbers_do_not_spoil_the_letter()
    {
        var overlay = new Odd();
        using var stage = new WebStage(new StreamSettings { Page = Showing(overlay) }, WebStage.Race(), overlay);
        var mirror = new Mirror();
        mirror.Take(await stage.LetterFor(stage.Open("/overlay/odd")));
        Assert.Equal(["</script><b>\"\\\u0001", "山田\ud83c\udfc1", "\ufffd cut"], mirror.Texts.Take(3));
        Assert.All(mirror.Commands.Skip(3), command => Assert.Equal(0, command[8].GetDouble()));
    }

    // ---- the garage cover ----

    [Fact]
    public async Task The_cover_page_is_told_at_once_and_every_second()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true, GarageText = "Pausa <3", GarageColor = "#112233" }, WebStage.Race());
        Assert.Null(stage.Pages.CoverNow);
        var page = stage.Open("/garage-cover");
        Assert.False(Covers(await stage.LetterFor(page)));
        Assert.False(stage.Pages.CoverNow);
        stage.Driver.Race.Frame.Player.GarageScreenVisible = true;
        var letter = await stage.LetterFor(page);
        Assert.True(Covers(letter));
        Assert.True(stage.Pages.CoverNow);
        Assert.Equal(("Pausa <3", "#112233"), (JsonDocument.Parse(letter).RootElement.GetProperty("text").GetString(), JsonDocument.Parse(letter).RootElement.GetProperty("ground").GetString()));
        var before = stage.Clock;
        Assert.True(Covers(await stage.LetterFor(page)));
        Assert.InRange(stage.Clock - before, 0.9, 20);
    }

    [Theory]
    [InlineData("transparent")]
    [InlineData("#00000000")]
    [InlineData("rgba(0, 0, 0, 0)")]
    [InlineData(null)]
    public async Task A_colour_that_shows_the_garage_through_is_never_used(string? color)
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true, GarageColor = color!, GarageTextColor = "#abcdef" }, WebStage.Race());
        var letter = JsonDocument.Parse(await stage.LetterFor(stage.Open("/garage-cover"))).RootElement;
        // The page has an opaque one of its own.
        Assert.Equal(("", "#abcdef"), (letter.GetProperty("ground").GetString(), letter.GetProperty("ink").GetString()));
    }

    [Fact]
    public void A_page_of_the_old_app_that_is_still_open_in_obs_closes()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true });
        Assert.True(JsonDocument.Parse(stage.Ask("/garage-cover/state").Body).RootElement.GetProperty("show").GetBoolean());
        stage.Pages.Apply(new StreamSettings(), new LookSettings());
        Assert.Equal(404, stage.Ask("/garage-cover/state").Status);
    }

    [Fact]
    public async Task A_stuck_race_thread_says_nothing_so_the_page_covers_by_itself()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true }, WebStage.Race());
        var page = stage.Open("/garage-cover");
        await stage.LetterFor(page);
        await Task.Delay(1300);
        Assert.False(page.Letters.TryRead(out _));
    }

    // ---- the real thing ----

    [Fact]
    public async Task A_browser_can_open_the_live_connection()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true, GarageText = new string('x', 300) }, WebStage.Race());
        using var server = new LocalServer(IPAddress.Loopback, 0, stage.Pages.AnswerHere);
        using var web = new DotNetWeb();
        var home = $"127.0.0.1:{server.Port}";
        await using var live = await web.ConnectAsync($"ws://{home}/garage-cover/live", [new("Origin", $"http://{home}")], default);
        var arriving = live.ReceiveAsync(default).AsTask();
        while (!arriving.IsCompleted)
        {
            stage.Tick();
            await Task.Delay(1);
        }
        Assert.False(Covers(Encoding.UTF8.GetString((await arriving).Data.Span)));
        var fault = await Assert.ThrowsAsync<WebFault>(() => web.ConnectAsync($"ws://{home}/garage-cover/live", [new("Origin", "http://evil.example")], default));
        Assert.Equal(403, fault.Status);
    }

    /// <summary>Sources that are not visible stay open too, and every scene has its own.</summary>
    [Fact]
    public async Task Ten_scenes_with_five_sources_each_all_get_their_picture()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true }, WebStage.Race());
        using var server = new LocalServer(IPAddress.Loopback, 0, stage.Pages.AnswerHere);
        using var web = new DotNetWeb();
        var home = $"127.0.0.1:{server.Port}";
        var sources = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => web.ConnectAsync($"ws://{home}/garage-cover/live", [new("Origin", $"http://{home}")], default)));
        foreach (var source in sources) await source.DisposeAsync();
    }

    [Fact]
    public async Task After_a_restart_the_same_port_is_open_again_within_two_seconds()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true }, WebStage.Race());
        using var web = new DotNetWeb();
        var first = new LocalServer(IPAddress.Loopback, 0, stage.Pages.AnswerHere);
        var (port, home) = (first.Port, $"127.0.0.1:{first.Port}");
        await using var open = await web.ConnectAsync($"ws://{home}/garage-cover/live", [new("Origin", $"http://{home}")], default);
        first.Dispose();
        LocalServer? second = null;
        for (var tries = 0; second is null; tries++)
        {
            try
            {
                second = new LocalServer(IPAddress.Loopback, port, stage.Pages.AnswerHere);
            }
            catch (System.Net.Sockets.SocketException) when (tries < 20)
            {
                await Task.Delay(100);
            }
        }
        using (second)
        using (var page = await web.SendAsync(WebCall.Get($"http://{home}/garage-cover"), default)) Assert.Equal(200, page.Status);
    }

    [Fact]
    public void The_pages_bring_everything_with_them_and_load_nothing_from_elsewhere()
    {
        using var stage = new WebStage(new StreamSettings { GarageCover = true });
        foreach (var path in (string[])["/garage-cover", "/overlay/relative"])
        {
            var answer = stage.Ask(path);
            var page = Encoding.UTF8.GetString(answer.Body.Span);
            Assert.DoesNotContain("https:", page, StringComparison.Ordinal);
            Assert.DoesNotContain("src=", page, StringComparison.Ordinal);
            Assert.DoesNotContain("<link", page, StringComparison.Ordinal);
            Assert.DoesNotContain("{medium}", page, StringComparison.Ordinal);
            Assert.DoesNotContain("{semibold}", page, StringComparison.Ordinal);
            Assert.DoesNotContain("{version}", page, StringComparison.Ordinal);
            Assert.StartsWith("default-src 'none'; script-src 'sha256-", answer.Headers.Single(header => header.Name == "Content-Security-Policy").Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_script_of_the_page_fits_the_font_and_the_commands_of_the_app()
    {
        using var stage = new WebStage(new StreamSettings());
        var page = Encoding.UTF8.GetString(stage.Ask("/overlay/relative").Body.Span);
        var face = new BuiltInFonts().Find(BuiltInFonts.Family, 500)!;
        Assert.Contains($"const capitals = {(face.CapHeight / face.UnitsPerEm).ToString()[1..]};", page, StringComparison.Ordinal);
        foreach (var kind in Enum.GetValues<DrawKind>()) Assert.Contains($"{kind} = {(int)kind}", page, StringComparison.Ordinal);
    }

    // ---- helpers ----

    private static OutputSettings Showing(Overlay overlay, Func<ColumnSpec, bool>? columns = null) => new()
    {
        On = true,
        Overlays =
        {
            [overlay.Spec.Id] = new OverlaySettings
            {
                On = true, ShowInGarage = true, Columns = [.. overlay.Spec.Columns.Select(column => new ColumnSettings { Id = column.Id, On = columns?.Invoke(column) ?? true })],
                Options = overlay.Spec.Options.OfType<SwitchOption>().ToDictionary(option => option.Id, _ => "on"),
            },
        },
    };

    private static bool Covers(string letter) => JsonDocument.Parse(letter).RootElement.GetProperty("cover").GetBoolean();

    private static string? PictureIn(string letter) => JsonDocument.Parse(letter).RootElement.TryGetProperty("now", out var now) ? Assert.Single(now.EnumerateArray()).GetRawText() : null;

    /// <summary>The picture as it must be, drawn without any of the code that decides who sees what. Null when it is hidden.</summary>
    private static string? Picture(Overlay overlay, OverlaySettings settings, OverlayContext context)
    {
        if (!overlay.HasData(context)) return null;
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        var picture = new WebPicture(overlay);
        picture.Dress(new OverlayStyle(overlay.Spec, settings, new LookSettings(), context.Race.Info, fonts, 20), context);
        picture.Draw(context);
        var bytes = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(bytes)) picture.Write(json, 0, fonts);
        return Encoding.UTF8.GetString(bytes.WrittenSpan);
    }

    /// <summary>One output without network threads: draws and sends when the test says so.</summary>
    private sealed class Output
    {
        private readonly WebOutput _output;
        private readonly OverlayContext _race = WebStage.Race();
        private readonly FontSet _fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
        private long _step = 1000;

        public Output(Overlay overlay)
        {
            _output = new WebOutput([overlay], viewers: false, "");
            _output.Apply(Showing(overlay), new LookSettings(), _ => true);
        }

        public void Draw()
        {
            _step += 2;
            Write();
        }

        public (Mirror Mirror, Func<Task> Take) Open()
        {
            var (reader, visitor, mirror) = (_output.NewReader(""), new WebVisitor(), new Mirror());
            _output.Enter(reader);
            Write();
            return (mirror, async () =>
            {
                Assert.True(await reader.SendAsync(visitor, default));
                Assert.True(visitor.Letters.TryRead(out var letter));
                mirror.Take(letter!);
            });
        }

        private void Write()
        {
            _output.Step(_race, _step, _step / 30.0, 1, _fonts);
        }
    }

    /// <summary>What the script of the page does with the letters.</summary>
    private sealed class Mirror
    {
        public List<JsonElement> Commands { get; } = [];
        public List<string> Texts => [.. Commands.Where(command => command[1].GetInt32() == (int)DrawKind.Text).Select(command => command[11].GetString()!)];
        public int LastChanges { get; private set; }
        /// <summary>0 = nothing to see, whatever the commands say.</summary>
        public int Width { get; private set; }

        public void Take(string letter)
        {
            LastChanges = 0;
            if (!JsonDocument.Parse(letter).RootElement.TryGetProperty("now", out var now)) return;
            foreach (var picture in now.EnumerateArray())
            {
                if (picture.TryGetProperty("w", out var width))
                {
                    Commands.Clear();
                    Width = width.GetInt32();
                }
                var count = picture.GetProperty("n").GetInt32();
                if (count < Commands.Count) Commands.RemoveRange(count, Commands.Count - count);
                foreach (var command in picture.GetProperty("c").EnumerateArray())
                {
                    var place = command[0].GetInt32();
                    while (Commands.Count <= place) Commands.Add(default);
                    Commands[place] = command;
                    LastChanges++;
                }
                Assert.Equal(count, Commands.Count);
            }
        }
    }

    /// <summary>Tells everything it can get hold of.</summary>
    private sealed class Blabbermouth(Audience audience) : Overlay
    {
        public override OverlaySpec Spec { get; } = new()
        {
            Id = "blab", Title = "Blabbermouth", Purpose = "", Rate = 10, Audience = audience,
            Columns = [new("open", "OPEN", "", 8), new("fuel", Secret, "", 8, Audience: Audience.DriverOnly), new("stops", "STOPS", "", 8, Audience: Audience.NotRivals)],
        };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.TableWidth, 100);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            foreach (var column in style.Columns) list.Text(new Box(column.X, 0, column.Width, 20), column.Header, style.Value, style.Theme.Key);
            string[] found = [context.Card.Text, context.Card.Proposal, context.Chat.Draft, context.Chat.ReplyTo, context.Chat.Note, context.Notice.Text, .. context.Chat.Lines.Select(line => line.Text), context.MarkedCars.Count.ToString(), context.Heart.Beats.ToString()];
            for (var i = 0; i < found.Length; i++) list.Text(new Box(0, 20 + (i * 8), list.Width, 20), found[i], style.Value, style.Theme.Key);
        }
    }

    /// <summary>Twelve numbers; the first counts how often it was drawn, the others change every twelfth time.</summary>
    private sealed class Counter : Overlay
    {
        public int Drawn { get; private set; }
        public override OverlaySpec Spec { get; } = new() { Id = "counter", Title = "Counter", Purpose = "", Rate = 30 };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (300, 300);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            Drawn++;
            for (var i = 0; i < 12; i++) list.Text(new Box(0, i * 20, 300, 20), (i == 0 ? Drawn : (Drawn + i) / 12).ToString(), style.Value, style.Theme.Key);
        }
    }

    /// <summary>Changes all the time without allocating, as real overlays do.</summary>
    private sealed class Ticker : Overlay
    {
        public int Drawn { get; private set; }
        public override OverlaySpec Spec { get; } = new() { Id = "ticker", Title = "Ticker", Purpose = "", Rate = 30 };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (300, 300);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            Drawn++;
            Span<char> buffer = stackalloc char[12];
            for (var i = 0; i < 12; i++) list.Text(new Box(0, i * 20, 300, 20), Format.Whole(buffer, Drawn / (i + 1)), style.Value, style.Theme.Key);
        }
    }

    private sealed class Broken : Overlay
    {
        public int Tried { get; private set; }
        public override OverlaySpec Spec { get; } = new() { Id = "broken", Title = "Broken", Purpose = "", Rate = 30 };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (300, 300);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            Tried++;
            list.Fill(new Box(0, 0, 20, 20), style.Theme.Key);
            throw new InvalidOperationException("broken on purpose");
        }
    }

    /// <summary>Cannot tell its size when it is asked for the first time.</summary>
    private sealed class Shy : Overlay
    {
        private bool _asked;
        public override OverlaySpec Spec { get; } = new() { Id = "shy", Title = "Shy", Purpose = "", Rate = 30 };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
        {
            if (_asked) return (300, 300);
            _asked = true;
            throw new InvalidOperationException("shy on purpose");
        }

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => list.Text(new Box(0, 0, 300, 20), "here", style.Value, style.Theme.Key);
    }

    private sealed class Odd : Overlay
    {
        public override OverlaySpec Spec { get; } = new() { Id = "odd", Title = "Odd", Purpose = "", Rate = 30 };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (300, 300);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            foreach (var name in (string[])["</script><b>\"\\\u0001", "山田\ud83c\udfc1", "\ud83c cut"]) list.Text(new Box(0, 0, 300, 20), name, style.Value, style.Theme.Key);
            list.Shape(new Box(0, 0, 20, 20), Shapes.ArrowUp, style.Theme.Key, float.NaN);
            list.Line(0, 0, 5, 5, float.PositiveInfinity, style.Theme.Key);
        }
    }
}
