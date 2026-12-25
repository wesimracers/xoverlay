using System.Globalization;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Web;

namespace Wsr.Core.Tests;

/// <summary>The sign on the door: read by people who do not race, and by nobody else.</summary>
public sealed class SmallDoorTests
{
    private const string Home = "192.168.1.20:8765";
    private static readonly DateTime Evening = new(2026, 12, 24, 20, 0, 0);

    private static DoorFacts Racing(double left, double toStop = double.NaN) => new(true, SessionKind.Race, false, left, toStop);

    private static string Words(DoorSign sign, DoorFacts facts, double seconds = 0) => string.Join(" / ", sign.Say(facts, Evening.AddSeconds(seconds), 1000 + seconds));

    [Theory]
    [InlineData(SessionKind.Race, 6180, 530, "RACING / Free at about 21:48 / Short break in 9 min")]
    [InlineData(SessionKind.Race, 6180, double.NaN, "RACING / Free at about 21:48")]
    [InlineData(SessionKind.Race, double.NaN, double.NaN, "RACING")]
    [InlineData(SessionKind.Race, 6180, 0, "RACING / Free at about 21:48 / Short break now")]
    [InlineData(SessionKind.Race, 6180, 3, "RACING / Free at about 21:48 / Short break in 1 min")]
    [InlineData(SessionKind.Qualifying, 700, double.NaN, "QUIET / 12 min")]
    [InlineData(SessionKind.Qualifying, 0, double.NaN, "QUIET")]
    [InlineData(SessionKind.Qualifying, double.NaN, double.NaN, "QUIET")]
    [InlineData(SessionKind.Practice, 700, double.NaN, "Come in")]
    [InlineData(SessionKind.Testing, double.NaN, double.NaN, "Come in")]
    [InlineData(SessionKind.WarmUp, 60, double.NaN, "Come in")]
    [InlineData(SessionKind.Unknown, 700, double.NaN, "QUIET")]
    [InlineData(SessionKind.Race, 24 * 3600, double.NaN, "RACING / Free at about 20:05 tomorrow")]
    [InlineData(SessionKind.Race, 8 * 3600, double.NaN, "RACING / Free at about 04:05")]
    public void The_sign_says_whether_and_when_somebody_may_come_in(SessionKind kind, double left, double toStop, string words) =>
        Assert.Equal(words, Words(new DoorSign(), new DoorFacts(true, kind, false, left, toStop)));

    [Fact]
    public void Nobody_drives_so_everybody_may_come_in() => Assert.Equal("Free", Words(new DoorSign(), new DoorFacts(false, SessionKind.Race, false, 600, 60)));

    [Fact]
    public void The_time_does_not_jump_to_and_fro_and_follows_real_news()
    {
        var sign = new DoorSign();
        Assert.Equal("RACING / Free at about 21:48", Words(sign, Racing(6180)));
        for (var second = 10; second <= 100; second += 10) Assert.Equal("RACING / Free at about 21:48", Words(sign, Racing(6180 - second + (second % 20 == 0 ? 40 : -40)), second));
        Assert.Equal("RACING / Free at about 21:50", Words(sign, Racing(6180), 120));
    }

    [Fact]
    public void A_moment_without_a_clock_forgets_nothing_and_another_race_forgets_everything()
    {
        var sign = new DoorSign();
        Words(sign, Racing(6180));
        Assert.Equal("RACING / Free at about 21:48", Words(sign, Racing(double.NaN), 10));
        Assert.Equal("RACING", Words(sign, Racing(double.NaN) with { Session = 1 }, 20));
    }

    [Fact]
    public void A_moment_in_the_garage_or_a_game_that_hangs_opens_no_door()
    {
        var sign = new DoorSign();
        Words(sign, Racing(6180));
        Assert.Equal("RACING / Free at about 21:48", Words(sign, default, 10));
        Assert.Equal("RACING / Free at about 21:48", Words(sign, default, 30));
        Assert.Equal("Free", Words(sign, default, 40));
        Assert.Equal("RACING / Free at about 21:48", Words(sign, Racing(6130), 50));
    }

    [Fact]
    public void After_the_flag_the_time_only_comes_closer_and_then_he_is_free_also_when_he_stays_in_the_car()
    {
        var (sign, finished) = (new DoorSign(), new DoorFacts(true, SessionKind.Race, true, 0, double.NaN));
        Assert.Equal("RACING / Free at about 20:06", Words(sign, Racing(70)));
        Assert.Equal("RACING / Free at about 20:05", Words(sign, finished, 20));      // the flag came sooner than expected
        Assert.Equal("RACING / Free at about 20:05", Words(sign, finished, 200));
        Assert.Equal("Free", Words(sign, finished, 330));
        Assert.Equal("RACING / Free at about 21:10", Words(sign, Racing(3600), 330));       // a second race on the same evening
    }

    [Fact]
    public void Through_a_whole_race_the_sign_is_right_about_the_end()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 4)], RaceSeconds = 900 });
        var (sign, times, next) = (new DoorSign(), new List<(double At, DateTime Free)>(), 10.0);
        simulator.RunUntil(1500, 0.5, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            if (simulator.Time < next || simulator.Finished(race.Me)) return;
            next += 10;
            var words = sign.Say(DoorFacts.Of(race), Evening.AddSeconds(simulator.Time), simulator.Time);
            Assert.Equal("RACING", words[0]);
            Assert.StartsWith("Free at about ", words[1], StringComparison.Ordinal);
            times.Add((simulator.Time, Evening.Date + TimeOnly.Parse(words[1][14..], CultureInfo.InvariantCulture).ToTimeSpan()));
        });
        var truth = Evening.AddSeconds(simulator.LineCrossings(race.Me)[^1]).AddMinutes(5);
        Assert.InRange(times.Count, 80, 150);
        Assert.All(times, time => Assert.InRange((time.Free - truth).TotalMinutes, -3, 3));
        race.Frame.Player.Driving = false;
        Assert.Equal(["Free"], sign.Say(DoorFacts.Of(race), Evening.AddSeconds(1560), 1560));
    }

    [Fact]
    public void The_break_is_the_next_stop_of_the_plan_and_not_one_that_is_over()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 4)], RaceSeconds = 1800 });
        simulator.RunUntil(600, 0.5, new Frame(), frame => race.Update(frame, simulator.Info));
        Assert.Equal(double.NaN, DoorFacts.Of(race).ToStop);
        var (driven, lap) = (race.Frame.Cars[race.Me].RaceDistance, race.Laps[race.Me].Last);
        var next = (int)driven + 3;
        Plan((int)driven - 1, next, next + 9);
        Assert.InRange(DoorFacts.Of(race).ToStop, (next - driven) * lap * 0.9, (next - driven) * lap * 1.15);
        Plan((int)driven - 1);
        Assert.Equal(double.NaN, DoorFacts.Of(race).ToStop);

        void Plan(params int[] laps) => typeof(StrategyDesk).GetProperty(nameof(StrategyDesk.Plan))!.SetValue(race.Strategy, new StopOption { Stops = [.. laps.Select(at => new PlannedStop(at, 40, float.NaN, 'D'))] });
    }

    // ---- the page ----

    [Fact]
    public async Task The_phone_gets_nothing_but_the_words_of_the_sign()
    {
        using var stage = new WebStage(new StreamSettings { Door = true }, WebStage.Race()) { DoorCode = "w3rt9" };
        Assert.Empty(stage.Pages.DoorSays);
        var letter = await Letter(stage);
        Assert.Matches("""^\{"page":"[0-9a-f]{12}","words":\["RACING"(,"Free at about \d\d:\d\d")?(,"Short break (now|in \d+ min)")?\]\}$""", letter);
        Assert.Equal("RACING", stage.Pages.DoorSays[0]);
        Assert.Equal(1, stage.Pages.Open);
        var page = Encoding.UTF8.GetString(stage.Ask("/door/w3rt9", Home).Body.Span);
        for (var car = 0; car < Frame.MaxCars; car++)
            if (stage.Driver.Race.Info.Driver(car) is { Name.Length: > 0 } driver) Assert.DoesNotContain(driver.Name, page + letter, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invented_race_for_the_stream_never_stands_on_the_door()
    {
        using var stage = new WebStage(new StreamSettings { Door = true, Phone = { On = true, Overlays = { ["relative"] = new() { On = true } } } }) { DoorCode = "w3rt9" };
        var wall = stage.Open("/wall/k7qm2");
        stage.Pages.ShowExample();
        for (var tries = 0; !(await stage.LetterFor(wall)).Contains("\"now\"", StringComparison.Ordinal); tries++) Assert.True(tries < 1000, "The invented race did not come.");
        Assert.Contains("\"Free\"", await Letter(stage), StringComparison.Ordinal);
    }

    [Fact]
    public void In_a_race_over_laps_the_clock_of_the_session_says_nothing_about_its_end()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var frame = new Frame { SessionId = 1, SessionIndex = 0, Phase = SessionPhase.Racing, TimeRemaining = 7200, LapLimit = 12, CarCount = 1, PlayerIndex = 0 };
        frame.Player.Driving = true;
        race.Update(frame, RaceInfo.Empty with { SessionId = 1, Sessions = [new SessionItem(0, SessionKind.Race, "Race", 7200, 12)] });
        Assert.Equal((SessionKind.Race, double.NaN), (DoorFacts.Of(race).Kind, DoorFacts.Of(race).Left));
        frame.LapLimit = 0;
        Assert.Equal(7200, DoorFacts.Of(race).Left);
    }

    [Fact]
    public void The_code_of_the_pit_wall_does_not_open_the_sign_and_the_other_way_round()
    {
        using var stage = new WebStage(new StreamSettings { Door = true, Phone = { On = true } }) { DoorCode = "w3rt9" };
        foreach (var path in (string[])["/wall/k7qm2", "/door/w3rt9", "/door/w3rt9/now"]) Assert.Equal(200, stage.Ask(path, Home).Status);
        foreach (var path in (string[])["/door/k7qm2", "/door/k7qm2/now", "/wall/w3rt9", "/door/", "/door//now", "/door/w3rt9/live", "/door/w3rt9/now/more", "/wall/k7qm2/now"]) Assert.Equal(404, stage.Ask(path, Home).Status);
        foreach (var host in (string[])["", "evil.example:8765", "127.0.0.1:8765"]) Assert.Equal(404, stage.Ask("/door/w3rt9/now", host).Status);
        Assert.Equal(404, stage.Pages.AnswerHere(new LocalRequest("GET", "/door/w3rt9", new Dictionary<string, string>(), new Dictionary<string, string> { ["Host"] = "127.0.0.1:8765" }, System.Net.IPAddress.Loopback)).Status);
    }

    [Fact]
    public void A_sign_that_is_off_is_closed_whatever_code_somebody_tries()
    {
        using var stage = new WebStage(new StreamSettings { Phone = { On = true } });
        foreach (var path in (string[])["/door", "/door//", "/door//now", "/door/k7qm2", "/door/w3rt9"]) Assert.Equal(404, stage.Ask(path, Home).Status);
    }

    /// <summary>What the page asks for every ten seconds.</summary>
    private static async Task<string> Letter(WebStage stage)
    {
        using var body = new MemoryStream();
        var writing = stage.Ask("/door/w3rt9/now", Home).Live!(body, default);
        stage.Tick();
        await writing;
        return Encoding.UTF8.GetString(body.ToArray());
    }
}
