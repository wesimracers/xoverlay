using System.Diagnostics;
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
    private static readonly DemoScript Sprint = DemoScript.Dry with { Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 5)], Player = 4, RaceSeconds = 800, Formation = 20 };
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

        private static RaceMemory Make(string folder)
        {
            var memory = new RaceMemory(folder, RunAtOnce.Instance);
            memory.Apply(new AppSettings { Recording = new RecordingSettings { On = true } });
            return memory;
        }

        public void Run(double seconds, double step = 0.2) => Simulator.RunUntil(Simulator.Time + seconds, step, Frame, _ =>
        {
            Change?.Invoke(Frame);
            Memory.Before(Race, Frame, Simulator.Info);
            Race.Update(Frame, Simulator.Info);
            Memory.After(Race);
        });

        public void Run(Func<bool> until)
        {
            while (!until()) Run(0.2);
        }

        public void Dispose() => Memory.Dispose();
    }

    private static SessionRecord Opened(IPastRaces page)
    {
        var id = Assert.Single(page.Sessions).Id;
        page.Open(id);
        return page.Open(id)!;
    }

    // ---- 1. he gets out of the car after the flag ----
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Who_gets_out_after_the_flag_still_finds_his_race(Sim sim)
    {
        using var evening = new Evening(_folder, Sprint with { Sim = sim });
        IPastRaces page = evening.Memory;
        evening.Run(until: () => evening.Race.Laps[4].Finished);
        evening.Run(8);
        var place = Opened(page).ClassPlace;
        evening.Change = frame => (frame.PlayerIndex, frame.Player.Driving) = (-1, false);
        evening.Run(30);
        Assert.Equal(place, Opened(page).ClassPlace);
        Assert.NotEmpty(Opened(page).Bills);
    }

    // ---- 2. the leader leaves ----
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Whoever_led_and_left_has_not_won(Sim sim)
    {
        using var evening = new Evening(_folder, Sprint with { Sim = sim });
        IPastRaces page = evening.Memory;
        evening.Run(420);
        var leader = Enumerable.Range(2, 5).Single(car => evening.Frame.Cars[car].ClassPosition == 1);
        Assert.NotEqual(4, leader);
        evening.Change = frame =>
        {
            // The table of the game holds only those who are there.
            frame.Cars[leader] = CarSample.Unknown;
            var places = 0;
            foreach (var car in Enumerable.Range(2, 5).Where(car => car != leader).OrderBy(car => frame.Cars[car].ClassPosition)) frame.Cars[car].ClassPosition = ++places;
        };
        evening.Run(until: () => evening.Race.Laps[4].Finished);
        evening.Run(150);
        var race = Opened(page);
        output.WriteLine($"leader {evening.Simulator.Info.Driver(leader)!.CarNumber}; {string.Join(" | ", race.Bills.Select(bill => $"P{bill.Place} #{bill.Number} laps {bill.Laps}"))}; people {string.Join(" ", race.People.Select(person => $"{person.Class} P{person.Place} #{person.Number}"))}");
        Assert.DoesNotContain(race.Bills, bill => bill.Number == evening.Simulator.Info.Driver(leader)!.CarNumber && bill.Place == 1);
        Assert.Single(race.People.Where(person => person.Class == "GT3" && person.Place == 1).Concat(race.ClassPlace == 1 ? [new Person(0, "", "", "", "", 1, [])] : []));
        Assert.Equal(race.Bills.Select(bill => bill.Place).Distinct().Count(), race.Bills.Count);
    }

    // ---- 3. won, against another than the second ----
    [Fact]
    public void Who_has_won_has_won_by_the_gap_to_the_second_and_not_to_the_third()
    {
        var bill = new RaceBill { Place = 3, Laps = 112, Gap = -45, Lines = [new(BillPart.Pace, -45, 81, 82, 112, 112)] };
        Assert.Equal("45.0 s ahead of P3", BillWords.Result(bill, 1));
        Assert.Equal("You won by 45.0 s", BillWords.Result(bill with { Place = 2 }, 1));
    }

    // ---- 4. two cars with one number, as in LMU where everybody may take the same livery ----
    [Fact]
    public void Two_cars_with_the_same_number_are_not_mixed_up()
    {
        var race = ReviewStage.Race();
        race = race with
        {
            People = [new(0, "Bernhard Keller", "Team", "61", "GT3", 1, []), new(0, "Eva Silva", "Team", "61", "GT3", 2, []), new(0, "Cyril Novak", "Team", "24", "GT3", 3, [])],
            Bills = [race.Bills[0] with { Number = "61" }, race.Bills[1] with { Number = "61" }, race.Bills[2]],
        };
        var stage = After(race);
        stage.Click("P1  #61  Bernhard Keller");
        Assert.True(stage.Shows("P2  #61  Eva Silva"), stage.Read());
        stage.Click("P2  #61  Eva Silva");
        Assert.True(stage.Shows("+41.2 s"), stage.Read());
        Assert.True(stage.Shows("P2  #61  Eva Silva"), stage.Read());
    }

    // ---- 5. where on the lap: a car that has left ----
    [Fact]
    public void A_car_that_has_left_is_compared_only_with_the_laps_it_has_driven()
    {
        // From the tenth minute on the driver is much slower in one place. The other one has gone home by then.
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 2)], Player = 1, RaceSeconds = 2400, Formation = 20, Noise = 0, Plants = [new Plant(PlantKind.SlowPlace, 700, 9999, Car: 1, Place: 0.4f, Length: 0.1f, Strength: 0.4f)] });
        var (race, frame, notes) = (new RaceState(NoKnowledge.Instance), new Frame(), new SectionNotes());
        simulator.RunUntil(2300, 0.25, frame, _ =>
        {
            if (simulator.Time > 690) frame.Cars[0] = CarSample.Unknown;
            race.Update(frame, simulator.Info);
            notes.Follow(race);
        });
        var lost = notes.Against(0);
        output.WriteLine(string.Join(' ', lost.Select(one => $"{one:F2}")));
        Assert.InRange(lost[8] + lost[9], -0.3f, 0.3f);
    }

    [Fact]
    public void Practice_is_not_followed()
    {
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 2)], Player = 1, Formation = 5 });
        var info = simulator.Info with { Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 3600, -1)] };
        var (race, frame, notes) = (new RaceState(NoKnowledge.Instance), new Frame(), new SectionNotes());
        simulator.RunUntil(800, 0.25, frame, _ =>
        {
            race.Update(frame, info);
            notes.Follow(race);
        });
        Assert.Empty(notes.Against(0));
    }

    // ---- 6. to 8. smoothness ----
    [Fact]
    public void A_burst_of_page_faults_is_one_hitch()
    {
        var hitches = Watch(300, (second, machine) => machine with { PageFaults = second is >= 200 and < 206 ? 900 : second % 5 });
        Assert.Single(hitches.Hitches);
    }

    [Fact]
    public void An_app_that_uses_a_third_of_a_core_does_not_say_that_it_did_no_more_than_always()
    {
        var hitches = Watch(300, (second, machine) => machine with { FrameRate = second == 200 ? 60 : 120 }, second => new OwnSecond(0, 1, 0.5f, 0, 0, second is 200 or 201 ? 350 : 16));
        output.WriteLine(hitches.Line);
        Assert.True(hitches.Hitches[0].WeWereBusy, hitches.Line);
    }

    private static SmoothnessReport Watch(int seconds, Func<int, MachineSample, MachineSample> machine, Func<int, OwnSecond>? own = null)
    {
        var (watch, frame) = (new HitchWatch(), new Frame());
        for (var step = 0; step < seconds * 10; step++)
        {
            var clock = 1000 + (step / 10.0);
            frame.Clear();
            (frame.Sim, frame.Clock, frame.SessionTime, frame.PlayerIndex, frame.CarCount) = (Sim.IRacing, clock, step / 10.0, 0, 1);
            (frame.Cars[0].Lap, frame.Cars[0].LapFraction) = ((step / 1000) + 1, step % 1000 / 1000f);
            (frame.Player.Driving, frame.Player.Speed) = (true, 60);
            frame.Machine = machine(step / 10, MachineSample.Unknown with { FrameRate = 120, PageFaults = 2, ClockSkew = 0.004f });
            watch.Look(frame);
            if (step % 10 == 9) watch.Note((own?.Invoke(step / 10) ?? new OwnSecond(0, 0.2f, 0.1f, 0, 0, 0)) with { Until = clock });
        }
        return watch.Report!;
    }

    // ---- 9. the penalty in the same measure as the lane ----
    [Fact]
    public void A_drive_through_costs_what_the_pit_lane_costs()
    {
        var (mine, theirs) = (Laps(30, 90), Laps(30, 90));
        // 30 s in the lane, beside it lies a tenth of the lap: 21 s are lost.
        var stop = new PitStop(5, 100 + (5 * 90), 30, 0, 'D', 'D', false, 0, float.NaN, false, float.NaN, float.NaN);
        for (var i = 5; i < mine.Length; i++) mine[i] = mine[i] with { EndedAt = mine[i].EndedAt + 21, Time = i == 5 ? 111 : 90, Marks = i == 5 ? LapMarks.In | LapMarks.Out : 0 };
        var bill = RaceBill.Between(new BillCar(mine, [stop], NoPenalty), new BillCar(theirs, [], NoPenalty), 100, road: 0.1f)!;
        foreach (var line in bill.Lines) output.WriteLine($"{line.Part} {line.Seconds}");
        Assert.Equal(21, bill.Lines.Single(line => line.Part == BillPart.PitLane).Seconds);
        Assert.Equal(21, bill.Lines.Single(line => line.Part == BillPart.Penalties).Seconds);
    }

    [Fact]
    public void A_stop_that_filled_only_energy_is_no_penalty()
    {
        var mine = Laps(30, 90);
        var stop = new PitStop(15, 100 + (15 * 90), 50, 30, 'M', 'M', false, 0.1f, 60, false, float.NaN, float.NaN);
        var bill = RaceBill.Between(new BillCar(mine, [stop], new PenaltyNote(PenaltyKind.Unknown, PenaltyReason.TrackLimits, 200, true)), new BillCar(Laps(30, 90), [], NoPenalty), 100)!;
        Assert.DoesNotContain(bill.Lines, line => line.Part == BillPart.Penalties);
    }

    private static readonly PenaltyNote NoPenalty = new(PenaltyKind.Unknown, PenaltyReason.Unknown, double.NaN, false);

    private static LapRecord[] Laps(int count, double lap) => [.. Enumerable.Range(1, count).Select(number => new LapRecord(number, (float)lap, LapMarks.None, 100 + (number * lap), 'D', 1, 1, 1, 2, 50, float.NaN, 30, 0))];

    // ---- 10. long names ----
    [Fact]
    public void Long_names_fit_into_the_picture_and_the_page()
    {
        var race = ReviewStage.Race();
        race = race with
        {
            Track = "Circuit de Spa-Francorchamps Grand Prix Pits Endurance", Car = "Mercedes-AMG GT3 EVO 2020 Endurance Edition", Class = "GT3 Class LMGT3 PRO-AM", ClassPlace = 24, CarsInClass = 58,
            People = [new(1001, "Maximilian Alexander von Hohenstein-Wittelsbach III", "", "10", "GT3 Class LMGT3 PRO-AM", 1, []), .. race.People.Skip(1)],
        };
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        foreach (var bill in race.Bills)
        {
            var list = ReviewPicture.Compose(race, bill with { Lines = [.. bill.Lines.Select(line => line with { Seconds = line.Seconds * 13 })], Gap = bill.Gap * 13 }, fonts);
            foreach (ref readonly var command in list.Commands)
                if (command.Kind == DrawKind.Text) Assert.True(fonts.ById(command.Resource).Measure(list.TextOf(command)) <= command.Box.Width + 1, list.TextOf(command).ToString());
        }
        foreach (var (width, height) in ((int, int)[])[(860, 560), (1180, 820)])
        {
            var stage = After(race, width, height);
            for (var turn = 0; turn < 12; turn++)
            {
                Assert.Equal([], stage.CutOff().Where(text => !text.Contains("Hohenstein", StringComparison.Ordinal)));
                stage.Send(new UiEvent(UiEventKind.Wheel, stage.Width / 2, stage.Height - 40, Wheel: -240));
            }
        }
    }

    [Theory]
    [InlineData(860, 560)]
    [InlineData(1180, 820)]
    public void Every_part_that_can_decide_a_race_fits_into_its_line(int width, int height)
    {
        var fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        foreach (var part in Enum.GetValues<BillPart>().Where(part => part < BillPart.Traffic))
        {
            foreach (var back in Enum.GetValues<BillPart>().Where(back => back < BillPart.Traffic && back != part))
            {
                var bill = new RaceBill { Place = 1, Number = "101", Laps = 812, TheirLaps = 813, Gap = 700.4f, Lines = [new(part, 1234.5f, 101.4f, 100.9f, 12, 31), new(back, -534.1f, 99.4f, 120.9f, 101, 112)] };
                var race = ReviewStage.Race() with { ClassPlace = 14, Bills = [bill] };
                var list = ReviewPicture.Compose(race, bill, fonts);
                foreach (ref readonly var command in list.Commands)
                    if (command.Kind == DrawKind.Text) Assert.True(fonts.ById(command.Resource).Measure(list.TextOf(command)) <= command.Box.Width + 1, list.TextOf(command).ToString());
                Assert.Empty(After(race, width, height).CutOff());
            }
        }
    }

    // ---- 11. a day at Le Mans ----
    [Fact]
    public void A_race_of_a_day_with_a_full_field_is_quick_to_count()
    {
        var random = new Random(4);
        var cars = Enumerable.Range(0, 128).Select(car =>
        {
            var at = 100.0;
            var laps = new LapRecord[850];
            var stops = new List<PitStop>();
            for (var i = 0; i < laps.Length; i++)
            {
                var stop = i % 28 == 27;
                var time = 100 + (car * 0.03) + random.NextDouble() + (stop ? 70 : 0);
                if (stop) stops.Add(new PitStop(i + 1, at + 95, 65, 40, 'D', 'D', false, 60, float.NaN, true, 10, 1));
                laps[i] = new LapRecord(i + 1, (float)time, stop ? LapMarks.In | LapMarks.Out : LapMarks.None, at += time, 'D', 1, 1, 1, 2, 50, float.NaN, 30, 0.2f);
            }
            return new BillCar(laps, [.. stops], NoPenalty);
        }).ToArray();
        var watch = Stopwatch.StartNew();
        for (var other = 1; other < cars.Length; other++)
        {
            var bill = RaceBill.Between(cars[0], cars[other], 100)!;
            Assert.Equal((int)MathF.Round(bill.Gap * 10), bill.Lines.Where(line => !line.IsEstimate).Sum(line => (int)MathF.Round(line.Seconds * 10)));
            var truth = cars[0].Laps[^1].EndedAt - cars[other].Laps[^1].EndedAt;
            Assert.InRange(bill.Gap - truth, -0.0501, 0.0501);
        }
        output.WriteLine($"{watch.Elapsed.TotalMilliseconds / 127:F2} ms for one bill");
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 3);
    }

    // ---- 12. an old file without a part of the bill ----
    [Fact]
    public void A_file_of_another_version_does_not_break_the_page()
    {
        var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.History.Add(ReviewStage.Race());
        var file = Directory.GetFiles(Path.Combine(_folder, "history")).Single();
        var text = File.ReadAllText(file);
        text = System.Text.RegularExpressions.Regex.Replace(text, "\"(Places|Sections)\":\\s*\\[[^\\]]*\\],?", "");
        text = System.Text.RegularExpressions.Regex.Replace(text, ",\\s*}", "}");
        File.WriteAllText(file, text);
        var later = new RaceMemory(_folder, RunAtOnce.Instance);
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = "iRacing" } };
        app.Extras.Add(later);
        var stage = new Stage(app, [new HomePage(), new AfterRacePage(), new RacesPage()]).Open("After the race").Send(default);
        Assert.True(stage.Shows("96.4 s behind the winner."), stage.Read());
    }

    // ---- 13. nothing for the garbage collector ----
    [Fact]
    public void Ordinary_frames_leave_no_garbage()
    {
        using var evening = new Evening(_folder, DemoScript.Busy with { RaceSeconds = 1200 });
        var (watch, hitches) = (new PreparationWatch(), new HitchWatch());
        evening.Run(400, 0.1);
        var clock = evening.Frame.Clock;
        Garbage.AssertNone(() =>
        {
            var bytes = 0L;
            for (var i = 0; i < 40; i++)
            {
                evening.Simulator.Step(1 / 60.0, evening.Frame);
                evening.Race.Update(evening.Frame, evening.Simulator.Info);
                bytes += Garbage.Of(() =>
                {
                    watch.Follow(evening.Race);
                    hitches.Look(evening.Race.Frame);
                });
            }
            return bytes;
        });
        Assert.True(evening.Frame.Clock > clock);
    }

    // ---- 14. out while leading ----
    [Fact]
    public void Who_retires_from_the_lead_has_not_won()
    {
        var stage = After(ReviewStage.Won() with { End = SessionEnd.Retired, Laps = 45 });
        output.WriteLine(stage.Read());
        Assert.False(stage.Shows("ou won by"), stage.Read());
    }

    // ---- 15. everybody in the same second ----
    [Fact]
    public void Another_number_than_the_place_of_the_winner_is_no_reason_to_lose_the_first()
    {
        // iRacing places the cars of the class a moment after they have crossed the line.
        using var evening = new Evening(_folder, Sprint with { RaceLaps = 6, RaceSeconds = 0 });
        evening.Run(until: () => evening.Race.Laps[4].Finished);
        evening.Run(120);
        var race = Opened(evening.Memory);
        output.WriteLine(string.Join(" | ", race.Bills.Select(bill => $"P{bill.Place} #{bill.Number} {bill.Gap} after {bill.Laps}")));
        Assert.Equal(6, race.Bills[0].Laps);
        Assert.Equal(race.Bills.OrderByDescending(bill => bill.Gap).Select(bill => bill.Number), race.Bills.Select(bill => bill.Number));
    }

    private Stage After(SessionRecord race, int width = 1180, int height = 820)
    {
        var memory = new RaceMemory(Path.Combine(_folder, Guid.NewGuid().ToString("N")), RunAtOnce.Instance);
        memory.History.Add(race);
        var app = new StandInApp { Status = new AppStatus { Connected = true, Game = "iRacing" } };
        app.Extras.Add(memory);
        return new Stage(app, [new HomePage(), new AfterRacePage(), new RacesPage()], width, height).Open("After the race").Send(default);
    }
}
