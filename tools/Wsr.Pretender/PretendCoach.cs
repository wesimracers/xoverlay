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
    private static readonly DemoTrack Circuit = new("Demo Ring", 1700, new Bend(0.13f, 80, -30), new Bend(0.36f, 90, 75), new Bend(0.55f, 70, -28), new Bend(0.80f, 100, -60));
    private static readonly DemoClass Driver = DemoScript.Gt3 with { CarName = "Lamborghini Temerario GT3", CarPath = Car };
    private readonly TargetBraking[] _brakes = TargetBraking.In(Circuit.LapOf(Driver));
    private readonly TextWriter _log;
    private readonly string _folder;
    private readonly double _leaves;
    private bool _hasNews;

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
        Put(BlapMaker.Write(Slower(mine, 1.012f), Car, @"demo\ring"), Car, "DEM", File);
        Put(BlapMaker.Write(Slower(mine, 1.03f), Car, @"demo\ring"), Car, "Übung für später", "alt", File);
        // A car folder with a space, as some have it.
        Put(BlapMaker.Write(Slower(mine, 0.9f), @"stockcars\toyotacamry2022", @"demo\ring"), "stockcars toyotacamry2022", "DEM", "100001_stockcars toyotacamry2022.blap");
    }

    public static DemoScript Script { get; } = new() { Track = Circuit, Field = [(Driver, 1)], Player = 0, Formation = 5, Noise = 0.001f, FuelAtStart = 0.5f };

    /// <summary>The same way round, but everything takes longer.</summary>
    private static TargetLap Slower(TargetLap lap, float share) =>
        new(lap.Length, [.. lap.Seconds.ToArray().Select(time => time * share)], lap.Throttle.ToArray(), lap.Brake.ToArray(), lap.Gear.ToArray()) { Speed = [.. lap.Speed.Select(speed => speed / share)] };

    private void Put(byte[] content, params string[] place)
    {
        var path = Path.Combine([_folder, .. place]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, content);
    }

    /// <summary>After every step of the race and before the game shows it.</summary>
    /// <param name="before">Laps driven at the row before.</param>
    /// <param name="shown">When the game showed that row, seconds on the clock of Stopwatch. The rows follow each other in equal steps.</param>
    public void Follow(RaceSimulator race, Frame frame, double before, double shown, double step, double passed)
    {
        var now = race.Distance(0);
        foreach (var braking in _brakes)
        {
            var place = Math.Floor(now) + braking.From;
            if (before < place && now >= place) _log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"brakes at {braking.From * Circuit.Length:F1} m, {shown + (step * (place - before) / (now - before)):F4}"));
        }
        if (passed < _leaves || passed > _leaves + Away) return;
        if (!_hasNews)
        {
            _hasNews = true;
            var lap = Circuit.LapOf(Driver);
            Put(BlapMaker.Write(lap, Car, @"demo\ring"), Car, "DEM", "100002_" + Car + ".blap");
            _log.WriteLine($"the driver is out of the car, and a faster lap has come: {Format.LapTime(stackalloc char[16], lap.Time)}");
        }
        frame.Cars[0] = CarSample.Unknown;
        frame.Player.Clear();
    }
}
