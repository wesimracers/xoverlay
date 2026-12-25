using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>iRacing's telemetry files, written here from simulated drives.</summary>
public sealed class IRacingFileTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 24, 19, 0, 0, TimeSpan.Zero);
    private static readonly string[] OnlyInFiles = ["LFrideHeight", "RFrideHeight", "LRrideHeight", "RRrideHeight", "CFSRrideHeight", "Lat", "Lon"];
    /// <summary>One prototype on a track so small that a lap takes about 25 seconds.</summary>
    private static readonly DemoScript Small = new()
    {
        Track = new DemoTrack("Little Park", 1500, new Bend(0.15f, 110, -45), new Bend(0.45f, 90, 60), new Bend(0.7f, 130, -55)), Field = [(DemoScript.Gtp, 1)], Player = 0, Formation = 2, RaceSeconds = 3600, Noise = 0,
    };
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-ibt").FullName;

    private IbtFiles Files => new(_folder, NoCars.Instance, RunAtOnce.Instance);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Drives and writes a file.</summary>
    /// <param name="clock">Clock of the session when the driver gets in.</param>
    /// <param name="text">Changes the text of the file.</param>
    /// <param name="row">Changes each row before it is written; the number is its number in the file.</param>
    /// <returns>When the car crossed the line, in seconds of the simulated race, and the fuel it had then.</returns>
    private List<(double At, float Fuel)> Drive(string name, double seconds, int session = 0, double clock = 0, bool finish = true, Func<string, string>? text = null, Action<FakeIRacing, Frame, int>? row = null, DemoScript? script = null)
    {
        var (race, frame, lines) = (new RaceSimulator(script ?? Small), new Frame(), new List<(double, float)>());
        var length = race.Info.Track.LengthMetres;
        var game = new FakeIRacing(8, OnlyInFiles) { LapMetres = length };
        race.Step(1 / 60.0, frame);
        var info = race.Info with { Sessions = [new(0, SessionKind.Practice, "PRACTICE", 3600, -1), new(1, SessionKind.Race, "RACE", 3600, -1)] };
        var words = FakeIRacing.Describe(info, frame, 0, session: session);
        using var file = new FakeIbt(Path.Combine(_folder, name), game, text?.Invoke(words) ?? words, Start.AddSeconds(clock));
        for (var number = 1; number <= seconds * 60; number++)
        {
            var laps = race.Distance(0);
            race.Step(1 / 60.0, frame);
            if (Math.Floor(race.Distance(0)) > Math.Floor(laps))
                lines.Add((race.Time - ((race.Distance(0) - Math.Floor(race.Distance(0))) / (race.Distance(0) - laps) / 60), frame.Player.FuelLitres));
            frame.SessionIndex = session;
            frame.SessionTime += clock;
            game.Take(frame);
            // The track is a circle somewhere in Germany, where a degree is 111.229 km to the north and 71.696 km to the east.
            var (angle, radius) = (frame.PlayerCar.LapFraction * Math.Tau, length / Math.Tau);
            game.Set("Lat", 50 + (Math.Cos(angle) * radius / 111_229));
            game.Set("Lon", 8 + (Math.Sin(angle) * radius / 71_696));
            game.Set("LFodometer", race.Distance(0) * length);
            foreach (var height in OnlyInFiles.Take(5)) game.Set(height, 0.05);
            row?.Invoke(game, frame, number);
            file.Add();
        }
        if (finish) file.Finish();
        return lines;
    }

    private async Task<IReadOnlyList<RecordedLap>> Laps() => await Files.LapsAsync(Assert.Single(await Files.NewestAsync(10, default)), default);

    private async Task<RecordedRun> Run() => Assert.Single(await Files.RunsAsync(Assert.Single(await Files.NewestAsync(10, default)), default));

    [Fact]
    public async Task Laps_out_of_a_file_are_those_that_were_driven()
    {
        var lines = Drive("one.ibt", 110);
        var session = Assert.Single(await Files.NewestAsync(10, default));
        Assert.Equal(("Little Park, Full", "demogtp", "Practice", Start), (session.Track, session.Car, session.Kind, session.At));
        Assert.Equal("10 deg", session.Setup!.Values["Chassis/Rear/WingAngle"]);
        var laps = await Files.LapsAsync(session, default);
        Assert.True(lines.Count >= 4);
        Assert.Equal(lines.Count, laps.Count);
        for (var lap = 0; lap < laps.Count - 1; lap++)
        {
            Assert.Equal((1, lap + 1, true, false, false), (laps[lap].Stint, laps[lap].Number, laps[lap].Complete, laps[lap].OutLap, laps[lap].InLap));
            Assert.Equal(lines[lap + 1].At - lines[lap].At, laps[lap].Time, 0.002);
        }
        Assert.True(laps[^1] is { Complete: false, Time: float.NaN });       // the driver got out in the middle of it
        Assert.All(laps[0].Heights, height => Assert.Equal(new HeightRange(0.05f, 0.05f, 0.05f), height));
    }

    [Fact]
    public async Task A_place_a_hair_before_the_line_does_not_move_the_line()
    {
        // The lap counts already, the place is still below 0. Without a time of the game ours has to be right.
        var lines = Drive("one.ibt", 80, row: (game, frame, _) =>
        {
            game.Set("LapLastLapTime", -1);
            var left = 1 - frame.PlayerCar.LapFraction;
            if (left > 0.0007f) return;
            game.Set("LapDistPct", -left);
            game.Set("Lap", frame.PlayerCar.Lap + 1);
        });
        var laps = (await Laps()).Where(lap => lap.Complete).ToArray();
        Assert.Equal(lines.Count - 1, laps.Length);
        for (var lap = 0; lap < laps.Length; lap++)
        {
            Assert.Equal(lap + 1, laps[lap].Number);
            Assert.Equal(lines[lap + 1].At - lines[lap].At, laps[lap].Time, 0.002);
        }
    }

    [Fact]
    public async Task Files_from_before_the_game_named_its_tyres_know_dry_and_wet_too()
    {
        Drive("one.ibt", 60, text: text => text.Replace("DriverTires:", "OtherThings:", StringComparison.Ordinal));
        Assert.Equal('D', (await Run()).Laps[0].Lap.Tyre);
    }

    [Fact]
    public async Task A_run_tells_fuel_tyres_and_place_of_every_lap()
    {
        var lines = Drive("one.ibt", 110, session: 1);
        var run = await Run();
        Assert.Equal((SessionKind.Race, "2026.12.16.02", "iracing-900", "demogtp", "demo.sto"), (run.Kind, run.GameBuild, run.Track.Key, run.Car.Path, run.Car.SetupName));
        var (first, second) = (run.Laps[0].Lap, run.Laps[1].Lap);
        Assert.Equal((LapMarks.First, LapMarks.None), (first.Marks, second.Marks));
        Assert.Equal((1, 1, 2, 2), (first.StintLap, first.TyreLaps, second.StintLap, second.TyreLaps));
        Assert.Equal(('D', (byte)1, 30f), (first.Tyre, first.Wetness, first.TrackTemp));
        Assert.Equal(lines[1].Fuel, first.FuelLeft, 0.03f);
        Assert.Equal(lines[1].Fuel - lines[2].Fuel, second.FuelUsed, 0.03f);
        Assert.Equal(lines[2].At, second.EndedAt, 0.02);
        Assert.True(run.Laps[2].Lap is { IsClean: true, CountsForPace: true, CountsForFuel: true });
        Assert.True(run.Laps[^1].Lap.Marks.HasFlag(LapMarks.Incomplete) && run.Laps[^1].Trace.Count == 0);
    }

    [Fact]
    public async Task An_old_lap_says_the_same_as_a_lap_driven_live()
    {
        // With a stop for fuel in the middle.
        var script = Small with { FuelAtStart = 0.2f };
        var live = new RaceState(NoKnowledge.Instance);
        var info = new RaceSimulator(script).Info with { Sessions = [new(0, SessionKind.Practice, "PRACTICE", 3600, -1), new(1, SessionKind.Race, "RACE", 3600, -1)] };
        Drive("one.ibt", 300, session: 1, script: script, row: (_, frame, _) =>
        {
            (frame.Clock, frame.Known) = (frame.SessionTime, KnownFacts.PitRequest);
            live.Update(frame, info);
        });
        var driven = live.Laps[0].All.ToArray();
        var old = (await Run()).Laps.Select(lap => lap.Lap).ToArray();
        Assert.True(driven.Length > 6 && driven.Any(lap => lap.Marks.HasFlag(LapMarks.Refuelled)));
        for (var i = 0; i < driven.Length; i++)
        {
            var (one, two) = (driven[i], old[i]);
            Assert.Equal((one.Number, one.Marks, one.Tyre, one.Wetness, one.StintLap, one.TyreLaps, one.TrackTemp), (two.Number, two.Marks, two.Tyre, two.Wetness, two.StintLap, two.TyreLaps, two.TrackTemp));
            Assert.Equal(one.Time, two.Time, 0.002f);
            Assert.Equal(one.EndedAt, two.EndedAt, 0.02);
            Assert.Equal(one.FuelLeft, two.FuelLeft, 0.05f);
            // Live, nothing is written down in the first six seconds of a session.
            if (i > 0) Assert.Equal(one.FuelUsed, two.FuelUsed, 0.05f);
        }
    }

    [Fact]
    public async Task There_is_a_point_every_ten_metres()
    {
        Drive("one.ibt", 80);
        var run = await Run();
        // The simulator starts with a jump in speed: the second lap is the first one that a car could drive.
        var laps = run.Laps.Where(lap => lap.Lap.Number > 1 && (lap.Lap.Marks & LapMarks.Incomplete) == 0).ToArray();
        Assert.NotEmpty(laps);
        foreach (var lap in laps)
        {
            Assert.Equal((int)(run.Track.LengthMetres / RunLap.Step) + 1, lap.Trace.Count, 1.0);
            Assert.Equal(0, lap.Trace[0].Time, 0.001f);
            for (var i = 1; i < lap.Trace.Count; i++)
            {
                var (before, now) = (lap.Trace[i - 1], lap.Trace[i]);
                Assert.Equal(RunLap.Step, MathF.Sqrt(MathF.Pow(now.X - before.X, 2) + MathF.Pow(now.Y - before.Y, 2)), 0.1f);
                Assert.Equal(RunLap.Step, (now.Time - before.Time) * (now.Speed + before.Speed) / 2, 0.8f);
            }
            Assert.True(lap.Trace.Count * RunLap.Step / lap.Trace[^1].Speed < 1000 && lap.Trace[^1].Time < lap.Lap.Time);
            // As wide and as long as the track really is.
            Assert.Equal(run.Track.LengthMetres / MathF.PI, lap.Trace.Max(point => point.X) - lap.Trace.Min(point => point.X), 0.15f);
            Assert.Equal(run.Track.LengthMetres / MathF.PI, lap.Trace.Max(point => point.Y) - lap.Trace.Min(point => point.Y), 0.15f);
        }
    }

    [Fact]
    public async Task Files_of_one_session_belong_together()
    {
        Drive("a.ibt", 1, clock: 10);
        Drive("b.ibt", 1, clock: 600);
        Drive("c.ibt", 1, session: 1, clock: 600);                       // another session of the event
        Drive("d.ibt", 1, clock: 5000, row: (game, frame, _) => game.Set("SessionTime", frame.SessionTime - 4000));       // the same track an hour later: its clock began anew
        for (var i = 0; i < 4; i++) File.SetLastWriteTimeUtc(Path.Combine(_folder, $"{"abcd"[i]}.ibt"), Start.UtcDateTime.AddMinutes(i));
        var sessions = await Files.NewestAsync(10, default);
        Assert.Equal(["d", "c", "ab"], sessions.Select(session => string.Concat(session.Files.Select(file => Path.GetFileNameWithoutExtension(file)))));
        Assert.Equal(["Practice", "Race", "Practice"], sessions.Select(session => session.Kind));
        Assert.Equal(["d", "c"], (await Files.NewestAsync(2, default)).Select(session => Path.GetFileNameWithoutExtension(session.Files[0])));
    }

    [Fact]
    public async Task A_file_that_was_never_finished_is_read_as_far_as_it_goes()
    {
        var lines = Drive("crash.ibt", 80, finish: false);
        var path = Path.Combine(_folder, "crash.ibt");
        using (var file = new FileStream(path, FileMode.Open)) file.SetLength((long)(file.Length * 0.8) + 7);
        var laps = (await Laps()).Where(lap => lap.Complete).ToArray();
        Assert.InRange(laps.Length, 1, lines.Count - 1);
        for (var lap = 0; lap < laps.Length; lap++) Assert.Equal(lines[lap + 1].At - lines[lap].At, laps[lap].Time, 0.002);
    }

    [Fact]
    public async Task What_is_no_telemetry_file_is_skipped()
    {
        Drive("good.ibt", 1);
        var good = await File.ReadAllBytesAsync(Path.Combine(_folder, "good.ibt"));
        byte[][] others = [[], "version https://git-lfs.github.com/spec/v1"u8.ToArray(), good[..100], good[..144], good[..5000], good[..20_000], new byte[50_000], [.. Enumerable.Repeat((byte)255, 50_000)]];
        for (var i = 0; i < others.Length; i++) await File.WriteAllBytesAsync(Path.Combine(_folder, $"other{i}.ibt"), others[i]);
        // Every place of the header with every kind of wrong number.
        for (var at = 0; at < 60; at += 4)
            foreach (var value in new byte[] { 0x00, 0x7F, 0x80, 0xFF })
            {
                var broken = good.ToArray();
                broken.AsSpan(at, 4).Fill(value);
                await File.WriteAllBytesAsync(Path.Combine(_folder, $"broken{at}-{value}.ibt"), broken);
            }
        var sessions = await Files.NewestAsync(1000, default);
        Assert.Contains(sessions, session => session.Files.Any(file => file.EndsWith("good.ibt", StringComparison.Ordinal)));
        foreach (var session in sessions) await Files.LapsAsync(session, default);
        Assert.DoesNotContain(sessions, session => session.Files.Any(file => file.Contains("other", StringComparison.Ordinal)));
        Assert.Empty(await new IbtFiles(Path.Combine(_folder, "none"), NoCars.Instance, RunAtOnce.Instance).NewestAsync(5, default));
    }

    [Fact]
    public async Task A_file_the_game_still_writes_is_left_alone()
    {
        Drive("done.ibt", 1);
        var game = new FakeIRacing(8);
        using var open = new FakeIbt(Path.Combine(_folder, "now.ibt"), game, "", Start);
        Assert.Equal("done.ibt", Path.GetFileName(Assert.Single(Assert.Single(await Files.NewestAsync(10, default)).Files)));
        open.Add();
    }

    [Fact]
    public async Task A_stop_begins_a_new_stint_and_a_tow_ends_the_lap()
    {
        // Into the box before the line at 60 s, and carried from the middle of the track to another place at 100 s.
        Drive("one.ibt", 130, row: (game, frame, number) =>
        {
            var place = frame.PlayerCar.LapFraction;
            var stops = number is > 40 * 60 and < 75 * 60;
            game.Set("OnPitRoad", stops && place is > 0.9f or < 0.05f ? 1 : 0);
            game.Set("PlayerCarInPitStall", stops && place is > 0.95f and < 0.96f ? 1 : 0);
            if (stops && place is > 0.95f and < 0.96f) game.Set("Speed", 0);
            if (number > 100 * 60) game.Set("LapDistPct", (place + 0.3f) % 1);
        });
        var laps = await Laps();
        var inLap = Assert.Single(laps, lap => lap.InLap);
        var next = laps[laps.ToList().IndexOf(inLap) + 1];
        Assert.Equal((1, 2, true), (inLap.Stint, next.Stint, next.OutLap));
        Assert.All(laps.Where(lap => lap.Number < inLap.Number), lap => Assert.Equal(1, lap.Stint));
        Assert.Contains(laps, lap => !lap.Complete && lap != laps[^1]);
    }

    [Fact]
    public async Task A_single_spike_is_no_ride_height_and_touches_of_the_splitter_are_counted()
    {
        Drive("one.ibt", 60, row: (game, _, number) =>
        {
            if (number == 1900) game.Set("LFrideHeight", -0.4);
            if (number is 1910 or 1911) game.Set("LFrideHeight", 0.02);
            if (number is >= 1920 and < 1925 or >= 1930 and < 1932 or 1940) game.Set("CFSRrideHeight", -0.002);
            if (number is 1926) game.Set("CFSRrideHeight", 0.0004);
        });
        var lap = (await Laps()).Single(lap => lap.SplitterDips > 0);
        Assert.Equal(3, lap.SplitterDips);
        Assert.Equal(0.02f, lap.Heights[0].Low, 0.0001f);
        Assert.Equal(-0.002f, lap.Heights[4].Low, 0.0001f);
    }

    [Fact]
    public async Task The_time_of_the_game_is_taken_when_it_arrives()
    {
        var lines = Drive("one.ibt", 60, row: (game, frame, _) => game.Set("LapLastLapTime", float.IsNaN(frame.PlayerCar.LastLap) ? -1 : frame.PlayerCar.LastLap + 0.0123f));
        var lap = (await Laps())[0];
        Assert.Equal(lines[1].At - lines[0].At + 0.0123, lap.Time, 0.002);
        Assert.Equal(lap.Time, (await Run()).Laps[0].Lap.Time);
    }

    [Fact]
    public async Task The_same_setup_has_the_same_print_whatever_driving_changed()
    {
        var first = await PrintOf("CornerWeight: 2822 N");
        Assert.Equal(first, await PrintOf("CornerWeight: 2822 N\n   LastHotPressure: 171 kPa\n   LastTempsOMI: 70C, 77C, 79C\n   TreadRemaining: 98%, 97%, 97%"));
        Assert.NotEqual(first, await PrintOf("CornerWeight: 2822 N\n   SpringRate: 230 N/mm"));
        Assert.NotEqual(0, first);

        async Task<long> PrintOf(string lines)
        {
            Drive("one.ibt", 10, text: text => text.Replace("CornerWeight: 2822 N", lines, StringComparison.Ordinal));
            return (await Run()).SetupPrint;
        }
    }

    [Fact]
    public async Task Laps_with_trouble_are_marked()
    {
        Drive("one.ibt", 230, row: (game, frame, _) =>
        {
            var (lap, place) = (frame.PlayerCar.Lap, frame.PlayerCar.LapFraction);
            game.Set("PlayerCarMyIncidentCount", lap > 2 || (lap == 2 && place > 0.5f) ? 4 : 0);
            if (lap == 3 && place is > 0.5f and < 0.7f) game.Set("PlayerTrackSurface", 0);
            if (lap == 4) game.Set("SessionFlags", 0x4000);
            if (lap >= 5) game.Set("FuelLevel", frame.Player.FuelLitres + 12);
            if (lap > 6 || (lap == 6 && place > 0.3f)) game.Set("TrackWetness", 3);
        });
        var marks = (await Run()).Laps.ToDictionary(lap => lap.Lap.Number, lap => lap.Lap.Marks);
        const LapMarks mine = LapMarks.Incident | LapMarks.OffTrack | LapMarks.Neutralised | LapMarks.First | LapMarks.Refuelled | LapMarks.TrackChanged;
        Assert.Equal([0, LapMarks.Incident, LapMarks.OffTrack, LapMarks.Neutralised, LapMarks.First | LapMarks.Refuelled, LapMarks.TrackChanged], Enumerable.Range(1, 6).Select(lap => marks[lap] & mine));
    }

    [Fact]
    public async Task Laps_that_the_game_does_not_count_are_marked()
    {
        Drive("one.ibt", 110, row: (game, frame, _) =>
        {
            // After a cut corner there is no time, or a quick one that is not taken for the best.
            if (frame.PlayerCar.LapsCompleted == 1) game.Set("LapLastLapTime", -1);
            if (frame.PlayerCar.LapsCompleted == 2) game.Set("LapBestLapTime", frame.PlayerCar.LastLap + 1);
        });
        var laps = (await Run()).Laps.Select(lap => lap.Lap).Where(lap => lap.Time > 0).ToArray();
        Assert.Equal([LapMarks.Invalid, LapMarks.Invalid, LapMarks.None], laps.Select(lap => lap.Marks & LapMarks.Invalid));
    }

    [Fact]
    public async Task Reading_ends_when_it_is_no_longer_wanted()
    {
        Drive("one.ibt", 60);
        var session = Assert.Single(await Files.NewestAsync(10, default));
        using var stop = new CancellationTokenSource();
        var rows = 0;
        using var file = IbtFile.Open(session.Files[0], NoCars.Instance)!;
        Assert.Throws<OperationCanceledException>(() => file.Read(["Speed", "no such channel"], (_, values) =>
        {
            Assert.True(values[0] > 0 && double.IsNaN(values[1]));
            if (rows++ == 0) stop.Cancel();
        }, stop.Token));
        Assert.InRange(rows, 1, 500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Files.RunsAsync(session, stop.Token));
    }
}
