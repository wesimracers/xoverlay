using System.Reflection;
using System.Text;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class MemoryRecordingTests : IDisposable
{
    private static readonly DemoScript Small = DemoScript.Busy with { Field = [(DemoScript.Gtp, 4), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 5)], Player = 1, Formation = 3 };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Every_field_of_a_frame_comes_back()
    {
        var frame = new Frame { SessionId = 5, Tick = 77, Clock = 1000.25, SessionTime = 812.5, TimeRemaining = 100, ReplayTime = 40.5, CarCount = 3, ReportCount = 2, PlayerIndex = 1 };
        var random = new Random(3);
        FillUnset(frame, random);
        for (var car = 0; car < frame.CarCount; car++)
        {
            object sample = CarSample.Unknown;
            FillUnset(sample, random);
            frame.Cars[car] = (CarSample)sample with { SeenAt = car == 0 ? frame.SessionTime : 812.3 };
        }
        for (var i = 0; i < frame.ReportCount; i++) frame.Reports[i] = new GameReport(GameReportKind.PenaltyGiven, i + 1, i + 2, 2.5f, IncidentCause.CarContact, PenaltyKind.StopAndGo, PenaltyReason.PitSpeeding);
        frame.Player.CurrentLapTime = 33.5f;
        var given = Describe(frame);
        Assert.DoesNotContain(given, field => field.Value is float.NaN or double.NaN);

        var block = new FrameBlock();
        block.Write(frame);
        var stored = Describe(frame);
        var back = new Frame();
        Unpacked(block).Read(back);

        Assert.Equal(stored, Describe(back));       // to the last bit what the race state got
        foreach (var (name, value) in given)
        {
            // Rounding is part of the format: small against every number here, which are all between 0.1 and 100.
            var (before, after) = (Convert.ToDouble(value), Convert.ToDouble(stored[name]));
            var coarse = name.Contains("Rpm", StringComparison.Ordinal) ? 32 : name.Contains("SuspensionForce", StringComparison.Ordinal) ? 2 : 0.51;
            Assert.True(Math.Abs(before - after) <= coarse, $"{name}: {before} became {after}");
        }
    }

    /// <summary>Also the ones that somebody adds later.</summary>
    [Fact]
    public void Every_fact_about_a_race_comes_back()
    {
        var facts = (RaceInfo)Made(typeof(RaceInfo), new Random(5));
        var back = RecordingFile.ValueOf(RecordingFile.Text(PartKind.Info, 0, facts, RecordingJson.Default.RaceInfo), RecordingJson.Default.RaceInfo);
        Assert.Equal(TextOf(facts), TextOf(back));
        Assert.DoesNotContain("NaN", TextOf(facts), StringComparison.Ordinal);

        static object Made(Type type, Random random)
        {
            if (Nullable.GetUnderlyingType(type) is { } inner) return Made(inner, random);
            if (type == typeof(string)) return $"text {random.Next()} é \"山\"";
            if (type.IsEnum) return Enum.ToObject(type, 1);
            if (type.IsPrimitive) return type == typeof(bool) ? true : type == typeof(char) ? 'W' : Convert.ChangeType(random.Next(1, 100), type);
            if (type.IsGenericType)
            {
                var parts = type.GetGenericArguments();
                var all = Activator.CreateInstance((parts.Length == 1 ? typeof(List<>) : typeof(Dictionary<,>)).MakeGenericType(parts))!;
                all.GetType().GetMethod("Add")!.Invoke(all, [.. parts.Select(part => Made(part, random))]);
                return all;
            }
            var how = type.GetConstructors().OrderByDescending(constructor => constructor.GetParameters().Length).FirstOrDefault();
            var made = how is null ? Activator.CreateInstance(type)! : how.Invoke([.. how.GetParameters().Select(parameter => Made(parameter.ParameterType, random))]);
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.SetMethod is not null)) property.SetValue(made, Made(property.PropertyType, random));
            return made;
        }

        static string TextOf(object? value) => value switch
        {
            null => "nothing",
            string text => text,
            System.Collections.IEnumerable all => $"[{string.Join(", ", all.Cast<object?>().Select(TextOf))}]",
            _ when value.GetType().IsPrimitive || value is Enum => $"{value}",
            _ => string.Join("\n", value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.GetIndexParameters().Length == 0).Select(property => $"{property.Name}={TextOf(property.GetValue(value))}")),
        };
    }

    [Fact]
    public void The_numbers_that_matter_are_rounded_finer_than_anybody_can_see()
    {
        var frame = new Frame { SessionId = 1, SessionTime = 5000.0166667, Clock = 90000.123456789, CarCount = 1, PlayerIndex = 0 };
        frame.Cars[0] = CarSample.Unknown with { LapFraction = 0.98765432f, SeenAt = 5000.0166667, SimTimeAtPosition = 101.23456f, LastLap = 101.32934f, Speed = 71.2345f };
        (frame.Player.FuelLitres, frame.Player.Speed, frame.Player.Steering, frame.Player.SideSpeed, frame.Player.YawRate) = (43.21098f, 71.23456f, -1.234567f, -0.123456f, 0.234567f);
        new FrameBlock().Write(frame);
        Assert.Equal(5000.0166667, frame.SessionTime, 1e-6);
        Assert.Equal(frame.SessionTime, frame.Cars[0].SeenAt);
        Assert.Equal(0.98765432, frame.Cars[0].LapFraction, 1e-6);
        Assert.Equal(101.32934f, frame.Cars[0].LastLap);
        Assert.Equal(43.21098, frame.Player.FuelLitres, 0.001);
        Assert.Equal(71.23456, frame.Player.Speed, 0.005);
        Assert.Equal(-1.234567, frame.Player.Steering, 0.0002);
        Assert.Equal(-0.123456, frame.Player.SideSpeed, 0.001);
        Assert.Equal(0.234567, frame.Player.YawRate, 0.0002);
    }

    /// <summary>LMU measures cars five times a second. Another time would tell every module that the car was measured again, and stood still meanwhile.</summary>
    [Fact]
    public void A_car_keeps_the_time_at_which_it_was_measured_in_the_frames_that_follow()
    {
        var (frame, seen) = (new Frame { SessionId = 1, CarCount = 1 }, new HashSet<double>());
        var block = new FrameBlock();
        for (var i = 0; i < 400; i++)
        {
            (frame.SessionTime, frame.Clock) = (812.3456784 + (i / 60.0), 5000 + (i / 60.0));
            frame.Cars[0] = CarSample.Unknown with { SeenAt = 812.3456784 };
            if (block.IsFullFor(frame)) block.Clear();
            block.Write(frame);
            seen.Add(frame.Cars[0].SeenAt);
        }
        Assert.Equal([812.345678], seen);
    }

    [Fact]
    public void Nothing_left_on_the_clock_stays_exactly_nothing()
    {
        var frame = new Frame { SessionId = 1, SessionTime = 3600.0004321, Clock = 10, TimeRemaining = 0 };
        var block = new FrameBlock();
        block.Write(frame);
        Assert.Equal(0, frame.TimeRemaining);
        var back = new Frame();
        Unpacked(block).Read(back);
        Assert.Equal(0, back.TimeRemaining);
    }

    [Fact]
    public void A_car_just_before_the_line_stays_before_it()
    {
        var frame = new Frame { SessionId = 1, SessionTime = 10, Clock = 10, CarCount = 1 };
        frame.Cars[0] = CarSample.Unknown with { Spot = TrackSpot.OnTrack, LapsCompleted = 4, LapFraction = 0.99999994f, SeenAt = 10 };
        new FrameBlock().Write(frame);
        Assert.InRange(frame.Cars[0].RaceDistance, 4.99999, 4.9999999);
    }

    /// <summary>Everything a broken game could write, in every field: no number, endless, far too large, cars that come and go, clocks that jump.</summary>
    [Fact]
    public void Whatever_stands_in_a_frame_comes_back_as_the_race_state_got_it()
    {
        var random = new Random(1);
        var (block, frame, stored) = (new FrameBlock(), new Frame(), new List<SortedDictionary<string, object>>());
        var (clock, time) = (5000.0, 100.0);
        for (var i = 0; i < 40; i++)
        {
            Scramble(frame, random);
            (clock, time) = (clock + 0.05, random.Next(9) == 0 ? time + (random.NextDouble() * 600) - 300 : time + 0.05);
            (frame.SessionId, frame.Clock, frame.Tick, frame.SessionTime) = (77, clock, i * 3, random.Next(9) == 0 ? double.NaN : time);
            (frame.CarCount, frame.ReportCount) = (random.Next(3) == 0 ? random.Next(Frame.MaxCars + 1) : 20, random.Next(Frame.MaxReports + 1));
            for (var car = random.Next(2); car < frame.CarCount; car += 2) frame.Cars[car].SeenAt = frame.SessionTime;
            if (block.IsFullFor(frame)) break;
            block.Write(frame);
            stored.Add(Describe(frame));
        }
        Assert.InRange(stored.Count, 5, 40);
        var back = Unpacked(block, session: 77);
        foreach (var before in stored)
        {
            back.Read(frame);
            Assert.Equal(before, Describe(frame));
        }
        Assert.True(back.IsRead);
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void A_replay_comes_to_exactly_the_same_results(Sim sim)
    {
        var live = new Live(_folder, Small with { Sim = sim });
        var seen = new List<string>();
        live.Run(200, 0.1, () => seen.Add(Results(live.Race)));
        live.End();

        using var replay = new ReplayReader(OnlyFile());
        var i = 0;
        var race = Play(replay, race => Assert.Equal(seen[i++], Results(race)));
        Assert.Equal(seen.Count, i);
        Assert.Equal((sim, "demo-park", 0), (replay.Sim, race.Info.Track.Key, replay.Damaged));
        Assert.True(race.Curves.CellTimes(1).Length > 0);
        Assert.Equal(live.Race.Curves.CellTimes(1), race.Curves.CellTimes(1));
    }

    [Fact]
    public void A_race_state_can_be_brought_up_to_date_in_slices_and_then_goes_on_live()
    {
        var live = new Live(_folder, Small);
        live.Run(190, 0.1);
        live.End();
        using var replay = new ReplayReader(OnlyFile());
        var (race, frame, slices) = (new RaceState(NoKnowledge.Instance), new Frame(), 1);
        while (!replay.Feed(race, frame, atMost: TimeSpan.FromMilliseconds(2))) slices++;
        Assert.InRange(slices, 5, 1000);
        Assert.Equal(live.Race.Now, race.Now);

        // The first race state never stopped, the second one was rebuilt: from here on both get the same.
        live.Simulator.RunUntil(205, 0.1, live.Frame, _ =>
        {
            new FrameBlock().Write(live.Frame);
            live.Race.Update(live.Frame, live.Simulator.Info);
            race.Update(live.Frame, live.Simulator.Info);
            Assert.Equal(Results(live.Race), Results(race));
        });
        Assert.True(race.Curves.CellTimes(1).Length > 0);
    }

    /// <summary>The app was restarted in the middle of the race: every lap and stop of every car is still there.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void After_a_restart_the_books_are_the_same_as_without_one(Sim sim)
    {
        var live = new Live(_folder, Small with { Sim = sim, FuelAtStart = 0.09f });
        live.Run(330, 0.25);
        live.Recorder.End();
        using var replay = new ReplayReader(OnlyFile());
        var (race, frame) = (new RaceState(replay.Knowledge), new Frame());
        replay.Feed(race, frame);
        live.Simulator.RunUntil(480, 0.25, live.Frame, _ =>
        {
            new FrameBlock().Write(live.Frame);
            live.Race.Update(live.Frame, live.Simulator.Info);
            race.Update(live.Frame, live.Simulator.Info);
        });
        var stops = 0;
        for (var car = 0; car < live.Frame.CarCount; car++)
        {
            Assert.Equal(live.Race.Laps[car].All, race.Laps[car].All);
            Assert.Equal(live.Race.Pits[car].Stops, race.Pits[car].Stops);
            Assert.Equal((live.Race.Laps[car].Best, live.Race.Pits[car].StintLaps, live.Race.Status[car]), (race.Laps[car].Best, race.Pits[car].StintLaps, race.Status[car]));
            stops += race.Pits[car].Stops.Length;
        }
        Assert.True(stops > 5, $"only {stops} stops");
        Assert.True(race.Laps[1].All.Length >= 3);
    }

    /// <summary>The PC was off for a minute: what happened then is unknown and must not look like something that was seen.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void A_hole_between_the_recording_and_the_race_invents_nothing(Sim sim)
    {
        var live = new Live(_folder, Small with { Sim = sim });
        live.Run(205, 0.25);
        live.Recorder.End();
        using var replay = new ReplayReader(OnlyFile());
        var (race, truth) = (new RaceState(replay.Knowledge), live.Simulator);
        replay.Feed(race, new Frame());
        truth.RunUntil(265, 0.25, live.Frame, _ => { });
        truth.RunUntil(350, 0.25, live.Frame, _ => race.Update(live.Frame, truth.Info));
        var incomplete = 0;
        for (var car = 0; car < live.Frame.CarCount; car++)
        {
            var laps = race.Laps[car].All;
            for (var i = 0; i < laps.Length; i++)
            {
                Assert.Equal(i + 1, laps[i].Number);
                if ((laps[i].Marks & LapMarks.Incomplete) != 0) incomplete++;
                else Assert.Equal(truth.LineCrossings(car)[laps[i].Number] - truth.LineCrossings(car)[laps[i].Number - 1], laps[i].Time, 0.02);
            }
            Assert.InRange(laps.Length, truth.LapsCompleted(car) - 1, truth.LapsCompleted(car));
        }
        Assert.InRange(incomplete, live.Frame.CarCount, 2 * live.Frame.CarCount);
        // In a minute the car has come as far as at its best pace: it cannot have stopped.
        Assert.Equal((0, truth.PitVisits(1).Count), (race.Pits[1].Count, race.Pits[1].Count));
    }

    [Fact]
    public void Events_of_a_replay_are_those_of_the_race()
    {
        var live = new Live(_folder, Small with { FuelAtStart = 0.09f });
        live.Run(330, 0.25);
        live.End();
        using var replay = new ReplayReader(OnlyFile());
        var seen = 0L;
        var again = new List<string>();
        Play(replay, race =>
        {
            while (race.Events.TryNext(ref seen, out var happened)) again.Add($"{happened.Kind} {happened.Car} {happened.Lap} {happened.Value:F3} {happened.SessionTime:F3}");
        });
        Assert.Equal(replay.Events.Select(happened => $"{happened.Kind} {happened.Car} {happened.Lap} {happened.Value:F3} {happened.SessionTime:F3}"), again);
        Assert.Contains(again, happened => happened.StartsWith("PitExited", StringComparison.Ordinal));
    }

    [Fact]
    public void A_jump_lands_exactly_at_the_moment_also_backwards()
    {
        var live = new Live(_folder, Small);
        live.Run(100, 0.1);
        live.End();
        using var replay = new ReplayReader(OnlyFile());
        foreach (var moment in (double[])[73.25, 20, 20.05, 99, 0])
        {
            var frame = new Frame();
            replay.JumpTo(moment);
            Assert.Equal(ReadResult.Fresh, replay.Read(frame));
            Assert.InRange(frame.SessionTime, moment, moment + 0.1001);
            Assert.Equal("demo-park", replay.Info.Track.Key);
        }
        replay.JumpTo(5000);
        Assert.Equal(ReadResult.NoGame, replay.Read(new Frame()));
    }

    [Fact]
    public void Leaving_frames_out_loses_no_report_of_the_game()
    {
        var live = new Live(_folder, Small with { Incidents = [new(40, 2, IncidentCause.WallContact), new(40.35f, 4, IncidentCause.CarContact), new(77, 1, IncidentCause.OffTrack)] });
        live.Run(100, 0.05);
        live.End();
        using var replay = new ReplayReader(OnlyFile()) { Step = 0.5 };
        var (frame, reports, frames) = (new Frame(), new List<GameReport>(), 0);
        while (replay.Read(frame) == ReadResult.Fresh)
        {
            frames++;
            reports.AddRange(frame.Reports[..frame.ReportCount]);
        }
        Assert.InRange(frames, 195, 205);
        Assert.Equal([2f, 4f, 1f], reports.Select(report => report.Value));
    }

    [Fact]
    public void After_a_crash_everything_but_the_last_seconds_can_be_read()
    {
        var live = new Live(_folder, Small);
        live.Run(100, 0.1);        // no End: the app has crashed
        var cut = Path.Combine(_folder, "cut.wsr");
        using (var written = new FileStream(OnlyFile(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var bytes = new byte[written.Length];
            written.ReadExactly(bytes);
            File.WriteAllBytes(cut, bytes[..^500]);
        }
        using var replay = new ReplayReader(cut);
        Assert.InRange(Play(replay).Now, 88, 97);
        live.Recorder.Dispose();
    }

    [Fact]
    public void A_damaged_piece_costs_its_five_seconds_and_nothing_else()
    {
        var live = new Live(_folder, Small);
        live.Run(100, 0.1);
        live.End();
        var file = OnlyFile();
        var bytes = File.ReadAllBytes(file);
        for (var i = 0; i < 20; i++) bytes[(bytes.Length / 2) + i] ^= 0x5A;
        File.WriteAllBytes(file, bytes);
        using var replay = new ReplayReader(file);
        var frames = 0;
        var end = Play(replay, _ => frames++).Now;
        Assert.Equal(1, replay.Damaged);
        Assert.InRange(end, 99.8, 100.2);
        Assert.InRange(frames, 945, 955);
    }

    [Fact]
    public void A_file_that_is_no_recording_is_refused_in_plain_words()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "letter.wsr");
        File.WriteAllText(file, "Dear driver, this is a letter.");
        Assert.Contains("not a recording", Assert.Throws<InvalidDataException>(() => new ReplayReader(file)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void What_was_learned_earlier_is_in_the_recording()
    {
        var store = new OneFact();
        var live = new Live(_folder, Small, store);
        live.Race.Settings = new() { FuelLaps = 9 };
        live.Run(70, 0.1, () =>
        {
            if (live.Race.Now is > 10 and < 10.05) store.Asked = live.Knowledge.Load(new KnowledgeKey("incidents", Sim.IRacing, "demo-park"), KnowledgeJsonForTests.Default.Fact);
        });
        live.End();
        using var replay = new ReplayReader(OnlyFile());
        Assert.Equal(9, Play(replay).Settings.FuelLaps);
        Assert.Equal(store.Asked, replay.Knowledge.Load(new KnowledgeKey("incidents", Sim.IRacing, "demo-park"), KnowledgeJsonForTests.Default.Fact));
        Assert.Null(replay.Knowledge.Load(new KnowledgeKey("incidents", Sim.IRacing, "elsewhere"), KnowledgeJsonForTests.Default.Fact));
    }

    [Fact]
    public void A_copy_for_others_has_no_name_no_id_and_no_setup()
    {
        var live = new Live(_folder, Small with { Seed = 987654320 }, new OneFact());     // the session number is one more
        var secret = live.Simulator.Info with
        {
            Setup = new SetupSheet("demogtp", "bought in a shop.sto", 3, new Dictionary<string, string> { ["Chassis/Wing"] = "SECRET 7" }),
            PlayerCar = live.Simulator.Info.PlayerCar with { SetupName = "bought in a shop.sto" }, EventKey = "iracing-71234567-0",
        };
        live.Race.Settings = new() { RedlineByCar = { ["Smith Family Racing"] = 8000 }, Target = { Lap = "100001_coach" } };
        live.Run(70, 0.1, info: secret);
        live.Knowledge.Load(new KnowledgeKey("incidents", Sim.IRacing), KnowledgeJsonForTests.Default.Fact);
        live.End();
        var copy = Path.Combine(_folder, "copy.wsr");
        var original = OnlyFile();
        Nameless.Copy(original, copy);

        string[] forbidden = ["Costa", "Keller", "Demo Team", "\"DriverId\":1000", "bought in a shop", "SECRET", "word of the driver", "Smith", "100001_coach", "71234567", "987654321", "\"Rating\":1637", "A 3.42"];
        Assert.All(forbidden, word => Assert.Contains(word, AllText(original), StringComparison.Ordinal));
        Assert.All(forbidden, word => Assert.DoesNotContain(word, AllText(copy), StringComparison.Ordinal));
        using var replay = new ReplayReader(copy);
        var race = Play(replay);
        Assert.Equal(("Driver 2", "GTP", "10"), (race.Info.Driver(1)!.Name, race.Info.Driver(1)!.ClassName, race.Info.Driver(1)!.CarNumber));
        Assert.Equal((1, 0), (race.Frame.SessionId, replay.Damaged));
        Assert.All(race.Info.Drivers, driver => Assert.Equal(0, driver!.Rating % 100));
    }

    [Fact]
    public void A_copy_leaves_out_what_it_cannot_read_and_therefore_not_clean()
    {
        var live = new Live(_folder, Small);
        live.Run(70, 0.1);
        live.End();
        var (original, copy) = (OnlyFile(), Path.Combine(_folder, "copy.wsr"));
        var bytes = File.ReadAllBytes(original);
        using (var file = File.OpenRead(original))
        {
            var facts = RecordingFile.Parts(file).First(part => part.Kind == PartKind.Info);
            for (var i = 0; i < 20; i++) bytes[facts.At + (facts.Length / 2) + i] ^= 0x5A;
        }
        File.WriteAllBytes(original, bytes);
        Nameless.Copy(original, copy);
        using var stream = File.OpenRead(copy);
        var kinds = RecordingFile.Parts(stream).Select(part => part.Kind).ToList();
        Assert.DoesNotContain(PartKind.Info, kinds);
        Assert.Contains(PartKind.Frames, kinds);
    }

    [Fact]
    public void A_second_driver_in_the_same_car_stays_somebody_else_without_a_name()
    {
        var live = new Live(_folder, Small);
        live.Run(20, 0.1);
        var drivers = live.Simulator.Info.Drivers.ToArray();
        drivers[3] = drivers[3]! with { Name = "Second driver", DriverId = 4711 };
        live.Run(40, 0.1, info: live.Simulator.Info with { Version = 2, Drivers = drivers });
        var report = Path.Combine(_folder, "report.wsr");
        live.Recorder.Save(report, 120, nameless: true);
        using var replay = new ReplayReader(report);
        var names = new HashSet<string>();
        var race = Play(replay, race => names.Add(race.Info.Driver(3)?.Name ?? ""));
        Assert.Equal(["Driver 4", "Driver 13"], names);
        Assert.Equal(4, race.Info.Driver(3)!.EntryId);
        live.Recorder.Dispose();
    }

    [Fact]
    public void Nothing_is_allocated_while_the_race_runs()
    {
        using var recorder = new Recorder(_folder, RunAtOnce.Instance);
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(Small);
        var frame = new Frame();
        var framesWithGarbage = 0;
        for (var i = 0; i < 1500; i++)
        {
            simulator.Step(1 / 60.0, frame);
            var before = GC.GetAllocatedBytesForCurrentThread();
            recorder.Before(race, frame, simulator.Info);
            recorder.After(race);
            if (i > 600 && GC.GetAllocatedBytesForCurrentThread() > before) framesWithGarbage++;
        }
        Assert.InRange(framesWithGarbage, 0, 3);        // only when a block is handed over, every five seconds
    }

    [Fact]
    public void Packing_leaves_little_behind_so_that_a_long_race_needs_no_clean_up()
    {
        var (simulator, frame, block, numbers) = (new RaceSimulator(DemoScript.Busy), new Frame(), new FrameBlock(), new NumberBuffer());
        long garbage = 0;
        for (var i = 0; i < 4; i++)
        {
            block.Clear();
            do
            {
                simulator.Step(1 / 60.0, frame);
                block.Write(frame);
            }
            while (!block.IsFullFor(frame));
            var before = GC.GetAllocatedBytesForCurrentThread();
            numbers.Clear();
            block.Put(numbers);
            garbage = GC.GetAllocatedBytesForCurrentThread() - before + numbers.Pack().Length;
        }
        Assert.InRange(garbage, 1, 60_000);     // 64 cars, five seconds
    }

    [Fact]
    public void A_worker_that_is_stuck_costs_frames_but_the_race_never_waits()
    {
        var worker = new Later();
        var live = new Live(_folder, Small, worker: worker);
        live.Run(60, 0.1);
        worker.Finish();
        live.Run(80, 0.1);
        worker.Finish();
        live.Run(100, 0.1);
        live.End();
        worker.Finish();
        using var replay = new ReplayReader(OnlyFile());
        var frames = 0;
        var race = Play(replay, _ => frames++);
        Assert.InRange(frames, 650, 750);           // half a minute lies ready, then a gap, then everything again
        Assert.InRange(race.Now, 99.9, 100.1);
    }

    [Fact]
    public void Every_session_gets_its_own_file_and_the_second_one_knows_the_settings_too()
    {
        var live = new Live(_folder, Small);
        live.Race.Settings = new() { FuelLaps = 9 };
        live.Run(70, 0.1);
        live.Frame.SessionId = 99;
        for (var i = 0; i < 300; i++)
        {
            live.Frame.Clock += 0.1;
            live.Take(live.Simulator.Info with { SessionId = 99 });
        }
        live.End();
        var files = RecordingFolder.All(_folder).OrderBy(file => file.LastWriteTimeUtc).ToList();
        Assert.Equal(2, files.Count);
        Assert.All(files, file => Assert.Matches("_race(-2)?\\.wsr$", file.Name));
        foreach (var (file, session, end) in new[] { (files[0], 24, 70.0), (files[1], 99, 100.0) })
        {
            using var replay = new ReplayReader(file.FullName);
            var race = Play(replay);
            Assert.Equal((session, 9), (race.Frame.SessionId, race.Settings.FuelLaps));
            Assert.Equal(end, race.Now, 0.11);
        }
    }

    /// <summary>Sessions change at any moment, facts come late, the disk is slow, the clock jumps and the driver plays with the switch.</summary>
    [Fact]
    public void Every_file_of_a_wild_evening_holds_exactly_what_the_race_state_got()
    {
        var (random, jobs, clock, tick) = (new Random(4), new Later(), 1000.0, 0L);
        var live = new Live(_folder, Small, worker: jobs);
        var got = new Dictionary<long, (string Numbers, long Facts)>();
        for (var session = 0; session < 12; session++)
        {
            var (simulator, late) = (new RaceSimulator(Small with { Seed = 100 + random.Next(4), Sim = (Sim)random.Next(1, 4) }), random.Next(3) * 4);
            simulator.RunUntil(random.Next(2, 45), 0.25, live.Frame, _ =>
            {
                clock += random.Next(80) == 0 ? 40 : 0.25;
                (live.Frame.Clock, live.Frame.Tick) = (clock, ++tick);
                if (random.Next(80) == 0) live.Recorder.SetByHand(random.Next(2) == 0);
                if (random.Next(80) == 0) live.Recorder.Save(Path.Combine(_folder, $"{tick}_moment_marked.wsr"), 30, nameless: false);
                live.Take(simulator.Time < late && live.Race.Info.SessionId != live.Frame.SessionId ? RaceInfo.Empty : simulator.Info);
                got[tick] = (NumbersOf(live.Frame), live.Race.Info.SessionId);
                while (random.Next(6) == 0 && jobs.One())
                {
                }
            });
        }
        live.End();
        jobs.Finish();
        var frames = 0;
        foreach (var file in RecordingFolder.All(_folder))
        {
            using var replay = new ReplayReader(file.FullName);
            var last = 0L;
            Play(replay, race =>
            {
                Assert.True(race.Frame.Tick > last);
                last = race.Frame.Tick;
                Assert.Equal(got[last], (NumbersOf(race.Frame), race.Info.SessionId));
                frames++;
            });
            Assert.Equal(0, replay.Damaged);
        }
        Assert.True(frames > 500, $"only {frames} frames");

        static string NumbersOf(Frame frame) => $"{frame.SessionId} {frame.Clock:R} {frame.SessionTime:R} {frame.Player.Speed:R} {string.Join(' ', frame.Cars[..frame.CarCount].Select(car => $"{car.LapFraction:R} {car.SeenAt:R} {car.LapsCompleted} {car.LastLap:R}"))}";
    }

    [Fact]
    public void A_forecast_the_driver_read_aloud_comes_at_the_same_moment_in_a_replay()
    {
        var live = new Live(_folder, Small);
        live.Run(50, 0.1);
        live.Race.Weather.Take([new RainPoint(600, 1200, 0.7f, float.NaN, FromDriver: true)]);
        var taken = live.Race.Weather.ForecastAt;
        live.Run(70, 0.1);
        live.End();
        using var replay = new ReplayReader(OnlyFile());
        var before = 0.0;
        var race = Play(replay, race => before = race.Weather.Forecast.Count == 0 ? race.Now : before);
        Assert.Equal(0.7f, race.Weather.Forecast[0].Chance);
        Assert.Equal(before, taken);
        Assert.Equal(before, race.Weather.ForecastAt, 0.1001);
    }

    [Fact]
    public void A_recording_started_by_hand_begins_with_the_last_two_minutes()
    {
        var live = new Live(_folder, Small) { On = false };
        live.Run(200, 0.1);
        Assert.Empty(RecordingFolder.All(_folder));
        live.Recorder.SetByHand(true);
        live.Run(230, 0.1);
        live.Recorder.SetByHand(false);
        live.Run(240, 0.1);
        using var replay = new ReplayReader(OnlyFile());
        double first = 0, last = 0;
        Play(replay, race => (first, last) = (first == 0 ? race.Now : first, race.Now));
        Assert.InRange(first, 70, 85);
        Assert.InRange(last, 225, 236);
        Assert.Equal("", live.Recorder.Status.File);
    }

    [Fact]
    public void A_disk_that_refuses_stops_the_recording_and_nothing_else()
    {
        File.WriteAllText(_folder, "a file where the folder should be");
        try
        {
            var live = new Live(_folder, Small);
            live.Run(70, 0.1);
            Assert.Contains("not being recorded", live.Recorder.Status.Problem, StringComparison.Ordinal);
            var report = Path.Combine(Path.GetTempPath(), $"{Path.GetFileName(_folder)}.wsr");
            live.Recorder.Save(report, 60, nameless: true);
            using (var replay = new ReplayReader(report)) Assert.InRange(Play(replay).Now, 69.9, 70.1);
            File.Delete(report);
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    /// <summary>Windows needs the disk for an update, or the folder in the network is gone for a while: a race of 24 hours must not pay for a few minutes.</summary>
    [Fact]
    public void When_the_disk_takes_it_again_the_recording_goes_on_by_itself()
    {
        File.WriteAllText(_folder, "a file where the folder should be");
        var live = new Live(_folder, Small);
        live.Run(150, 0.1);
        Assert.Contains("not being recorded", live.Recorder.Status.Problem, StringComparison.Ordinal);
        File.Delete(_folder);
        live.Run(220, 0.1);
        Assert.Equal("", live.Recorder.Status.Problem);
        live.End();
        using var replay = new ReplayReader(OnlyFile());
        var first = 0.0;
        var race = Play(replay, race => first = first == 0 ? race.Now : first);
        Assert.InRange(race.Now - first, 125, 200);     // the two minutes before come along
        Assert.InRange(race.Now, 219.8, 220.2);
    }

    [Fact]
    public void The_oldest_recordings_go_first_and_marked_ones_last()
    {
        Directory.CreateDirectory(_folder);
        foreach (var name in (string[])["261201-100000_a_marked", "261202-100000_b", "261203-100000_c", "261204-100000_d"]) File.WriteAllBytes(Path.Combine(_folder, name + ".wsr"), new byte[1000]);
        string[] Left() => [.. Directory.GetFiles(_folder).Select(file => Path.GetFileName(file)[14..15]).Order()];
        RecordingFolder.MakeRoom(_folder, 4000);
        Assert.Equal(["a", "b", "c", "d"], Left());
        RecordingFolder.MakeRoom(_folder, 2500, inUse: "261202-100000_b.wsr");
        Assert.Equal(["a", "b", "d"], Left());
        RecordingFolder.MakeRoom(_folder, 500, inUse: "261202-100000_b.wsr");
        Assert.Equal(["b"], Left());
    }

    [Fact]
    public void A_recording_that_fills_all_the_room_ends_with_a_reason_and_leaves_the_others_alone()
    {
        Directory.CreateDirectory(_folder);
        var other = Path.Combine(_folder, "261201-100000_a.wsr");
        File.WriteAllBytes(other, new byte[1000]);
        var live = new Live(_folder, Small);
        live.Run(90, 0.1);
        live.Recorder.Set(on: true, mostBytes: 20_000);
        live.Run(130, 0.1);
        Assert.Contains("reached the limit", live.Recorder.Status.Problem, StringComparison.Ordinal);
        Assert.True(File.Exists(other));
        Assert.Equal(2, RecordingFolder.All(_folder).Count());      // what was recorded until then is still there
        live.Recorder.Set(on: true, mostBytes: 1 << 30);            // the driver has raised it, as he was told
        live.Run(140, 0.1);
        Assert.Equal((3, ""), (RecordingFolder.All(_folder).Count(), live.Recorder.Status.Problem));
        live.End();
    }

    [Fact]
    public void In_real_time_frames_come_when_they_came_in_the_race()
    {
        var live = new Live(_folder, Small);
        live.Run(100, 0.1);
        live.End();
        using var replay = new ReplayReader(OnlyFile()) { RealTime = true };
        replay.JumpTo(60);
        var frame = new Frame();
        Assert.Equal(ReadResult.Fresh, replay.Read(frame));
        Assert.InRange(frame.SessionTime, 60, 60.11);
        Assert.Equal(ReadResult.Nothing, replay.Read(frame));
        Thread.Sleep(120);
        Assert.Equal(ReadResult.Fresh, replay.Read(frame));
    }

    // ---- helpers ----

    private string OnlyFile() => Assert.Single(RecordingFolder.All(_folder)).FullName;

    private static RaceState Play(ReplayReader replay, Action<RaceState>? each = null)
    {
        var race = new RaceState(replay.Knowledge);
        Assert.True(replay.Feed(race, new Frame(), each: each));
        return race;
    }

    private static string AllText(string file)
    {
        using var stream = File.OpenRead(file);
        var text = new StringBuilder();
        foreach (var place in RecordingFile.Parts(stream))
            if (place.Kind != PartKind.Frames) text.Append(Encoding.UTF8.GetString(RecordingFile.TextOf(RecordingFile.Read(stream, place))));
        return text.ToString();
    }

    private static FrameBlock Unpacked(FrameBlock block, long session = 5)
    {
        var numbers = new NumberBuffer();
        block.Put(numbers);
        var packed = numbers.Pack().ToArray();
        numbers.Unpack(new MemoryStream(packed));
        var back = new FrameBlock { SessionId = session };
        back.Take(numbers);
        return back;
    }

    /// <summary>What the race state shows, as text: enough numbers to notice the smallest difference.</summary>
    private static string Results(RaceState race)
    {
        var text = new StringBuilder($"{race.Now:R} {race.Frame.SessionTime:R} {race.Frame.TimeRemaining:R} {race.Frame.Player.CurrentLapTime:R} {race.Epoch}");
        text.Append($" {race.Moment.Topic} {race.Moment.Since:R} {race.Pits.Mine} {race.Pits.Lost} {race.Cockpit.Forgotten}");
        foreach (var row in race.Relative.Ahead) text.Append($" {row.Car}:{row.Interval:R}/{row.Closing:R}/{row.LapsApart}");
        foreach (var row in race.Relative.Behind) text.Append($" {row.Car}:{row.Interval:R}/{row.Closing:R}/{row.LapsApart}");
        for (var car = 0; car < race.Frame.CarCount; car++)
            if (race.Passed(car, 0.5f, out var at)) text.Append($" {car}@{at:R}");
        for (var car = 0; car < race.Frame.CarCount; car++) text.Append($" {race.Field.Time(car, 20):R}/{race.Field.DryTime(car, 20).Value:R}/{race.Prices.OnThisLap(car):R}");
        text.Append($" {race.Field.Slow(20):R} {race.Field.Slippery.Length} {race.Field.Traps.Length} {race.Prices.Known}");
        var (track, driving) = (race.Track, race.Driving);
        text.Append($" {track.Zone} {track.Load} {track.Ready} {track.SecondsToBraking:R} {track.NextQuiet(3).StartsIn:R} {track.PitEntry:R} {track.PitExit:R} {track.Outline.Count}");
        foreach (var corner in track.Corners) text.Append($" T{corner.Official}:{corner.BrakingStart:R}/{corner.Apex:R}/{corner.ApexSpeed:R}");
        text.Append($" {driving.RearSlip:R} {driving.LastLap?.Time:R} {driving.LastLap?.FullThrottle:R} {driving.Slides.Count} {driving.Health.SinceLap}/{driving.Health.Laps}");
        foreach (var pass in driving.LastPasses) text.Append($" {pass.Corner}:{pass.Time:R}/{pass.Lost:R}/{pass.BrakePoint:R}");
        text.Append($" {race.Fuel.PerLap:R}/{race.Fuel.LapsLeft:R}/{race.Fuel.ToAdd:R} {race.Tyres.Tread(Wheel.LeftFront)} {race.Tyres.Fade} {race.Weather.Track} {race.Weather.Crossover}");
        return text.ToString();
    }

    /// <summary>Every number field that still has its start value gets one of its own, also inside arrays.</summary>
    private static void FillUnset(object target, Random random)
    {
        foreach (var field in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = field.GetValue(target);
            switch (value)
            {
                case float number when float.IsNaN(number): field.SetValue(target, field.Name == "LapFraction" ? 0.25f + (random.NextSingle() / 2) : 0.1f + (100 * random.NextSingle())); break;
                case float[] numbers: for (var i = 0; i < numbers.Length; i++) numbers[i] = 0.1f + (100 * random.NextSingle()); break;
                case Splits: field.SetValue(target, new Splits(30 * random.NextSingle(), 30 * random.NextSingle())); break;
                case GroundKind[] grounds: Array.Fill(grounds, GroundKind.Gravel); break;
                case PlayerSample player: FillUnset(player, random); break;
                case WeatherSample or MachineSample:
                    FillUnset(value, random);
                    field.SetValue(target, value);
                    break;
                case bool: field.SetValue(target, true); break;
                case Enum: field.SetValue(target, Enum.ToObject(field.FieldType, 1)); break;
                case int and (-1 or 0): field.SetValue(target, random.Next(1, 90)); break;
                case sbyte: field.SetValue(target, (sbyte)random.Next(1, 90)); break;
                case byte: field.SetValue(target, (byte)random.Next(1, 7)); break;
                case char: field.SetValue(target, 'S'); break;
            }
        }
    }

    /// <summary>Puts something strange into two of three fields, also inside arrays.</summary>
    private static void Scramble(object target, Random random)
    {
        foreach (var field in target.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = field.GetValue(target)!;
            if (value is Array all)
            {
                for (var i = 0; i < all.Length; i++) all.SetValue(Strange(all.GetValue(i)!, random), i);
            }
            else if (!field.IsInitOnly) field.SetValue(target, Strange(value, random));
            else Scramble(value, random);
        }
    }

    private static object Strange(object value, Random random)
    {
        if (value is CarSample or WeatherSample or MachineSample)
        {
            Scramble(value, random);
            return value;
        }
        if (random.Next(3) == 0) return value;
        float Number() => random.Next(8) switch { 0 => float.NaN, 1 => 0, 2 => -1, 3 => float.PositiveInfinity, 4 => float.NegativeInfinity, 5 => float.MaxValue, 6 => 1e-30f, _ => (random.NextSingle() * 1000) - 100 };
        return value switch
        {
            float => Number(),
            double => random.Next(4) switch { 0 => double.NaN, 1 => 0d, 2 => 1e300, _ => random.NextDouble() * 90000 },
            int => random.Next(4) switch { 0 => -1, 1 => int.MinValue, 2 => int.MaxValue, _ => random.Next(1000) },
            long => random.NextInt64(),
            bool => random.Next(2) == 0,
            byte => (byte)random.Next(256),
            sbyte => (sbyte)random.Next(-128, 128),
            char => (char)random.Next(65536),
            Splits => new Splits(Number(), Number()),
            GameReport => new GameReport((GameReportKind)random.Next(6), random.Next(-1, 128), random.Next(-1, 128), Number(), (IncidentCause)random.Next(5), (PenaltyKind)random.Next(5), (PenaltyReason)random.Next(7)),
            Enum => Enum.ToObject(value.GetType(), random.Next(100)),
            _ => throw new NotSupportedException(value.GetType().Name),
        };
    }

    /// <summary>Name and value of everything in a frame.</summary>
    private static SortedDictionary<string, object> Describe(Frame frame)
    {
        var all = new SortedDictionary<string, object>(StringComparer.Ordinal);
        Add("", frame);
        return all;

        void Add(string path, object value)
        {
            if (value is Array { Length: Frame.MaxCars or Frame.MaxReports } entries)
            {
                for (var i = 0; i < (entries.Length == Frame.MaxCars ? frame.CarCount : frame.ReportCount); i++) Add($"{path}[{i}]", entries.GetValue(i)!);
                return;
            }
            if (value is Array numbers)
            {
                for (var i = 0; i < numbers.Length; i++) Add($"{path}[{i}]", numbers.GetValue(i)!);
                return;
            }
            var type = value.GetType();
            if (type.IsPrimitive || type.IsEnum)
            {
                all[path] = type.IsEnum ? Convert.ToInt64(value) : value is bool or char ? Convert.ToInt32(value) : value;
                return;
            }
            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance)) Add($"{path}.{field.Name}", field.GetValue(value)!);
            if (type != typeof(Splits) && type != typeof(GameReport)) return;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)) Add($"{path}.{property.Name}", property.GetValue(value)!);
        }
    }

    private sealed class OneFact : IKnowledge
    {
        public Fact? Asked;
        public T? Load<T>(KnowledgeKey key, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : KnowledgeDocument => new Fact("a word of the driver", float.NaN) as T;
        public void Save<T>(KnowledgeKey key, T document, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type) where T : KnowledgeDocument { }
    }

    /// <summary>What the race loop does, with an invented race.</summary>
    private sealed class Live
    {
        public Live(string folder, DemoScript script, IKnowledge? store = null, IWorker? worker = null)
        {
            Recorder = new Recorder(folder, worker ?? RunAtOnce.Instance);
            Recorder.Set(on: true, mostBytes: 1 << 30);
            Knowledge = Recorder.Listen(store ?? NoKnowledge.Instance);
            Race = new RaceState(Knowledge);
            Race.Ending += race =>
            {
                if (race.Info.SessionId == race.Frame.SessionId) Recorder.End();
            };
            Simulator = new RaceSimulator(script);
        }

        public bool On { init => Recorder.Set(value, 1 << 30); }
        public Recorder Recorder { get; }
        public IKnowledge Knowledge { get; }
        public RaceState Race { get; }
        public RaceSimulator Simulator { get; }
        public Frame Frame { get; } = new();

        public void Run(double until, double step, Action? each = null, RaceInfo? info = null)
        {
            Simulator.RunUntil(until, step, Frame, _ =>
            {
                Take(info ?? Simulator.Info);
                each?.Invoke();
            });
        }

        public void Take(RaceInfo info)
        {
            Recorder.Before(Race, Frame, info);
            Race.Update(Frame, info);
            Recorder.After(Race);
        }

        public void End() => Race.End();
    }
}

public sealed record Fact(string Words, float Number) : KnowledgeDocument;

[System.Text.Json.Serialization.JsonSourceGenerationOptions(NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals, WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(Fact))]
internal sealed partial class KnowledgeJsonForTests : System.Text.Json.Serialization.JsonSerializerContext;
