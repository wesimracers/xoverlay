using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Race;

public enum ResourceKind : byte
{
    /// <summary>Fuel in litres.</summary>
    Fuel,
    /// <summary>Virtual energy in percent (LMU).</summary>
    Energy,
}

/// <summary>
/// What is left in the tank, what a lap costs, and what it takes to finish. The same rules serve fuel and virtual energy.
/// Use per lap comes from the last laps on this kind of tyre that count for fuel, as the driver chose in the race settings;
/// as long as there are fewer, earlier sessions here fill the gap. The finish is always <see cref="RaceFinish.LapsTotalSafe"/>.
/// All values NaN until known.
/// </summary>
public sealed class ResourcePlan(RaceState race, ResourceKind kind) : RaceModule(race)
{
    private const int ThirstyLaps = 10, MostLaps = 50;
    /// <summary>Percent. A car without energy stands for 100 seconds in LMU.</summary>
    private const float EnergyReserve = 1;
    /// <summary>Fuel for a lap behind the pace car as a share of a racing lap, measured: 0.4 to 0.63. Energy is not counted before the green flag.</summary>
    internal const float FormationLap = 0.6f;
    /// <summary>For some laps a driver can get along with so much less.</summary>
    internal const float MostSaving = 0.15f;
    /// <summary>What earlier sessions say is thrown away when this one differs by more: other rules, another way to drive.</summary>
    private const float SomethingElse = 0.1f;
    /// <summary>In one half of the lap more flows than in the other. Without some play the rounded number would jump up and down.</summary>
    private const float Play = 0.3f;
    private const float LowLaps = 2;
    /// <summary>Seconds. A lap more in the forecast counts at once, a lap less when it has stayed so: the refill must not jump to and fro.</summary>
    private const double CalmTotal = 15;

    private UseNote _earlier = new();
    private KnowledgeKey? _key;
    private KnowledgeKey _classKey;
    private RaceSettings? _settings;
    private int _me = -1, _seen, _stops;
    private float _level = float.NaN, _thirsty = float.NaN;
    /// <summary>What the finish forecast has said for a while, and whether the car is on the way of its formation lap.</summary>
    private Steady<int> _total;
    private bool _met, _wet, _low, _rolling;

    public ResourceKind Kind { get; } = kind;
    /// <summary>The car has this resource and we know its level.</summary>
    public bool Available { get; private set; }
    public float Level { get; private set; } = float.NaN;
    public float Capacity { get; private set; } = float.NaN;
    /// <summary>Use on the last lap that counts for fuel.</summary>
    public float LastLap { get; private set; } = float.NaN;
    /// <summary>Use per lap that every plan is based on, safety margin included.</summary>
    public float PerLap { get; private set; } = float.NaN;
    /// <summary>Spread of the use per lap.</summary>
    public float Noise { get; private set; } = float.NaN;
    /// <summary>Laps of this session behind <see cref="PerLap"/>; 0 means it comes from an earlier session or from the other kind of tyre (an estimate).</summary>
    public int LapsKnown { get; private set; }
    /// <summary>Total used in this session. NaN when a part of it was not seen: we came late, or a teammate drove.</summary>
    public float Used { get; private set; } = float.NaN;
    /// <summary>Laps the current level lasts after taking off the reserve.</summary>
    public float LapsLeft { get; private set; } = float.NaN;
    /// <summary>Laps that a driver who saves all he can gets out of it, to the last drop. As long as this is enough nobody has to come in.</summary>
    public float LapsAtMost => Level / (PerLap * (1 - MostSaving));
    /// <summary>Laps too many (+) or too few (-) at the finish without another stop.</summary>
    public float Margin { get; private set; } = float.NaN;
    /// <summary>
    /// What to add at the next stop to reach the finish: leans to the thirsty laps, plus reserve, rounded up, never more than
    /// fits. On track that means a tank driven empty first, in the pit lane the room there is now. 0 when enough.
    /// </summary>
    public float ToAdd { get; private set; } = float.NaN;
    /// <summary>
    /// The same as he sets it in the pit menu of his game, at the end of this lap: in LMU the level with which he reaches the finish. NaN also where the
    /// menu does not ask for it, see <see cref="PlannedStop.InMenuOf"/>.
    /// </summary>
    public float ToSet { get; private set; } = float.NaN;
    /// <summary>The same without looking at the size of the tank, below 0 when there is more than enough. For the strategist.</summary>
    internal float Need { get; private set; } = float.NaN;
    /// <summary>What shall be left at the finish.</summary>
    public float Reserve { get; private set; }
    /// <summary>The finish needs more than the tank can take, so another stop is unavoidable.</summary>
    public bool ToAddIsFullTank { get; private set; }
    /// <summary>Use per lap that would avoid the stop. NaN when already enough, or when it would take more than 15% saving.</summary>
    public float SaveTarget { get; private set; } = float.NaN;
    /// <summary>Of fuel and energy, this one runs out first.</summary>
    public bool Limiting => Available && (!Other.Available || LapsLeft <= Other.LapsLeft);

    /// <summary>
    /// It lasts to the pits at the end of this lap, but not once more round, and the flag is further away than that. False when the pit entry is behind him:
    /// on this lap he cannot come in any more.
    /// </summary>
    /// <param name="toTheLastDrop">Not even for a driver who saves all he can, the reserve included: then there is really nothing left. The strategist may count with both.</param>
    public bool RunsDry(bool toTheLastDrop)
    {
        var (laps, way) = (toTheLastDrop ? LapsAtMost : LapsLeft, Race.Track.WayToPits);
        return Available && way > 0 && laps < way + 1 && !(Race.Finish.LapsToGo <= laps) && !Race.Finish.EndsWithThisLap;
    }

    private ResourcePlan Other => Kind == ResourceKind.Fuel ? Race.Energy : Race.Fuel;

    /// <summary>-1 in the pits, and when nobody knows.</summary>
    private int StopsIfOut => Race.Pits[_me] is { Complete: true, IsIn: false } pits ? pits.Count : -1;

    public override void Reset()
    {
        (_earlier, _key) = (new UseNote(), null);
        (_settings, _me, _seen, _stops, _level, _thirsty, _total) = (null, -1, 0, -1, float.NaN, float.NaN, default);
        _met = _wet = _low = _rolling = Available = ToAddIsFullTank = false;
        Level = Capacity = LastLap = PerLap = Noise = Used = LapsLeft = Margin = ToAdd = ToSet = SaveTarget = Need = float.NaN;
        LapsKnown = 0;
    }

    /// <summary>
    /// The car may only be known when the driver sits in it, and after the race the game may have forgotten it again. In a new
    /// car the last one of its class gives a first idea, after a big update of the game the old number does.
    /// </summary>
    private void Recall()
    {
        if (Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return;
        _key = new KnowledgeKey(Kind == ResourceKind.Fuel ? "fuel" : "energy", Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _classKey = _key.Value with { Car = Info.Driver(_me)?.ClassName ?? "" };
        if (Race.Knowledge.Load(_key.Value, ResourceJson.Default.UseNote) is { } note) _earlier = GameUpdate.Between(Info.Sim, note.GameBuild, Info.GameBuild) ? note.AsHint() : note;
        else if (Race.Knowledge.Load(_classKey, ResourceJson.Default.UseNote) is { } hint) _earlier = hint.AsHint();
        _settings = null;       // work it out again
    }

    /// <summary>What was loaded stays as it was: storing twice counts nothing twice.</summary>
    public override void Store()
    {
        if (_me < 0 || _key is not { } key) return;
        var note = _earlier.With(Race.Laps[_me].All, Kind, Race.Settings.MostFuelPerLap);
        if (ReferenceEquals(note, _earlier)) return;
        note = note with { GameBuild = Info.GameBuild };
        Race.Knowledge.Save(key, note, ResourceJson.Default.UseNote);
        if (_classKey.Car.Length > 0) Race.Knowledge.Save(_classKey, note, ResourceJson.Default.UseNote);
    }

    public override void Update()
    {
        if (Race.Me < 0)
        {
            Available = false;
            Level = _level = LapsLeft = Margin = ToAdd = ToSet = SaveTarget = float.NaN;
            return;
        }
        if (Race.Me != _me) (_me, _seen, _met) = (Race.Me, 0, false);
        if (_key is null) Recall();
        var level = Kind == ResourceKind.Fuel ? Frame.Player.FuelLitres : Frame.PlayerCar.EnergyFraction * 100;
        Available = level >= 0;
        Level = Available ? level : float.NaN;
        if (Available)
        {
            var share = Frame.Player.FuelFraction;
            Capacity = Kind == ResourceKind.Energy ? 100 : Info.PlayerCar.TankLitres > 0 ? Info.PlayerCar.TankLitres : share > 0 ? Level / share : float.NaN;
            if (!_met) (_met, Used) = (true, Frame.PlayerCar.LapsCompleted > 0 || Race.Session is { IsRace: true, Racing: true, SawStart: false } ? float.NaN : 0);
            if (_level > Level) Used += _level - Level;
            // Perhaps it was filled while nobody looked: then nobody knows what was burnt.
            if (Race.Session.Away > 0 && !(_level >= Level && _stops >= 0 && _stops == StopsIfOut)) Used = float.NaN;
        }
        _stops = StopsIfOut;
        // In the garage the driver changes the filling himself. Out on the track it may be a teammate who burns it.
        _level = Frame.Player.Driving || !Race.Pits[_me].InLane ? Level : float.NaN;
        Learn(Race.Laps[_me].All, Race.Settings);
        Plan(Race.Settings);
    }

    /// <summary>After a lap, a change of the settings or of the kind of tyre: what does a lap cost?</summary>
    private void Learn(ReadOnlySpan<LapRecord> laps, RaceSettings settings)
    {
        var wet = Race.Tyres.Kind(_me) == TyreKind.Wet;
        if (laps.Length == _seen && wet == _wet && ReferenceEquals(settings, _settings)) return;
        (_wet, _settings) = (wet, settings);
        for (; _seen < laps.Length; _seen++)
        {
            if (!laps[_seen].CountsForFuel) continue;
            var use = UseNote.Of(laps[_seen], Kind);
            if (float.IsNaN(use)) Used = float.NaN;     // a teammate drove it
            else if (use > 0 && use < settings.MostFuelPerLap) LastLap = use;
        }
        Span<float> own = stackalloc float[MostLaps];
        var wanted = Math.Clamp(settings.FuelLaps, 1, MostLaps);
        var known = UseNote.Newest(laps, Kind, wet, settings.MostFuelPerLap, own[..Math.Max(wanted, ThirstyLaps)]);
        var (earlier, margin) = (Earlier(laps, wet, own[..known]), 1 + (settings.FuelMargin / 100));
        LapsKnown = Math.Min(known, wanted);
        PerLap = Pick(own[..LapsKnown], wanted, earlier.PerLap, settings.FuelPercentile) * margin;
        _thirsty = Math.Max(PerLap, Pick(own[..Math.Min(known, ThirstyLaps)], ThirstyLaps, earlier.PerLap, (settings.FuelPercentile + 100) / 2) * margin);
        Noise = known >= 3 ? UseNote.SpreadOf(own[..Math.Min(known, ThirstyLaps)]) : earlier.Noise;
    }

    /// <summary>What stands in for the laps that are still missing: this kind of tyre in earlier sessions, else the other kind.</summary>
    private LapUse Earlier(ReadOnlySpan<LapRecord> laps, bool wet, ReadOnlySpan<float> own)
    {
        var note = wet ? _earlier.Wet : _earlier.Dry;
        if (own.Length >= 2 && MathF.Abs((Pick(own, own.Length, float.NaN, 50) / note.PerLap) - 1) > SomethingElse) return LapUse.Unknown;
        if (note.Laps > 0) return note;
        if (own.Length > 0) return LapUse.Unknown;
        Span<float> others = stackalloc float[5];
        var known = UseNote.Newest(laps, Kind, !wet, Race.Settings.MostFuelPerLap, others);
        return known > 0 ? new LapUse(Pick(others[..known], known, float.NaN, 50), float.NaN, 0) : !float.IsNaN(note.PerLap) ? note : wet ? _earlier.Dry : _earlier.Wet;
    }

    /// <summary>The lap at this percentile of <paramref name="wanted"/> laps, the missing ones filled up with <paramref name="filler"/> when there is one. Between two laps the thirstier one.</summary>
    private static float Pick(ReadOnlySpan<float> laps, int wanted, float filler, int percentile)
    {
        Span<float> all = stackalloc float[MostLaps];
        laps.CopyTo(all);
        all[laps.Length..].Fill(filler);
        all = all[..(float.IsNaN(filler) ? laps.Length : wanted)];
        if (all.Length == 0) return float.NaN;
        all.Sort();
        return all[((Math.Clamp(percentile, 0, 100) * (all.Length - 1)) + 99) / 100];
    }

    private void Plan(RaceSettings settings)
    {
        var reserve = Kind == ResourceKind.Fuel ? settings.FuelReserve : EnergyReserve;
        var toGo = LapsToGo();
        LapsLeft = Math.Max(0, Level - reserve) / PerLap;
        Margin = LapsLeft - toGo;
        var target = (Level - reserve) / toGo;
        SaveTarget = target < PerLap && target > PerLap * (1 - MostSaving) ? target : float.NaN;

        var need = (toGo * _thirsty) + reserve - Level;
        (Need, Reserve) = (need, reserve);
        var room = Capacity - (Race.Pits[_me].InLane ? Level : Math.Min(Level, reserve));
        ToAddIsFullTank = need > room - (ToAddIsFullTank ? Play : 0);
        if (need > room) need = room;
        if (!(need <= ToAdd && need > ToAdd - 1 - Play)) ToAdd = Math.Max(0, MathF.Ceiling(need));
        // Counted from the line on, so that the number stands still for a lap.
        var after = Race.Pits[_me].InLane ? toGo : MathF.Floor(toGo);
        var isEnergy = Kind == ResourceKind.Energy;
        ToSet = !Info.Sim.FillsUpTo() || !(ToAdd > 0 || (isEnergy && Other.ToAdd > 0)) ? ToAdd
            : Other.Available && !isEnergy ? float.NaN : Math.Min(Capacity, MathF.Ceiling((after * _thirsty) + reserve));

        if (LapsLeft > LowLaps * 2) _low = false;
        if (_low || !(LapsLeft < LowLaps) || Margin >= 0 || Race.Laps[_me].Finished) return;
        _low = true;
        Race.Events.Add(RaceEventKind.TankLow, _me, (int)Kind, LapsLeft);
    }

    /// <summary>Laps to the latest flag that is still likely, with the rest of this one and of the formation lap. NaN outside of races and while nobody knows.</summary>
    private float LapsToGo()
    {
        ref readonly var car = ref Frame.PlayerCar;
        var total = Race.Finish.LapsTotalSafe;
        // Who waits on the grid right before the line has a whole formation lap to come, who waits half a lap away only the rest.
        _rolling = car.LapFraction < 0.9f || (_rolling && Race.Session.Phase == SessionPhase.Formation);
        if (!Race.Session.IsRace || total < 0 || !car.InWorld) return float.NaN;
        if (Race.Laps[_me].Finished) return 0;
        _total.Take(total, Race.Now, total > _total.Value ? 0 : CalmTotal, out _);
        // In the formation lap iRacing counts a lap at the line and takes it back some seconds later.
        if (Race.Session.Phase < SessionPhase.Racing) return _total.Value + (Kind == ResourceKind.Fuel ? FormationLap * (1 - car.LapFraction + (_rolling ? 0 : 1)) : 0);
        return (float)Math.Max(0, _total.Value - car.RaceDistance);
    }
}
