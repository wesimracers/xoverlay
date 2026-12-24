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
    /// <summary>A lap of about 45 seconds.</summary>
    private static readonly DemoTrack Park = new("Little Park", 2600, new Bend(0.12f, 100, -95), new Bend(0.3f, 90, 60), new Bend(0.42f, 80, -80), new Bend(0.6f, 140, -160), new Bend(0.82f, 110, -85));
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
        Assert.Equal(live.Keys.Where(key => key.Topic is "track" or "lap-dry" or "fuel").Select(key => key.ToString()).Order(), read.Keys.Where(key => key.Topic is "track" or "lap-dry" or "fuel").Select(key => key.ToString()).Order());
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
        Assert.True(differences.Count == 0, string.Join('\n', differences));

        static float Apart(float one, float two) => MathF.Abs(one - two - MathF.Round(one - two));
        // Not those over the line, where the invented car has a hiccup.
        static IReadOnlyList<(float From, float Until)> Calm(TrackPaceDocument lap, float length) =>
            [.. new TrackPace(new TrackLap(length / lap.Seconds.Length, lap.Seconds, lap.Work), []).Calm.Where(calm => calm.Until - calm.From > 2 && calm.From > 1 && calm.Until < lap.Seconds.Sum() - 1)];
    }

    private static DemoScript Script(int seed = 1) => new() { Track = Park, Field = [(DemoScript.Gtp, 1)], Player = 0, Formation = 2, RaceSeconds = 3600, Noise = 0.002f, Seed = seed };

    private static RaceInfo Facts(RaceSimulator race, string build = "2026.12.16.02") =>
        race.Info with { GameBuild = build, Track = race.Info.Track with { Key = "iracing-900" }, Sessions = [new(0, SessionKind.Practice, "PRACTICE", 3600, -1), new(1, SessionKind.Race, "RACE", 3600, -1)] };

    /// <summary>Drives, writes the file, and lets a race state watch the same laps.</summary>
    private void Write(string name, int laps, IKnowledge live, DateTimeOffset at, string build = "2026.12.16.02", int seed = 1, int session = 0)
    {
        var (race, frame) = (new RaceSimulator(Script(seed)), new Frame());
        var game = new FakeIRacing(1, "Lat", "Lon", "LFodometer") { LapMetres = Park.Length };
        race.Step(1 / 60.0, frame);
        var info = Facts(race, build);
        using var file = new FakeIbt(Path.Combine(_folder, name), game, FakeIRacing.Describe(info, frame, 0, session: session), at);
        var watching = new RaceState(live);
        // He sat in the car for a while: in the first seconds nothing counts.
        var begin = (Session: frame.SessionTime, Seen: frame.PlayerCar.SeenAt);
        for (var early = 8.0; early > 0; early -= 0.1)
        {
            (frame.SessionTime, frame.PlayerCar.SeenAt, frame.Clock) = (begin.Session - early, begin.Seen - early, begin.Session - early);
            watching.Update(frame, info);
        }
        while (race.Distance(0) < laps + 0.4)
        {
            race.Step(1 / 60.0, frame);
            (frame.SessionIndex, frame.Clock) = (session, frame.SessionTime);
            game.Take(frame);
            var (x, y) = race.PointAt(frame.PlayerCar.LapFraction);
            game.Set("Lat", 50 + (y / 111_229));
            game.Set("Lon", 8 + (x / 71_696));
            file.Add();
            watching.Update(frame, info);
        }
        watching.End();
        file.Finish();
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
            Sim = Sim.LeMansUltimate, Version = 1, SessionId = 9, GameBuild = "1.5.0.2", Track = new TrackInfo { Key = track, Name = "Little Park", LengthMetres = Park.Length }, PlayerCar = new PlayerCarInfo { Path = car, Name = car },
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
            (me.SeenAt, me.LapFraction, me.Spot, me.LapsCompleted, me.Lap, me.Tyre) = (time, (float)Math.Clamp(place[tick] / Park.Length, 0, 0.9999999), TrackSpot.OnTrack, done, done + 1, 'M');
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
