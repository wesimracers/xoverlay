using System.Text.Json.Serialization;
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
    /// <summary>What a lap behind the pace car costs as a share of a racing lap: 0.47 and 0.57 in recorded races.</summary>
    private const float FormationLap = 0.6f;
    private const float MostSaving = 0.15f;
    /// <summary>What earlier sessions say is thrown away when this one differs by more: other rules, another way to drive.</summary>
    private const float SomethingElse = 0.1f;
    /// <summary>In one half of the lap more flows than in the other. Without some play the rounded number would jump up and down.</summary>
    private const float Play = 0.3f;
    private const float LowLaps = 2;

    private UseNote _earlier = new();
    private KnowledgeKey? _key;
    private KnowledgeKey _classKey;
    private RaceSettings? _settings;
    private int _me = -1, _seen;
    private float _level = float.NaN, _thirsty = float.NaN;
    private bool _met, _wet, _low;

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
    /// <summary>Laps too many (+) or too few (-) at the finish without another stop.</summary>
    public float Margin { get; private set; } = float.NaN;
    /// <summary>
    /// What to add at the next stop to reach the finish: leans to the thirsty laps, plus reserve, rounded up, never more than
    /// fits. On track that means a tank driven empty first, in the pit lane the room there is now. 0 when enough.
    /// </summary>
    public float ToAdd { get; private set; } = float.NaN;
    /// <summary>The finish needs more than the tank can take, so another stop is unavoidable.</summary>
    public bool ToAddIsFullTank { get; private set; }
    /// <summary>Use per lap that would avoid the stop. NaN when already enough, or when it would take more than 15% saving.</summary>
    public float SaveTarget { get; private set; } = float.NaN;
    /// <summary>Of fuel and energy, this one runs out first.</summary>
    public bool Limiting => Available && (!Other.Available || LapsLeft <= Other.LapsLeft);

    private ResourcePlan Other => Kind == ResourceKind.Fuel ? Race.Energy : Race.Fuel;

    public override void Reset()
    {
        (_earlier, _key) = (new UseNote(), null);
        (_settings, _me, _seen, _level, _thirsty) = (null, -1, 0, float.NaN, float.NaN);
        _met = _wet = _low = Available = ToAddIsFullTank = false;
        Level = Capacity = LastLap = PerLap = Noise = Used = LapsLeft = Margin = ToAdd = SaveTarget = float.NaN;
        LapsKnown = 0;
    }

    /// <summary>
    /// The car may only be known when the driver sits in it, and after the race the game may have forgotten it again. In a new
    /// car the last one of its class gives a first idea.
    /// </summary>
    private void Recall()
    {
        if (Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return;
        _key = new KnowledgeKey(Kind == ResourceKind.Fuel ? "fuel" : "energy", Info.Sim, Info.Track.Key, Info.PlayerCar.Path);
        _classKey = _key.Value with { Car = Info.Driver(_me)?.ClassName ?? "" };
        _earlier = Race.Knowledge.Load(_key.Value, ResourceJson.Default.UseNote) ?? Race.Knowledge.Load(_classKey, ResourceJson.Default.UseNote)?.AsHint() ?? _earlier;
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
            Level = _level = LapsLeft = Margin = ToAdd = SaveTarget = float.NaN;
            return;
        }
        if (Race.Me != _me) (_me, _seen, _met) = (Race.Me, 0, false);
        if (_key is null) Recall();
        Level = Kind == ResourceKind.Fuel ? Frame.Player.FuelLitres : Frame.PlayerCar.EnergyFraction * 100;
        Available = !float.IsNaN(Level);
        if (Available)
        {
            Capacity = Kind == ResourceKind.Energy ? 100 : Info.PlayerCar.TankLitres > 0 ? Info.PlayerCar.TankLitres : Level / Frame.Player.FuelFraction;
            if (!_met) (_met, Used) = (true, Frame.PlayerCar.LapsCompleted > 0 ? float.NaN : 0);
            if (_level > Level) Used += _level - Level;
        }
        _level = Level;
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
        return all[(int)MathF.Ceiling(Math.Clamp(percentile, 0, 100) / 100f * (all.Length - 1))];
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
        var room = Capacity - (Race.Pits[_me].InLane ? Level : Math.Min(Level, reserve));
        ToAddIsFullTank = need > room - (ToAddIsFullTank ? Play : 0);
        need = float.MinNumber(need, room);
        if (!(need <= ToAdd && need > ToAdd - 1 - Play)) ToAdd = Math.Max(0, MathF.Ceiling(need));

        if (LapsLeft > LowLaps * 2) _low = false;
        if (_low || !(LapsLeft < LowLaps) || Margin >= 0 || Race.Laps[_me].Finished) return;
        _low = true;
        Race.Events.Add(RaceEventKind.TankLow, _me, (int)Kind, LapsLeft);
    }

    /// <summary>Laps to the latest flag that is still likely, with the rest of this one. NaN outside of races and while nobody knows.</summary>
    private float LapsToGo()
    {
        ref readonly var car = ref Frame.PlayerCar;
        var total = Race.Finish.LapsTotalSafe;
        if (!Race.Session.IsRace || total < 0 || !car.InWorld) return float.NaN;
        if (Race.Laps[_me].Finished) return 0;
        if (car.LapsCompleted < 0) return total + ((1 - car.LapFraction) * (Race.Session.Racing ? 1 : FormationLap));
        return Math.Max(0, total - car.LapsCompleted - car.LapFraction);
    }
}

/// <summary>Use per lap: the middle one, the spread, and the laps behind it. 0 laps = only a hint, good as long as nothing better is known.</summary>
internal sealed record LapUse(float PerLap, float Noise, int Laps)
{
    public static readonly LapUse Unknown = new(float.NaN, float.NaN, 0);
}

/// <summary>What laps in this car on this track have used so far, litres or percent.</summary>
internal sealed record UseNote : KnowledgeDocument
{
    /// <summary>Earlier sessions together never count for more than this, so that a new season or another way to drive is learned in one evening.</summary>
    private const int KeepLaps = 10;
    private const int MostLaps = 60, FewestLaps = 3;

    public LapUse Dry { get; init; } = LapUse.Unknown;
    public LapUse Wet { get; init; } = LapUse.Unknown;

    /// <summary>Adds the laps of one session, or gives back the same note when they say nothing.</summary>
    public UseNote With(ReadOnlySpan<LapRecord> laps, ResourceKind kind, float most)
    {
        var (dry, wet) = (Add(Dry, laps, kind, false, most), Add(Wet, laps, kind, true, most));
        return ReferenceEquals(dry, Dry) && ReferenceEquals(wet, Wet) ? this : this with { Dry = dry, Wet = wet };
    }

    /// <summary>What another car of the class has used: better than nothing for the first lap, and gone after it.</summary>
    public UseNote AsHint() => this with { Dry = Dry with { Laps = 0 }, Wet = Wet with { Laps = 0 } };

    public static float Of(in LapRecord lap, ResourceKind kind) => kind == ResourceKind.Fuel ? lap.FuelUsed : lap.EnergyUsed;

    /// <summary>The use of the newest laps on this kind of tyre that count, newest first.</summary>
    public static int Newest(ReadOnlySpan<LapRecord> laps, ResourceKind kind, bool wet, float most, Span<float> uses)
    {
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && count < uses.Length; i--)
            if (laps[i].CountsForFuel && (TyreMark.KindOf(laps[i].Tyre) == TyreKind.Wet) == wet && Of(laps[i], kind) is var use && use > 0 && use < most) uses[count++] = use;
        return count;
    }

    /// <summary>As large as a standard deviation, but one strange lap does not blow it up.</summary>
    public static float SpreadOf(ReadOnlySpan<float> uses)
    {
        var (mean, spread) = (0f, 0f);
        foreach (var use in uses) mean += use / uses.Length;
        foreach (var use in uses) spread += MathF.Abs(use - mean) / uses.Length;
        return spread * 1.25f;
    }

    private static LapUse Add(LapUse before, ReadOnlySpan<LapRecord> laps, ResourceKind kind, bool wet, float most)
    {
        Span<float> uses = stackalloc float[MostLaps];
        uses = uses[..Newest(laps, kind, wet, most, uses)];
        if (uses.Length < FewestLaps) return before;
        var spread = SpreadOf(uses);
        uses.Sort();
        var weight = Math.Min(before.Laps, KeepLaps) / (float)(Math.Min(before.Laps, KeepLaps) + uses.Length);
        return weight == 0 ? new LapUse(uses[uses.Length / 2], spread, uses.Length)
            : new LapUse((before.PerLap * weight) + (uses[uses.Length / 2] * (1 - weight)), (before.Noise * weight) + (spread * (1 - weight)), before.Laps + uses.Length);
    }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(UseNote))]
[JsonSerializable(typeof(TyreNote))]
[JsonSerializable(typeof(WetNote))]
internal sealed partial class ResourceJson : JsonSerializerContext;
