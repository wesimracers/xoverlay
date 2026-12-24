using System.Numerics;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What the pit lane of a track takes: seconds from line to line without standing, and what a stop costs beyond the time in the lane.</summary>
internal sealed record LaneNote(float Drive, float Extra, int Stops) : KnowledgeDocument;

/// <summary>How the crew of a car works under one set of rules, seen at the driver's own stops.</summary>
internal sealed record CrewRule(string Tag, bool Official, float LitresPerSecond, float FourTyres, bool Together);

internal sealed record CrewNote(CrewRule[] Rules) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(LaneNote))]
[JsonSerializable(typeof(CrewNote))]
[JsonSerializable(typeof(NormalUse))]
[JsonSerializable(typeof(RangeNote))]
[JsonSerializable(typeof(StrategyInput))]
internal sealed partial class StrategyJson : JsonSerializerContext;

/// <summary>
/// What a stop costs: the way through the lane, learned from every car that stops, and the work of the crew. The game's own numbers
/// win (LMU), then what the driver's own stops have shown, then the start values below.
/// </summary>
internal sealed class StrategyPits(RaceState race)
{
    /// <summary>
    /// iRacing: seconds for an empty tank, for four tyres, and for the tank under the NEC rules. Two tyres take half of four. From
    /// the game's release notes and from stops in recorded races (GTP, LMP2, GT3); the fill times of GT4, TCR and Cup cars are guesses.
    /// </summary>
    private static readonly (string[] Names, float Fill, float Four)[] Crews =
        [(["gt4"], 45, 35), (["tcr", "ctsv"], 48, 40), (["gte", "rsr", "c8r"], 34, 20), (["mx5", "gr86", "clio"], 60, 40), (["optima"], 48, 40), (["m2"], 40, 40), ([""], 40, 20)];
    private const float SlowFill = 120, QuickTyres = 7;
    /// <summary>Seconds: standing before the crew begins and after it has finished in iRacing, the way through a usual lane with braking and starting, the same for a car that does not stop, and what a stop costs beyond that.</summary>
    private const float StartAndLeave = 1.3f, UsualDrive = 28, BrakeAndLaunch = 2, UsualExtra = 2;
    /// <summary>A stop that took longer had another reason than fuel and tyres.</summary>
    private const float LongestStand = 75, ShortestFull = 15;
    private const int Kept = 200, KnownFrom = 2;

    private readonly List<float> _drives = [], _extras = [];
    private readonly Dictionary<int, List<float>> _stands = [];
    private LaneNote? _before;
    private CrewNote _crews = new([]);
    private CrewRule? _rule;
    private string _car = "";
    private float _low, _flowFrom, _flowUntil;
    private double _flowSince, _flowEnd;

    /// <summary>Seconds from the pit entry to the exit without standing, and what a stop costs on top of its time in the lane: slower laps in and out, less the piece of road beside the lane.</summary>
    public float Drive { get; private set; } = UsualDrive;
    public float Extra { get; private set; } = UsualExtra;
    /// <summary>Real stops behind these numbers, those of earlier races too.</summary>
    public int Known { get; private set; }
    /// <summary>How long the crew of the player's car needs for everything.</summary>
    public PitTimes Crew { get; private set; } = new();
    /// <summary>What nobody plans: seconds a stop takes longer than the work.</summary>
    private float Late(in StopWork work) => race.Frame.Sim == Sim.IRacing ? StartAndLeave : 1 + (work.Litres > 0 ? Crew.FuelDelay / 2 : 0) + (work.Tyres > 0 ? Crew.TyreDelay / 2 : 0);

    public float Stand(in StopWork work) => Crew.Stand(work) + Late(work);

    /// <summary>What a stop with this work costs altogether.</summary>
    public float Loss(in StopWork work) => Drive + Extra + Stand(work);

    /// <summary>A tank that is nearly empty, and four tyres.</summary>
    public StopWork FullStop => new(0.95f * (race.Info.PlayerCar.TankLitres > 0 ? race.Info.PlayerCar.TankLitres : race.Fuel.Capacity > 0 ? race.Fuel.Capacity : 0), race.Energy.Available ? 0.95f : 0, 4);

    /// <summary>Middle of the time the cars of a class stand at a normal stop, NaN before the third one.</summary>
    public float UsualStand(int classId) => _stands.TryGetValue(classId, out var stands) && stands.Count >= 3 ? Middle(stands) : float.NaN;

    public void Reset()
    {
        _drives.Clear();
        _extras.Clear();
        _stands.Clear();
        (_before, _crews, _rule, _car) = (null, new([]), null, "");
        (Drive, Extra, Known, Crew) = (UsualDrive, UsualExtra, 0, new());
        ForgetFlow();
    }

    public void Begin()
    {
        if (race.Info.Track.Key.Length == 0) return;
        if (race.Knowledge.Load(LaneKey, StrategyJson.Default.LaneNote) is { Drive: > 0 } note) _before = GameUpdate.Between(race.Info.Sim, note.GameBuild, race.Info.GameBuild) ? note with { Stops = 1 } : note;
        Weigh();
    }

    public void Store()
    {
        if (_drives.Count > 0 && race.Info.Track.Key.Length > 0) race.Knowledge.Save(LaneKey, new LaneNote(Drive, Extra, Known) { GameBuild = race.Info.GameBuild }, StrategyJson.Default.LaneNote);
    }

    private KnowledgeKey LaneKey => new("pit-loss", race.Info.Sim, race.Info.Track.Key);

    private KnowledgeKey CrewKey => new("pit-crew", race.Info.Sim, "", _car);

    /// <summary>The player's car or the rules have become known.</summary>
    public void FindCrew()
    {
        if (race.Info.PlayerCar.Path.Length == 0 && _car.Length == 0) return;
        if (race.Info.PlayerCar.Path is { Length: > 0 } car && car != _car)
        {
            _car = car;
            _crews = race.Knowledge.Load(CrewKey, StrategyJson.Default.CrewNote) is { } note && !GameUpdate.Between(race.Info.Sim, note.GameBuild, race.Info.GameBuild) ? note : new([]);
            _rule = Array.Find(_crews.Rules, IsNow);
        }
        Crew = race.Info.PitTimes ?? Usual();
        if (race.Info.PitTimes is null && _rule is { } rule) Crew = Crew with { LitresPerSecond = rule.LitresPerSecond, TwoTyres = Crew.TwoTyres * rule.FourTyres / Crew.FourTyres, FourTyres = rule.FourTyres, TyresBesideFuel = rule.Together };
    }

    private bool IsNow(CrewRule rule) => rule.Tag == race.Info.Rules.SeriesTag && rule.Official == race.Info.Rules.Official;

    private PitTimes Usual()
    {
        var name = StrategyClass.NameOf(race.Info.Driver(race.Me));
        var tank = race.Info.PlayerCar.TankLitres > 0 ? race.Info.PlayerCar.TankLitres : 100;
        var tag = race.Info.Rules.SeriesTag;
        if (race.Info.Sim == Sim.IRacing)
        {
            var (_, fill, four) = Array.Find(Crews, crew => StrategyClass.IsOneOf(name, crew.Names));
            if (tag == "NEC") fill = SlowFill;
            if (tag == "DTM") four = QuickTyres;
            return new PitTimes { LitresPerSecond = tank / fill, FourTyres = four, TwoTyres = four / 2, DriverChange = 30, TyresBesideFuel = tag is "IMSA" or "NEC" or "DTM" };
        }
        // LMU: the game's own table for LMP3 and GT3, the rules of its balance for GTE, and LMP2 as others have measured it.
        var rate = StrategyClass.IsOneOf(name, "gte") ? tank / 30 : StrategyClass.IsOneOf(name, "lmp3") ? 2.86f : StrategyClass.IsOneOf(name, "lmp2") ? 1.9f : StrategyClass.IsOneOf(name, "gt3") ? 3.4f : 4;
        return new PitTimes { LitresPerSecond = rate, FuelHose = 2, EnergyPerSecond = 0.025f, FourTyres = 12, TwoTyres = 4.5f, DriverChange = 25, Brakes = 120, FuelDelay = 2, TyreDelay = 1 };
    }

    // ---- learning ----

    /// <summary>A car has left the pits after a real stop.</summary>
    public void TakeStop(int car, in PitStop stop)
    {
        if (stop.DriveThrough || !(stop.StandSeconds < LongestStand) || !(stop.LaneSeconds > stop.StandSeconds)) return;
        Note(_drives, stop.LaneSeconds - stop.StandSeconds);
        if (stop.StandSeconds >= ShortestFull && race.Info.Driver(car) is { } driver)
        {
            if (!_stands.TryGetValue(driver.ClassId, out var stands)) _stands[driver.ClassId] = stands = [];
            Note(stands, stop.StandSeconds);
        }
        if (car == race.Me) LearnCrew(stop);
        Weigh();
    }

    /// <summary>The first lap after a stop is in the book: what have the laps in and out cost against normal ones?</summary>
    public void TakeOutLap(int car)
    {
        var laps = race.Laps[car].All;
        if (laps.IsEmpty || race.Pits[car].Stops is not [.., var stop] || stop.DriveThrough || stop.Neutralised || !(stop.StandSeconds < LongestStand) || !(race.Pace[car].Typical > 0)) return;
        // With the line in the lane they are two laps, else only one.
        var (time, count) = (0f, 0);
        for (var i = laps.Length - 1; i >= 0 && laps[i].Number >= stop.Lap; i--)
        {
            const LapMarks spoiled = LapMarks.Neutralised | LapMarks.Incomplete | LapMarks.First | LapMarks.OffTrack | LapMarks.Incident;
            if ((laps[i].Marks & spoiled) != 0 || !(laps[i].Time > 0)) return;
            (time, count) = (time + laps[i].Time, count + 1);
        }
        if (count is 0 or > 2 || (count == 1 && (laps[^1].Marks & LapMarks.In) == 0) || TyreMark.KindOf(stop.TyreBefore) != TyreMark.KindOf(stop.TyreAfter)) return;
        var extra = time - (count * race.Pace[car].Typical) - stop.LaneSeconds;
        if (extra is < -25 or > 25) return;
        Note(_extras, extra);
        Weigh();
    }

    private static void Note(List<float> values, float value)
    {
        if (values.Count < Kept) values.Add(value);
    }

    /// <summary>Until three cars have shown it today, earlier races and the start values count too.</summary>
    private void Weigh()
    {
        var entry = race.Track.PitEntry;
        var way = race.Track.PitExit - entry;
        var lane = (way - MathF.Floor(way)) * race.Track.Length / race.Info.Track.PitSpeedLimit;
        var usual = _before?.Drive ?? (lane is > 5 and < 90 ? lane + BrakeAndLaunch : UsualDrive);
        (Drive, Extra) = (Blend(_drives, usual, _before is null ? 1 : 2), Blend(_extras, _before?.Extra ?? UsualExtra, _before is null ? 1 : 3));
        Known = Math.Min(Kept, (_before?.Stops ?? 0) + _drives.Count);
    }

    public Trust Trust => Known >= KnownFrom ? Trust.Measured : Trust.Estimated;

    private static float Blend(List<float> values, float usual, int weight) => values.Count == 0 ? usual : ((Middle(values) * values.Count) + (usual * weight)) / (values.Count + weight);

    private static float Middle(List<float> values)
    {
        Span<float> sorted = stackalloc float[Kept];
        sorted = sorted[..values.Count];
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(values).CopyTo(sorted);
        sorted.Sort();
        return sorted[values.Count / 2];
    }

    /// <summary>In every frame while the driver's car stands in the pits: how fast does the fuel come in?</summary>
    public void Watch(float litres, double now)
    {
        if (!(litres >= _low)) (_low, _flowSince) = (litres, double.NaN);
        else if (double.IsNaN(_flowSince) && litres > _low + 0.3f) (_flowFrom, _flowUntil, _flowSince, _flowEnd) = (litres, litres, now, now);
        else if (litres > _flowUntil) (_flowUntil, _flowEnd) = (litres, now);
    }

    public void ForgetFlow() => (_low, _flowFrom, _flowUntil, _flowSince, _flowEnd) = (float.NaN, float.NaN, float.NaN, double.NaN, double.NaN);

    /// <summary>
    /// The speed of the fuel is measured. Whether tyres are changed at the same time or afterwards, the length of the work says:
    /// what fits better counts, whatever the rules of the series promise. Hosts can change all of this.
    /// </summary>
    private void LearnCrew(in PitStop stop)
    {
        var rate = (_flowUntil - _flowFrom) / (float)(_flowEnd - _flowSince);
        var (fuel, work) = (0f, stop.StandSeconds - (stop.WaitSeconds > 0 ? stop.WaitSeconds : 0) - 0.5f);
        var measured = _flowEnd - _flowSince > 5 && rate is > 0.3f and < 12;
        ForgetFlow();
        if (race.Info.PitTimes is not null || race.Frame.Player.RepairNeeded || _car.Length == 0) return;
        var now = new CrewRule(race.Info.Rules.SeriesTag, race.Info.Rules.Official, measured ? rate : Crew.LitresPerSecond, Crew.FourTyres, Crew.TyresBesideFuel);
        if (stop.FuelAdded > 0) fuel = Crew.FuelHose + (stop.FuelAdded / now.LitresPerSecond);
        var wheels = BitOperations.PopCount((uint)race.Pits.TyresChanged);
        if (stop.NewTyres && wheels is 0 or > 2 && work - fuel is var idle and > -2)
        {
            var (beside, after) = (MathF.Abs(idle - Math.Max(0, now.FourTyres - fuel)), MathF.Abs(idle - now.FourTyres));
            now = now with { Together = beside < after };
            if (Math.Min(beside, after) > 2 && idle is > 3 and < 60) now = now with { FourTyres = now.Together ? fuel + idle : idle };
        }
        else if (!measured) return;
        _rule = now;
        _crews = new CrewNote([.. _crews.Rules.Where(rule => !IsNow(rule)), now]) { GameBuild = race.Info.GameBuild };
        race.Knowledge.Save(CrewKey, _crews, StrategyJson.Default.CrewNote);
        FindCrew();
    }

    /// <summary>
    /// Before the driver has stopped himself, the full stops of his class tell whether tyres and fuel go together: under one rule a
    /// GT3 stands 41 s, under the other 61 s.
    /// </summary>
    public void CompareWithClass(int classId)
    {
        if (_rule is not null || race.Info.PitTimes is not null || race.Frame.Sim != Sim.IRacing || !_stands.TryGetValue(classId, out var stands) || stands.Count < 4) return;
        var (seen, work) = (Middle(stands), FullStop);
        var (beside, after) = ((Crew with { TyresBesideFuel = true }).Stand(work) + StartAndLeave, (Crew with { TyresBesideFuel = false }).Stand(work) + StartAndLeave);
        if (Math.Min(MathF.Abs(seen - beside), MathF.Abs(seen - after)) < 5) Crew = Crew with { TyresBesideFuel = MathF.Abs(seen - beside) < MathF.Abs(seen - after) };
    }
}
