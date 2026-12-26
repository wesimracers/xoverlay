using Wsr.Core.Knowledge;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Wet or dry tyres, asked of every car.</summary>
public sealed partial class WeatherTrend
{
    /// <summary>A round counts when nearly all of it is there: the first dry tyres shine in the dry part of the lap, and the wet corners may be the last ones.</summary>
    private const int Parts = FieldScout.Parts, EnoughParts = Parts * 85 / 100;
    /// <summary>Looks to remember: ten minutes and a bit.</summary>
    private const int Kept = 128;
    /// <summary>A middle lap on wets against the best dry lap of the same car, before anything has been learned: 1.12 (GT3) to 1.14 (GTP) in a recorded race.</summary>
    private const float UsualWetPace = 1.13f;
    /// <summary>A stretch is damp where dry tyres are so much slower than in the driest part. The game's reference lap is good to 5% in single corners, so it takes more there.</summary>
    private const float DampFrom = 1.04f, DampFromReference = 1.08f;
    /// <summary>Laps on the other kind of tyre before the driver's own pace says anything about it: the first one begins in the pits, and on the second the tyres are cold.</summary>
    private const int NewTyres = 2;

    private readonly Runner[] _cars = new Runner[Frame.MaxCars];
    private readonly float[] _pace = new float[Frame.MaxCars];
    private readonly Moment[] _past = new Moment[Kept];
    private long _looks;
    private float _wetPace, _middleOwn;
    private ulong _damp;
    private bool _told, _recalled;
    /// <summary>On which kind the driver is, and whether he has only just changed to it.</summary>
    private TyreKind _mine;
    private bool _isNew;
    /// <summary>Our clock when the cars on the road could tell it for the last time.</summary>
    private double _knownAt;

    private struct Runner
    {
        /// <summary>How much slower than the field on the same tyres the car normally is, from so many laps.</summary>
        public float Own;
        public int Known, Laps;
        /// <summary>Seconds of the lap it is measured with. HasOwn = that is a dry lap of its own.</summary>
        public float Reference;
        public bool HasOwn;
        /// <summary>Session time at which its newest round began.</summary>
        public double Since;
        /// <summary>Its quickest round of the last four minutes and when that was, outside of races only.</summary>
        public float Quick;
        public double QuickAt;
    }

    /// <summary>The field at one moment: pace on dry and on wet tyres and the cars behind it, NaN when nobody drives on them. Reference = the game's reference lap for the player's car.</summary>
    private readonly record struct Moment(double At, float Dry, float Wet, int DryCars, int WetCars, float TrackTemp, float Reference);

    /// <summary>Known = how many of the cars we had seen before on the tyres of everybody.</summary>
    private readonly record struct Group(float Pace, int Cars, int Known, int Laps);

    public Crossover Crossover { get; private set; }

    /// <summary>One of the <see cref="FieldScout.Parts"/> parts of the lap where the field on dry tyres still loses more than elsewhere. False everywhere while nobody can tell.</summary>
    public bool IsDamp(int part) => (_damp >> part & 1) != 0;

    public override void Forget(int car) => _cars[car] = default;

    private void ForgetField()
    {
        Array.Clear(_cars);
        Array.Fill(_pace, float.NaN);
        (_looks, _damp, _wetPace) = (0, 0, UsualWetPace);
        _told = _recalled = false;
        (_mine, _isNew, _knownAt) = (TyreKind.Unknown, false, double.NegativeInfinity);
        Crossover = default;
    }

    private Moment LookAtField(in WeatherSample weather)
    {
        if (!_recalled) Recall();
        for (var car = 0; car < _pace.Length; car++)
        {
            _pace[car] = PaceOf(car, ref _cars[car]);
            if (!Race.Session.IsRace) _pace[car] = QuickOf(_pace[car], Race.Pits[car].LeftAt, ref _cars[car]);
        }
        _middleOwn = MiddleOwn();
        // var (dry, wet) = (Gather(TyreKind.Dry, -1), Gather(TyreKind.Wet, -1));  // 261226-201731 CLA
        var (dry, wet) = (Gather(_pace, TyreKind.Dry, -1), Gather(_pace, TyreKind.Wet, -1));  // 261226-201731 CLA
        LearnWhatIsNormal(dry, wet);
        return _past[_looks++ % Kept] = new Moment(Race.Now, dry.Pace, wet.Pace, dry.Cars, wet.Cars, weather.TrackTemp, Info.Driver(Race.Me)?.ReferenceLap ?? float.NaN);
    }

    /// <summary>The newest look that is at least so many seconds old; all NaN when there is none.</summary>
    private Moment Ago(double seconds)
    {
        for (var back = 1; back <= Math.Min(_looks, Kept); back++)
            if (Race.Now - _past[(_looks - back) % Kept].At >= seconds - (LookEvery / 2)) return _past[(_looks - back) % Kept];
        return new Moment(double.NaN, float.NaN, float.NaN, 0, 0, float.NaN, float.NaN);
    }

    /// <summary>
    /// The newest round of a car against its reference lap, part by part: 0.12 = 12% slower. NaN in the pits and until a round
    /// after them is nearly done. For a moment after the exit the stop is not in the book yet: its last lap on slicks and the stop itself would be one on wets.
    /// </summary>
    private float PaceOf(int car, ref Runner runner)
    {
        if (!Frame.Cars[car].InWorld || Race.Pits[car].IsIn || Info.Driver(car) is not { IsPaceCar: false } driver) return float.NaN;
        Span<float> lap = stackalloc float[Parts];
        var isOwn = false;
        if (!IsDryLap(car, lap, ref isOwn) && !IsClassLap(driver.ClassId, lap)) return float.NaN;
        var (reference, round, known) = (0f, 0f, 0);
        for (var part = 0; part < Parts; part++)
        {
            reference += lap[part];
            if (Race.Field.Time(car, part) is var time && time > 0) (round, known) = (round + time, known + 1);
        }
        if (known < EnoughParts) return float.NaN;
        // With another reference the same driving gives another number: what is normal for the car moves with it.
        if (runner.Reference > 0 && runner.Reference != reference)
        {
            var moved = MathF.Log(runner.Reference / reference);
            (runner.Own, runner.Quick) = (runner.Own + moved, runner.Quick + moved);
        }
        (runner.Reference, runner.HasOwn) = (reference, isOwn);
        runner.Since = double.MaxNumber(Frame.SessionTime - (1.2 * round * Parts / known), Race.Pits[car].LeftAt);
        var (driven, usual, used) = (0f, 0f, 0);
        for (var part = 0; part < Parts; part++)
            if (Race.Field.PassedAt(car, part) > runner.Since && Race.Field.Time(car, part) is var time && time > 0) (driven, usual, used) = (driven + time, usual + lap[part], used + 1);
        return used < EnoughParts ? float.NaN : MathF.Log(driven / usual);
    }

    /// <summary>In practice and qualifying many roll through every other lap to cool tyres or to find a gap: there the quickest round of the last minutes shows what the tyres can do.</summary>
    private float QuickOf(float pace, double leftAt, ref Runner runner)
    {
        if (float.IsNaN(pace)) return pace;
        if (!(pace > runner.Quick) || !(runner.QuickAt > double.MaxNumber(Frame.SessionTime - FourMinutes, leftAt))) (runner.Quick, runner.QuickAt) = (pace, Frame.SessionTime);
        return runner.Quick;
    }

    /// <summary>The car's own best dry lap of today, else the normal one of its class here or the game's reference lap for its model.</summary>
    private bool IsDryLap(int car, Span<float> lap, ref bool isOwn)
    {
        var own = 0;
        for (var part = 0; part < Parts; part++)
        {
            var time = Race.Field.DryTime(car, part);
            if (!(time.Value > 0)) return false;
            lap[part] = time.Value;
            if (time.Trust == Trust.Measured) own++;
        }
        isOwn = own > Parts / 2;
        return true;
    }

    /// <summary>A race that starts wet in a game without reference laps: how the class drives now is as good for comparing cars with themselves.</summary>
    private bool IsClassLap(int classId, Span<float> lap)
    {
        var cells = Race.Curves.ClassCellTimes(classId);
        const int each = PaceCurves.Cells / Parts;
        if (cells.IsEmpty) return false;
        for (var cell = 0; cell < cells.Length; cell++) lap[cell / each] = (cell % each == 0 ? 0 : lap[cell / each]) + cells[cell];
        return true;
    }

    /// <summary>
    /// The middle of the cars on one kind of tyre, with what is normal for each of them taken off. Strangers only help out when
    /// we know fewer than three. Outside of races it is the quicker quarter: there always some do not try.
    /// </summary>
    /// <param name="cars">The pace of every car, of the whole lap or of a piece of it.</param>
    /// <param name="classId">-1 = all classes.</param>
    // private Group Gather(TyreKind kind, int classId)  // 261226-201731 CLA
    private Group Gather(ReadOnlySpan<float> cars, TyreKind kind, int classId)  // 261226-201731 CLA
    {
        Span<float> paces = stackalloc float[Frame.MaxCars];
        var (count, known, laps) = (0, 0, 0);
        for (var strangers = 0; strangers < 2 && count < 3; strangers++)
        {
            // for (var car = 0; car < _pace.Length; car++)  // 261226-201731 CLA
            for (var car = 0; car < cars.Length; car++)  // 261226-201731 CLA
            {
                // if (float.IsNaN(_pace[car]) || Race.Tyres.Kind(car) != kind || (_cars[car].Known == 0) != (strangers == 1) || (classId >= 0 && Info.Driver(car)?.ClassId != classId)) continue;  // 261226-201731 CLA
                if (float.IsNaN(cars[car]) || Race.Tyres.Kind(car) != kind || (_cars[car].Known == 0) != (strangers == 1) || (classId >= 0 && Info.Driver(car)?.ClassId != classId)) continue;  // 261226-201731 CLA
                // paces[count++] = _pace[car] - (strangers == 0 ? _cars[car].Own : _middleOwn);  // 261226-201731 CLA
                paces[count++] = cars[car] - (strangers == 0 ? _cars[car].Own : _middleOwn);  // 261226-201731 CLA
                laps += Math.Max(1, Race.Pits[car].StintLaps);
            }
            if (strangers == 0) known = count;
        }
        var pace = TrackLap.MiddleOf(paces[..count]);
        return new Group(count == 0 || Race.Session.IsRace ? pace : paces[count / 4], count, known, laps);
    }

    /// <summary>What is normal for the middle one of the cars we know: the best guess for a car we do not know. It moves with the game's reference lap while the track dries.</summary>
    private float MiddleOwn()
    {
        Span<float> own = stackalloc float[Frame.MaxCars];
        var count = 0;
        foreach (ref readonly var runner in _cars.AsSpan())
            if (runner.Known > 0) own[count++] = runner.Own;
        return count == 0 ? 0 : TrackLap.MiddleOf(own[..count]);
    }

    /// <summary>
    /// Once per lap of every car: is it quicker or slower than the others on the same tyres? A change of tyres does not change that. Outside of races single
    /// laps say too little about it, and the first one says where a car stood on the grid. Only the larger group is asked: a few cars that are compared
    /// with nobody but each other could all be wrong by the same number of seconds, and nothing would ever show it.
    /// </summary>
    private void LearnWhatIsNormal(in Group dry, in Group wet)
    {
        if (!Race.Session.IsRace) return;
        var (kind, group) = dry.Cars > wet.Cars ? (TyreKind.Dry, dry) : (TyreKind.Wet, wet);
        for (var car = 0; car < _pace.Length; car++)
        {
            ref var runner = ref _cars[car];
            var laps = Race.Laps[car].All;
            if (laps.Length == runner.Laps) continue;
            runner.Laps = laps.Length;
            if (float.IsNaN(_pace[car]) || Race.Tyres.Kind(car) != kind || group.Cars < 3 || laps is [.., { Marks: var marks }] && (marks & LapMarks.First) != 0) continue;
            runner.Known = Math.Min(runner.Known + 1, 8);
            runner.Own += (_pace[car] - group.Pace - runner.Own) / runner.Known;
        }
    }

    private void Compare(in WeatherSample weather)
    {
        var kind = Race.Tyres.Kind(Race.Me);
        if (kind != _mine) (_told, _mine, _isNew, _knownAt) = (false, kind, _mine != TyreKind.Unknown && Race.Session.IsRace, double.NegativeInfinity);
        else if (Race.Me >= 0 && Race.Pits[Race.Me] is { IsIn: false, StintLaps: < 0 or >= NewTyres }) _isNew = false;
        Crossover = kind == TyreKind.Unknown ? default : Compare(kind, weather);
        if (Crossover.Better == kind) _told = false;
        if (_told || Crossover.Better is TyreKind.Unknown || Crossover.Better == kind) return;
        _told = true;
        Race.Events.Add(RaceEventKind.CrossoverNear, Race.Me, value: (float)Crossover.Better, before: Crossover.Gain);
    }

    private Crossover Compare(TyreKind kind, in WeatherSample weather)
    {
        const float close = 0.01f, oneCar = 0.01f, oneStranger = 0.02f, unproven = 0.02f;
        const int fewStrangers = 3, lapsOfEach = 3;
        var otherKind = kind == TyreKind.Dry ? TyreKind.Wet : TyreKind.Dry;
        var classId = Info.Driver(Race.Me)?.ClassId ?? -1;
        // var (own, other) = (Gather(kind, classId), Gather(otherKind, classId));  // 261226-201731 CLA
        var (own, other) = (Gather(_pace, kind, classId), Gather(_pace, otherKind, classId));  // 261226-201731 CLA
        // if (own.Cars < 3 || other.Cars < 3) (own, other) = (Gather(kind, -1), Gather(otherKind, -1));  // 261226-201731 CLA
        if (own.Cars < 3 || other.Cars < 3) (own, other) = (Gather(_pace, kind, -1), Gather(_pace, otherKind, -1));  // 261226-201731 CLA
        var changing = Raining || Track is TrackTrend.Drying or TrackTrend.GettingWetter || (kind == TyreKind.Dry && RainIn < TenMinutes && ForecastTrust == Trust.Estimated);
        var nobody = other.Cars == 0;
        // iRacing lets wets on the track only after race control has declared it wet.
        var allowed = weather.DeclaredWet || (Frame.Known & KnownFacts.WetDeclared) == 0;
        // How slicks would go on a drying track nobody can know before somebody has tried. How wets go is known: always about the same.
        var untried = kind == TyreKind.Dry && changing && allowed ? AgainstOwnBest() - MathF.Log(_wetPace) : float.NaN;
        var enough = other.Known >= 2 || (other.Known == 1 && other.Laps >= 2) || other.Cars >= 5 || (other.Cars >= fewStrangers && other.Laps >= lapsOfEach * other.Cars);
        // The first car on wets proves nothing, also not against what the whole field loses on slicks: or he would be called in, told to stay out, and called in once more.
        var byRule = !enough && !float.IsNaN(untried);
        var apart = byRule ? untried : own.Pace - other.Pace;
        var canTell = (enough || byRule) && !float.IsNaN(apart);
        var lap = Race.Laps[Race.Me].AverageOf(3);
        if (float.IsNaN(lap)) lap = Race.Laps[Race.Me].Last;
        // When all the others change on the same lap nobody can tell for a while: what was known before still holds.
        if (!canTell && !_isNew && Race.Now - _knownAt < NewTyres * lap) return Crossover with { Active = changing || !nobody };
        // How he drives on other tyres nobody knows yet: in a recorded race the first one on slicks was called back in for wets on his lap out of the pits.
        if (_isNew || float.IsNaN(apart)) return new Crossover { Active = changing || !nobody, Gain = float.NaN, GainTrend = float.NaN };
        if (canTell) _knownAt = Race.Now;
        // Who has never been on the tyres of the others may simply be the better driver.
        var needed = byRule || !Race.Session.IsRace ? unproven : Math.Max(close, (other.Known >= 2 ? oneCar : oneStranger) * MathF.Sqrt((1f / own.Cars) + (1f / other.Cars)));
        var better = apart > 0 ? otherKind : kind;
        // What has been said stands until the opposite is true, or it would come and go.
        if (Crossover.Better == better) needed = 0;
        return new Crossover
        {
            Active = changing || !nobody, Better = canTell && MathF.Abs(apart) > needed ? better : TyreKind.Unknown, Gain = (1 - MathF.Exp(-apart)) * lap, GainTrend = TrendOfGain(kind, lap), Cars = other.Cars, Laps = nobody ? 0 : other.Laps,
            Trust = Race.Session.IsRace && (other.Cars >= 3 || (other.Cars == 2 && other.Laps >= 4)) ? Trust.Measured : Trust.Estimated,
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
            if (_cars[car].HasOwn && !float.IsNaN(_pace[car]) && Race.Tyres.Kind(car) == TyreKind.Dry) paces[count++] = _pace[car];
        return count < 3 ? float.NaN : TrackLap.MiddleOf(paces[..count]);
    }

    /// <summary>Only dry tyres feel it: wets are about as slow on a dry corner as on a wet one.</summary>
    private void FindDampParts(in Moment now, in WeatherSample weather)
    {
        const int enough = 4;
        _damp = 0;
        if (now.DryCars < enough || (weather.Wetness == 1 && !Raining)) return;
        var own = !float.IsNaN(AgainstOwnBest());
        Span<float> slower = stackalloc float[Parts], sorted = stackalloc float[Parts], cars = stackalloc float[Frame.MaxCars];
        for (var part = 0; part < Parts; part++)
        {
            var count = 0;
            for (var car = 0; car < _pace.Length; car++)
            {
                if (float.IsNaN(_pace[car]) || Race.Tyres.Kind(car) != TyreKind.Dry || (own && !_cars[car].HasOwn) || !(Race.Field.PassedAt(car, part) > _cars[car].Since)) continue;
                var share = Race.Field.Time(car, part) / Race.Field.DryTime(car, part).Value;
                if (share > 0) cars[count++] = share;
            }
            slower[part] = count < enough ? float.NaN : TrackLap.MiddleOf(cars[..count]);
        }
        slower.CopyTo(sorted);
        sorted.Sort();      // unknown ones first
        var driest = sorted[^(Parts * 9 / 10)];
        var limit = driest * (own ? DampFrom : DampFromReference);
        for (var part = 0; part < Parts; part++)
            if (slower[part] > limit) _damp |= 1UL << part;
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
            foreach (var track in new[] { Info.Track.Key, "" }) Race.Knowledge.Save(Key(track, name), new WetNote { Pace = paces[paces.Count / 2], GameBuild = Info.GameBuild }, ResourceJson.Default.WetNote);
        }
    }

    /// <summary>A middle lap on wets on a wet track against the best dry one of the same car, NaN when it has not driven both.</summary>
    private static float WetPaceOf(ReadOnlySpan<LapRecord> laps)
    {
        var (wet, best) = (new List<float>(), float.NaN);
        foreach (var lap in laps)
        {
            if (!lap.CountsForPace) continue;
            if (TyreMark.KindOf(lap.Tyre) == TyreKind.Wet && lap.Wetness >= WeatherSample.WetFrom) wet.Add(lap.Time);
            else if (TyreMark.KindOf(lap.Tyre) == TyreKind.Dry) best = float.MinNumber(best, lap.Time);
        }
        wet.Sort();
        return wet.Count < 3 ? float.NaN : wet[wet.Count / 2] / best;
    }
}
