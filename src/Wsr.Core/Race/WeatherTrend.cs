using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum TrackTrend : sbyte { Unknown = -2, Drying = -1, Steady = 0, GettingWetter = 1 }

/// <summary>Is it time for the other kind of tyre? Built from what every car of every class loses against its own dry pace.</summary>
public readonly record struct Crossover
{
    /// <summary>There are cars on both kinds, or the track changes: the question is real.</summary>
    public bool Active { get; init; }
    /// <summary>The kind that is faster now, Unknown when too close to call or when only one car says so.</summary>
    public TyreKind Better { get; init; }
    /// <summary>Seconds per lap the other kind would bring the player, negative when it would cost.</summary>
    public float Gain { get; init; }
    /// <summary>Change of <see cref="Gain"/> per lap.</summary>
    public float GainTrend { get; init; }
    /// <summary>Cars on the other kind that this rests on, and their laps. 0 = nobody has tried it: worked out from what such tyres usually cost.</summary>
    public int Cars { get; init; }
    public int Laps { get; init; }
    /// <summary>Measured with three cars, or two cars for two laps each. Estimated with fewer: not proven.</summary>
    public Trust Trust { get; init; }
}

/// <summary>A piece of a rain forecast. iRacing gives apps none: then it is what the driver read aloud.</summary>
/// <param name="From">Session time.</param>
/// <param name="Chance">0..1.</param>
/// <param name="Rain">Expected strength 0..1, NaN when unknown.</param>
public readonly record struct RainPoint(double From, double To, float Chance, float Rain, bool FromDriver);

/// <summary>
/// What the weather does and what it means for the tyres. A driver on wets feels nothing of a drying track: his lap times stay
/// the same. So every car is a test driver. Each is compared only with itself: how it stood against the field on the same
/// tyres before, and how it stands now. All paces are natural logarithms: differences are shares of a lap, and cars, classes
/// and the reference they are measured with drop out.
/// </summary>
public sealed class WeatherTrend : RaceModule
{
    /// <summary>Seconds.</summary>
    private const double LookEvery = 5, TenMinutes = 600, FourMinutes = 240, RainBegins = 5, RainEnds = 60, PlanIsLate = 600, ReadLongAgo = 1800;
    private const int Parts = FieldScout.Parts, EnoughParts = Parts * 6 / 10, Kept = 128;
    /// <summary>Wets against the best dry lap of the same car when nothing has been learned yet.</summary>
    private const float UsualWetPace = 1.14f;
    /// <summary>A stretch is damp where dry tyres are so much slower than in the driest part. The game's reference lap is good to 5% in single corners, so it takes more there.</summary>
    private const float DampFrom = 1.04f, DampFromReference = 1.08f;
    private const float StrongWind = 8, CalmerWind = 7;
    private const float RainLikely = 0.5f;

    private readonly Runner[] _cars = new Runner[Frame.MaxCars];
    private readonly float[] _pace = new float[Frame.MaxCars];
    private readonly Moment[] _past = new Moment[Kept];
    private long _looks;
    private double _nextLook, _wetterAt, _drierAt;
    private Steady<bool> _rain;
    private Steady<byte> _wetness;
    private Steady<int> _track;
    private float _wetPace;
    private ulong _damp;
    private bool _forecastWrong, _told, _recalled;
    private TyreKind _toldFor;
    private RaceInfo? _rubberOf;
    private (int Session, float Level) _rubberFor;

    public WeatherTrend(RaceState race) : base(race) => Reset();

    /// <summary>Own = how much slower than the field on the same tyres the car normally is, from so many laps. Reference = the dry lap it is measured with, Measured when it is its own.</summary>
    private struct Runner
    {
        public float Own, Reference;
        public int Known, Laps;
        public bool Measured;
    }

    /// <summary>The field at one moment: pace on dry and on wet tyres and the cars behind it, NaN when nobody drives on them.</summary>
    private readonly record struct Moment(double At, float Dry, float Wet, int DryCars, int WetCars, float TrackTemp);

    /// <summary>Known = how many of the cars we had seen before on the tyres of everybody.</summary>
    private readonly record struct Group(float Pace, int Cars, int Known, int Laps);

    public TrackTrend Track { get; private set; } = TrackTrend.Unknown;
    /// <summary>Change of the track temperature over the last ten minutes, NaN when unknown.</summary>
    public float TrackTempChange { get; private set; } = float.NaN;
    public bool Raining => _rain.Value;
    public Crossover Crossover { get; private set; }
    /// <summary>One of the <see cref="FieldScout.Parts"/> parts of the lap where the field on dry tyres still loses more than elsewhere. False everywhere while nobody can tell.</summary>
    public bool IsDamp(int part) => (_damp >> part & 1) != 0;

    /// <summary>In order of time, empty when there is none.</summary>
    public IReadOnlyList<RainPoint> Forecast { get; private set; } = [];
    /// <summary>Our clock when the forecast was taken.</summary>
    public double ForecastAt { get; private set; } = double.NaN;

    /// <summary>Estimated as long as it holds. Old when the sky has proved it wrong, or half an hour after the driver read it. Unknown when there is none.</summary>
    public Trust ForecastTrust => Forecast.Count == 0 ? Trust.Unknown : _forecastWrong || (Forecast[0].FromDriver && Race.Now - ForecastAt > ReadLongAgo) ? Trust.Old : Trust.Estimated;

    /// <summary>Seconds until the forecast has rain at 50% or more, 0 when it should rain now, NaN when it has none.</summary>
    public float RainIn
    {
        get
        {
            for (var i = 0; i < Forecast.Count; i++)
                if (Forecast[i].Chance >= RainLikely && Forecast[i].To > Frame.SessionTime) return (float)Math.Max(0, Forecast[i].From - Frame.SessionTime);
            return float.NaN;
        }
    }

    /// <summary>A new forecast replaces the old one. On the race thread.</summary>
    public void Take(IReadOnlyList<RainPoint> forecast) => (Forecast, ForecastAt, _forecastWrong) = (forecast, Race.Now, false);

    /// <summary>Wind along the car in m/s: positive = headwind. NaN when the game has no wind.</summary>
    public float HeadWind { get; private set; } = float.NaN;
    /// <summary>Wind across the car in m/s: positive = pushes to the right.</summary>
    public float SideWind { get; private set; } = float.NaN;
    /// <summary>Strong enough to change braking points or balance: about 30 km/h.</summary>
    public bool WindMatters { get; private set; }

    /// <summary>Rubber on the track in the game's words, empty when unknown.</summary>
    public string Rubber { get; private set; } = "";

    public override void Reset()
    {
        Array.Clear(_cars);
        Array.Fill(_pace, float.NaN);
        (_looks, _nextLook, _wetterAt, _drierAt) = (0, 0, double.NaN, double.NaN);
        (_rain, _wetness, _track, _wetPace, _damp) = (default, default, default, UsualWetPace, 0);
        _forecastWrong = _told = _recalled = WindMatters = false;
        (_rubberOf, Rubber, Track, Crossover) = (null, "", TrackTrend.Unknown, default);
        TrackTempChange = HeadWind = SideWind = float.NaN;
        (Forecast, ForecastAt) = ([], double.NaN);
    }

    public override void Forget(int car) => _cars[car] = default;

    public override void Update()
    {
        var weather = Frame.Weather;
        FeelWind(weather);
        NameRubber(weather.Rubber);
        var rain = weather.Rain > (Raining ? 0.001f : 0.01f);
        _rain.Take(rain, Race.Now, rain ? RainBegins : RainEnds, out _);
        if (weather.Wetness > 0 && _wetness.Take(weather.Wetness, Race.Now, LookEvery, out var before))
            (_wetterAt, _drierAt) = weather.Wetness > before ? (Race.Now, double.NaN) : (double.NaN, Race.Now);
        // After the flag everybody rolls home: that says nothing about the track.
        if (Race.Now < _nextLook || Race.Session.Phase >= SessionPhase.Checkered) return;
        _nextLook = Race.Now + LookEvery;
        Look(weather);
    }

    private void FeelWind(in WeatherSample weather)
    {
        var from = weather.WindFrom - Frame.Player.Heading;
        (HeadWind, SideWind) = (weather.WindSpeed * MathF.Cos(from), -weather.WindSpeed * MathF.Sin(from));
        WindMatters = weather.WindSpeed > (WindMatters ? CalmerWind : StrongWind);
    }

    /// <summary>iRacing tells it once per session of the event; "carry over" only says that it is still what it was before. LMU has five steps.</summary>
    private void NameRubber(float level)
    {
        if (ReferenceEquals(_rubberOf, Info) && _rubberFor.Session == Frame.SessionIndex && _rubberFor.Level.Equals(level)) return;
        (_rubberOf, _rubberFor) = (Info, (Frame.SessionIndex, level));
        if (!float.IsNaN(level))
        {
            Rubber = level switch { < 0.125f => "green", < 0.375f => "low", < 0.625f => "medium", < 0.875f => "high", _ => "saturated" };
            return;
        }
        Rubber = "";
        for (var session = Frame.SessionIndex; session >= 0; session--)
        {
            if (!Info.RubberText.TryGetValue(session, out var text) || text.Length == 0) continue;
            var carried = text.EndsWith("carry over", StringComparison.OrdinalIgnoreCase);
            if (Rubber.Length == 0 || !carried) Rubber = text.Replace(" usage", "", StringComparison.OrdinalIgnoreCase).Replace(" carry over", "", StringComparison.OrdinalIgnoreCase);
            if (!carried) return;
        }
    }

    // ---- every few seconds: what does the field say? ----

    private void Look(in WeatherSample weather)
    {
        if (!_recalled) Recall();
        for (var car = 0; car < _pace.Length; car++) _pace[car] = PaceOf(car, ref _cars[car]);
        var (dry, wet) = (Gather(TyreKind.Dry, -1), Gather(TyreKind.Wet, -1));
        LearnWhatIsNormal(dry, wet);
        var now = new Moment(Race.Now, dry.Pace, wet.Pace, dry.Cars, wet.Cars, weather.TrackTemp);
        _past[_looks++ % Kept] = now;
        TrackTempChange = weather.TrackTemp - Ago(TenMinutes).TrackTemp;
        // The first word counts at once, another one when it has held for a minute.
        _track.Take((int)TrendOf(now, weather), Race.Now, RainEnds, out _);
        Track = (TrackTrend)_track.Value;
        Crossover = Compare(weather);
        Tell();
        FindDampParts(dry, weather);
        if (!_forecastWrong) _forecastWrong = IsForecastWrong();
    }

    /// <summary>The newest look that is at least so many seconds old; all NaN when there is none.</summary>
    private Moment Ago(double seconds)
    {
        for (var back = 1; back <= Math.Min(_looks, Kept); back++)
            if (Race.Now - _past[(_looks - back) % Kept].At >= seconds - (LookEvery / 2)) return _past[(_looks - back) % Kept];
        return new Moment(double.NaN, float.NaN, float.NaN, 0, 0, float.NaN);
    }

    /// <summary>
    /// The newest round of a car against its dry lap, part by part: 0.12 = 12% slower. NaN in the pits and until most of a
    /// round after them is done.
    /// </summary>
    private float PaceOf(int car, ref Runner runner)
    {
        if (!Frame.Cars[car].InWorld || Race.Pits[car].InLane || Info.Driver(car) is not { IsPaceCar: false }) return float.NaN;
        var (round, known, reference, measured) = (0f, 0, 0f, 0);
        for (var part = 0; part < Parts; part++)
        {
            if (Race.Field.Time(car, part) is var time && time > 0) (round, known) = (round + time, known + 1);
            var usual = Race.Field.DryTime(car, part);
            reference += usual.Value;
            if (usual.Trust == Trust.Measured) measured++;
        }
        if (known < EnoughParts || !(reference > 0)) return float.NaN;
        // With another reference the same driving gives another number: what is normal for the car moves with it.
        if (runner.Known > 0 && runner.Reference != reference) runner.Own += MathF.Log(runner.Reference / reference);
        (runner.Reference, runner.Measured) = (reference, measured > Parts / 2);
        var since = Math.Max(Frame.SessionTime - (1.2 * round * Parts / known), Race.Pits[car].LeftAt is var left && double.IsNaN(left) ? 0 : left);
        var (driven, dry, used) = (0f, 0f, 0);
        for (var part = 0; part < Parts; part++)
            if (Race.Field.PassedAt(car, part) > since && Race.Field.Time(car, part) is var time && time > 0) (driven, dry, used) = (driven + time, dry + Race.Field.DryTime(car, part).Value, used + 1);
        return used < EnoughParts ? float.NaN : MathF.Log(driven / dry);
    }

    /// <summary>The middle of the cars on one kind of tyre, with what is normal for each of them taken off. Strangers only help out when we know fewer than three.</summary>
    /// <param name="classId">-1 = all classes.</param>
    private Group Gather(TyreKind kind, int classId)
    {
        Span<float> paces = stackalloc float[Frame.MaxCars];
        var (count, known, laps) = (0, 0, 0);
        for (var strangers = 0; strangers < 2 && count < 3; strangers++)
        {
            for (var car = 0; car < _pace.Length; car++)
            {
                if (float.IsNaN(_pace[car]) || Race.Tyres.Kind(car) != kind || (_cars[car].Known == 0) != (strangers == 1) || (classId >= 0 && Info.Driver(car)?.ClassId != classId)) continue;
                paces[count++] = _pace[car] - _cars[car].Own;
                laps += Math.Max(1, Race.Pits[car].StintLaps);
            }
            if (strangers == 0) known = count;
        }
        paces[..count].Sort();
        return new Group(count == 0 ? float.NaN : (paces[(count - 1) / 2] + paces[count / 2]) / 2, count, known, laps);
    }

    /// <summary>Once per lap of every car: is it quicker or slower than the others on the same tyres? A change of tyres does not change that.</summary>
    private void LearnWhatIsNormal(in Group dry, in Group wet)
    {
        for (var car = 0; car < _pace.Length; car++)
        {
            ref var runner = ref _cars[car];
            var laps = Race.Laps[car].All.Length;
            if (laps == runner.Laps) continue;
            runner.Laps = laps;
            var group = Race.Tyres.Kind(car) switch { TyreKind.Dry => dry, TyreKind.Wet => wet, _ => default };
            if (float.IsNaN(_pace[car]) || group.Cars < 3) continue;
            runner.Known = Math.Min(runner.Known + 1, 8);
            runner.Own += (_pace[car] - group.Pace - runner.Own) / runner.Known;
        }
    }

    /// <summary>
    /// The game's own steps, and the pace of the larger group on the same tyres against four minutes ago. Water that nobody
    /// adds to dries up: after a step down that goes on until the field on dry tyres does not get faster any more.
    /// </summary>
    private TrackTrend TrendOf(in Moment now, in WeatherSample weather)
    {
        const float clearly = 0.02f, hardly = 0.01f;
        var before = Ago(FourMinutes);
        // In the crowd of the first laps everybody is slow.
        var enough = Race.Session is { IsRace: true, TimeGone: < 2 * FourMinutes } ? int.MaxValue : 5;
        var (onDry, onWet) = (Math.Min(now.DryCars, before.DryCars) >= enough, Math.Min(now.WetCars, before.WetCars) >= enough);
        var slower = onDry ? now.Dry - before.Dry : onWet ? now.Wet - before.Wet : float.NaN;
        if (weather.Wetness == 0 && float.IsNaN(slower)) return TrackTrend.Unknown;
        if (weather.Wetness == 1 && !Raining) return TrackTrend.Steady;
        if (Race.Now - _wetterAt < TenMinutes || slower > (Track == TrackTrend.GettingWetter ? hardly : clearly)) return TrackTrend.GettingWetter;
        if (slower < (Track == TrackTrend.Drying ? -hardly : -clearly)) return TrackTrend.Drying;
        return !Raining && !double.IsNaN(_drierAt) && !(onDry && MathF.Abs(slower) < hardly) ? TrackTrend.Drying : TrackTrend.Steady;
    }

    private Crossover Compare(in WeatherSample weather)
    {
        const float close = 0.01f, oneCar = 0.01f, unproven = 0.02f;
        var kind = Race.Tyres.Kind(Race.Me);
        if (Race.Me < 0 || kind == TyreKind.Unknown) return default;
        var otherKind = kind == TyreKind.Dry ? TyreKind.Wet : TyreKind.Dry;
        var classId = Info.Driver(Race.Me)?.ClassId ?? -1;
        var (own, other) = (Gather(kind, classId), Gather(otherKind, classId));
        if (own.Cars < 3 || other.Cars < 3) (own, other) = (Gather(kind, -1), Gather(otherKind, -1));
        var changing = Raining || (Track is TrackTrend.Drying or TrackTrend.GettingWetter && weather.Wetness is 0 or >= 2) || (kind == TyreKind.Dry && RainIn < TenMinutes && ForecastTrust == Trust.Estimated);
        var nobody = other.Cars == 0;
        // On a drying track nobody can know how slicks would go before somebody has tried. How wets go is known: always about the same.
        var untried = kind == TyreKind.Dry && changing ? AgainstOwnBest() - MathF.Log(_wetPace) : float.NaN;
        if (nobody && float.IsNaN(untried)) return new Crossover { Active = changing, Gain = float.NaN, GainTrend = float.NaN };
        var apart = nobody ? untried : own.Pace - other.Pace;
        var lap = Race.Laps[Race.Me].AverageOf(3);
        if (float.IsNaN(lap)) lap = Race.Laps[Race.Me].Last;
        var needed = nobody ? unproven : Math.Max(close, oneCar * MathF.Sqrt((1f / own.Cars) + (1f / other.Cars)));
        var better = apart > 0 ? otherKind : kind;
        // What has been said stands until the opposite is true, or it would come and go.
        if (Crossover.Better == better) needed = 0;
        var enough = nobody || other.Known >= 2 || (other.Known == 1 && other.Laps >= 2) || other.Cars >= 5;
        return new Crossover
        {
            Active = changing || !nobody, Better = enough && MathF.Abs(apart) > needed ? better : TyreKind.Unknown, Gain = (1 - MathF.Exp(-apart)) * lap, GainTrend = TrendOfGain(kind, lap), Cars = other.Cars, Laps = nobody ? 0 : other.Laps,
            Trust = other.Cars >= 3 || (other.Cars == 2 && other.Laps >= 4) ? Trust.Measured : Trust.Estimated,
        };
    }

    /// <summary>How the difference between the two kinds has moved over the last three laps, seconds per lap and lap.</summary>
    private float TrendOfGain(TyreKind kind, float lap)
    {
        var now = _past[(_looks - 1) % Kept];
        for (var back = 3; back >= 1; back--)
        {
            var before = Ago(back * lap);
            var moved = now.Dry - now.Wet - (before.Dry - before.Wet);
            if (!float.IsNaN(moved)) return (kind == TyreKind.Dry ? moved : -moved) * lap / back;
        }
        return float.NaN;
    }

    /// <summary>What cars on dry tyres lose now against the best dry lap each of them has driven today. NaN with fewer than three that have.</summary>
    private float AgainstOwnBest()
    {
        Span<float> paces = stackalloc float[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < _pace.Length; car++)
            if (_cars[car].Measured && !float.IsNaN(_pace[car]) && Race.Tyres.Kind(car) == TyreKind.Dry) paces[count++] = _pace[car];
        paces[..count].Sort();
        return count < 3 ? float.NaN : paces[count / 2];
    }

    private void Tell()
    {
        var kind = Race.Tyres.Kind(Race.Me);
        if (kind != _toldFor || Crossover.Better == kind) (_told, _toldFor) = (false, kind);
        if (_told || Crossover.Better is TyreKind.Unknown || Crossover.Better == kind) return;
        _told = true;
        Race.Events.Add(RaceEventKind.CrossoverNear, Race.Me, value: (float)Crossover.Better, before: Crossover.Gain);
    }

    /// <summary>Only dry tyres feel it: wets are about as slow on a dry corner as on a wet one.</summary>
    private void FindDampParts(in Group dry, in WeatherSample weather)
    {
        _damp = 0;
        if (dry.Cars < 3 || (weather.Wetness == 1 && !Raining)) return;
        Span<float> slower = stackalloc float[Parts], sorted = stackalloc float[Parts], cars = stackalloc float[Frame.MaxCars];
        var newest = Frame.SessionTime - 250;
        for (var part = 0; part < Parts; part++)
        {
            var count = 0;
            for (var car = 0; car < _pace.Length; car++)
                if (!float.IsNaN(_pace[car]) && Race.Tyres.Kind(car) == TyreKind.Dry && Race.Field.PassedAt(car, part) is var at && at > newest && !(at < Race.Pits[car].LeftAt)) cars[count++] = Race.Field.Time(car, part) / Race.Field.DryTime(car, part).Value;
            cars[..count].Sort();
            slower[part] = count < 3 ? float.NaN : cars[count / 2];
        }
        slower.CopyTo(sorted);
        sorted.Sort();      // unknown ones first
        var driest = sorted[^(Parts * 9 / 10)];
        var limit = driest * (float.IsNaN(AgainstOwnBest()) ? DampFromReference : DampFrom);
        for (var part = 0; part < Parts; part++)
            if (slower[part] > limit) _damp |= 1UL << part;
    }

    /// <summary>It should have rained for ten minutes and has not, or the other way round.</summary>
    private bool IsForecastWrong()
    {
        for (var i = 0; i < Forecast.Count; i++)
            if (Frame.SessionTime > Forecast[i].From + PlanIsLate && Frame.SessionTime < Forecast[i].To) return Raining ? Forecast[i].Chance == 0 : Forecast[i].Chance > RainLikely && _wetness.Value <= 1;
        return false;
    }

    // ---- what wets cost, learned per class ----

    /// <summary>First this track, then all tracks of this class.</summary>
    private void Recall()
    {
        if (Info.Driver(Race.Me) is not { ClassName.Length: > 0 } driver) return;
        _recalled = true;
        var note = Race.Knowledge.Load(Key(Info.Track.Key, driver.ClassName), ResourceJson.Default.WetNote) ?? Race.Knowledge.Load(Key("", driver.ClassName), ResourceJson.Default.WetNote);
        if (note is { Pace: > 1.02f and < 1.4f }) _wetPace = note.Pace;
    }

    private KnowledgeKey Key(string track, string className) => new("wet-tyres", Info.Sim, track, className);

    public override void Store()
    {
        if (Info.Track.Key.Length == 0) return;
        foreach (var name in Info.Drivers.Where(driver => driver is { ClassName.Length: > 0 }).Select(driver => driver!.ClassName).Distinct())
        {
            var paces = Info.Drivers.Where(driver => driver?.ClassName == name).Select(driver => WetPaceOf(Race.Laps[driver!.CarIndex].All)).Where(pace => pace is > 1.04f and < 1.35f).Order().ToList();
            if (paces.Count < 3) continue;
            foreach (var track in new[] { Info.Track.Key, "" }) Race.Knowledge.Save(Key(track, name), new WetNote { Pace = paces[paces.Count / 2], Cars = paces.Count, GameBuild = Info.GameBuild }, ResourceJson.Default.WetNote);
        }
    }

    /// <summary>A middle lap on wets on a wet track against the best dry one of the same car, NaN when it has not driven both.</summary>
    private static float WetPaceOf(ReadOnlySpan<LapRecord> laps)
    {
        var (wet, best) = (new List<float>(), float.NaN);
        foreach (var lap in laps)
        {
            if (!lap.CountsForPace) continue;
            if (TyreMark.KindOf(lap.Tyre) == TyreKind.Wet && lap.Wetness >= 3) wet.Add(lap.Time);
            else if (TyreMark.KindOf(lap.Tyre) == TyreKind.Dry) best = float.MinNumber(best, lap.Time);
        }
        wet.Sort();
        return wet.Count < 3 ? float.NaN : wet[wet.Count / 2] / best;
    }
}

/// <summary>What a lap on wets in the wet takes, as a share of the best dry lap.</summary>
internal sealed record WetNote : KnowledgeDocument
{
    public float Pace { get; init; } = float.NaN;
    public int Cars { get; init; }
}
