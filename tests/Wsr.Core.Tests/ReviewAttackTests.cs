using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class ReviewAttackTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private sealed class Evening(string folder, DemoScript script) : IDisposable
    {
        public RaceSimulator Simulator { get; } = new(script);
        public RaceMemory Memory { get; } = Make(folder);
        public RaceState Race { get; } = new(NoKnowledge.Instance);
        public Frame Frame { get; } = new();
        public Action<Frame>? Change { get; set; }
        public Func<RaceInfo, RaceInfo> Facts { get; set; } = info => info;
        private RaceInfo? _facts;

        private static RaceMemory Make(string folder)
        {
            var memory = new RaceMemory(folder, RunAtOnce.Instance);
            memory.Apply(new AppSettings { Recording = new RecordingSettings { On = true } });
            return memory;
        }

        public void Run(double seconds, double step = 0.2) => Simulator.RunUntil(Simulator.Time + seconds, step, Frame, _ =>
        {
            Change?.Invoke(Frame);
            _facts ??= Facts(Simulator.Info);
            Memory.Before(Race, Frame, _facts);
            Race.Update(Frame, _facts);
            Memory.After(Race);
        });

        public void Skip(double seconds) => Simulator.RunUntil(Simulator.Time + seconds, 0.2, Frame, _ => { });

        public void Run(Func<bool> until)
        {
            while (!until()) Run(0.2);
        }

        public void Dispose() => Memory.Dispose();
    }

    private static SessionRecord Opened(IPastRaces page)
    {
        var id = page.Sessions[0].Id;
        page.Open(id);
        return page.Open(id)!;
    }

    private void Show(RaceMemory memory, string what)
    {
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = "iRacing" } };
        app.Extras.Add(memory);
        var stage = new Stage(app, [new HomePage(), new AfterRacePage(), new RacesPage()], 1180, 2400).Open("After the race").Send(default);
        output.WriteLine($"== {what}\n{string.Join('\n', stage.Read().Split('\n').Skip(6))}");
        Assert.Empty(stage.CutOff());
    }

    private static readonly DemoScript Hour = DemoScript.Busy with { RaceSeconds = 2700, FuelAtStart = 0.6f, PassCost = [0.1f, 0.3f, 0.2f] };

    [Theory]
    [InlineData(Sim.IRacing, 0)]
    [InlineData(Sim.IRacing, 1100)]
    [InlineData(Sim.LeMansUltimate, 0)]
    [InlineData(Sim.LeMansUltimate, 1100)]
    [InlineData(Sim.LeMansUltimate, 2300)]
    [InlineData(Sim.RFactor2, 0)]
    [InlineData(Sim.RFactor2, 600)]
    public void A_whole_race_in_every_game_seen_from_here_on(Sim sim, double from)
    {
        using var evening = new Evening(_folder, Hour with { Sim = sim, Player = 40 });
        evening.Skip(from);
        evening.Run(until: () => evening.Race.Laps[40].Finished);
        evening.Run(200);
        Show(evening.Memory, $"{sim} from {from}");
        var race = Opened(evening.Memory);
        foreach (var bill in race.Bills)
        {
            var other = evening.Simulator.Info.Drivers.Single(driver => driver!.CarNumber == bill.Number)!.CarIndex;
            var truth = evening.Simulator.LineCrossings(40)[bill.Laps] - evening.Simulator.LineCrossings(other)[bill.Laps];
            output.WriteLine($"P{bill.Place} #{bill.Number}: {bill.Gap:F1} truth {truth:F2}, {bill.Laps} of {bill.TheirLaps}: {string.Join(", ", bill.Lines.Select(line => $"{line.Part} {line.Seconds:F1} ({line.MyCount}/{line.TheirCount})"))}");
            Assert.InRange(bill.Gap - truth, -0.12, 0.12);
            Assert.Equal((int)MathF.Round(bill.Gap * 10), bill.Lines.Where(line => !line.IsEstimate).Sum(line => (int)MathF.Round(line.Seconds * 10)));
            // What the simulator knows about the stops.
            if (from == 0) Assert.Equal(evening.Simulator.PitVisits(other).Count(stop => stop.In < evening.Simulator.LineCrossings(other)[bill.Laps]), bill.Lines.FirstOrDefault(line => line.Part == BillPart.PitLane).TheirCount);
        }
        Assert.Equal(race.Bills.Select(bill => bill.Place).Distinct().Count(), race.Bills.Count);
        // The classification: who has a better place is ahead at the line.
        Assert.All(race.Bills, bill => Assert.True(bill.Place < race.ClassPlace ? bill.Gap > -0.1 || bill.TheirLaps > race.Laps : bill.Gap < 0.1 || bill.TheirLaps < race.Laps, $"P{bill.Place} {bill.Gap}"));
    }

    [Fact]
    public void Rain_on_the_way_and_everybody_changes_tyres()
    {
        using var evening = new Evening(_folder, DemoScript.RainBegins with { RaceSeconds = 3000, Player = 4 });
        evening.Run(until: () => evening.Race.Laps[4].Finished);
        evening.Run(200);
        Show(evening.Memory, "rain begins");
    }

    [Fact]
    public void Alone_in_the_class_and_alone_on_the_track()
    {
        foreach (var field in (IReadOnlyList<(DemoClass, int)>[])[[(DemoScript.Gtp, 1), (DemoScript.Gt3, 3)], [(DemoScript.Gtp, 1)]])
        {
            using var evening = new Evening(Path.Combine(_folder, $"{field.Count}"), DemoScript.Dry with { Field = field, Player = 0, RaceSeconds = 600, Formation = 10 });
            evening.Run(until: () => evening.Race.Laps[0].Finished);
            evening.Run(20);
            Show(evening.Memory, "alone");
        }
    }

    [Fact]
    public void A_race_of_three_laps()
    {
        using var evening = new Evening(_folder, DemoScript.Dry with { Field = [(DemoScript.Gt3, 6)], Player = 2, RaceSeconds = 0, RaceLaps = 3, Formation = 10 });
        evening.Run(until: () => evening.Race.Laps[2].Finished);
        evening.Run(100);
        Show(evening.Memory, "three laps");
    }

    [Fact]
    public void He_goes_home_in_the_middle()
    {
        using var evening = new Evening(_folder, DemoScript.Dry with { Field = [(DemoScript.Gt3, 6)], Player = 2, RaceSeconds = 1500, Formation = 10 });
        evening.Run(700);
        evening.Change = frame => (frame.Cars[2].Outcome, frame.Player.Driving) = (CarOutcome.Retired, false);
        evening.Run(10);
        evening.Race.GoSilent();
        evening.Race.Keep();
        Show(evening.Memory, "he goes home");
    }

    [Fact]
    public void A_team_shares_a_car()
    {
        using var evening = new Evening(_folder, DemoScript.Dry with { Field = [(DemoScript.Gt3, 6)], Player = 2, RaceSeconds = 900, Formation = 10 }) { Facts = info => info with { Rules = info.Rules with { TeamRacing = true } } };
        evening.Run(until: () => evening.Race.Laps[2].Finished);
        evening.Run(100);
        Assert.Contains("Demo Team", Opened(evening.Memory).Bills[0].Name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("日本 太郎 – Ünïcödé Ångström", "Ø")]
    [InlineData("مرحبا بالعالم", "")]
    [InlineData("A\nB\tC\u0000D \"quoted\" <b> \\u0041 {0} %s", "#7\"")]
    [InlineData("", "")]
    public void Names_with_any_letters(string name, string number)
    {
        var race = ReviewStage.Race();
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.History.Add(race with { Bills = [race.Bills[0] with { Name = name, Number = number, Place = 0 }, race.Bills[1]] });
        using var later = new RaceMemory(_folder, RunAtOnce.Instance);
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = "iRacing" } };
        app.Extras.Add(later);
        new Stage(app, [new AfterRacePage()]).Open("After the race").Send(default).Click("How it is counted");
        Assert.Equal((name, number), (Opened(later).Bills[0].Name, Opened(later).Bills[0].Number));
    }

    [Fact]
    public void A_file_of_another_version_does_not_break_the_page()
    {
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.History.Add(ReviewStage.Race());
        var file = Directory.GetFiles(Path.Combine(_folder, "history")).Single();
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!;
        foreach (var bill in json["Bills"]!.AsArray())
            foreach (var name in (string[])["Places", "Sections", "Name"]) Assert.True(bill!.AsObject().Remove(name), name);
        foreach (var call in json["Calls"]!.AsArray()) call!.AsObject().Remove("Off");
        foreach (var hitch in json["Smoothness"]!["Hitches"]!.AsArray()) hitch!.AsObject().Remove("Program");
        File.WriteAllText(file, json.ToJsonString());
        Show(new RaceMemory(_folder, RunAtOnce.Instance), "old file");
    }

    [Fact]
    public void A_day_of_calls_and_hitches_can_be_opened()
    {
        var race = ReviewStage.Race() with
        {
            Calls = [.. Enumerable.Range(1, 2000).Select(i => new CallNote(i / 3, "Hold. Thirty seconds each way, there is nothing to win here and a lot to lose.", i % 7 == 0 ? "something newer took its place" : "", i % 3 == 0 ? true : null))],
            Smoothness = new SmoothnessReport(1400, [.. Enumerable.Range(1, 100).Select(i => new Hitch(i * 7, 84, 120, float.NaN, OwnWork.AsAlways, 1, 94, "Windows Update"))], 12),
        };
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.History.Add(race);
        output.WriteLine($"{new FileInfo(Directory.GetFiles(Path.Combine(_folder, "history")).Single()).Length / 1024} KB");
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = "iRacing" } };
        app.Extras.Add(memory);
        var stage = new Stage(app, [new HomePage(), new AfterRacePage(), new RacesPage()]).Open("After the race").Send(default);
        stage.ScrollTo("All of them", 600, 600).Click("All of them");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < 20; i++) stage.Send(new UiEvent(UiEventKind.Wheel, 600, 600, Wheel: -480));
        output.WriteLine($"{watch.Elapsed.TotalMilliseconds / 20:F1} ms for one picture, {stage.List.Commands.Length} commands");
        Assert.True(stage.List.Commands.Length < 400);
    }

    /// <summary>Practice, then the race, as an evening goes: what the page before the race says at every stage.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void The_page_before_the_race_through_an_evening(Sim sim)
    {
        var (simulator, frame, watch) = (new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gt3, 8)], Player = 3, Sim = sim, FuelAtStart = 0.2f, Formation = 5 }), new Frame(), new PreparationWatch());
        var race = new RaceState(new KnowledgeStore(_folder, RunAtOnce.Instance));
        var practice = simulator.Info with { GameBuild = "2026.12.16.02", Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 7200, -1), .. sim == Sim.IRacing ? [new SessionItem(1, SessionKind.Race, "RACE", 7200, -1)] : Array.Empty<SessionItem>()] };
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = sim.ToString() } };
        app.Extras.Add(watch);
        var stage = new Stage(app, [new HomePage(), new BeforeRacePage(), new AfterRacePage()], 1180, 1300).Open("Before the race");
        var before = "";
        for (var moment = 0; moment < 1500; moment += 10)
        {
            simulator.RunUntil(moment, 0.2, frame, _ =>
            {
                race.Update(frame, practice);
                watch.Follow(race);
            });
            stage.Send(default);
            simulator.RunUntil(moment + 2, 0.2, frame, _ =>
            {
                race.Update(frame, practice);
                watch.Follow(race);
            });
            var text = string.Join(" | ", stage.Send(default).Read().Split('\n').Skip(6).TakeWhile(line => !line.StartsWith("Your own", StringComparison.Ordinal)));
            Assert.Empty(stage.CutOff());
            if (text != before) output.WriteLine($"{moment} s: {text}");
            before = text;
        }
    }
}
