using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Games.Lmu;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The app is new, but the driver is not: his old telemetry files know him.</summary>
public sealed class DayOneLearningTests : IDisposable
{
    private static readonly DateTimeOffset Installed = new(2026, 12, 24, 20, 0, 0, TimeSpan.Zero);
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-dayone").FullName;
    private readonly Shelf _shelf = new();
    private DateTimeOffset _now = Installed;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Learning Learner(ITelemetryFiles files, ICarLibrary? cars = null) => new(_folder, _shelf, files, cars ?? NoCars.Instance, RunAtOnce.Instance, new Clock(() => _now));

    // ---- the same as live ----

    [Fact]
    public async Task An_iracing_file_teaches_the_same_as_its_laps_driven_live()
    {
        var live = new Shelf();
        Write("spa.ibt", laps: 7, live, Installed.AddDays(-20));
        var learner = Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance));
        await learner.GoOnAsync(20, default);
        Assert.Equal("1 session, 1 car, 1 track. All of it is read.", learner.State!.Text);
        AssertSame(live, _shelf, Sim.IRacing, "iracing-900", "demogtp", "GTP", laps: 7);
        // The first race in this car here: a number on the first lap, and the corners before he has seen them.
        var race = new RaceState(_shelf);
        var (simulator, frame) = (new RaceSimulator(Script()), new Frame());
        simulator.RunUntil(20, 0.1, frame, _ => race.Update(frame, Facts(simulator)));
        Assert.Equal(0, race.Laps[0].All.Length);
        Assert.True(race.Fuel is { LapsKnown: 0, PerLap: > 1 } && race.Fuel.LapsLeft > 0, $"{race.Fuel.PerLap}");
        Assert.True(race.Track is { Ready: true, Corners.Count: 5 } && race.Track.NextQuiet(2).Seconds >= 2, $"{race.Track.Corners.Count} corners");
    }

    /// <summary>LMU's files do not name the car. The track and the use of the class are known on day one, the rest when the car was on track once.</summary>
    [Fact]
    public async Task An_lmu_file_teaches_the_same_as_its_laps_driven_live()
    {
        const string track = "lmu-little-park", car = "Porsche 911 GT3 R LMGT3";
        _now = new DateTimeOffset(2026, 6, 20, 20, 0, 0, TimeSpan.Zero);     // the recording is from the first of June
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "Telemetry")).FullName, "park.duckdb");
        using (var packed = new GZipStream(typeof(DayOneLearningTests).Assembly.GetManifestResourceStream("LmuPark")!, CompressionMode.Decompress))
        using (var plain = File.Create(path)) packed.CopyTo(plain);
        var live = new Shelf();
        PlayLmu(path, track, car, live);

        var names = new CarNames(_shelf);
        var files = new LmuRecording(() => _folder, names, RunAtOnce.Instance);
        await Learner(files).GoOnAsync(20, default);
        Assert.Null(_shelf.Load(new KnowledgeKey("fuel", Sim.LeMansUltimate, track, car), ResourceJson.Default.UseNote));
        Assert.Equal(1.99f, _shelf.Load(new KnowledgeKey("fuel", Sim.LeMansUltimate, track, "GT3"), ResourceJson.Default.UseNote)!.Dry.PerLap, 0.02f);
        Assert.Equal(5, _shelf.Load(new KnowledgeKey("track", Sim.LeMansUltimate, track), TrackJson.Default.TrackDocument)!.Corners.Count);
        Assert.DoesNotContain(_shelf.Keys, key => key.Topic is "lap-dry" or "best-lap" || key.Car.Contains('#'));

        names.Learn("Test Team 2026 #7:LM", car);
        await Learner(files).GoOnAsync(20, default);
        AssertSame(live, _shelf, Sim.LeMansUltimate, track, car, "GT3", laps: 6);
        Assert.DoesNotContain(_shelf.Keys, key => key.Topic == "best-lap");     // nobody knows with which version it was driven
    }

    private static void AssertSame(Shelf live, Shelf read, Sim sim, string track, string car, string type, int laps)
    {
        foreach (var name in (string[])[car, type])
        {
            var (then, now) = (live.Load(new KnowledgeKey("fuel", sim, track, name), ResourceJson.Default.UseNote)!, read.Load(new KnowledgeKey("fuel", sim, track, name), ResourceJson.Default.UseNote)!);
            Assert.Equal((then.Dry.Laps, laps), (now.Dry.Laps, now.Dry.Laps));
            Assert.Equal(then.Dry.PerLap, now.Dry.PerLap, 0.02f);
            Assert.Equal(then.Dry.Noise, now.Dry.Noise, 0.02f);
        }
        Assert.Equal(Learned(live), Learned(read));
        var pace = new KnowledgeKey("pace", sim, track, type);
        Assert.Equal(live.Load(pace, PaceJson.Default.PaceDocument)!.Lap, read.Load(pace, PaceJson.Default.PaceDocument)!.Lap, 0.1f);
        var (known, other) = (live.Load(new KnowledgeKey("track", sim, track), TrackJson.Default.TrackDocument)!, read.Load(new KnowledgeKey("track", sim, track), TrackJson.Default.TrackDocument)!);
        var differences = new List<string>();
        if (known.Corners.Count != other.Corners.Count) differences.Add($"{known.Corners.Count} corners are {other.Corners.Count}");
        foreach (var (one, two) in known.Corners.Zip(other.Corners))
        {
            const float near = 0.006f;      // of the lap
            // In a long corner of one speed the slowest point can be anywhere.
            if (Apart(one.Apex, two.Apex) > 2 * near || Apart(one.Braking, two.Braking) > near || Apart(one.Exit, two.Exit) > 3 * near || MathF.Abs(one.Degrees - two.Degrees) > 6 || MathF.Abs(one.ApexSpeed - two.ApexSpeed) > 1 || one.Slows != two.Slows)
                differences.Add($"{one}\n  is {two}");
        }
        var points = known.Shape.Count / 2;
        Assert.Equal((800, 800), (known.Shape.Count, other.Shape.Count));
        var farthest = Enumerable.Range(0, points).Max(i => MathF.Sqrt(MathF.Pow(known.Shape[i] - other.Shape[i], 2) + MathF.Pow(known.Shape[points + i] - other.Shape[points + i], 2)));
        if (farthest > 12) differences.Add($"the map is off by {farthest:F1} m");
        var (lap, again) = (live.Load(new KnowledgeKey("lap-dry", sim, track, car), TrackJson.Default.TrackPaceDocument)!, read.Load(new KnowledgeKey("lap-dry", sim, track, car), TrackJson.Default.TrackPaceDocument)!);
        if (MathF.Abs(lap.Seconds.Sum() - again.Seconds.Sum()) > 0.05f) differences.Add($"a lap of {lap.Seconds.Sum()} s is one of {again.Seconds.Sum()}");
        var (calm, calmAgain) = (Calm(lap, known.Length), Calm(again, known.Length));
        if (calm.Count != calmAgain.Count || calm.Zip(calmAgain).Any(pair => MathF.Abs(pair.First.From - pair.Second.From) > 0.6f || MathF.Abs(pair.First.Until - pair.Second.Until) > 0.6f))
            differences.Add($"quiet {string.Join(' ', calm)}\n  is {string.Join(' ', calmAgain)}");
        // His best lap with everything of it, to drive against on the first evening.
        var (best, bestAgain) = (Best(live), Best(read));
        Assert.Equal(best.Time, bestAgain.Time, 0.02f);
        for (var place = 0.005f; place < 1; place += 0.01f)
            if (MathF.Abs(best.SecondsAt(place) - bestAgain.SecondsAt(place)) > 0.05f || MathF.Abs(best.SpeedAt(place) - bestAgain.SpeedAt(place)) > 1) differences.Add($"at {place} {best.SpeedAt(place)} m/s after {best.SecondsAt(place)} s is {bestAgain.SpeedAt(place)} after {bestAgain.SecondsAt(place)}");
        Assert.True(differences.Count == 0, string.Join('\n', differences));

        TargetLap Best(Shelf shelf) => shelf.Load(OwnLapDocument.KeyOf(sim, track, car), TargetJson.Default.OwnLapDocument)!.Unpack()!;
        static IEnumerable<string> Learned(Shelf shelf) => shelf.Keys.Where(key => key.Topic is "track" or "lap-dry" or "pace" or "fuel").Select(key => key.ToString()).Order();
        static float Apart(float one, float two) => MathF.Abs(one - two - MathF.Round(one - two));
        // Not those over the line, where the invented car has a hiccup.
        static IReadOnlyList<(float From, float Until)> Calm(TrackPaceDocument lap, float length) =>
            [.. new TrackPace(new TrackLap(length / lap.Seconds.Length, lap.Seconds, lap.Work), []).Calm.Where(calm => calm.Until - calm.From > 2 && calm.From > 1 && calm.Until < lap.Seconds.Sum() - 1)];
    }

    // ---- his best lap, to drive against ----

    private static TargetLap Lap(float seconds)
    {
        var lap = BlapMaker.Lap();
        return new TargetLap(lap.Length, [.. lap.Seconds.ToArray().Select(time => time * seconds / lap.Time)], lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()) { Speed = new float[lap.Steps + 1] };
    }

    /// <summary>Within one season the fastest one, else the one of the newer season. LMU's recordings do not tell the version: young ones count as today's.</summary>
    [Theory]
    [InlineData(Sim.IRacing, "", 0, "2026.12.16.02 101", 10, 101)]
    [InlineData(Sim.IRacing, "2026.12.16.02", 100, "2026.12.20.01 99.5", 1, 99.5)]
    [InlineData(Sim.IRacing, "2026.12.16.02", 100, "2026.12.20.01 100.5", 1, 100)]
    [InlineData(Sim.IRacing, "2026.12.16.02", 100, "2026.09.14.02 99", 60, 100)]
    [InlineData(Sim.IRacing, "2026.09.14.02", 99, "2026.12.16.02 100", 1, 100)]
    [InlineData(Sim.IRacing, "", 0, "2026.09.14.02 99", 60, 99)]
    [InlineData(Sim.LeMansUltimate, "", 0, " 101", 60, 101)]
    [InlineData(Sim.LeMansUltimate, "", 0, " 101", 200, 0)]
    [InlineData(Sim.LeMansUltimate, "1.5.0.2", 100, " 99", 60, 99)]
    [InlineData(Sim.LeMansUltimate, "1.5.0.2", 100, " 101", 60, 100)]
    public void Of_all_his_laps_the_best_one_is_kept(Sim sim, string known, float before, string old, int days, float best)
    {
        var key = OwnLapDocument.KeyOf(sim, "spa", "gt3");
        if (before > 0) _shelf.Save(key, OwnLapDocument.Pack(Lap(before)) with { GameBuild = known }, TargetJson.Default.OwnLapDocument);
        var (build, seconds) = (old.Split(' ')[0], float.Parse(old.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture));
        var record = new LapRecord(4, seconds, LapMarks.None, 500, 'D', 1, 4, 4, 2, 80, float.NaN, 30, 0);
        var run = new RecordedRun(Installed.AddDays(-days), SessionKind.Practice, build, new TrackInfo { Key = "spa", LengthMetres = 5000 }, new PlayerCarInfo { Path = "gt3" }, 0, [new RunLap(record, [])]) { Best = Lap(seconds) };
        new LearningDrive(_shelf, NoCars.Instance, sim, 200, "2026.12.24", Installed).Teach([(run, 1)], default);
        Assert.Equal(best, _shelf.Load(key, TargetJson.Default.OwnLapDocument)?.Unpack()!.Time ?? 0, 0.001f);
    }

    [Fact]
    public async Task What_a_friend_has_sent_teaches_nothing_about_the_driver()
    {
        for (var day = 1; day <= 2; day++) OldDrive.Write(Path.Combine(_folder, $"mine {day}.ibt"), laps: 1, Installed.AddDays(-day));
        OldDrive.Write(Path.Combine(_folder, "from a friend.ibt"), laps: 1, Installed.AddDays(-3), driver: 2000);
        var files = new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance);
        Assert.Equal(["mine 1.ibt", "mine 2.ibt"], (await files.HeadsAsync(default)).Select(head => Path.GetFileName(head.File)));
        Assert.Empty(await new IbtFiles(Path.Combine(_folder, "nothing here"), NoCars.Instance, RunAtOnce.Instance).HeadsAsync(default));
    }

    // ---- which files, how many, and when ----

    [Fact]
    public async Task The_newest_three_drives_that_are_worth_it_count_and_those_he_drove_last_come_first()
    {
        var files = new Files();
        files.Add("Spa", "gt3", days: 40, laps: 9);
        files.Add("Spa", "gt3", days: 30, laps: 9);
        files.Add("Spa", "gt3", days: 20, laps: 0);        // to the pits and back
        files.Add("Spa", "gt3", days: 10, laps: 9);
        files.Add("Spa", "gt3", days: 9, laps: 9);
        files.Add("Monza", "gt3", days: 3, laps: 9);
        files.Add("Monza", "gtp", days: 90, laps: 9);
        files.Add("Monza", "gt3", days: -2, laps: 9);      // since the app is there it learns while he drives
        var (learner, driven) = (Learner(files), new List<string>());
        learner.Driven = (_, run, _) => driven.Add($"{run.Track.Name} {run.Car.Path} {(Installed - run.At).TotalDays}");
        await learner.GoOnAsync(200, default);
        Assert.Equal(["Monza 3", "Spa 9", "Spa 10", "Spa 20", "Spa 30", "Monza 90"], files.Read);
        Assert.Equal(["Monza gt3 3", "Spa gt3 30", "Spa gt3 10", "Spa gt3 9", "Monza gtp 90"], driven);     // the oldest teaches first
        Assert.Equal("7 sessions, 2 cars, 2 tracks. All of it is read.", learner.State!.Text);

        // The next start of the app has nothing to do, and a new drive is no old one.
        files.Read.Clear();
        await Learner(files).GoOnAsync(200, default);
        Assert.Empty(files.Read);
    }

    /// <summary>Whoever tries setups goes out for two laps and comes in again. On the track they are one session, and here too; on their own such drives would say nothing.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Short_drives_teach_together(bool oneSession)
    {
        for (var i = 0; i < 4; i++) Write($"try{i}.ibt", laps: 2, new Shelf(), oneSession ? Installed.AddDays(-9).AddSeconds(i * 20) : Installed.AddDays(-9 + i), seed: i + 1);
        var learner = Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance));
        await learner.GoOnAsync(20, default);
        Assert.Equal($"{(oneSession ? "1 session" : "4 sessions")}, 1 car, 1 track. All of it is read.", learner.State!.Text);
        // A session of two laps teaches no use of fuel, on the track neither.
        Assert.Equal(oneSession, _shelf.Load(new KnowledgeKey("fuel", Sim.IRacing, "iracing-900", "demogtp"), ResourceJson.Default.UseNote) is { Dry.Laps: >= 4 });
        var track = _shelf.Load(new KnowledgeKey("track", Sim.IRacing, "iracing-900"), TrackJson.Default.TrackDocument)!;
        Assert.Equal((5, 800), (track.Corners.Count, track.Shape.Count));
        Assert.True(track.Laps >= 2, $"{track.Laps} laps");
        Assert.InRange(_shelf.Load(new KnowledgeKey("lap-dry", Sim.IRacing, "iracing-900", "demogtp"), TrackJson.Default.TrackPaceDocument)!.Seconds.Sum(), 40, 50);
        // Every file counts its metres from another point: the map has no step at the line.
        var points = track.Shape.Count / 2;
        var steps = Enumerable.Range(0, points).Select(i => MathF.Sqrt(MathF.Pow(track.Shape[(i + 1) % points] - track.Shape[i], 2) + MathF.Pow(track.Shape[points + ((i + 1) % points)] - track.Shape[points + i], 2))).ToList();
        Assert.InRange(steps.Max(), 0, 2.5f * steps.Average());
    }

    [Fact]
    public async Task Two_gigabytes_are_enough_for_one_evening()
    {
        var files = new Files();
        for (var i = 0; i < 5; i++) files.Add($"Track {i}", "gt3", days: 1 + i, laps: 9, bytes: 900L << 20);
        files.Add("Track 9", "gt3", days: 50, laps: 9, bytes: 3L << 30);       // nobody drives so long
        var learner = Learner(files);
        await learner.GoOnAsync(200, default);
        Assert.Equal(2, files.Read.Count);
        Assert.Equal("6 sessions, 1 car, 6 tracks. 33 % is read, that is enough for today.", learner.State!.Text);
        await learner.GoOnAsync(200, default);
        _now += TimeSpan.FromHours(6);      // two in the morning is still the same evening
        await Learner(files).GoOnAsync(200, default);
        Assert.Equal(2, files.Read.Count);
        _now += TimeSpan.FromHours(16);
        learner = Learner(files);
        await learner.GoOnAsync(200, default);
        Assert.Equal(4, files.Read.Count);
        _now += TimeSpan.FromHours(24);
        await learner.GoOnAsync(200, default);
        Assert.Equal((5, true), (files.Read.Count, learner.State!.IsDone));
    }

    /// <summary>What he did with this app counts more than what is in old files.</summary>
    [Fact]
    public async Task What_the_app_has_learned_itself_stays()
    {
        var key = new KnowledgeKey("fuel", Sim.IRacing, "spa", "gt3");
        _shelf.Save(key, new UseNote { Dry = new LapUse(3.3f, 0.1f, 12), GameBuild = "2026.12.16.02" }, ResourceJson.Default.UseNote);
        var files = new Files();
        files.Add("Spa", "gt3", days: 5, laps: 9);
        files.Add("Spa", "gt4", days: 6, laps: 9);
        await Learner(files).GoOnAsync(200, default);
        Assert.Equal((3.3f, 12), (_shelf.Load(key, ResourceJson.Default.UseNote)!.Dry.PerLap, _shelf.Load(key, ResourceJson.Default.UseNote)!.Dry.Laps));
        Assert.Equal(2f, _shelf.Load(key with { Car = "gt4" }, ResourceJson.Default.UseNote)!.Dry.PerLap, 0.01f);
    }

    /// <summary>With an older version of the game a number is only a hint, and after new tyres or another suspension it is worth nothing.</summary>
    [Fact]
    public async Task Of_a_car_that_was_changed_since_only_the_map_is_used()
    {
        Write("old.ibt", laps: 4, new Shelf(), Installed.AddDays(-150), build: "2026.07.20.01");
        await Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance), new SomeCars(new CarFacts { Paths = ["demogtp"], RebuiltIn = "2026.09" })).GoOnAsync(20, default);
        Assert.Equal([new KnowledgeKey("track", Sim.IRacing, "iracing-900")], _shelf.Keys);

        File.Delete(Path.Combine(_folder, "old-telemetry.txt"));
        await Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance), new SomeCars(new CarFacts { Paths = ["demogtp"], RebuiltIn = "2026.06" })).GoOnAsync(20, default);
        Assert.Contains(_shelf.Keys, key => key is { Topic: "lap-dry", Car: "demogtp" });
        Assert.DoesNotContain(_shelf.Keys, key => key.Topic == "best-lap");     // no measure for today
        var race = new RaceState(_shelf);
        var (simulator, frame) = (new RaceSimulator(Script()), new Frame());
        simulator.RunUntil(20, 0.1, frame, _ => race.Update(frame, Facts(simulator)));
        Assert.True(race.Fuel is { LapsKnown: 0, PerLap: > 1 });
    }

    [Fact]
    public async Task A_broken_file_is_left_out_with_one_line()
    {
        Write("good.ibt", laps: 4, new Shelf(), Installed.AddDays(-3));
        var bytes = File.ReadAllBytes(Path.Combine(_folder, "good.ibt"));
        File.WriteAllBytes(Path.Combine(_folder, "cut.ibt"), bytes[..100]);
        var (said, thread) = (new List<string>(), Environment.CurrentManagedThreadId);
        void Hear(string line)
        {
            // Other tests break their own files at the same time.
            if (line.Contains("telemetry file", StringComparison.Ordinal) && Environment.CurrentManagedThreadId == thread) said.Add(line);
        }
        Log.Written += Hear;
        var learner = Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance));
        await learner.GoOnAsync(20, default);
        Log.Written -= Hear;
        Assert.Single(said);
        Assert.Equal("1 session, 1 car, 1 track. All of it is read.", learner.State!.Text);
        Assert.Contains(_shelf.Keys, key => key is { Topic: "fuel", Car: "demogtp" });
    }

    /// <summary>A file that breaks our own code must not keep the others from being read, now or tomorrow.</summary>
    [Fact]
    public async Task A_file_that_nobody_understands_is_not_tried_again_and_again()
    {
        var files = new Files();
        files.Add("Spa", "gt3", days: 5, laps: 9);
        files.Add("Monza", "gt3", days: 6, laps: 9);
        files.Harmful = "Spa";
        await Learner(files).GoOnAsync(200, default);
        Assert.Equal(["Spa 5", "Monza 6"], files.Read);
        files.Read.Clear();
        await Learner(files).GoOnAsync(200, default);
        Assert.Empty(files.Read);
        Assert.Contains(_shelf.Keys, key => key.Track == "monza");
    }

    /// <summary>He starts the game while a file is being read: within a second the disk and the processor are his. Later it goes on.</summary>
    [Fact]
    public async Task A_game_that_starts_stops_the_work_within_a_second()
    {
        for (var i = 0; i < 3; i++) Write($"{i}.ibt", laps: 3, NoKnowledge.Instance, Installed.AddDays(-3 - i), seed: i);
        using var worker = new OwnThread();
        var files = new IbtFiles(_folder, NoCars.Instance, worker);
        var learner = new Learning(_folder, _shelf, files, NoCars.Instance, worker, new Clock(() => _now));
        foreach (var wait in (int[])[5, 60, 200])
        {
            using var stop = new CancellationTokenSource();
            var work = learner.GoOnAsync(20, stop.Token);
            Thread.Sleep(wait);
            stop.Cancel();
            var stopped = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                await work;
            }
            catch (OperationCanceledException)
            {
            }
            Assert.True(stopped.Elapsed.TotalSeconds < 1, $"It took {stopped.Elapsed.TotalSeconds:F1} s.");
        }
        await learner.GoOnAsync(20, default);
        Assert.True(learner.State!.IsDone);
        Assert.Contains(_shelf.Keys, key => key is { Topic: "fuel", Car: "demogtp" });
    }

    [Fact]
    public async Task Races_teach_too_but_are_no_test_of_a_setup()
    {
        Write("race.ibt", laps: 5, new Shelf(), Installed.AddDays(-3), session: 1);
        var learner = Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance));
        learner.Driven = (_, _, _) => Assert.Fail("A race is no test.");
        await learner.GoOnAsync(20, default);
        Assert.Contains(_shelf.Keys, key => key is { Topic: "fuel", Car: "demogtp" });
        Assert.Contains(_shelf.Keys, key => key.Topic == "track");
    }

    /// <summary>In qualifying the tanks are empty: that says little about the pace of a race, and nothing when that is known.</summary>
    [Fact]
    public async Task A_drive_in_qualifying_counts_for_the_pace_as_little_as_live()
    {
        var (live, pace) = (new Shelf(), new KnowledgeKey("pace", Sim.IRacing, "iracing-900", "GTP"));
        Write("quali.ibt", laps: 5, live, Installed.AddDays(-3), session: 2);
        await Learner(new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance)).GoOnAsync(20, default);
        Assert.Equal(live.Load(pace, PaceJson.Default.PaceDocument)!.Lap, _shelf.Load(pace, PaceJson.Default.PaceDocument)!.Lap, 0.1f);
    }

    /// <summary>He has compared two setups on one evening, long before he had this app. Where they come from only he can say.</summary>
    [Fact]
    public async Task Old_drives_are_runs_in_the_setup_lab_and_the_setups_wait_on_the_shelf()
    {
        var files = new Files();
        var (one, other) = (SetupStage.Gt3("baseline"), SetupStage.Gt3("race_v3", 1, ("Chassis/Rear/ArbBlades", "5")));
        files.Add("Spa", "demogt3", days: 9, laps: 9, setup: one, began: 1_800_000_100);
        files.Add("Spa", "demogt3", days: 8.98, laps: 8, setup: other, began: 1_800_000_101.5);
        files.Add("Spa", "demogt3", days: 2, laps: 9, setup: one, began: 1_800_090_000);
        var lab = new SetupLab(_shelf, NoCars.Instance, RunAtOnce.Instance);
        var learner = Learner(files);
        learner.Driven = (sim, run, test) => lab.Learn(sim, run.Car.Path, run.Track.Key, test, run.Setup);
        await learner.GoOnAsync(200, default);
        var runs = new RunBook(_shelf, Sim.IRacing, "spa", "demogt3").Runs;
        Assert.Equal([("baseline#1", 9, 1_800_000_100L), ("race_v3#1", 8, 1_800_000_100L), ("baseline#1", 9, 1_800_090_000L)], runs.Select(run => (run.Setup, run.Laps.Count, run.Session)));
        Assert.Equal((runs[0].Print, true), (runs[2].Print, runs[0].Print != runs[1].Print && runs[0].Print != 0));
        var shelf = new SetupShelf(_shelf, NoCars.Instance);
        Assert.Equal([("baseline", 18, SetupOrigin.Unknown), ("race_v3", 8, SetupOrigin.Unknown)], shelf.Of(Sim.IRacing, "demogt3").Select(setup => (setup.Name, setup.Laps, setup.Told)).Order());
        Assert.Null(lab.Shelf.ChangesForAi(one, other));

        // Read once more, nothing is there twice.
        learner.Forget();
        await learner.GoOnAsync(200, default);
        Assert.Equal(3, new RunBook(_shelf, Sim.IRacing, "spa", "demogt3").Runs.Count);
        Assert.Equal(18, new SetupShelf(_shelf, NoCars.Instance).Of(Sim.IRacing, "demogt3").Single(setup => setup.Name == "baseline").Laps);
    }

    /// <summary>Telemetry files that exist only as heads and as invented laps.</summary>
    private sealed class Files : ITelemetryFiles
    {
        private readonly Dictionary<string, (TelemetryHead Head, int Laps, SetupSheet? Setup)> _files = [];

        public List<string> Read { get; } = [];
        public string Harmful { get; set; } = "";

        /// <param name="began">When the session began, as its file says.</param>
        public void Add(string track, string car, double days, int laps, long bytes = 1000, SetupSheet? setup = null, double began = double.NaN)
        {
            var at = Installed.AddDays(-days);
            var head = new TelemetryHead(Sim.IRacing, at, double.IsNaN(began) ? at.AddMinutes(-5) : DateTimeOffset.UnixEpoch.AddSeconds(began), track, car, true, $"{track} {days}", bytes);
            _files[head.File] = (head, laps, setup);
        }

        public Task<IReadOnlyList<TelemetryHead>> HeadsAsync(CancellationToken stop) => Task.FromResult<IReadOnlyList<TelemetryHead>>([.. _files.Values.Select(file => file.Head).OrderByDescending(head => head.At)]);

        public Task<IReadOnlyList<RecordedRun>> RunsAsync(RecordedSession session, CancellationToken stop)
        {
            var (head, laps, setup) = _files[Assert.Single(session.Files)];
            Read.Add(head.File);
            if (head.Track == Harmful) throw new InvalidOperationException("Nobody thought of this.");
            var driven = Enumerable.Range(1, laps).Select(lap => new RunLap(new LapRecord(lap, 100, LapMarks.None, lap * 100, 'D', 1, (short)lap, (short)lap, 2, 90 - (2 * lap), float.NaN, 30, 0), [])).ToList();
            return Task.FromResult<IReadOnlyList<RecordedRun>>([new RecordedRun(head.At, SessionKind.Practice, "2026.12.16.02", new TrackInfo { Key = head.Track.ToLowerInvariant(), Name = head.Track, LengthMetres = 5000 }, new PlayerCarInfo { Path = head.Car }, setup is null ? 0 : SetupReader.PrintOf(setup), driven) { Setup = setup }]);
        }

        public Task<IReadOnlyList<RecordedSession>> NewestAsync(int files, CancellationToken stop) => throw new NotSupportedException();

        public Task<IReadOnlyList<RecordedLap>> LapsAsync(RecordedSession session, CancellationToken stop) => throw new NotSupportedException();
    }

    /// <summary>As in the app: one job after the other on a thread that nobody waits for.</summary>
    private sealed class OwnThread : IWorker, IDisposable
    {
        private readonly System.Collections.Concurrent.BlockingCollection<Action> _jobs = [];

        public OwnThread() => new Thread(() =>
        {
            foreach (var job in _jobs.GetConsumingEnumerable()) job();
        }) { IsBackground = true, Priority = ThreadPriority.Lowest }.Start();

        public void Run(Action job) => _jobs.Add(job);

        public void Dispose() => _jobs.CompleteAdding();
    }

    private static DemoScript Script() => OldDrive.Script(1);

    private static RaceInfo Facts(RaceSimulator race) => OldDrive.Facts(race);

    /// <summary>Drives, writes the file, and lets a race state watch the same laps.</summary>
    private void Write(string name, int laps, IKnowledge live, DateTimeOffset at, string build = "2026.12.16.02", int seed = 1, int session = 0)
    {
        var watching = new RaceState(live);
        OldDrive.Write(Path.Combine(_folder, name), laps, at, build, seed, session, watching.Update);
        watching.End();
    }

    /// <summary>What the running game would have shown on that drive.</summary>
    private static void PlayLmu(string path, string track, string car, IKnowledge live)
    {
        using var drive = DriveFile.Open(path)!;
        var (race, frame) = (new RaceState(live), new Frame());
        var (place, speed, throttle, brake, steering, push, north, east) = (drive.Find("Lap Dist")!, drive.Find("Ground Speed")!, drive.Find("Throttle Pos Unfiltered")!, drive.Find("Brake Pos Unfiltered")!,
            drive.Find("Steering Pos")!, drive.Find("G Force Long")!, drive.Find("GPS Latitude")!, drive.Find("GPS Longitude")!);
        var (fuel, turning, heading, laps, times, pits) = (drive.Find("Fuel Level")!, drive.Find("Test Turning")!, drive.Find("Test Heading")!, drive.Changes("Lap"), drive.Changes("Lap Time"), drive.Changes("In Pits"));
        var info = new RaceInfo
        {
            Sim = Sim.LeMansUltimate, Version = 1, SessionId = 9, GameBuild = "1.5.0.2", Track = new TrackInfo { Key = track, Name = "Little Park", LengthMetres = OldDrive.Park.Length }, PlayerCar = new PlayerCarInfo { Path = car, Name = car },
            Sessions = [new(0, SessionKind.Practice, "Practice", 7200, -1)], Drivers = [new DriverEntry { CarIndex = 0, EntryId = 1, ClassId = 1, ClassName = "GT3", CarPath = car }],
        };
        // Its distance comes ten times a second.
        for (var tick = 0L; tick < drive.Ticks; tick += 2)
        {
            var time = drive.Time(tick);
            frame.Clear();
            (frame.Sim, frame.SessionId, frame.SessionIndex, frame.Phase, frame.PlayerIndex, frame.CarCount, frame.SessionTime, frame.Clock) = (Sim.LeMansUltimate, 9, 0, SessionPhase.Racing, 0, 1, time, time);
            ref var me = ref frame.Cars[0];
            var (player, done) = (frame.Player, (int)laps.Last(change => change.At <= time).Value);
            (me.SeenAt, me.LapFraction, me.Spot, me.LapsCompleted, me.Lap, me.Tyre) = (time, (float)Math.Clamp(place[tick] / OldDrive.Park.Length, 0, 0.9999999), TrackSpot.OnTrack, done, done + 1, 'M');
            me.LastLap = times.Last(change => change.At <= time).Value is > 0 and var last ? (float)last : float.NaN;
            me.OnPitRoad = pits.Last(change => change.At <= time).Value > 0;
            (me.X, me.Z, me.Speed) = ((float)(east[tick] * 55_660), (float)((north[tick] - 60) * 111_320), (float)(speed[tick] / 3.6));
            (player.Driving, player.Speed, player.ForwardSpeed, player.Throttle, player.Brake, player.Steering) = (true, me.Speed, me.Speed, (float)throttle[tick] / 100, (float)brake[tick] / 100, (float)(-steering[tick] / 100 * double.DegreesToRadians(270)));
            (player.LatAccel, player.YawRate, player.Heading, player.FuelLitres) = ((float)push[tick] * 9.81f, (float)turning[tick], (float)heading[tick], (float)fuel[tick]);
            frame.Weather = WeatherSample.Unknown with { Wetness = 1 };
            race.Update(frame, info);
        }
        race.End();
    }

    private sealed class Shelf : IKnowledge
    {
        private readonly Dictionary<KnowledgeKey, string> _kept = [];

        public IEnumerable<KnowledgeKey> Keys => _kept.Keys;

        public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept.TryGetValue(key, out var json) ? JsonSerializer.Deserialize(json, type) : null;

        public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _kept[key] = JsonSerializer.Serialize(document, type);
    }

    private sealed class Clock(Func<DateTimeOffset> now) : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => now();
    }
}
