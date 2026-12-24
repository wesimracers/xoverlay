using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>How the driver uses fuel here when he does not save: use per lap and the share of the lap on neither pedal.</summary>
internal sealed record NormalUse(float PerLap, float Coasting, int Laps) : KnowledgeDocument;

/// <summary>
/// What saving has cost. Every clean lap is compared with what the class drove in the same minutes, without the seconds lost in
/// traffic; then the saving laps with the normal ones.
/// </summary>
internal sealed class StrategySaving(RaceState race)
{
    /// <summary>So much less fuel, or so much more of the lap on neither pedal, makes a saving lap.</summary>
    private const float LessFuel = 0.03f, MoreCoasting = 0.03f;
    /// <summary>He is saving when so many of the last laps say so. Two lists of laps can be compared from Few on, with Enough it is measured.</summary>
    private const int Lately = 4, MostOfThem = 3, Few = 2, Enough = 5;
    /// <summary>Seconds in which laps of others belong to the same minutes.</summary>
    private const double SameMinutes = 200;
    /// <summary>Litres that lifting a metre earlier saves on a long straight, metres that are never exceeded, straights worth lifting on, and how many of them.</summary>
    private const float LitresPerMetre = 0.0006f, LongestLift = 150, ShortestStraight = 300;
    private const int Straights = 4;

    private const float LeastPrice = 0.3f, HighestPrice = 30;

    private readonly List<Lap> _laps = [];
    private NormalUse? _known;
    private bool _recalled;

    /// <param name="Against">Seconds slower than the class at that time, NaN when the lap says nothing about pace.</param>
    private readonly record struct Lap(int Number, float Against, float Use, float Coasting, TyreKind Tyre);

    /// <summary>What saving costs this driver, as a multiple of what it usually costs: 1 until his own laps have shown it.</summary>
    public float Price { get; private set; } = 1;

    public void Reset()
    {
        _laps.Clear();
        (_known, _recalled, Price) = (null, false, 1);
    }

    private KnowledgeKey Key => new("normal-use", race.Info.Sim, race.Info.Track.Key, race.Info.PlayerCar.Path);

    private bool IsEnergy => race.Energy.Available;

    public void TakeLap(in LapRecord lap)
    {
        if (!lap.CountsForFuel || TyreMark.KindOf(lap.Tyre) is var tyre && tyre == TyreKind.Unknown) return;
        _laps.Add(new Lap(lap.Number, lap.CountsForPace ? lap.Time - (lap.TrafficCost > 0 ? lap.TrafficCost : 0) - ClassPace(lap.EndedAt) : float.NaN, IsEnergy ? lap.EnergyUsed : lap.FuelUsed, float.NaN, tyre));
    }

    /// <summary>What the pedals say about the last lap comes some seconds after the lap itself.</summary>
    public void TakeDriving(LapDriving? driving)
    {
        for (var i = _laps.Count - 1; i >= 0 && driving is not null; i--)
            if (_laps[i].Number == driving.Lap) _laps[i] = _laps[i] with { Coasting = driving.Coasting };
    }

    /// <summary>Middle of the newest laps of the others in the class, 0 with fewer than three.</summary>
    private float ClassPace(double at)
    {
        Span<float> times = stackalloc float[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < Frame.MaxCars; car++)
            if (car != race.Me && race.SameClass(car, race.Me) && race.Laps[car].All is [.., { CountsForPace: true } lap] && at - lap.EndedAt < SameMinutes) times[count++] = lap.Time;
        times[..count].Sort();
        return count < 3 ? 0 : times[count / 2];
    }

    private NormalUse? Known()
    {
        if (_recalled || race.Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 }) return _known;
        _recalled = true;
        return _known = race.Knowledge.Load(Key, StrategyJson.Default.NormalUse) is { Laps: > 0 } note && !GameUpdate.Between(race.Info.Sim, note.GameBuild, race.Info.GameBuild) ? note : null;
    }

    public void Store()
    {
        if (_laps.Count < Enough || race.Info is not { Track.Key.Length: > 0, PlayerCar.Path.Length: > 0 } || NormalNow() is not { Laps: >= Enough } note) return;
        race.Knowledge.Save(Key, note with { GameBuild = race.Info.GameBuild }, StrategyJson.Default.NormalUse);
    }

    /// <summary>The thirsty fifth of his laps, and those with the least coasting: today or in an earlier session. Whoever saves from the first lap to the last has no normal lap.</summary>
    private NormalUse? NormalNow()
    {
        if (_laps.Count < Few) return Known();
        List<float> uses = [.. _laps.Where(lap => lap is { Tyre: TyreKind.Dry, Use: > 0 }).Select(lap => lap.Use).Order()];
        List<float> coasting = [.. _laps.Where(lap => lap is { Tyre: TyreKind.Dry, Coasting: >= 0 }).Select(lap => lap.Coasting).Order()];
        var now = new NormalUse(uses.Count == 0 ? float.NaN : uses[uses.Count * 4 / 5], coasting.Count == 0 ? float.NaN : coasting[coasting.Count / 5], uses.Count);
        return Known() is { } known ? now with { PerLap = float.MaxNumber(now.PerLap, known.PerLap), Coasting = float.MinNumber(now.Coasting, known.Coasting) } : now;
    }

    /// <summary>Null when he does not save and the plan does not ask for it.</summary>
    public SavingBill? BillOf(StrategyAnswer answer)
    {
        var (lift, where) = answer.Plan is { Save: > 0 } plan ? LiftFor(plan.Save) : (float.NaN, []);
        var normal = NormalNow();
        var tyre = race.Tyres.Kind(race.Me);
        var laps = _laps.Where(lap => lap.Tyre == tyre).ToList();
        bool Saves(Lap lap) => normal is not null && (lap.Use < normal.PerLap * (1 - LessFuel) || lap.Coasting > normal.Coasting + MoreCoasting);
        var isSaving = laps.Count >= MostOfThem && laps.TakeLast(Lately).Count(Saves) >= MostOfThem;
        if (!isSaving && float.IsNaN(lift)) return null;
        List<float> saving = [.. laps.Where(lap => Saves(lap) && !float.IsNaN(lap.Against)).Select(lap => lap.Against)], usual = [.. laps.Where(lap => !Saves(lap) && !float.IsNaN(lap.Against)).Select(lap => lap.Against)];
        var known = saving.Count >= Few && usual.Count >= Few;
        var perLap = known ? saving.Average() - usual.Average() : float.NaN;
        // The bill and the plan must speak of the same price, or one says "save" and the other that it is too dear.
        var share = known ? 1 - (laps.Where(Saves).Average(lap => lap.Use) / normal!.PerLap) : 0;
        if (share >= LessFuel) Price = Math.Clamp(perLap / (StrategyBrain.SavingCost * share * share * race.Pace[race.Me].Typical / 95), LeastPrice, HighestPrice) is > 0 and var price ? price : 1;
        var trust = !known ? Trust.Unknown : saving.Count >= Enough && usual.Count >= Enough ? Trust.Measured : Trust.Estimated;
        return new SavingBill(perLap, perLap * saving.Count, answer.ExtraStop, saving.Count, usual.Count, lift, where, trust);
    }

    /// <summary>The longest straights first, the same metres before each corner behind them.</summary>
    private (float Metres, IReadOnlyList<int> At) LiftFor(float perLap)
    {
        var straights = Straight.Of(race.Track, ShortestStraight, Straights);
        if (straights.Length == 0) return (float.NaN, []);
        var litres = race.Energy.Limiting ? perLap * race.Fuel.PerLap / race.Energy.PerLap : perLap;
        return (Math.Min(LongestLift, litres / LitresPerMetre / straights.Length), [.. straights.Select(straight => straight.Corner)]);
    }
}
