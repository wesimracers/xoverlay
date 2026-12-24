using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>A stretch where the whole field has just become slower.</summary>
/// <param name="From">Lap fraction where it begins.</param>
/// <param name="To">Where it ends, smaller than <paramref name="From"/> when the line lies in between.</param>
/// <param name="Slower">0.08 = 8% slower than before, compared with the rest of the lap.</param>
/// <param name="Cars">How many different cars show it now, at most one of every train.</param>
/// <param name="Since">Our clock when it was noticed. It stays the same while the stretch grows, shrinks or hides behind a yellow: it is one piece of news.</param>
public readonly record struct SlipperyStretch(float From, float To, float Slower, int Cars, double Since);

/// <summary>A place where many different drivers lose the car. It speaks about the place, never about who it was.</summary>
/// <param name="Moments">Times a car left the track within 1% of the lap to either side.</param>
/// <param name="Cars">Different cars among them; in another session everybody counts as somebody else.</param>
public readonly record struct TrapPlace(float Fraction, int Moments, int Cars, bool Wet);

/// <summary>One car has just driven through one part of the lap.</summary>
/// <param name="From">Session time at the beginning of the part, and <paramref name="Until"/> at its end.</param>
/// <param name="Usual">
/// Median of the car's last six clean passes before this one. NaN with fewer than three, and on the first lap out of the pits:
/// that one is slow for reasons of its own.
/// </param>
internal readonly record struct PartPass(int Car, int Part, double From, double Until, float Usual, bool Clean);

/// <summary>
/// The other cars feel the track for the driver. The lap is cut into equal parts; every car's time through each part is
/// compared with its own earlier passes, so class and skill do not matter. From this come slippery stretches, places that
/// catch people, and the comparison of wet and dry tyres.
/// </summary>
public sealed partial class FieldScout(RaceState race) : RaceModule(race)
{
    public const int Parts = 40;

    /// <summary>A part is slippery when the field needs this much longer than elsewhere, and normal again below half of it.</summary>
    private const float SlowerBy = 0.05f;
    /// <summary>
    /// Seconds: how far back the field is looked at, how far back for something that happens everywhere at once, the gap that
    /// separates two trains, and how long a stretch stays slippery when nobody comes by who could show that it is over.
    /// </summary>
    private const double Window = 45, Lately = 5, FreeRoad = 1.5, Forgotten = 120;
    private const int CarsOnTrack = 20, FewestCars = 4;
    /// <summary>First cars of a train come at least <see cref="FreeRoad"/> apart, so this many are always enough for the window.</summary>
    private const int Echoes = 32;
    /// <summary>Seconds after which a standing car or a yellow no longer explains slow passes.</summary>
    private const double Hazardous = 10;
    /// <summary>Seconds a car can be out of sight without losing its times, the same as in <see cref="RaceState.Passed"/>.</summary>
    private const double Blink = 2;

    private readonly Runner?[] _runners = new Runner?[Frame.MaxCars];
    private readonly PartPass[] _finished = new PartPass[Frame.MaxCars * 2];
    private readonly Echo[] _echoes = new Echo[Parts * Echoes];
    private readonly int[] _written = new int[Parts];
    /// <summary>The newest passes of all cars through any part, enough for the last seconds with a full field.</summary>
    private readonly (double At, float Slower)[] _newest = new (double, float)[512];
    private int _newestCount;
    /// <summary>Per part: when the last car came through, when a car last stood there or a yellow was out, and since when its echoes count.</summary>
    private readonly double[] _through = new double[Parts], _hazard = new double[Parts], _countFrom = new double[Parts];
    /// <summary>How much slower than usual the first cars of the trains are, NaN with fewer than four different ones.</summary>
    private readonly float[] _level = new float[Parts];
    /// <summary>The same over the whole lap: the middle of all parts, and of everything seen in the last seconds.</summary>
    private float _middle = float.NaN, _lately = float.NaN;
    private bool _enoughCars;
    private readonly double[] _slipperySince = new double[Parts];
    private readonly SlipperyStretch[] _slippery = new SlipperyStretch[Parts / 2];
    private int _finishedCount, _slipperyCount;
    private double _nextLook;
    private TrackFlags _danger;

    /// <summary>How the first car of a train came through a part.</summary>
    private readonly record struct Echo(double At, float Slower, int Car);

    /// <summary>
    /// Seconds of the car's latest pass through a part. NaN when there was none, or when it was not clean: pits, off the track,
    /// a yellow over the whole track or a standstill in it.
    /// </summary>
    public float Time(int car, int part) => _runners[car]?.Seconds[part] ?? float.NaN;

    /// <summary>Session time at which that pass ended, NaN when there is no clean one.</summary>
    public double PassedAt(int car, int part) => _runners[car]?.EndedAt[part] ?? double.NaN;

    /// <summary>
    /// The same part on the car's best clean dry lap of this session (measured). Without one, an estimate: the normal dry lap
    /// of its class here, from this or an earlier session, else the game's reference lap of its model at this moment.
    /// </summary>
    public Reading DryTime(int car, int part)
    {
        if (_runners[car] is { HasBest: true } runner) return Reading.Measured(runner.Best[part]);
        if (Info.Driver(car) is not { } driver) return Reading.Unknown;
        return GroupOf(driver).DryLap is { } lap ? Reading.Estimated(lap[part]) : Race.Curves.ByModel(car, part / (float)Parts, (part + 1) / (float)Parts);
    }

    /// <summary>How much slower the field is here now than in its own last passes, compared with the rest of the lap: 0.05 = 5%. NaN with too few cars. Renewed once per second.</summary>
    public float Slow(int part) => _enoughCars || IsNoticed(part) ? _level[part] - Elsewhere : float.NaN;

    /// <summary>Rain on the whole track shows in some parts sooner than in others, but then none of them is worse than the rest.</summary>
    private float Elsewhere => float.MaxNumber(_lately, _middle);

    /// <summary>
    /// In driving order. Only in races: elsewhere whole groups slow down at the same place to cool their tyres. Not where a car
    /// stands or a yellow is out: that is a hazard. A stretch ends when the newest three cars were normal again.
    /// </summary>
    public ReadOnlySpan<SlipperyStretch> Slippery => _slippery.AsSpan(0, _slipperyCount);

    /// <summary>What was finished in this frame, for modules that come later.</summary>
    internal ReadOnlySpan<PartPass> Finished => _finished.AsSpan(0, _finishedCount);

    /// <summary>The part a car is in, since when (session time), and whether it is clean so far. Since is NaN when the car is not on its way or the beginning was not seen.</summary>
    internal (int Part, double Since, bool Clean) PartOf(int car) => _runners[car] is { } runner ? (runner.Part, runner.Since, runner.Clean) : (-1, double.NaN, false);

    /// <summary>How much slower than usual everybody is in this part now: what they lose everywhere at this moment, and what is special here. 0 while nobody knows.</summary>
    internal float SlowerThanUsual(int part)
    {
        var here = _level[part] - _middle;
        return (float.IsNaN(_lately) ? 0 : _lately) + (float.IsNaN(here) ? 0 : here);
    }

    public override void Reset()
    {
        foreach (var runner in _runners) runner?.Clear();
        Array.Fill(_echoes, new Echo(double.NaN, 0, 0));
        Array.Clear(_written);
        Array.Fill(_newest, (double.NaN, 0));
        Array.Fill(_through, double.NegativeInfinity);
        Array.Fill(_hazard, double.NegativeInfinity);
        Array.Fill(_countFrom, double.NegativeInfinity);
        (_finishedCount, _nextLook) = (0, 0);
        LoseSight();
        ResetTraps();
    }

    /// <summary>Nobody can say how the track is: before the start, under a full-course yellow and after the flag.</summary>
    private void LoseSight()
    {
        Array.Fill(_level, float.NaN);
        Array.Fill(_slipperySince, double.NaN);
        _middle = _lately = float.NaN;
        (_enoughCars, _slipperyCount) = (false, 0);
    }

    public override void Forget(int car) => _runners[car]?.Clear();

    public override void Update()
    {
        _finishedCount = 0;
        var quiet = Race.Session.Phase != SessionPhase.Racing || Race.Session.Neutralised;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            var runner = _runners[car];
            if (!sample.InWorld)
            {
                // Cars blink for a moment now and then.
                if (!(Frame.SessionTime - runner?.SeenAt < Blink)) runner?.Lose();
                continue;
            }
            // LMU and rFactor 2 measure cars five times per second.
            if (runner?.SeenAt == sample.SeenAt || sample.HeldAtLine) continue;
            if (Info.Driver(car) is not { IsPaceCar: false } driver) continue;
            Follow(car, driver, runner ?? (_runners[car] = new Runner()), sample, quiet);
        }
        var danger = Frame.Flags & (TrackFlags.Yellow | TrackFlags.Caution | TrackFlags.Red);
        if ((danger & TrackFlags.Yellow) != 0) MarkYellow();
        if (Race.Now < _nextLook && danger == _danger) return;
        (_nextLook, _danger) = (Race.Now + 1, danger);
        if (quiet) LoseSight();
        else LookAtTheField();
        FindTraps();
    }

    private void Follow(int car, DriverEntry driver, Runner runner, in CarSample sample, bool quiet)
    {
        var part = PartAt(sample.LapFraction);
        var pits = sample.OnPitRoad || sample.Spot is TrackSpot.PitLane or TrackSpot.PitStall;
        var jumped = runner.Move(sample.LapFraction, sample.SeenAt, Race.Track.Length);
        if (runner.Stands && !pits)
        {
            // Everybody brakes before a standing car and accelerates after it.
            for (var near = Parts - 1; near <= Parts + 1; near++) _hazard[(part + near) % Parts] = Frame.SessionTime;
        }
        var clean = !quiet && !pits && !runner.Stands && sample.Spot == TrackSpot.OnTrack;
        if (part != runner.Part) Advance(car, driver, runner, part, clean, jumped);
        runner.Clean &= clean;
        if (pits) runner.Outside = 0;
        // The tyre book knows when the game's number is wrong. It comes later: what it says is one frame old.
        runner.Fit(Race.Tyres.Kind(car) is not TyreKind.Unknown and var tyres ? tyres : TyreMark.KindOf(sample.Tyre));
        if (sample.Spot != TrackSpot.OffTrack || pits || quiet) return;
        if (sample.SeenAt - runner.OffAt is not < OneMoment) NoteOff(car, driver, sample.LapFraction);
        runner.OffAt = sample.SeenAt;
    }

    /// <summary>With the borders as <see cref="RaceState.Passed"/> sees them, also for a car exactly on one or a hair before it.</summary>
    private static int PartAt(float place)
    {
        var part = Math.Min((int)(place * Parts), Parts - 1);
        return place < part / (float)Parts ? part - 1 : part;
    }

    /// <summary>Finishes every part between the last measurement and this one.</summary>
    private void Advance(int car, DriverEntry driver, Runner runner, int part, bool clean, bool jumped)
    {
        while (runner.Part != part)
        {
            var next = (runner.Part + 1) % Parts;
            if (runner.Part < 0 || jumped || !Race.Passed(car, next / (float)Parts, out var at))
            {
                runner.Begin(part);
                return;
            }
            if (!double.IsNaN(runner.Since)) Finish(car, driver, runner, at);
            (runner.Part, runner.Since, runner.Clean) = (next, at, clean);
        }
    }

    private void Finish(int car, DriverEntry driver, Runner runner, double at)
    {
        var part = runner.Part;
        var seconds = (float)(at - runner.Since);
        var usual = runner.Outside < Parts ? float.NaN : runner.Usual(part);
        if (_finishedCount < _finished.Length) _finished[_finishedCount++] = new PartPass(car, part, runner.Since, at, usual, runner.Clean);
        (runner.Seconds[part], runner.EndedAt[part]) = runner.Clean ? (seconds, at) : (float.NaN, double.NaN);
        // Only the first car of a train has a free road. The others drive as fast as he does.
        var first = at - _through[part] >= FreeRoad;
        _through[part] = Math.Max(_through[part], at);
        runner.Outside++;
        if (runner.Clean)
        {
            if (usual > 0)
            {
                var slower = (seconds / usual) - 1;
                _newest[_newestCount++ % _newest.Length] = (at, slower);
                if (first && _hazard[part] < runner.Since - 2) _echoes[(part * Echoes) + (_written[part]++ % Echoes)] = new Echo(at, slower, car);
            }
            // A pass far off the usual time says nothing about the next ones.
            if (!(seconds > usual * 1.5f)) runner.Remember(part, seconds);
        }
        // 1 = dry, 2 = mostly dry.
        if (runner.TakeLap(part, seconds, Frame.Weather.Wetness is 1 or 2 && !runner.OnWets)) TakeDryLap(driver);
    }

    /// <summary>A local yellow means danger somewhere close, so a good distance ahead of the player nothing is said about grip.</summary>
    private void MarkYellow()
    {
        var part = Race.Me < 0 ? -1 : PartOf(Race.Me).Part;
        for (var ahead = 0; part >= 0 && ahead <= Parts / 5; ahead++) _hazard[(part + ahead) % Parts] = Frame.SessionTime;
    }

    // ---- slippery ----

    /// <summary>Once per second: how is the field in every part, and what changed?</summary>
    private void LookAtTheField()
    {
        _enoughCars = CountOnTrack() >= CarsOnTrack;
        Span<float> known = stackalloc float[Parts];
        var count = 0;
        for (var part = 0; part < Parts; part++)
        {
            var level = LevelOf(part, out var cars);
            if (cars > 0) known[count++] = level;
            _level[part] = cars >= FewestCars || IsNoticed(part) ? level : float.NaN;
        }
        _middle = count >= Parts / 2 ? Middle(known[..count]) : float.NaN;
        _lately = LevelLately();
        for (var part = 0; part < Parts; part++)
        {
            if (!IsNoticed(part) || (!IsOver(part) && Frame.SessionTime - EchoOf(part, 0).At < Forgotten && !float.IsNaN(Elsewhere))) continue;
            (_slipperySince[part], _countFrom[part]) = (double.NaN, EchoOf(part, 2).At);
        }
        for (var part = 0; part < Parts && Race.Session.IsRace; part++)
        {
            var next = (part + 1) % Parts;
            if (!IsNews(part, next)) continue;
            // What joins a stretch is part of the same news.
            _slipperySince[part] = _slipperySince[next] = double.MinNumber(double.MinNumber(_slipperySince[part], _slipperySince[next]), Race.Now);
        }
        CollectStretches();
    }

    /// <summary>Two neighbouring parts are slower than the rest of the lap, at least four cars show it, and it is not over already.</summary>
    private bool IsNews(int part, int next) => _enoughCars && Slow(part) > SlowerBy && Slow(next) > SlowerBy
        && Count(SlowCars(part, SlowerBy) | SlowCars(next, SlowerBy)) >= FewestCars && !IsOver(part) && !IsOver(next);

    private int CountOnTrack()
    {
        var count = 0;
        for (var car = 0; car < Frame.CarCount; car++)
            if (_runners[car] is { Part: >= 0, Outside: > 0 }) count++;
        return count;
    }

    private static int Count(UInt128 cars) => (int)UInt128.PopCount(cars);

    /// <summary>The newest one is number 0. At is NaN where there are not so many.</summary>
    private ref readonly Echo EchoOf(int part, int back) => ref _echoes[(part * Echoes) + ((_written[part] + Echoes - 1 - back) % Echoes)];

    /// <summary>
    /// So many of the newest echoes say how a part is now: all of the last 45 seconds. Where it is slippery at least four,
    /// however old: what four cars have shown holds until others show something else.
    /// </summary>
    private int Recent(int part)
    {
        var least = IsNoticed(part) ? FewestCars : 0;
        var count = 0;
        while (count < Echoes && EchoOf(part, count).At is var at && at >= _countFrom[part] && (count < least || at > Frame.SessionTime - Window)) count++;
        return count;
    }

    /// <summary>The middle one of the first cars of all trains.</summary>
    private float LevelOf(int part, out int cars)
    {
        Span<float> slower = stackalloc float[Echoes];
        var (count, seen) = (Recent(part), UInt128.Zero);
        for (var back = 0; back < count; back++)
        {
            slower[back] = EchoOf(part, back).Slower;
            seen |= UInt128.One << EchoOf(part, back).Car;
        }
        cars = Count(seen);
        return Middle(slower[..count]);
    }

    /// <summary>The middle of everything seen on the whole lap in the last seconds, NaN when that is not much.</summary>
    private float LevelLately()
    {
        Span<float> slower = stackalloc float[_newest.Length];
        var count = 0;
        foreach (ref readonly var pass in _newest.AsSpan())
            if (pass.At > Frame.SessionTime - Lately) slower[count++] = pass.Slower;
        return count < 10 ? float.NaN : Middle(slower[..count]);
    }

    /// <summary>The median, NaN of nothing. The values are sorted afterwards.</summary>
    private static float Middle(Span<float> values)
    {
        if (values.IsEmpty) return float.NaN;
        values.Sort();
        return (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2;
    }

    /// <summary>The cars that were slower here than elsewhere by more than a limit, one bit for each.</summary>
    private UInt128 SlowCars(int part, float limit)
    {
        var cars = UInt128.Zero;
        for (var back = Recent(part) - 1; back >= 0; back--)
            if (EchoOf(part, back).Slower - Elsewhere > limit) cars |= UInt128.One << EchoOf(part, back).Car;
        return cars;
    }

    /// <summary>The newest three were normal again.</summary>
    private bool IsOver(int part)
    {
        for (var back = 0; back < 3; back++)
            if (!(EchoOf(part, back).At >= _countFrom[part] && EchoOf(part, back).Slower - Elsewhere < SlowerBy / 2)) return false;
        return true;
    }

    private void CollectStretches()
    {
        _slipperyCount = 0;
        for (var part = 0; part < Parts; part++)
        {
            // A stretch over the line begins before it.
            if (!IsSlippery(part) || IsSlippery((part + Parts - 1) % Parts)) continue;
            var (length, slower, since, cars) = (0, 0f, double.MaxValue, UInt128.Zero);
            while (length < Parts && (part + length) % Parts is var at && IsSlippery(at))
            {
                slower += Slow(at);
                since = Math.Min(since, _slipperySince[at]);
                cars |= SlowCars(at, SlowerBy / 2);
                length++;
            }
            var end = part + length;
            _slippery[_slipperyCount++] = new SlipperyStretch(part / (float)Parts, (end > Parts ? end - Parts : end) / (float)Parts, slower / length, Count(cars), since);
        }
    }

    private bool IsNoticed(int part) => !double.IsNaN(_slipperySince[part]);

    private bool IsSlippery(int part) => IsNoticed(part) && Frame.SessionTime - _hazard[part] > Hazardous;

    /// <summary>One car on its way round the lap.</summary>
    private sealed class Runner
    {
        private const int Kept = 6;
        private readonly float[] _recent = new float[Parts * Kept], _lap = new float[Parts];
        private readonly int[] _count = new int[Parts];
        private float _place = float.NaN, _markPlace = float.NaN;
        private double _markAt = double.NaN;
        private int _unbroken;
        private bool _dry;
        private TyreKind _tyres;

        public Runner() => Clear();

        public float[] Seconds { get; } = new float[Parts];
        public double[] EndedAt { get; } = new double[Parts];
        /// <summary>The parts of the best clean dry lap.</summary>
        public float[] Best { get; } = new float[Parts];
        public float BestLap { get; private set; }
        public bool HasBest => BestLap < float.MaxValue;

        /// <summary>-1 while the car is not on its way.</summary>
        public int Part;
        /// <summary>Session time at which it entered the part, NaN when that was not seen.</summary>
        public double Since;
        public bool Clean;
        /// <summary>Parts finished since the pit lane.</summary>
        public int Outside;
        public double SeenAt, OffAt;
        /// <summary>Slower than 5 m/s for at least half a second.</summary>
        public bool Stands { get; private set; }
        public bool OnWets => _tyres == TyreKind.Wet;

        public void Clear()
        {
            Lose();
            Array.Fill(Seconds, float.NaN);
            Array.Fill(EndedAt, double.NaN);
            Array.Clear(_count);
            BestLap = float.MaxValue;
            Outside = 0;
            OffAt = double.NaN;
            _tyres = TyreKind.Unknown;
        }

        public void Lose()
        {
            Begin(-1);
            _place = float.NaN;
            SeenAt = _markAt = double.NaN;
            Stands = false;
        }

        /// <summary>On the other kind of tyre the car is another car: its earlier passes say nothing about the next ones.</summary>
        public void Fit(TyreKind tyres)
        {
            if (tyres == _tyres || tyres == TyreKind.Unknown) return;
            if (_tyres != TyreKind.Unknown) Array.Clear(_count);
            _tyres = tyres;
        }

        public void Begin(int part) => (Part, Since, Clean, _unbroken) = (part, double.NaN, false, 0);

        /// <summary>Takes the new place. True when no car can have driven there: a bad connection held it back and now it jumps.</summary>
        public bool Move(float place, double at, float length)
        {
            var (way, seconds) = (place - _place, at - SeenAt);
            var jumped = MathF.Abs(way - MathF.Round(way)) * length > (150 * seconds) + 5;
            (_place, SeenAt) = (place, at);
            if (at - _markAt is >= 0 and < 0.5) return jumped;
            way = place - _markPlace;
            Stands = at - _markAt < 2 && MathF.Abs(way - MathF.Round(way)) * length < 5 * (at - _markAt);
            (_markPlace, _markAt) = (place, at);
            return jumped;
        }

        /// <summary>Median of the last six clean passes, NaN with fewer than three.</summary>
        public float Usual(int part)
        {
            var count = Math.Min(_count[part], Kept);
            if (count < 3) return float.NaN;
            Span<float> passes = stackalloc float[Kept];
            _recent.AsSpan(part * Kept, count).CopyTo(passes);
            return Middle(passes[..count]);
        }

        public void Remember(int part, float seconds) => _recent[(part * Kept) + (_count[part]++ % Kept)] = seconds;

        /// <summary>Notes a part of the running lap. True when a clean dry lap is complete and the best so far.</summary>
        public bool TakeLap(int part, float seconds, bool dry)
        {
            if (part == 0) (_unbroken, _dry) = (0, true);
            _dry &= dry;
            if (!Clean || part != _unbroken) return false;
            _lap[part] = seconds;
            if (++_unbroken < Parts || !_dry) return false;
            var lap = 0f;
            foreach (var time in _lap) lap += time;
            if (lap >= BestLap) return false;
            BestLap = lap;
            _lap.CopyTo(Best, 0);
            return true;
        }
    }
}
