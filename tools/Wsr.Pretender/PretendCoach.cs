using System.Diagnostics;
using System.Globalization;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Pretender;

/// <summary>
/// An evening alone on a small circuit against a lap of a coach. It fills a Documents folder the way it looks on the PC of a
/// driver who buys setups with lap files: folders with short names that do not always tell the truth. And it writes down when
/// the car is at every braking point of that lap, on the clock that all programs of a PC share.
/// </summary>
internal sealed class PretendCoach
{
    private const string Car = "lamborghinitemerariogt3", File = "100001_" + Car + ".blap";
    private const double Away = 10;
    /// <summary>A lap takes half a minute: enough of them fit into a trial.</summary>
    private static readonly DemoTrack Circuit = new("Demo Ring", 1250, new Bend(0.20f, 80, -30), new Bend(0.52f, 90, 60), new Bend(0.82f, 70, -28));
    private static readonly DemoClass Driver = DemoScript.Gt3 with { CarName = "Lamborghini Temerario GT3", CarPath = Car };
    private readonly TargetBraking[] _brakes = TargetBraking.In(Circuit.LapOf(Driver));
    private readonly TextWriter _log;
    private readonly string _folder;
    private readonly double _leaves;
    private bool _hasNews;
    /// <summary>The row before: laps driven, and when it was shown.</summary>
    private (double Laps, double At) _shown;

    /// <param name="documents">Where the folder "iRacing" goes.</param>
    /// <param name="leaves">Second at which a faster lap arrives and the driver gets out for a moment.</param>
    public PretendCoach(string documents, double leaves, TextWriter log)
    {
        (_folder, _leaves, _log) = (Path.Combine(documents, "iRacing", "setups"), leaves, log);
        var (mine, elsewhere) = (Circuit.LapOf(Driver), DemoTrack.Default.LapOf(Driver));
        // His own code for Monza, and in it a lap that is from somewhere else.
        foreach (var name in (string[])["E_261215_F66_CLEAR_H50_N5", "Q_261215_F66_CLEAR_H50_N5", "R_261215_F66_CLEAR_H50_N5", "EW_261215_F66_CLEAR_H50_N5", "QW_261215_F66_CLEAR_H50_N5", "RW_261215_F66_CLEAR_H50_N5", "E_261215_R1_FULL_SAFE", "Q_261215_R1_FULL_SAFE", "R_261215_R1_FULL_SAFE"])
            foreach (var code in (string[])["MON", "DEM"]) Put([0], Car, code, name + ".sto");
        Put(BlapMaker.Write(elsewhere, Car, @"roadamerica\full"), Car, "MON", File);
        Put(BlapMaker.Write(In(mine, 0.99f), Car, @"demo\ring"), Car, "DEM", File);
        Put(BlapMaker.Write(In(mine, 1.03f), Car, @"demo\ring"), Car, "Übung für später", "alt", File);
        // A car folder with a space, as some have it.
        Put(BlapMaker.Write(In(mine, 0.9f), @"stockcars\toyotacamry2022", @"demo\ring"), "stockcars toyotacamry2022", "DEM", "100001_stockcars toyotacamry2022.blap");
    }

    public static DemoScript Script { get; } = new() { Track = Circuit, Field = [(Driver, 1)], Player = 0, Formation = 5, Noise = 0.001f, FuelAtStart = 0.5f };

    /// <summary>The same way round with the same feet, in this share of the time. A coach is faster than the driver, or the app would take the driver's own best lap.</summary>
    private static TargetLap In(TargetLap lap, float share) =>
        new(lap.Length, [.. lap.Seconds.ToArray().Select(time => time * share)], lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()) { Speed = [.. lap.Speed.Select(speed => speed / share)] };

    private void Put(byte[] content, params string[] place)
    {
        var path = Path.Combine([_folder, .. place]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, content);
    }

    /// <summary>After every step of the race, just before the game shows it.</summary>
    public void Follow(RaceSimulator race, Frame frame, double passed)
    {
        // Between two rows it is where a line from one to the other says. If this PC was busy, everybody saw them late.
        var (before, now) = (_shown, (Laps: race.Distance(0), At: Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency));
        _shown = now;
        foreach (var braking in _brakes)
        {
            var place = Math.Floor(now.Laps) + braking.From;
            if (before.Laps < place && now.Laps >= place) _log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"brakes at {braking.From * Circuit.Length:F1} m, {before.At + ((now.At - before.At) * (place - before.Laps) / (now.Laps - before.Laps)):F4}"));
        }
        if (passed < _leaves || passed > _leaves + Away) return;
        if (!_hasNews)
        {
            _hasNews = true;
            var lap = In(Circuit.LapOf(Driver), 0.98f);
            Put(BlapMaker.Write(lap, Car, @"demo\ring"), Car, "DEM", "100002_" + Car + ".blap");
            _log.WriteLine($"the driver is out of the car, and a faster lap has come: {Format.LapTime(stackalloc char[16], lap.Time)}");
        }
        frame.Cars[0] = CarSample.Unknown;
        frame.Player.Clear();
    }
}
