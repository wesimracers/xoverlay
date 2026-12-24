using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>The speed of one car right now, in seconds per lap. Every number is NaN until there are enough clean laps.</summary>
public sealed class CarPace
{
    /// <summary>For the next few laps: weighted mean, newest laps count most. A mean, because medians forecast too fast.</summary>
    public float Now { get; internal set; } = float.NaN;
    /// <summary>For long forecasts: a slower weighted mean.</summary>
    public float Forecast { get; internal set; } = float.NaN;
    /// <summary>Median of the last nine clean laps: "a normal lap". Never multiply it by laps to go.</summary>
    public float Typical { get; internal set; } = float.NaN;
    /// <summary>What the driver can do on a free lap (30th percentile). For display only.</summary>
    public float Potential { get; internal set; } = float.NaN;
    /// <summary>Lap-to-lap spread in seconds, blended with what is normal for the class.</summary>
    public float Noise { get; internal set; } = float.NaN;
    /// <summary>Seconds per lap the car gets slower (+) or faster (-) within the running stint, fuel and tyres together: burning fuel hides most of the wear. For the tyres alone see <see cref="TyreBook.Fade"/>.</summary>
    public float Slope { get; internal set; } = float.NaN;
    /// <summary>Clean laps behind these numbers.</summary>
    public int CleanLaps { get; internal set; }
    /// <summary>Confirmed change of pace in seconds per lap against the level before; 0 when steady, and again after the next stop.</summary>
    public float Shift { get; internal set; }
    /// <summary>A first guess as long as there is nothing better: the mean of one or two clean laps, the second lap of a race, or the pace on the other kind of tyre with what that usually makes.</summary>
    internal float Early = float.NaN;
    /// <summary>The kind of tyre these numbers are for.</summary>
    internal TyreKind Tyre;

    internal void Clear()
    {
        Now = Forecast = Typical = Potential = Noise = Slope = Early = float.NaN;
        CleanLaps = 0;
        Shift = 0;
        Tyre = TyreKind.Unknown;
    }
}

/// <summary>What a class drives here on a dry track with some fuel on board.</summary>
internal sealed record PaceDocument(float Lap) : KnowledgeDocument;

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals)]
[JsonSerializable(typeof(PaceDocument))]
internal sealed partial class PaceJson : JsonSerializerContext;

/// <summary>
/// Pace of every car, cleaned from stops, yellows and accidents. Only laps on the same kind of tyre as the newest one and of
/// the same driver count: a mean over wet and dry laps belongs to neither.
/// </summary>
public sealed class PaceBook : RaceModule
{
    /// <summary>Laps: looked at, for the median, needed at all, and needed for the slope. With fewer laps noise looks like a slope.</summary>
    private const int LookBack = 40, Middle = 9, Enough = 3, EnoughForSlope = 8;
    /// <summary>A lap that is slower than the median by more than this counts as no slower: one spin must not colour ten laps.</summary>
    private const float SlowestCounted = 1.02f;
    /// <summary>Shares of a lap: normal spread before the class has shown its own, the smallest that is believed, and how much a stint usually changes per lap.</summary>
    private const float UsualNoise = 0.006f, LeastNoise = 0.003f, UsualSlope = 0.0004f;
    /// <summary>Share of a lap that a car gains when it takes off its wet tyres in time: 10 to 11% in a recorded race, in all classes.</summary>
    internal const float DryGain = 0.1f;
    /// <summary>A lap in the race against one in qualifying.</summary>
    private const float QualifyingToRace = 1.025f;
    private readonly CarPace[] _cars = new CarPace[Frame.MaxCars];
    private readonly Watch[] _watches = new Watch[Frame.MaxCars];
    private readonly Dictionary<int, float> _learned = [];
    private RaceInfo? _info;
    private bool _dry;

    public PaceBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarPace();
        Reset();
    }

    public CarPace this[int car] => _cars[car];

    /// <summary>Median of <see cref="CarPace.Now"/> over a class, NaN when unknown.</summary>
    public float ClassNow(int classId) => MedianOfClass(classId, guess: false);

    /// <summary>The same with the first guesses of the first laps.</summary>
    internal float ClassGuess(int classId) => MedianOfClass(classId, guess: true);

    private float MedianOfClass(int classId, bool guess)
    {
        Span<float> all = stackalloc float[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < _cars.Length; car++)
        {
            if (Info.Driver(car)?.ClassId != classId) continue;
            var pace = _cars[car].Now;
            if (guess && !(pace > 0)) pace = _cars[car].Early > 0 ? _cars[car].Early : LapOnShow(Frame.Cars[car]);
            if (pace > 0) all[count++] = pace;
        }
        return MedianOf(all[..count]);
    }

    /// <summary>Whoever joins a running race sees the last lap of every car at once. Not the first lap, which contains the start, and none through the pits.</summary>
    private static float LapOnShow(in CarSample sample) => sample is { LapsCompleted: >= 2, LastLap: > 0 } && sample.LastLap < sample.BestLap * 1.07f ? sample.LastLap : float.NaN;

    /// <summary>What this class drives here when it is dry, from earlier sessions: for the first laps of a race. NaN when unknown.</summary>
    internal float Learned(int classId)
    {
        if (_learned.TryGetValue(classId, out var known)) return known;
        if (Info.Track.Key.Length == 0 || NameOf(classId) is not { Length: > 0 } name) return float.NaN;
        return _learned[classId] = Race.Knowledge.Load(KeyOf(name), PaceJson.Default.PaceDocument)?.Lap ?? float.NaN;
    }

    public override void Store()
    {
        if (!_dry || Info.Track.Key.Length == 0) return;
        var done = new HashSet<int>();
        foreach (var driver in Info.Drivers)
        {
            if (driver is not { IsPaceCar: false } || !done.Add(driver.ClassId) || NameOf(driver.ClassId) is not { Length: > 0 } name) continue;
            // In qualifying the tanks are empty and the track is free, no race is like that: it only helps out where nothing else is known.
            var lap = Race.Session.Kind != SessionKind.Qualifying ? ClassNow(driver.ClassId) : float.IsNaN(Learned(driver.ClassId)) ? ClassGuess(driver.ClassId) * QualifyingToRace : float.NaN;
            if (lap > 0) Race.Knowledge.Save(KeyOf(name), new PaceDocument(MathF.Round(lap, 2)) { GameBuild = Info.GameBuild }, PaceJson.Default.PaceDocument);
        }
    }

    public override void Reset()
    {
        for (var car = 0; car < _cars.Length; car++) Forget(car);
        _learned.Clear();
        (_info, _dry) = (null, false);
    }

    public override void Forget(int car)
    {
        _cars[car].Clear();
        _watches[car] = Watch.New;
    }

    public override void Update()
    {
        if (!ReferenceEquals(_info, Info)) CompareDrivers();
        _dry = Frame.Weather.Wetness <= 2;
        for (var car = 0; car < _cars.Length; car++)
        {
            var laps = Race.Laps[car].All;
            ref var watch = ref _watches[car];
            if (laps.Length <= watch.Seen) continue;
            Learn(car, laps);
            for (var i = watch.Seen; i < laps.Length; i++) LookForChange(car, laps[i]);
            watch.Seen = laps.Length;
        }
    }

    /// <summary>Another driver in the same car has another pace.</summary>
    private void CompareDrivers()
    {
        for (var car = 0; _info is { } old && car < Info.Drivers.Count; car++)
        {
            if (Info.Driver(car) is not { } driver || old.Driver(car) is not { } before || driver.EntryId != before.EntryId || driver.Name == before.Name || before.Name.Length == 0) continue;
            var laps = Race.Laps[car].All;
            Forget(car);
            (_watches[car].Seen, _watches[car].From) = (laps.Length, laps is [.., var last] ? last.Number + 1 : 0);
        }
        _info = Info;
    }

    /// <summary>The first two laps of a race belong to the start.</summary>
    private bool Counts(in LapRecord lap) => lap.CountsForPace && !(Race.Session.IsRace && lap.Number <= 2);

    private void Learn(int car, ReadOnlySpan<LapRecord> laps)
    {
        Span<float> times = stackalloc float[LookBack], free = stackalloc float[LookBack], stint = stackalloc float[LookBack], age = stackalloc float[LookBack];
        var (count, freeCount, stintCount) = (0, 0, 0);
        var pace = _cars[car];
        // The first lap on other tyres shows the change, long before one of them counts.
        var (shift, tyre, old) = (pace.Shift, TyreMark.KindOf(laps[^1].Tyre), float.MinNumber(pace.Forecast, pace.Early));
        var guess = (pace.Tyre, tyre) switch { (TyreKind.Dry, TyreKind.Wet) => old * (1 + DryGain), (TyreKind.Wet, TyreKind.Dry) => old * (1 - DryGain), _ => pace.Early };
        var newest = default(LapRecord);
        for (var i = laps.Length - 1; i >= 0 && count < LookBack; i--)
        {
            ref readonly var lap = ref laps[i];
            if (lap.Number < _watches[car].From || TyreMark.KindOf(lap.Tyre) != tyre) break;
            if (!Counts(lap))
            {
                // The second lap of a race.
                if (lap.CountsForPace) guess = lap.Time;
                continue;
            }
            if (count == 0) newest = lap;
            times[count++] = lap.Time;
            if ((lap.Marks & LapMarks.Traffic) == 0) free[freeCount++] = lap.Time;
            if (lap.StintLap > 0 && lap.Number - lap.StintLap == newest.Number - newest.StintLap) (stint[stintCount], age[stintCount++]) = (lap.Time, lap.StintLap);
        }
        pace.Clear();
        (pace.CleanLaps, pace.Shift, pace.Tyre) = (count, shift, tyre);
        if (count < Enough)
        {
            pace.Early = count == 0 ? guess : Mean(times[..count], 0, float.PositiveInfinity);
            return;
        }
        Span<float> sorted = stackalloc float[LookBack];
        times[..count].CopyTo(sorted);
        pace.Typical = MedianOf(sorted[..Math.Min(count, Middle)]);
        pace.Now = Mean(times[..count], 0.2f, pace.Typical * SlowestCounted);
        pace.Forecast = Mean(times[..count], 0.1f, pace.Typical * SlowestCounted);
        if (freeCount < Enough) times[..(freeCount = count)].CopyTo(free);
        free[..freeCount].Sort();
        pace.Potential = free[(int)((freeCount - 1) * 0.3f)];
        ref var spread = ref _watches[car].Spread;
        spread = SpreadOf(times[..count]);
        const int doubt = 10;
        pace.Noise = Math.Max(LeastNoise * pace.Typical, ((UsualSpread(car) * pace.Typical * doubt) + (spread * count)) / (doubt + count));
        pace.Slope = stintCount < EnoughForSlope ? float.NaN : SlopeOf(age[..stintCount], stint[..stintCount], pace.Noise, UsualSlope * pace.Typical);
    }

    /// <summary>Weighted mean, newest first. Dividing by the sum of the weights makes it right from the first lap on.</summary>
    private static float Mean(ReadOnlySpan<float> times, float share, float slowest)
    {
        var (sum, weights, weight) = (0f, 0f, 1f);
        foreach (var time in times)
        {
            sum += Math.Min(time, slowest) * weight;
            weights += weight;
            weight *= 1 - share;
        }
        return sum / weights;
    }

    /// <summary>From lap to lap, so that a pace that changes slowly does not look like spread. Not disturbed by single slow laps.</summary>
    private static float SpreadOf(ReadOnlySpan<float> times)
    {
        Span<float> steps = stackalloc float[times.Length - 1];
        for (var i = 0; i < steps.Length; i++) steps[i] = MathF.Abs(times[i] - times[i + 1]);
        return MedianOf(steps) * 1.4826f / MathF.Sqrt(2);
    }

    /// <summary>What is normal for the class as a share of the lap, from the cars that have shown it.</summary>
    private float UsualSpread(int car)
    {
        Span<float> all = stackalloc float[Frame.MaxCars];
        var (count, mine) = (0, Info.Driver(car)?.ClassId);
        for (var other = 0; other < _cars.Length; other++)
            if (_cars[other].CleanLaps >= EnoughForSlope && Info.Driver(other)?.ClassId == mine) all[count++] = _watches[other].Spread / _cars[other].Typical;
        return count < 3 ? UsualNoise : MedianOf(all[..count]);
    }

    /// <summary>The middle one of the slopes between all pairs of laps, drawn towards 0 as long as noise could have made it.</summary>
    private static float SlopeOf(ReadOnlySpan<float> age, ReadOnlySpan<float> times, float noise, float usual)
    {
        Span<float> slopes = stackalloc float[LookBack * (LookBack - 1) / 2];
        var count = 0;
        for (var i = 0; i < times.Length; i++)
            for (var j = i + 1; j < times.Length; j++) slopes[count++] = (times[i] - times[j]) / (age[i] - age[j]);
        var n = (float)times.Length;
        var doubt = 12 * noise * noise / (n * ((n * n) - 1));
        return MedianOf(slopes[..count]) * usual * usual / ((usual * usual) + doubt);
    }

    // ---- change of pace ----

    /// <summary>
    /// A running sum of what the laps are slower or faster than the level opens a case; one more lap of the same kind confirms
    /// it. What the whole class loses at the same time is no change of this car, and neither is what traffic has cost.
    /// </summary>
    private void LookForChange(int car, in LapRecord lap)
    {
        const float everyLap = 1, enough = 3, most = 2.5f;
        ref var watch = ref _watches[car];
        var pace = _cars[car];
        if (lap.StintLap == 1 || lap.Wetness != watch.Wetness)
        {
            // After a stop, and while the track changes, the old level says nothing.
            (watch.Wetness, watch.LevelFrom, watch.Level, watch.Slower, watch.Faster, watch.Off) = (lap.Wetness, lap.Number, float.NaN, 0, 0, float.NaN);
            pace.Shift = 0;
        }
        if ((lap.Marks & (LapRecord.Explained | LapMarks.FreshTyres | LapMarks.TrackChanged)) != 0 || !(lap.Time > 0) || float.IsNaN(pace.Noise)) return;
        if (watch is { Slower: 0, Faster: 0 }) watch.Level = LevelSince(car, watch.LevelFrom, lap.Number);
        if (float.IsNaN(watch.Level)) return;
        (watch.Off, watch.OffAt) = (lap.Time - lap.TrafficCost - watch.Level, lap.EndedAt);
        var off = watch.Off - ClassDrift(car, lap.EndedAt);
        var step = Math.Clamp(off / pace.Noise, -most, most);
        var (slower, faster) = (watch.Slower > enough && step > everyLap, watch.Faster > enough && step < -everyLap);
        (watch.Slower, watch.Faster) = (Math.Max(0, watch.Slower + step - everyLap), Math.Max(0, watch.Faster - step - everyLap));
        (watch.Sum, watch.Laps) = watch is { Slower: 0, Faster: 0 } ? (0, 0) : (watch.Sum + off, watch.Laps + 1);
        if (!slower && !faster) return;
        var change = watch.Sum / watch.Laps;
        Race.Events.Add(change > 0 ? RaceEventKind.PaceSlower : RaceEventKind.PaceFaster, car, value: change, before: watch.Level, lap: lap.Number);
        pace.Shift = MathF.Abs(pace.Shift + change) < pace.Noise ? 0 : pace.Shift + change;
        (watch.LevelFrom, watch.Slower, watch.Faster, watch.Sum, watch.Laps) = (lap.Number - watch.Laps + 1, 0, 0, 0, 0);
    }

    /// <summary>Median of the twelve newest clean laps before this one and since the last change, NaN with fewer than four.</summary>
    private float LevelSince(int car, int from, int before)
    {
        Span<float> times = stackalloc float[12];
        var laps = Race.Laps[car].All;
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && count < times.Length && laps[i].Number >= from; i--)
            if (laps[i].Number < before && Counts(laps[i])) times[count++] = laps[i].Time - laps[i].TrafficCost;
        return count < 4 ? float.NaN : MedianOf(times[..count]);
    }

    /// <summary>How much the others of the class are off their level on this lap: a warmer track slows everybody. 0 with fewer than three.</summary>
    private float ClassDrift(int car, double at)
    {
        Span<float> all = stackalloc float[Frame.MaxCars];
        var (count, mine) = (0, Info.Driver(car)?.ClassId);
        for (var other = 0; other < _cars.Length; other++)
            if (other != car && at - _watches[other].OffAt < _cars[car].Typical * 2 && !float.IsNaN(_watches[other].Off) && Info.Driver(other)?.ClassId == mine) all[count++] = _watches[other].Off;
        return count < 3 ? 0 : MedianOf(all[..count]);
    }

    private static float MedianOf(Span<float> values)
    {
        if (values.IsEmpty) return float.NaN;
        values.Sort();
        return values[values.Length / 2];
    }

    /// <summary>The name under which a class is kept: its number means something else in the next session.</summary>
    private string NameOf(int classId)
    {
        foreach (var driver in Info.Drivers)
            if (driver?.ClassId == classId && !driver.IsPaceCar) return driver.ClassName.Length > 0 ? driver.ClassName : driver.CarPath;
        return "";
    }

    private KnowledgeKey KeyOf(string name) => new("pace", Info.Sim, Info.Track.Key, name);

    private struct Watch
    {
        public static readonly Watch New = new() { Level = float.NaN, Off = float.NaN, OffAt = double.NaN };

        /// <summary>Laps already looked at, and the first one of this driver.</summary>
        public int Seen, From;
        /// <summary>The car's own spread, before it is blended with that of the class.</summary>
        public float Spread;
        // ---- change of pace ----
        public byte Wetness;
        /// <summary>First lap of the present level.</summary>
        public int LevelFrom;
        public float Level, Slower, Faster;
        /// <summary>What the laps of the open case were off, added up.</summary>
        public float Sum;
        public int Laps;
        /// <summary>What the newest lap was off, for the others of the class.</summary>
        public float Off;
        public double OffAt;
    }
}
