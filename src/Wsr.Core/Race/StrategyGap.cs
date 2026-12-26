namespace Wsr.Core.Race;

/// <summary>
/// What is normal for a class, measured on 157 real endurance races (a million laps, 2021 to 2026). Percent of a lap, unless the
/// name says something else; seconds are those of a lap of 95 s.
/// </summary>
internal sealed record StrategyClass(params string[] Names)
{
    /// <summary>The gap between two cars after n laps lies about Wide * n^Power around what their pace says. A difference in pace counts for Kept of itself and fades over Fades laps.</summary>
    public float Wide { get; init; } = 0.94f;
    public float Power { get; init; } = 0.73f;
    public float Kept { get; init; } = 0.91f;
    public float Fades { get; init; } = 49;
    /// <summary>The same for the question who is in front after n laps. Passing is hard: Held * n^0.75 has to be overcome on top.</summary>
    public float FrontWide { get; init; } = 0.77f;
    public float FrontPower { get; init; } = 0.83f;
    public float FrontKept { get; init; } = 0.94f;
    public float FrontFades { get; init; } = 49;
    public float Held { get; init; } = 0.65f;
    /// <summary>Seconds per lap that one more lap of age costs on the tyres, and a lap within a second behind a car of the own class.</summary>
    public float Fade { get; init; } = 0.06f;
    public float Stuck { get; init; } = 0.3f;

    private static readonly StrategyClass[] All =
    [
        new("gt4") { Wide = 1.03f, Fade = 0.05f, Stuck = 0.25f },
        new("gt3") { FrontWide = 0.71f, FrontPower = 0.81f, FrontKept = 0.92f, FrontFades = 50, Held = 0.59f, Fade = 0.08f, Stuck = 0.21f },
        new("gtp", "hyper", "lmdh", "lmh", "499p", "lmp1") { Wide = 1.36f, Power = 0.6f, Kept = 0.73f, Fades = 71, FrontWide = 0.7f, FrontPower = 0.76f, FrontKept = 0.57f, FrontFades = 37, Held = 0.49f, Fade = 0.065f, Stuck = 0.36f },
        new("lmp2", "p217") { Wide = 1.41f, Power = 0.69f, Kept = 0.82f, Fades = 54, FrontWide = 0.97f, FrontPower = 0.84f, FrontKept = 0.88f, FrontFades = 50, Held = 0.76f, Fade = 0.06f, Stuck = 0.46f },
        new("lmp3", "p320") { Wide = 1.31f, Power = 0.69f, Kept = 0.98f, Fades = 39, FrontWide = 0.95f, FrontPower = 0.82f, FrontKept = 0.96f, FrontFades = 95, Held = 0.57f, Fade = 0.05f, Stuck = 0.45f },
        new(""),
    ];

    /// <param name="name">Of the class, with that of the car behind it: not every game names its classes.</param>
    public static StrategyClass Of(string name)
    {
        foreach (var known in All)
            if (IsOneOf(name, known.Names)) return known;
        return All[^1];
    }

    public static string NameOf(Model.DriverEntry? driver) => driver is null ? "" : $"{driver.ClassName} {driver.CarPath}";

    public static bool IsOneOf(string name, params ReadOnlySpan<string> words)
    {
        foreach (var word in words)
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

/// <summary>
/// Will he catch him? Forecasts of gaps lose their value much faster than most tools say: the error grows with about n^0.7 over n
/// laps, and half of today's difference in pace is gone after some laps.
/// </summary>
internal static class StrategyGap
{
    /// <summary>While the track dries or gets wet the gaps spread twice as much. In simulators passing is easier than in reality: a third of the hold-up is left.</summary>
    private const float Changing = 2, HoldUp = 0.35f;
    /// <summary>With real races 8 of 10 gaps were within so many spreads.</summary>
    private const float Usual = 1.05f, Meeting = 1.15f;
    /// <summary>Contact: closer than this many seconds. Farther than so many laps nobody can see.</summary>
    private const float Contact = 0.5f;
    private const int Farthest = 30;
    /// <summary>Laps: a range wider than this, and half as wide again as the number itself, says nothing.</summary>
    private const float Widest = 8, WidestShare = 1.5f;
    private const float LikelyEnough = 0.7f;

    /// <param name="gap">Seconds the chaser is behind.</param>
    /// <param name="faster">Seconds per lap the chaser is faster.</param>
    /// <param name="until">Laps until one of the two stops or the race ends: contact after that is none.</param>
    /// <param name="ranges">How wide the ranges must be here today.</param>
    public static CatchForecast Of(StrategyClass usual, float gap, float faster, float lap, int laps, float until, bool changing, StrategyRanges ranges, int cleanLaps)
    {
        var (g, d) = (gap / lap * 100, -faster / lap * 100);
        var more = changing ? Changing : 1;
        laps = Math.Max(1, laps);
        var expected = After(usual, g, d, laps);
        var width = Spread(usual, laps) * ranges.WidthAt(laps) * more;
        var (likely, earliest, latest) = gap is >= 0 and < Contact ? (0f, 0f, 0f) : (float.NaN, float.NaN, float.NaN);
        var met = 0f;
        for (var n = 1; n <= Farthest && float.IsNaN(latest) && gap > 0; n++)
        {
            met = Math.Max(met, HasMet(g - (Contact / lap * 100), g - After(usual, g, d, n), Spread(usual, n) * ranges.WidthAt(n) / Meeting * more));
            if (met >= 0.1f && float.IsNaN(earliest)) earliest = n;
            if (met >= 0.5f && float.IsNaN(likely)) likely = n;
            if (met >= 0.9f) latest = n;
        }
        if (float.IsNaN(latest) && met >= LikelyEnough) latest = Farthest;
        // Without an end the range says nothing, and what comes after a stop is another story.
        if (!(likely <= until) || float.IsNaN(latest) || latest - earliest > Math.Max(Widest, likely * WidestShare) || (faster <= 0 && gap >= Contact)) likely = float.NaN;
        var percent = lap / 100;
        return new CatchForecast(gap, faster, likely, earliest, latest, laps, expected * percent, (expected - width) * percent, (expected + width) * percent,
            InFront(usual, gap, faster, lap, laps, ranges.WidthAt(laps) / Usual * more), cleanLaps, Trust.Estimated);
    }

    /// <summary>
    /// Chance that a gap that has to shrink by one number and is expected to shrink by another has been closed at least once. It swings,
    /// so once is easier than at the end; Swings says how much of the spread is that and how much is a pace we do not know. With recorded
    /// races the ranges that follow from it are right in more than 9 of 10 cases.
    /// </summary>
    private static float HasMet(float needed, float shrinks, float spread)
    {
        const float swings = 0.3f;
        if (needed <= 0) return 1;
        var (direct, back) = ((shrinks - needed) / spread, (shrinks + needed) / spread);
        // exp(2 needed shrinks / spread²) times the bell curve below -back, written so that it cannot run over.
        var twice = back > 0 ? MathF.Exp(-direct * direct / 2) * Tail(back) : MathF.Exp(2 * needed * shrinks / (spread * spread)) * Bell(-back);
        return Math.Min(1, Bell(direct) + (swings * twice));
    }

    /// <summary>The share of a bell curve below a value, and what is left above it, without the factor exp(-value²/2).</summary>
    private static float Bell(float value) => value > 0 ? 1 - (MathF.Exp(-value * value / 2) * Tail(value)) : MathF.Exp(-value * value / 2) * Tail(-value);

    private static float Tail(float value)
    {
        var t = 1 / (1 + (0.2316419f * value));
        return t * (0.319381530f + (t * (-0.356563782f + (t * (1.781477937f + (t * (-1.821255978f + (t * 1.330274429f)))))))) / MathF.Sqrt(MathF.Tau);
    }

    /// <summary>Chance that a car that is so many seconds behind and so much faster per lap is in front after so many laps.</summary>
    public static float InFront(StrategyClass usual, float gap, float faster, float lap, float laps, float scale)
    {
        var (g, d) = (gap / lap * 100, -faster / lap * 100);
        // Whoever is in front already has the hold-up on his side.
        var held = HoldUp * usual.Held * MathF.Pow(laps, 0.75f) * (gap >= 0 ? 1 : -1);
        var expected = g + (usual.FrontKept * MathF.Exp(-laps / usual.FrontFades) * laps * d) + held;
        return Below(-expected, usual.FrontWide * MathF.Pow(laps, usual.FrontPower) * scale);
    }

    public static float After(StrategyClass usual, float gap, float slower, float laps) => gap + (usual.Kept * MathF.Exp(-laps / usual.Fades) * laps * slower);

    /// <summary>Percent of a lap: how far a gap is off its forecast after so many laps, as a standard deviation.</summary>
    public static float Spread(StrategyClass usual, float laps) => usual.Wide * MathF.Pow(laps, usual.Power);

    /// <summary>
    /// The same up to the flag, with everybody's stops: seconds that the gap of two cars may be off, and for how many of the laps to go their difference in pace counts.
    /// </summary>
    public static (float Spread, float Laps) ToTheFlag(StrategyClass usual, float laps, float lap) => (Spread(usual, laps) * 1.2f * lap / 100, laps * 0.9f / (1 + (laps / 60)));

    /// <summary>Chance that something with this spread around 0 is below a value.</summary>
    public static float Below(float value, float spread) => 1 / (1 + MathF.Exp(-1.7f * value / spread));
}

/// <summary>How wide the ranges of gap forecasts must be in this game, see <see cref="StrategyRanges"/>.</summary>
internal sealed record RangeNote(float Five, float Ten) : Knowledge.KnowledgeDocument;

/// <summary>
/// Keeps the ranges honest. For every car it makes a silent forecast of the gap to the next car of its class, five and ten laps
/// ahead, and looks later whether the gap was inside. Each miss makes the ranges wider, each hit a little narrower, until 8 of 10
/// are right, whatever game and whoever drives.
/// </summary>
internal sealed class StrategyRanges(RaceState race)
{
    private const float Step = 0.06f, Misses = 0.2f, Narrowest = 0.3f, Widest = 5;
    /// <summary>Spreads to either side before anything was learned, from recorded races.</summary>
    private static readonly RangeNote Start = new(1.15f, 1.4f);
    private readonly Said[] _five = new Said[Model.Frame.MaxCars], _ten = new Said[Model.Frame.MaxCars];
    private bool _hasNews;

    /// <param name="Target">The car in front, -1 = nothing is being checked.</param>
    /// <param name="Spread">Seconds.</param>
    private readonly record struct Said(int Target, int Lap, float Expected, float Spread);

    public float Five { get; private set; } = Start.Five;
    public float Ten { get; private set; } = Start.Ten;

    /// <summary>Half of the range after so many laps, in usual spreads.</summary>
    public float WidthAt(float laps) => Five * MathF.Pow(Math.Clamp(laps, 1, 20) / 5, Math.Clamp(MathF.Log2(Ten / Five), -0.2f, 0.9f));

    public void Reset()
    {
        (Five, Ten, _hasNews) = (Start.Five, Start.Ten, false);
        Array.Fill(_five, new Said(-1, 0, 0, 0));
        Array.Fill(_ten, new Said(-1, 0, 0, 0));
    }

    public void Forget(int car) => _five[car] = _ten[car] = new Said(-1, 0, 0, 0);

    private Knowledge.KnowledgeKey Key => new("gap-ranges", race.Info.Sim);

    public void Begin()
    {
        if (race.Knowledge.Load(Key, StrategyJson.Default.RangeNote) is { Five: > 0, Ten: > 0 } note) (Five, Ten) = (Math.Clamp(note.Five, Narrowest, Widest), Math.Clamp(note.Ten, Narrowest, Widest));
    }

    public void Store()
    {
        if (_hasNews) race.Knowledge.Save(Key, new RangeNote(Five, Ten) { GameBuild = race.Info.GameBuild }, StrategyJson.Default.RangeNote);
    }

    /// <summary>A car has finished a lap: check what is due, and say what comes next.</summary>
    /// <param name="ahead">The next car of the class in front, -1 when there is none.</param>
    public void TakeLap(int car, int lap, int ahead, StrategyField field, StrategyClass usual)
    {
        Five = Check(ref _five[car], car, lap, 5, field, Five);
        Ten = Check(ref _ten[car], car, lap, 10, field, Ten);
        if (ahead < 0 || race.Pace[car].CleanLaps < 3 || race.Pace[ahead].CleanLaps < 3 || race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter || race.Pits[car].InLane || race.Pits[ahead].InLane) return;
        var (one, two) = (race.Pace[car].Forecast, race.Pace[ahead].Forecast);
        // Like the forecasts that are asked for: far away nobody is anybody's rival.
        if (field.Lead(ahead, car) is not (> 0 and var gap) || gap > one * 0.15f) return;
        if (_five[car].Target < 0) _five[car] = Say(5);
        if (_ten[car].Target < 0) _ten[car] = Say(10);

        Said Say(int laps) => new(ahead, lap, StrategyGap.After(usual, gap / one * 100, (one - two) / one * 100, laps) * one / 100, StrategyGap.Spread(usual, laps) * one / 100);
    }

    private float Check(ref Said said, int car, int lap, int laps, StrategyField field, float width)
    {
        if (said.Target < 0 || lap < said.Lap + laps) return width;
        var (target, expected, spread, isDue) = (said.Target, said.Expected, said.Spread, lap == said.Lap + laps);
        said = new Said(-1, 0, 0, 0);
        // A stop of one of the two was not part of the forecast.
        if (!isDue || race.Pits[car].StintLaps < laps || race.Pits[target].StintLaps < laps - 1 || race.Pits[car].InLane || race.Pits[target].InLane || field.Lead(target, car) is var gap && float.IsNaN(gap)) return width;
        _hasNews = true;
        return Math.Clamp(width * MathF.Exp(Step * ((MathF.Abs(gap - expected) > width * spread ? 1 : 0) - Misses)), Narrowest, Widest);
    }
}
