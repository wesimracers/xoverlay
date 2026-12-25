using System.Numerics;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What the pit lane of a track takes: seconds from line to line without standing, and what the laps before and after it cost.</summary>
internal sealed record LaneNote(float Drive, float WayIn, float WayOut, int Stops) : KnowledgeDocument;

/// <summary>How the crew of a car works under one set of rules, seen at the driver's own stops.</summary>
/// <param name="Late">Seconds the car stands longer than the work should take: this driver, and what our numbers leave out. Below 0 when they are too high.</param>
internal sealed record CrewRule(string Tag, bool Official, float LitresPerSecond, float FourTyres, bool Together, float Late);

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
    /// <summary>
    /// Seconds: standing before the crew begins and after it has finished in iRacing; a usual lane with braking and starting, and what
    /// these two take; what the way in costs and the lap out on cold tyres, seen in recorded races; the road beside a usual lane.
    /// </summary>
    private const float StartAndLeave = 1.3f, UsualDrive = 30, BrakeAndLaunch = 2, UsualWayIn = 2.2f, UsualWayOut = 4.1f, UsualRoad = 7;
    private const float ShortestFull = 15, LongestLate = 8, LateStep = 3, TellsApart = 5;
    private const int Kept = 200, KnownFrom = 2;

    private readonly List<float> _drives = [], _waysIn = [], _waysOut = [];
    private readonly Dictionary<int, List<float>> _stands = [];
    /// <summary>What an empty tank and four tyres usually take in every class.</summary>
    private readonly Dictionary<int, (float Fill, float Four)> _usual = [];
    private LaneNote? _before;
    private CrewNote _crews = new([]);
    private CrewRule? _rule;
    private string _car = "";
    private RaceInfo? _info;
    private int _me = -1;
    private bool _hasNews;
    private float _low, _flowFrom, _flowUntil;
    private double _flowSince, _flowEnd;
    /// <summary>When the crew began with the first tyre and with the third one, and whether fuel was still to come at the first.</summary>
    private double _firstTyre, _thirdTyre;
    private bool _besideFuel;

    /// <summary>Seconds from the pit entry to the exit without standing.</summary>
    public float Drive { get; private set; } = UsualDrive;
    /// <summary>What the lap in and the lap out cost, each against a normal one.</summary>
    public float WayIn { get; private set; } = UsualWayIn;
    public float WayOut { get; private set; } = UsualWayOut;
    /// <summary>What a stop costs beside the time in the lane, the road that the car does not drive meanwhile taken off.</summary>
    public float Extra => WayIn + WayOut - Road(race.Me);
    /// <summary>Real stops behind these numbers, those of earlier races too.</summary>
    public int Known { get; private set; }
    /// <summary>How long the crew of the player's car needs for everything.</summary>
    public PitTimes Crew { get; private set; } = new();
    /// <summary>What nobody plans: seconds a stop takes longer than the work.</summary>
    private float Late(in StopWork work) => _rule?.Late ?? (race.Frame.Sim == Sim.IRacing ? StartAndLeave : 1 + (work.Litres > 0 ? Crew.FuelDelay / 2 : 0) + (work.Tyres > 0 ? Crew.TyreDelay / 2 : 0));

    /// <summary>Seconds a car takes for the road beside the pit lane.</summary>
    public float Road(int car) => car >= 0 && race.Curves.Seconds(car, race.Track.PitEntry, race.Track.PitExit).Value is > 0 and < 40 and var seconds ? seconds : UsualRoad;

    public float Stand(in StopWork work) => Crew.Stand(work) + Late(work);

    /// <summary>What a stop with this work costs altogether.</summary>
    public float Loss(in StopWork work) => Drive + Extra + Stand(work);

    /// <summary>A tank that is nearly empty, and four tyres.</summary>
    public StopWork FullStop => new(0.95f * (race.Info.PlayerCar.TankLitres > 0 ? race.Info.PlayerCar.TankLitres : race.Fuel.Capacity > 0 ? race.Fuel.Capacity : 0), race.Energy.Available && Crew.EnergyPerSecond > 0 ? 0.95f : 0, 4);

    /// <summary>Middle of the time the cars of a class stand when they need a full tank, NaN before the third one.</summary>
    public float UsualStand(int classId) => _stands.TryGetValue(classId, out var stands) && stands.Count >= 3 ? Middle(stands) : float.NaN;

    public void Reset()
    {
        _drives.Clear();
        _waysIn.Clear();
        _waysOut.Clear();
        _stands.Clear();
        _usual.Clear();
        (_before, _crews, _rule, _car, _info, _me, _hasNews) = (null, new([]), null, "", null, -1, false);
        (Drive, WayIn, WayOut, Known, Crew) = (UsualDrive, UsualWayIn, UsualWayOut, 0, new());
        ForgetVisit();
    }

    public void Begin()
    {
        if (race.Info.Track.Key.Length == 0) return;
        if (race.Knowledge.Load(LaneKey, StrategyJson.Default.LaneNote) is { Drive: > 0 } note) _before = GameUpdate.Between(race.Info.Sim, note.GameBuild, race.Info.GameBuild) ? note with { Stops = 1 } : note;
        Weigh();
    }

    public void Store()
    {
        if (_drives.Count > 0 && race.Info.Track.Key.Length > 0) race.Knowledge.Save(LaneKey, new LaneNote(Drive, WayIn, WayOut, Known) { GameBuild = race.Info.GameBuild }, StrategyJson.Default.LaneNote);
    }

    private KnowledgeKey LaneKey => new("pit-loss", race.Info.Sim, race.Info.Track.Key);

    private KnowledgeKey CrewKey => new("pit-crew", race.Info.Sim, "", _car);

    /// <summary>How the crew works, thought over again when the car, the rules or the stops of the class have changed.</summary>
    public void FindCrew()
    {
        if (ReferenceEquals(race.Info, _info) && race.Me == _me && !_hasNews) return;
        (_info, _me, _hasNews) = (race.Info, race.Me, false);
        if (race.Info.PlayerCar.Path is { Length: > 0 } car && car != _car)
        {
            _car = car;
            _crews = race.Knowledge.Load(CrewKey, StrategyJson.Default.CrewNote) is { } note && !GameUpdate.Between(race.Info.Sim, note.GameBuild, race.Info.GameBuild) ? note : new([]);
        }
        _rule = Array.Find(_crews.Rules, IsNow);
        Crew = race.Info.PitTimes is { } told ? Whole(told, Usual()) : Usual();
        if (race.Info.PitTimes is not null) return;
        if (_rule is { } rule) Crew = Crew with { LitresPerSecond = rule.LitresPerSecond, TwoTyres = Crew.TwoTyres * rule.FourTyres / Crew.FourTyres, FourTyres = rule.FourTyres, TyresBesideFuel = rule.Together };
        else if (race.Frame.Sim == Sim.IRacing) CompareWithClass();
    }

    /// <summary>What the game's own table does not hold, or no longer calls by its name, is as usual: one number that is missing must not make every plan unknown.</summary>
    private static PitTimes Whole(PitTimes told, PitTimes usual) => told with
    {
        EnergyPerSecond = told.EnergyPerSecond > 0 ? told.EnergyPerSecond : usual.EnergyPerSecond, EnergyHose = float.MaxNumber(told.EnergyHose, 0),
        FuelDelay = float.IsNaN(told.FuelDelay) ? usual.FuelDelay : told.FuelDelay, TyreDelay = float.IsNaN(told.TyreDelay) ? usual.TyreDelay : told.TyreDelay,
    };

    private bool IsNow(CrewRule rule) => rule.Tag == race.Info.Rules.SeriesTag && rule.Official == race.Info.Rules.Official;

    /// <summary>iRacing: seconds for a whole tank and for four tyres, as long as nobody has seen this crew at work.</summary>
    /// <param name="name">Of the car, with that of its class where it is known.</param>
    internal static (float Fill, float Four) UsualCrew(string seriesTag, string name)
    {
        var kind = 0;
        while (!StrategyClass.IsOneOf(name, Crews[kind].Names)) kind++;
        return (seriesTag == "NEC" ? SlowFill : Crews[kind].Fill, seriesTag == "DTM" ? QuickTyres : Crews[kind].Four);
    }

    /// <summary>The same for the class of any car. The other games do not tell it: there it is what most of them take.</summary>
    public (float Fill, float Four) UsualFor(int car)
    {
        if (race.Info.Sim != Sim.IRacing || race.Info.Driver(car) is not { } driver) return (40, 20);
        if (!_usual.TryGetValue(driver.ClassId, out var known)) _usual[driver.ClassId] = known = UsualCrew(race.Info.Rules.SeriesTag, StrategyClass.NameOf(driver));
        return known;
    }

    /// <summary>He stood half as long again as fuel and tyres take one after the other: that had another reason. True as well when nobody saw how long.</summary>
    public bool StoodTooLong(int car, in PitStop stop)
    {
        var (fill, four) = UsualFor(car);
        return !(stop.StandSeconds < 1.5f * (fill + four));
    }

    private PitTimes Usual()
    {
        var name = StrategyClass.NameOf(race.Info.Driver(race.Me));
        // With half of the tank allowed the crew needs half of the time: in recorded races 32 litres took 13 seconds.
        var tank = race.Info.PlayerCar is var car && car.WholeTankLitres > 0 ? car.WholeTankLitres : car.TankLitres > 0 ? car.TankLitres : 100;
        var tag = race.Info.Rules.SeriesTag;
        if (race.Info.Sim == Sim.IRacing)
        {
            var (fill, four) = UsualCrew(tag, name);
            return new PitTimes { LitresPerSecond = tank / fill, FourTyres = four, TwoTyres = four / 2, DriverChange = 30, TyresBesideFuel = EventRules.BothAtOnce(tag) };
        }
        // LMU: the game's own table for LMP3 and GT3, the rules of its balance for GTE, and LMP2 as others have measured it.
        var rate = StrategyClass.IsOneOf(name, "gte") ? tank / 30 : StrategyClass.IsOneOf(name, "lmp3") ? 2.86f : StrategyClass.IsOneOf(name, "lmp2") ? 1.9f : StrategyClass.IsOneOf(name, "gt3") ? 3.4f : 4;
        return new PitTimes { LitresPerSecond = rate, FuelHose = 2, EnergyPerSecond = 0.025f, FourTyres = 12, TwoTyres = 4.5f, DriverChange = 25, Brakes = 120, FuelDelay = 2, TyreDelay = 1 };
    }

    // ---- learning ----

    /// <summary>A car has left the pits after a real stop.</summary>
    /// <param name="wasFull">It came in with an empty tank and needs a whole one: near the end of a race everybody takes only what is missing.</param>
    public void TakeStop(int car, in PitStop stop, bool wasFull)
    {
        if (stop.DriveThrough || StoodTooLong(car, stop) || !(stop.LaneSeconds > stop.StandSeconds))
        {
            if (car == race.Me) ForgetVisit();
            return;
        }
        Note(_drives, stop.LaneSeconds - stop.StandSeconds);
        if (wasFull && stop.StandSeconds >= ShortestFull && race.Info.Driver(car) is { } driver)
        {
            if (!_stands.TryGetValue(driver.ClassId, out var stands)) _stands[driver.ClassId] = stands = [];
            Note(stands, stop.StandSeconds);
            _hasNews = true;
        }
        if (car == race.Me) LearnCrew(stop);
        Weigh();
    }

    /// <summary>
    /// The first lap after a stop is in the book: what have the laps in and out cost against normal ones? Up to the pit exit that decides
    /// where a car comes back; the rest is lost afterwards on cold tyres.
    /// </summary>
    public void TakeOutLap(int car)
    {
        var laps = race.Laps[car].All;
        var usual = race.Pace[car].Typical;
        if (laps.IsEmpty || race.Pits[car].Stops is not [.., var stop] || stop.DriveThrough || stop.Neutralised || StoodTooLong(car, stop) || !(usual > 0)) return;
        // With the line in the lane they are two laps, else only one.
        var (time, count) = (0f, 0);
        for (var i = laps.Length - 1; i >= 0 && laps[i].Number >= stop.Lap; i--)
        {
            const LapMarks spoiled = LapMarks.Neutralised | LapMarks.Incomplete | LapMarks.First | LapMarks.OffTrack | LapMarks.Incident;
            if ((laps[i].Marks & spoiled) != 0 || !(laps[i].Time > 0)) return;
            (time, count) = (time + laps[i].Time, count + 1);
        }
        if (count is 0 or > 2 || (count == 1 && (laps[^1].Marks & LapMarks.In) == 0) || TyreMark.KindOf(stop.TyreBefore) != TyreMark.KindOf(stop.TyreAfter)) return;
        var toTheExit = race.Curves.Seconds(car, 0, race.Track.PitExit).Value + ((count - 1) * usual);
        var road = Road(car);
        var wayIn = (float)(stop.EnteredAt + stop.LaneSeconds - (laps[^count].EndedAt - laps[^count].Time)) - toTheExit - stop.LaneSeconds + road;
        var wayOut = time - (count * usual) - stop.LaneSeconds + road - wayIn;
        if (wayIn is not (> -15 and < 15) || wayOut is not (> -15 and < 15)) return;
        Note(_waysIn, wayIn);
        Note(_waysOut, wayOut);
        Weigh();
    }

    private static void Note(List<float> values, float value)
    {
        if (values.Count < Kept) values.Add(value);
    }

    /// <summary>Until three cars have shown it today, earlier races and the start values count too.</summary>
    private void Weigh()
    {
        var lane = LapPlace.Ahead(race.Track.PitEntry, race.Track.PitExit) * race.Track.Length / race.Info.Track.PitSpeedLimit;
        var usual = _before?.Drive ?? (lane is > 5 and < 90 ? lane + BrakeAndLaunch : UsualDrive);
        Drive = Blend(_drives, usual, _before is null ? 1 : 2);
        (WayIn, WayOut) = (Blend(_waysIn, _before?.WayIn ?? UsualWayIn, _before is null ? 1 : 3), Blend(_waysOut, _before?.WayOut ?? UsualWayOut, _before is null ? 1 : 3));
        Known = Math.Min(Kept, (_before?.Stops ?? 0) + _drives.Count);
    }

    public Trust Trust => Known >= KnownFrom ? Trust.Measured : Trust.Estimated;

    private static float Blend(List<float> values, float usual, int weight) => values.Count == 0 ? usual : ((Middle(values) * values.Count) + (usual * weight)) / (values.Count + weight);

    private static float Middle(List<float> values)
    {
        Span<float> sorted = stackalloc float[Kept];
        sorted = sorted[..values.Count];
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(values).CopyTo(sorted);
        return PaceBook.MedianOf(sorted);
    }

    /// <summary>In every frame while the driver's car is in the pit lane: how fast does the fuel come in, and when does the crew begin with each pair of tyres?</summary>
    public void Watch()
    {
        var (litres, now) = (race.Frame.Player.FuelLitres, race.Frame.SessionTime);
        if (!(litres >= _low)) (_low, _flowSince) = (litres, double.NaN);
        else if (double.IsNaN(_flowSince) && litres > _low + 0.3f) (_flowFrom, _flowUntil, _flowSince, _flowEnd) = (litres, litres, now, now);
        else if (litres > _flowUntil) (_flowUntil, _flowEnd) = (litres, now);
        // iRacing takes a tyre off the list of wishes when the crew begins with it, and the fuel when it is in.
        var begun = BitOperations.PopCount((uint)race.Pits.TyresChanged);
        if (begun > 0 && double.IsNaN(_firstTyre)) (_firstTyre, _besideFuel) = (now, (race.Frame.Player.PitRequest & PitService.Fuel) != 0);
        if (begun > 2 && double.IsNaN(_thirdTyre)) _thirdTyre = now;
    }

    public void ForgetVisit() => (_low, _flowFrom, _flowUntil, _flowSince, _flowEnd, _firstTyre, _thirdTyre) = (float.NaN, float.NaN, float.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

    /// <summary>
    /// What the own stop has shown wins over whatever the rules of the series promise: hosts can change all of this. The speed of the fuel is
    /// measured. In iRacing the list of wishes shows when the crew begins with each pair of tyres and whether fuel flows meanwhile. LMU has one
    /// table for all cars. In rFactor 2 only the length of the work tells it.
    /// </summary>
    private void LearnCrew(in PitStop stop)
    {
        const float quickest = 3, slowest = 60;
        var rate = (_flowUntil - _flowFrom) / (float)(_flowEnd - _flowSince);
        var isMeasured = _flowEnd - _flowSince > 5 && rate is > 0.3f and < 12;
        var (pair, isSeen, isBeside) = ((float)(_thirdTyre - _firstTyre), !double.IsNaN(_firstTyre), _besideFuel);
        ForgetVisit();
        if (race.Frame.Player.RepairNeeded || _car.Length == 0) return;
        var now = new CrewRule(race.Info.Rules.SeriesTag, race.Info.Rules.Official, isMeasured ? rate : Crew.LitresPerSecond, Crew.FourTyres, Crew.TyresBesideFuel, _rule?.Late ?? Late(FullStop));
        var filled = new StopWork(Math.Max(0, stop.FuelAdded), stop.EnergyAdded > 0 ? stop.EnergyAdded / 100 : 0);
        var filling = (Crew with { LitresPerSecond = now.LitresPerSecond }).Stand(filled);
        if (isSeen)
        {
            if (filling > TellsApart) now = now with { Together = isBeside };
            // The second pair begins a little before the first one is quite done.
            if (pair * 2 is > quickest and < slowest && MathF.Abs((pair * 2) - now.FourTyres) > now.FourTyres / 10) now = now with { FourTyres = pair * 2 };
        }
        else if (race.Frame.Sim == Sim.RFactor2 && stop.NewTyres && stop.StandSeconds - stop.WaitSeconds - filling is > quickest and < slowest and var more)
        {
            // With hardly any fuel both ways take as long.
            if (Math.Min(filling, now.FourTyres) > TellsApart) now = now with { Together = MathF.Abs(more - Math.Max(0, now.FourTyres - filling)) < MathF.Abs(more - now.FourTyres) };
            now = now with { FourTyres = now.Together ? filling + more : more };
        }
        // In iRacing only the list says what was done. Without it new tyres are a guess from the time the car stood.
        if (race.Frame.Sim != Sim.IRacing || race.Pits.SeesCrew)
        {
            // What is left over is his own: stopping on the marks, waking up when the crew is done. Half of it comes from what was known before, and a single long sleep is no habit.
            var done = filled with { Tyres = !stop.NewTyres ? 0 : BitOperations.PopCount((uint)race.Pits.TyresChanged) is 1 or 2 ? 2 : 4 };
            var late = stop.StandSeconds - (Crew with { LitresPerSecond = now.LitresPerSecond, FourTyres = now.FourTyres, TyresBesideFuel = now.Together }).Stand(done);
            now = now with { Late = Math.Clamp(now.Late + (Math.Clamp(late - now.Late, -LateStep, LateStep) / 2), -LongestLate / 2, LongestLate) };
        }
        else if (!isMeasured) return;
        _crews = new CrewNote([.. _crews.Rules.Where(rule => !IsNow(rule)), now]) { GameBuild = race.Info.GameBuild };
        race.Knowledge.Save(CrewKey, _crews, StrategyJson.Default.CrewNote);
        _hasNews = true;
        FindCrew();
    }

    /// <summary>
    /// Before the driver has stopped himself, the full stops of his class can show that tyres come on top of the fuel, whatever the series says: then
    /// a GT3 stands 61 s instead of 41. The other way round they prove nothing: whoever stands as long as the fuel takes may have kept his tyres.
    /// </summary>
    private void CompareWithClass()
    {
        if (!Crew.TyresBesideFuel || race.Info.Driver(race.Me) is not { } driver || !_stands.TryGetValue(driver.ClassId, out var stands) || stands.Count < 4) return;
        var after = Crew with { TyresBesideFuel = false };
        if (MathF.Abs(Middle(stands) - after.Stand(FullStop) - StartAndLeave) < 5) Crew = after;
    }
}
