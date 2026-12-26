using Wsr.Core.Demo;
using Wsr.Core.Model;

namespace Wsr.Tests;

/// <summary>A practice from before the app was there: an invented drive, written into a telemetry file as iRacing does it.</summary>
internal static class OldDrive
{
    /// <summary>A lap of about 45 seconds.</summary>
    public static readonly DemoTrack Park = new("Little Park", 2600, new Bend(0.12f, 100, -95), new Bend(0.3f, 90, 60), new Bend(0.42f, 80, -80), new Bend(0.6f, 140, -160), new Bend(0.82f, 110, -85));

    public static DemoScript Script(int seed) => new() { Track = Park, Field = [(DemoScript.Gtp, 1)], Player = 0, Formation = 2, RaceSeconds = 3600, Noise = 0.002f, Seed = seed };

    public static RaceInfo Facts(RaceSimulator race, string build = "2026.12.16.02") =>
        race.Info with { GameBuild = build, Track = race.Info.Track with { Key = "iracing-900" }, Sessions = [new(0, SessionKind.Practice, "PRACTICE", 3600, -1), new(1, SessionKind.Race, "RACE", 3600, -1), new(2, SessionKind.Qualifying, "QUALIFY", 3600, -1)] };

    /// <param name="watch">Somebody who sits beside him and sees the running game.</param>
    /// <param name="driver">His number at iRacing.</param>
    public static void Write(string path, int laps, DateTimeOffset at, string build = "2026.12.16.02", int seed = 1, int session = 0, Action<Frame, RaceInfo>? watch = null, long driver = 1000)
    {
        var (race, frame) = (new RaceSimulator(Script(seed)), new Frame());
        var game = new FakeIRacing(1, "Lat", "Lon", "LFodometer") { LapMetres = Park.Length };
        race.Step(1 / 60.0, frame);
        var info = Facts(race, build);
        info = info with { Drivers = [.. info.Drivers.OfType<DriverEntry>().Select(entry => entry with { DriverId = driver + entry.CarIndex })] };
        using var file = new FakeIbt(path, game, FakeIRacing.Describe(info, frame, 0, session: session).Replace("2026.12.16.02", build, StringComparison.Ordinal), at);
        // He sat in the car for a while: in the first seconds nothing counts.
        var begin = (Session: frame.SessionTime, Seen: frame.PlayerCar.SeenAt);
        for (var early = 8.0; early > 0; early -= 0.1)
        {
            (frame.SessionTime, frame.PlayerCar.SeenAt, frame.Clock) = (begin.Session - early, begin.Seen - early, begin.Session - early);
            watch?.Invoke(frame, info);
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
            watch?.Invoke(frame, info);
        }
        file.Finish();
        File.SetLastWriteTimeUtc(path, at.UtcDateTime);
    }
}
