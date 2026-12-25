using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// How long each car needs from any place on the lap to any other, learned from its own laps. This is what makes gaps
/// between different classes correct: a gap is the time the car BEHIND needs to reach the place where the car ahead is now.
/// Order of trust: the car's own curve, its class's curve, the game's reference curve scaled to a real lap, distance times
/// lap time.
/// </summary>
public sealed class PaceCurves(RaceState race) : RaceModule(race)
{
    /// <summary>The lap is cut into this many equal pieces.</summary>
    public const int Cells = 200;

    private const int KeepLaps = 3, KeepClassLaps = 5;
    /// <summary>Slower laps (first lap, traffic, accident) are left out as soon as there is a better one.</summary>
    internal const float SlowLap = 1.07f;
    private readonly Runner?[] _runners = new Runner?[Frame.MaxCars];
    private readonly Dictionary<int, CurveSet> _classes = [];
    private readonly Dictionary<string, Reference> _references = [];
    private readonly Dictionary<int, Reference> _classReferences = [];

    /// <summary>Seconds this car needs from one place to another, driving forwards (a lap fraction may wrap over the line).</summary>
    public Reading Seconds(int car, float from, float to) => Along(car, from, LapPlace.Ahead(from, to));

    /// <summary>Seconds until the car behind reaches the place of the car ahead.</summary>
    public Reading Gap(int behind, int ahead) => Seconds(behind, Frame.Cars[behind].LapFraction, Frame.Cars[ahead].LapFraction);

    /// <summary>Seconds this car needs for a whole lap.</summary>
    internal float Lap(int car) => Seconds(car, 0, 0.5f).Value + Seconds(car, 0.5f, 0).Value;

    /// <summary>A hair before the line a place is 1 as a float. For the curves 1 is the same as 0, and a lap that is not counted is not over.</summary>
    internal const float JustBefore = 0.9999999f;

    /// <summary>Share of its lap time that a car has behind it at a place of the lap: half way round is not half of the time. 0 at a place nobody knows.</summary>
    internal float ShareOfLap(int car, float place)
    {
        if (float.IsNaN(place)) return 0;
        place = Math.Min(place, JustBefore);
        var share = Seconds(car, 0, place).Value / Lap(car);
        return share is >= 0 and < 1 ? share : place;
    }

    /// <summary>
    /// The same for the game's own reference lap of the car's model, whoever drives it. iRacing makes it slower when the track
    /// is wet, but by less than cars really lose: good for comparing cars at one moment. Unknown in the other games.
    /// </summary>
    public Reading ByModel(int car, float from, float to)
    {
        if (Info.Driver(car) is not { } driver || !_references.TryGetValue(driver.CarPath, out var reference)) return Reading.Unknown;
        return reference.TryShare(from, LapPlace.Ahead(from, to), out var share) ? Reading.Estimated(share * driver.ReferenceLap) : Reading.Unknown;
    }

    /// <summary>
    /// Seconds on the road between a car and another one, whichever is in front, as the game's own list of the cars around him counts them. iRacing
    /// takes the reference lap of HIS car's model for every car: beside its box in a race of four classes 93 cars were 0.02 s off, nine of ten within
    /// 0.06 s, with any other curve up to five seconds. The other games have no such lap, there it is his own pace as soon as it is known.
    /// </summary>
    public Reading AsInTheGame(int car, float here, int other, float there)
    {
        if (Info.Driver(car) is not { } driver) return Reading.Unknown;
        var isAhead = LapPlace.Way(here, there) > 0;
        var (from, to) = isAhead ? (here, there) : (there, here);
        var lap = driver.ReferenceLap;
        if (!(lap > 0)) return Knows(car) ? Seconds(car, from, to) : Reading.Unknown;
        var way = LapPlace.Ahead(from, to);
        if (_references.TryGetValue(driver.CarPath, out var model) && model.TryShare(from, way, out var share)) return Reading.Measured(share * lap);
        // Nobody else drives his model and he has not been round yet: the others of his class brake and turn at the same places.
        if (_classReferences.TryGetValue(driver.ClassId, out var others) && others.TryShare(from, way, out share)) return Reading.Measured(share * lap);
        // In the first lap nobody has been everywhere. But the game gives each car its time on the reference lap of its own model, and as a share of the lap that is nearly the same place on his.
        if (Frame.Cars[car].SimTimeAtPosition is > 0 and var mine && Frame.Cars[other].SimTimeAtPosition is > 0 and var his && Info.Driver(other) is { ReferenceLap: > 0 } theirs)
            return Reading.Estimated(Math.Max(0, LapPlace.Way(mine / lap, his / theirs.ReferenceLap) * (isAhead ? 1 : -1)) * lap);
        // A replay file holds none of that: the shape of his own laps.
        return Reading.Estimated((Knows(car) ? Seconds(car, from, to).Value / Lap(car) : way) * lap);
    }

    /// <summary>Somebody of its class has driven a whole clean lap before our eyes.</summary>
    public bool Knows(int car) => _runners[car] is { Own.Ready: true } || (Info.Driver(car) is { } driver && _classes.TryGetValue(driver.ClassId, out var shared) && shared.Ready);

    /// <summary>Seconds since this car was at that place at racing speed, NaN when nobody saw it there or it has been in the pits since. Good a moment after joining a race, when no pace is known yet.</summary>
    public float Since(int car, float place) => _runners[car] is { } runner ? (float)(Frame.SessionTime - runner.WasAt(place, runner.Racing)) : float.NaN;

    /// <summary>Session time at which this car came past that place last, in the pits and behind a safety car too. Measured, no estimate. NaN when nobody saw it there.</summary>
    public double WasAt(int car, float place) => _runners[car] is { } runner ? runner.WasAt(place, runner.Seen) : double.NaN;

    /// <summary>
    /// Time per cell in seconds for one car (index = cell), empty when nothing is known yet. The sum is one lap.
    /// Valid until the next frame.
    /// </summary>
    public ReadOnlySpan<float> CellTimes(int car) => _runners[car] is { Own.Ready: true } runner ? runner.Own.CellTimes : default;

    /// <summary>Median time per cell of a class in this session, empty when unknown.</summary>
    public ReadOnlySpan<float> ClassCellTimes(int classId) => _classes.TryGetValue(classId, out var set) && set.Ready ? set.CellTimes : default;

    /// <summary>Time per cell of the fastest clean lap of a class in this session (one lap, not a median), empty when unknown.</summary>
    public ReadOnlySpan<float> BestLapCells(int classId) => _classes.TryGetValue(classId, out var set) && set.Ready ? set.BestCells : default;

    /// <summary>
    /// Seconds per lap that a car loses to the mean of some others in each twentieth of the lap, below 0 where it wins. What may be chance is left
    /// out (two standard errors): in eleven recorded races nine of ten such places were still there some laps later, and with the amount that was
    /// told. Empty as long as one of them has driven too few clean laps.
    /// </summary>
    internal float[] Lost(int car, ReadOnlySpan<int> others)
    {
        Span<float> mine = stackalloc float[LapSections.Count], theirs = stackalloc float[LapSections.Count], error = stackalloc float[LapSections.Count], errors = stackalloc float[LapSections.Count];
        if (others.IsEmpty || _runners[car]?.Laps.Usual(mine, error) != true) return [];
        for (var i = 0; i < errors.Length; i++) errors[i] = error[i] * error[i];
        foreach (var other in others)
        {
            if (_runners[other]?.Laps.Usual(theirs, error) != true) return [];
            for (var i = 0; i < theirs.Length; i++)
            {
                mine[i] -= theirs[i] / others.Length;
                errors[i] += error[i] * error[i] / (others.Length * others.Length);
            }
        }
        var lost = new float[LapSections.Count];
        for (var i = 0; i < lost.Length; i++) lost[i] = MathF.CopySign(Math.Max(0, MathF.Abs(mine[i]) - (2 * MathF.Sqrt(errors[i]))), mine[i]);
        return lost;
    }

    /// <summary>The same from the last three laps of both and with all that is chance in it: for a mean over many looks. Empty when nobody knows one of them.</summary>
    internal static float[] LostBySection(ReadOnlySpan<float> mine, ReadOnlySpan<float> theirs)
    {
        if (mine.IsEmpty || theirs.IsEmpty) return [];
        var lost = new float[LapSections.Count];
        for (var cell = 0; cell < Cells; cell++) lost[cell * LapSections.Count / Cells] += mine[cell] - theirs[cell];
        return lost;
    }

    public override void Reset()
    {
        foreach (var runner in _runners) runner?.Reset();
        _classes.Clear();
        _references.Clear();
        _classReferences.Clear();
    }

    public override void Forget(int car) => _runners[car]?.Reset();

    public override void Update()
    {
        var learn = Race.Session.Phase == SessionPhase.Racing && !Race.Session.Neutralised;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            if (!sample.InWorld)
            {
                _runners[car]?.Interrupt();
                continue;
            }
            if (Info.Driver(car) is not { IsPaceCar: false } driver || sample.HeldAtLine) continue;
            NoteReference(driver, sample);
            var runner = _runners[car] ??= new Runner();
            if (runner.Follow(sample.LapFraction, sample.SeenAt, learn && !sample.OnPitRoad && sample.Spot is not (TrackSpot.PitLane or TrackSpot.PitStall)))
            {
                runner.Own.Add(runner.Finished, KeepLaps);
                runner.Laps.Add(runner.Finished);
                if (!_classes.TryGetValue(driver.ClassId, out var shared)) _classes[driver.ClassId] = shared = new CurveSet();
                shared.Add(runner.Finished, KeepClassLaps);
            }
        }
    }

    private Reading Along(int car, float from, float distance)
    {
        if (float.IsNaN(distance) || Info.Driver(car) is not { } driver) return Reading.Unknown;
        if (_runners[car] is { Own.Ready: true } runner)
        {
            var seconds = runner.Own.Between(from, distance) * runner.Slower;
            return runner.Slower == 1 ? Reading.Measured(seconds) : Reading.Estimated(seconds);
        }
        if (_classes.TryGetValue(driver.ClassId, out var shared) && shared.Ready) return Reading.Estimated(shared.Between(from, distance));
        ref readonly var sample = ref Frame.Cars[car];
        // LMU and rFactor 2 do not say what a normal lap is: whoever joins in the middle of a race has only the times on the board.
        var usual = driver.ReferenceLap > 0 ? driver.ReferenceLap : sample.BestLap > 0 ? sample.BestLap : sample.LastLap;
        // The first lap contains the start and says nothing about pace.
        var lap = sample.LapsCompleted >= 2 && sample.LastLap > usual * 0.8f && sample.LastLap < usual * 1.3f ? sample.LastLap : usual;
        if (!(lap > 0)) return Reading.Unknown;
        if (_references.TryGetValue(driver.CarPath, out var reference) && reference.TryShare(from, distance, out var share)) return Reading.Estimated(share * lap);
        return Reading.Estimated(distance * lap);
    }

    /// <summary>
    /// The game publishes for every car how long its model normally needs from the line to where the car is now. Collected
    /// from all cars of a model, this draws the whole curve within the first minutes, before anybody has finished a lap.
    /// </summary>
    private void NoteReference(DriverEntry driver, in CarSample sample)
    {
        if (!(sample.SimTimeAtPosition > 0) || !(driver.ReferenceLap > 0)) return;
        if (!_references.TryGetValue(driver.CarPath, out var reference)) _references[driver.CarPath] = reference = new Reference();
        if (!_classReferences.TryGetValue(driver.ClassId, out var shared)) _classReferences[driver.ClassId] = shared = new Reference();
        var share = sample.SimTimeAtPosition / driver.ReferenceLap;
        reference.Note(sample.LapFraction, share);
        shared.Note(sample.LapFraction, share);
    }

    /// <summary>Follows one car and notes the moment it passes each cell border.</summary>
    private sealed class Runner
    {
        private float _fraction;
        private double _time;
        private int _filled = -1;
        private bool _following, _clean;
        private double[] _running = new double[Cells + 1];
        private readonly double[] _passed = new double[Cells];

        /// <summary>Cells passed without a hole in what we saw, and those of them at racing speed.</summary>
        public int Seen { get; private set; }
        public int Racing { get; private set; }

        /// <summary>Times of the finished lap at every border, index 0 = the line, <see cref="Cells"/> = the line again.</summary>
        public double[] Finished { get; private set; } = new double[Cells + 1];
        public CurveSet Own { get; } = new();
        public LapSections Laps { get; } = new();
        /// <summary>
        /// Present pace against the learned curve over the last quarter lap: above 1 = slower. Only what holds in all four parts of it counts:
        /// rain and a broken car do, long before new laps are done, but not one corner that he lost in traffic or in a spin.
        /// </summary>
        public float Slower { get; private set; } = 1;

        private void Compare(int border)
        {
            const int part = 12;
            if (!Own.Ready || Racing <= part * 4) return;
            float low = float.MaxValue, high = 0;
            for (var i = 0; i < 4; i++)
            {
                int end = (border - (i * part) + Cells) % Cells, start = (end - part + Cells) % Cells;
                var ratio = (float)(_passed[end] - _passed[start]) / Math.Max(0.05f, Own.Between(start / (float)Cells, part / (float)Cells));
                (low, high) = (Math.Min(low, ratio), Math.Max(high, ratio));
            }
            Slower = low > 1.02f ? Math.Min(low, 2) : high < 0.98f ? Math.Max(high, 0.8f) : 1;
        }

        public void Interrupt() => (_following, _filled, Seen, Racing) = (false, -1, 0, 0);

        /// <summary>When it came past this place, NaN = not within its last cells.</summary>
        public double WasAt(float place, int cells)
        {
            var (at, here) = (place * (double)Cells, _fraction * (double)Cells);
            var border = Math.Min((int)at, Cells - 1);
            var since = (int)here - (border + 1);
            // It is still in the same piece of the lap: what stands at the end of that is from the lap before.
            if (since == -1) return cells > 0 && at <= here ? _passed[border] + ((_time - _passed[border]) * (at - border) / (here - border)) : double.NaN;
            if (since < 0) since += Cells;
            if (since + 2 > cells) return double.NaN;
            var (before, after) = (_passed[border], _passed[(border + 1) % Cells]);
            return before + ((after - before) * (at - border));
        }

        public void Reset()
        {
            Interrupt();
            Own.Clear();
            Laps.Clear();
            Slower = 1;
        }

        /// <summary>True when a whole clean lap has just been completed; it is in <see cref="Finished"/>.</summary>
        /// <param name="racing">Not in the pits and not behind a safety car.</param>
        public bool Follow(float fraction, double time, bool racing)
        {
            if (!_following)
            {
                (_following, _fraction, _time, _filled) = (true, fraction, time, -1);
                return false;
            }
            var elapsed = time - _time;
            if (elapsed == 0) return false;
            var moved = LapPlace.Way(_fraction, fraction);
            if (!(elapsed is > 0 and <= 2) || moved is < -0.002f or > 0.05f)
            {
                // The clock went back, data is missing, or the car was moved: never join both sides.
                (_fraction, _time, _filled, Seen, Racing) = (fraction, time, -1, 0, 0);
                return false;
            }
            if (moved <= 0)
            {
                // It stands. It goes on from here at that later time, and such a lap says nothing about pace.
                if (elapsed > 1) (_time, _clean, Racing) = (time, false, 0);
                return false;
            }
            if (!racing) _clean = false;
            // Borders are counted from the stored positions themselves, so none is skipped or counted twice by rounding.
            var start = _fraction * (double)Cells;
            var first = (int)Math.Floor(start) + 1;
            var last = (int)Math.Floor(fraction * (double)Cells) + (fraction < _fraction ? Cells : 0);
            var done = false;
            for (var border = first; border <= last; border++)
            {
                var passed = _time + (elapsed * (border - start) / (moved * (double)Cells));
                _passed[border % Cells] = passed;
                (Seen, Racing) = (Seen + 1, racing ? Racing + 1 : 0);
                if (border % Cells == 0)
                {
                    if (_filled == Cells - 1 && _clean)
                    {
                        _running[Cells] = passed;
                        (_running, Finished) = (Finished, _running);
                        done = true;
                    }
                    _running[0] = passed;
                    (_filled, _clean) = (0, racing);
                }
                else if (_filled >= 0 && _filled == (border % Cells) - 1)
                {
                    _running[++_filled] = passed;
                }
                else _filled = -1;
            }
            (_fraction, _time) = (fraction, time);
            if (last >= first) Compare(last % Cells);
            return done;
        }
    }

    /// <summary>The last few laps as curves and their median.</summary>
    private sealed class CurveSet
    {
        private readonly float[][] _laps = new float[KeepClassLaps][];
        private readonly float[] _curve = new float[Cells + 1], _cells = new float[Cells];
        private readonly float[] _best = new float[Cells];
        private float _bestLap = float.MaxValue;
        private int _count, _next;

        public bool Ready => _count > 0;
        public ReadOnlySpan<float> CellTimes => _cells;
        public ReadOnlySpan<float> BestCells => _best;

        public void Clear() => (_count, _next, _bestLap) = (0, 0, float.MaxValue);

        public void Add(double[] crossings, int keep)
        {
            var lap = _laps[_next] ??= new float[Cells + 1];
            for (var i = 0; i <= Cells; i++) lap[i] = (float)(crossings[i] - crossings[0]);
            if (lap[Cells] < _bestLap)
            {
                _bestLap = lap[Cells];
                for (var i = 0; i < Cells; i++) _best[i] = lap[i + 1] - lap[i];
            }
            _next = (_next + 1) % keep;
            _count = Math.Min(_count + 1, keep);
            TakeMedian();
        }

        private void TakeMedian()
        {
            var best = float.MaxValue;
            for (var i = 0; i < _count; i++) best = Math.Min(best, _laps[i][Cells]);
            Span<float> values = stackalloc float[KeepClassLaps];
            for (var border = 0; border <= Cells; border++)
            {
                var used = 0;
                for (var i = 0; i < _count; i++)
                    if (_laps[i][Cells] <= best * SlowLap) values[used++] = _laps[i][border];
                values[..used].Sort();
                _curve[border] = values[used / 2];
            }
            for (var i = 0; i < Cells; i++) _cells[i] = Math.Max(0, _curve[i + 1] - _curve[i]);
        }

        public float Between(float from, float distance) => At(from + distance) - At(from);

        private float At(float place)
        {
            var laps = MathF.Floor(place);
            var cell = (place - laps) * Cells;
            var low = Math.Min((int)cell, Cells - 1);
            return (laps * _curve[Cells]) + _curve[low] + ((_curve[low + 1] - _curve[low]) * (cell - low));
        }
    }

    /// <summary>The game's reference curve of one car model as shares of its lap: the newest point of it in every cell. In iRacing it moves with the water on the track.</summary>
    private sealed class Reference
    {
        private readonly float[] _place = new float[Cells], _share = new float[Cells];
        private int _known;

        public Reference() => Array.Fill(_share, float.NaN);

        public void Note(float fraction, float share)
        {
            var cell = (int)(fraction * Cells);
            // On the line the game sometimes gives the new place with the time of the old lap.
            if ((uint)cell >= Cells || !(MathF.Abs(share - fraction) < 0.5f)) return;
            if (float.IsNaN(_share[cell])) _known++;
            (_place[cell], _share[cell]) = (fraction, share);
        }

        public bool TryShare(float from, float distance, out float share)
        {
            share = 0;
            if (_known < Cells * 9 / 10) return false;
            var a = At(from);
            var end = from + distance;
            var b = At(LapPlace.Within(end)) + MathF.Floor(end);
            share = b - a;
            return !float.IsNaN(share) && share >= 0;
        }

        /// <summary>On the straight line between the points before and after. The lap begins with 0 and ends with 1.</summary>
        private float At(float fraction)
        {
            var cell = Math.Min((int)(fraction * Cells), Cells - 1);
            if (fraction < _place[cell]) cell--;
            var (from, low) = cell < 0 ? (0, 0) : (_place[cell], _share[cell]);
            var (to, high) = cell + 1 == Cells ? (1, 1) : (_place[cell + 1], _share[cell + 1]);
            return low + ((high - low) * (fraction - from) / (to - from));
        }
    }
}
