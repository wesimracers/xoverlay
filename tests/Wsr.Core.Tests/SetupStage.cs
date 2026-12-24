using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;

namespace Wsr.Core.Tests;

/// <summary>Home-made setups and test evenings with a known truth.</summary>
internal static class SetupStage
{
    /// <summary>A GT3 car as iRacing writes it: the ride height is a setting, because the car shows a bump rubber gap.</summary>
    public static SetupSheet Gt3(string name = "race", int count = 1, params (string Path, string Text)[] changes) => Sheet("demogt3", name, count, new()
    {
        ["TiresAero/TireType/TireType"] = "Dry", ["TiresAero/LeftFront/StartingPressure"] = "138 kPa", ["TiresAero/LeftFront/LastHotPressure"] = "165 kPa", ["TiresAero/RightFront/StartingPressure"] = "138 kPa",
        ["TiresAero/AeroBalanceCalc/FrontRhAtSpeed"] = "35.0 mm", ["TiresAero/AeroBalanceCalc/RearWingAngle"] = "7 degrees", ["TiresAero/AeroBalanceCalc/FrontDownforce"] = "38.92%",
        ["Chassis/FrontBrakes/ArbBlades"] = "4", ["Chassis/FrontBrakes/TotalToeIn"] = "-1.2 mm", ["Chassis/FrontBrakes/FrontMasterCyl"] = "20.6 mm", ["Chassis/FrontBrakes/BrakePads"] = "Medium", ["Chassis/FrontBrakes/CenterFrontSplitterHeight"] = "52.1 mm",
        ["Chassis/LeftFront/CornerWeight"] = "3421 N", ["Chassis/LeftFront/RideHeight"] = "50.0 mm", ["Chassis/LeftFront/BumpRubberGap"] = "15 mm", ["Chassis/LeftFront/SpringRate"] = "230 N/mm", ["Chassis/LeftFront/Camber"] = "-3.5 deg",
        ["Chassis/RightFront/CornerWeight"] = "3421 N", ["Chassis/RightFront/RideHeight"] = "50.0 mm", ["Chassis/RightFront/BumpRubberGap"] = "15 mm", ["Chassis/RightFront/SpringRate"] = "230 N/mm", ["Chassis/RightFront/Camber"] = "-3.5 deg",
        ["Chassis/LeftRear/CornerWeight"] = "3902 N", ["Chassis/LeftRear/RideHeight"] = "66.0 mm", ["Chassis/LeftRear/BumpRubberGap"] = "20 mm", ["Chassis/LeftRear/SpringRate"] = "200 N/mm", ["Chassis/LeftRear/Camber"] = "-2.8 deg", ["Chassis/LeftRear/ToeIn"] = "+0.8 mm",
        ["Chassis/RightRear/CornerWeight"] = "3902 N", ["Chassis/RightRear/RideHeight"] = "66.0 mm", ["Chassis/RightRear/BumpRubberGap"] = "20 mm", ["Chassis/RightRear/SpringRate"] = "200 N/mm", ["Chassis/RightRear/Camber"] = "-2.8 deg", ["Chassis/RightRear/ToeIn"] = "+0.8 mm",
        ["Chassis/Rear/FuelLevel"] = "50.0 L", ["Chassis/Rear/ArbBlades"] = "3", ["Chassis/Rear/RearWingAngle"] = "7 degrees",
        ["Chassis/InCarAdjustments/BrakePressureBias"] = "52.50%", ["Chassis/InCarAdjustments/AbsSetting"] = "5 (ABS)", ["Chassis/InCarAdjustments/TcSetting"] = "4 (TC)", ["Chassis/InCarAdjustments/DashDisplayPage"] = "Race", ["Chassis/InCarAdjustments/CrossWeight"] = "50.0%",
        ["Chassis/GearsDifferential/GearStack"] = "FIA", ["Chassis/GearsDifferential/FrictionFaces"] = "8", ["Chassis/GearsDifferential/DiffPreload"] = "100 Nm",
        ["Dampers/FrontDampers/LowSpeedCompressionDamping"] = "6 clicks", ["Dampers/FrontDampers/HighSpeedCompressionDamping"] = "5 clicks", ["Dampers/RearDampers/LowSpeedReboundDamping"] = "7 clicks",
    }, changes);

    /// <summary>A prototype: heave springs, torsion bars, and a ride height that is only shown.</summary>
    public static SetupSheet Prototype(string name = "race", int count = 1, params (string Path, string Text)[] changes) => Sheet("demogtp", name, count, new()
    {
        ["TiresAero/AeroSettings/RearWingAngle"] = "17 deg", ["TiresAero/AeroCalculator/FrontRhAtSpeed"] = "15.0 mm", ["TiresAero/AeroCalculator/DownforceBalance"] = "48.98%", ["TiresAero/AeroCalculator/LD"] = "3.855",
        ["Chassis/Front/HeaveSpring"] = "180 N/mm", ["Chassis/Front/HeavePerchOffset"] = "-10.5 mm", ["Chassis/Front/HeaveSpringDefl"] = "13.2 mm 82.5 mm", ["Chassis/Front/ArbSize"] = "Medium", ["Chassis/Front/ArbBlades"] = "3", ["Chassis/Front/ToeIn"] = "-0.4 mm", ["Chassis/Front/PushrodLengthOffset"] = "-21.5 mm",
        ["Chassis/LeftFront/CornerWeight"] = "2700 N", ["Chassis/LeftFront/RideHeight"] = "30.2 mm", ["Chassis/LeftFront/TorsionBarTurns"] = "0.088 Turns", ["Chassis/LeftFront/TorsionBarOD"] = "14.34 mm", ["Chassis/LeftFront/LsCompDamping"] = "7 clicks", ["Chassis/LeftFront/Camber"] = "-2.9 deg",
        ["Chassis/RightFront/CornerWeight"] = "2700 N", ["Chassis/RightFront/RideHeight"] = "30.2 mm", ["Chassis/RightFront/TorsionBarTurns"] = "0.088 Turns", ["Chassis/RightFront/TorsionBarOD"] = "14.34 mm", ["Chassis/RightFront/LsCompDamping"] = "7 clicks", ["Chassis/RightFront/Camber"] = "-2.9 deg",
        ["Chassis/LeftRear/CornerWeight"] = "3000 N", ["Chassis/LeftRear/RideHeight"] = "48.8 mm", ["Chassis/LeftRear/SpringPerchOffset"] = "30.0 mm", ["Chassis/LeftRear/SpringRate"] = "160 N/mm", ["Chassis/LeftRear/Camber"] = "-1.8 deg",
        ["Chassis/RightRear/CornerWeight"] = "3000 N", ["Chassis/RightRear/RideHeight"] = "48.8 mm", ["Chassis/RightRear/SpringPerchOffset"] = "30.0 mm", ["Chassis/RightRear/SpringRate"] = "160 N/mm", ["Chassis/RightRear/Camber"] = "-1.8 deg",
        ["Chassis/Rear/ThirdSpring"] = "450 N/mm", ["Chassis/Rear/ArbBlades"] = "2", ["Chassis/Rear/PushrodLengthOffset"] = "-24.0 mm",
        ["BrakesDriveUnit/BrakeSpec/BrakePressureBias"] = "47.50%", ["BrakesDriveUnit/Fuel/FuelLevel"] = "58.0 L", ["BrakesDriveUnit/TractionControl/TractionControlGain"] = "4 (TCLAT)", ["BrakesDriveUnit/TractionControl/TractionControlSlip"] = "3 (TCLON)",
        ["BrakesDriveUnit/RearDiffSpec/CoastDriveRampAngles"] = "40/65", ["BrakesDriveUnit/RearDiffSpec/Preload"] = "75 Nm",
    }, changes);

    /// <summary>LMU: positions with a label in the language of the game.</summary>
    public static SetupSheet Lmu(string name = "race", int count = 1, params (string Path, string Text, int Position)[] changes)
    {
        var all = new Dictionary<string, (string Text, int Position)>
        {
            ["GENERAL/Fuel"] = ("54.0L", 40), ["GENERAL/CGHeight"] = ("N/A", 0), ["REARWING/RW"] = ("6.7 deg", 16), ["SUSPENSION/FrontAntiSway"] = ("P3", 3), ["SUSPENSION/RearAntiSway"] = ("P1 (soft)", 1), ["SUSPENSION/FrontToeIn"] = ("-0.12 deg", 14),
            ["CONTROLS/RearBrake"] = ("55.0:45.0", 8), ["CONTROLS/TractionControlMap"] = ("4", 4), ["DRIVELINE/DiffPreload"] = ("60 Nm", 12), ["FRONTLEFT/Camber"] = ("-2.5 deg", 25), ["FRONTRIGHT/Camber"] = ("-2.5 deg", 25),
            ["FRONTLEFT/RideHeight"] = ("5.4 cm", 4), ["FRONTRIGHT/RideHeight"] = ("5.4 cm", 4), ["REARLEFT/RideHeight"] = ("7.2 cm", 12), ["REARRIGHT/RideHeight"] = ("7.2 cm", 12), ["FRONTLEFT/Spring"] = ("220 N/mm", 3), ["FRONTRIGHT/Spring"] = ("220 N/mm", 3),
        };
        foreach (var (path, text, position) in changes) all[path] = (text, position);
        return new SetupSheet("demolmu", name, count, all.ToDictionary(line => line.Key, line => line.Value.Text)) { Positions = all.ToDictionary(line => line.Key, line => new SettingPosition(line.Value.Position)) };
    }

    private static SetupSheet Sheet(string car, string name, int count, Dictionary<string, string> values, (string Path, string Text)[] changes)
    {
        foreach (var (path, text) in changes) values[path] = text;
        return new SetupSheet(car, name, count, values);
    }

    /// <summary>What the car library knows about the home-made GT3: the front bar runs the other way.</summary>
    public static readonly CarFacts Facts = new()
    {
        Name = "Demo GT3", Paths = ["demogt3"], Wing = new WingRule(-1.5f, 4.5f, 1.5f, -4.5f, 9), TestOrder = ["rear-wing", "rear-ride-height", "front-bar", "rear-bar", "diff-preload"],
        Settings =
        [
            new("rear-wing", "Rear wing", Direction.HigherIsMore, new(Direction.HigherIsLess, Direction.HigherIsLess, Direction.HigherIsLess), 1, 1, 12, float.NaN, "", ""),
            new("front-bar", "Front bar", Direction.HigherIsLess, new(Direction.HigherIsMore, Direction.HigherIsMore, Direction.HigherIsMore), 1, 1, 8, float.NaN, "", ""),
            new("rear-bar", "Rear bar", Direction.HigherIsMore, new(Direction.HigherIsMore, Direction.HigherIsMore, Direction.HigherIsMore), 1, 1, 8, float.NaN, "", ""),
            new("traction-control", "Traction control", Direction.HigherIsMore, default, 1, 1, 12, 0, "", ""),
            new("rear-ride-height", "Rear ride height", Direction.HigherIsMore, new(Direction.HigherIsMore, Direction.HigherIsMore, Direction.HigherIsMore), 0.5f, 60, 90, float.NaN, "", ""),
            new("diff-preload", "Preload", Direction.HigherIsMore, new(Direction.HigherIsLess, Direction.Unknown, Direction.Unknown), 5, 0, 150, float.NaN, "", ""),
        ],
    };

    // ---- evenings ----

    /// <param name="Gain">Seconds on a lap of 90 s that the second setup is faster.</param>
    /// <param name="Noise">Percent of the lap from lap to lap, RunNoise from run to run.</param>
    /// <param name="Learning">Seconds per lap the driver gets faster.</param>
    /// <param name="WarmUp">Seconds the first lap of the evening is slower.</param>
    /// <param name="Spins">Share of laps with a spin, with the first and with the second setup, and what one costs.</param>
    public sealed record Truth(double Gain = 0, double Noise = 0.35, double RunNoise = 0.12, double Learning = 0.02, double WarmUp = 0.4, double Spins = 0, double OtherSpins = 0, double SpinCost = 6);

    public static double Bell(Random random) => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    /// <summary>Runs in the given order, "ABBA ABA" = two evenings. B is the second setup. Every run has an out lap and a lap on cold tyres before the laps that count.</summary>
    public static List<RunSide> Drive(Random random, string order, Truth truth, int laps = 3)
    {
        var sides = new List<RunSide>();
        var evening = new DateTimeOffset(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
        foreach (var runs in order.Split(' '))
        {
            var (number, level) = (0, 100 + (0.4 * Bell(random)));
            for (var i = 0; i < runs.Length; i++)
            {
                var (other, own, fuel, driven) = (runs[i] == 'B', truth.RunNoise * Bell(random), 40f, new List<LapRecord>());
                for (var lap = 1; lap <= laps + 2; lap++)
                {
                    number++;
                    fuel -= 3;
                    var time = (0.9 * (level + own + (truth.Noise * Bell(random)) + (0.03 * (fuel - 30)))) - (truth.Learning * number) + (truth.WarmUp * Math.Exp(-(number - 1) / 5.0)) - (other ? truth.Gain : 0);
                    var spins = lap > 2 && random.NextDouble() < (other ? truth.OtherSpins : truth.Spins);
                    var marks = lap == 1 ? LapMarks.Out : lap == 2 ? LapMarks.FreshTyres : spins ? LapMarks.OffTrack : LapMarks.None;
                    driven.Add(new LapRecord(number, (float)(time + (spins ? truth.SpinCost : 0)), marks, number * 90, 'D', 1, (short)lap, (short)lap, 3, fuel, float.NaN, 30, 0));
                }
                sides.Add(new RunSide(new TestRun(other ? "b#1" : "a#1", evening.AddMinutes(12 * i), "2026.12.16.02", [], driven, [], []) { Session = evening.ToUnixTimeSeconds() }, other));
            }
            evening = evening.AddDays(1);
        }
        return sides;
    }

    /// <summary>The same evenings as somebody sees them who looks after every single lap.</summary>
    public static IEnumerable<List<RunSide>> LookAfterEveryLap(List<RunSide> sides)
    {
        for (var i = 0; i < sides.Count; i++)
            for (var laps = 3; laps <= sides[i].Run.Laps.Count; laps++) yield return [.. sides.Take(i), sides[i] with { Run = sides[i].Run with { Laps = [.. sides[i].Run.Laps.Take(laps)] } }];
    }
}

/// <summary>Knowledge in memory that goes through JSON like the real one, so that nothing gets lost on the way unnoticed.</summary>
internal sealed class MemoryKnowledge : IKnowledge
{
    public readonly ConcurrentDictionary<KnowledgeKey, byte[]> Files = new();
    private readonly ConcurrentDictionary<KnowledgeKey, bool> _erased = new();

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        _erased.TryRemove(key, out _);
        return Files.TryGetValue(key, out var json) ? JsonSerializer.Deserialize(json, type) : null;
    }

    /// <summary>What was erased is only written again by somebody who knows that it is gone.</summary>
    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        if (!_erased.ContainsKey(key)) Files[key] = JsonSerializer.SerializeToUtf8Bytes(document, type);
    }

    public void Erase()
    {
        foreach (var key in Files.Keys) _erased[key] = true;
        Files.Clear();
    }
}

/// <summary>A clock that a test moves.</summary>
internal sealed class StageTime : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
    public override long GetTimestamp() => Now.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
}

internal sealed class StageCars(params CarFacts[] cars) : ICarLibrary
{
    public CarFacts? Find(string carPath) => cars.FirstOrDefault(car => car.Paths.Contains(carPath));
}
