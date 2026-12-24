using System.Runtime.InteropServices;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Why a lap may not be comparable with others.</summary>
[Flags]
public enum LapMarks : ushort
{
    None = 0,
    /// <summary>The car turned into the pit lane during the lap.</summary>
    In = 1 << 0,
    /// <summary>The lap began in the pit lane, or the car came out of it during the lap.</summary>
    Out = 1 << 1,
    /// <summary>Full-course yellow, safety car or red flag during the lap.</summary>
    Neutralised = 1 << 2,
    /// <summary>The car got incident points (only where the game tells: the player, and everybody in some sessions).</summary>
    Incident = 1 << 3,
    /// <summary>Off the track for 1.5 seconds or more in one go. In recorded races shorter trips cost nothing, and some drivers use the run-off on every lap.</summary>
    OffTrack = 1 << 4,
    /// <summary>First lap of the race, or first lap after a neutralisation.</summary>
    First = 1 << 5,
    /// <summary>We did not see the whole lap.</summary>
    Incomplete = 1 << 6,
    /// <summary>More than 7% slower than the car's usual lap.</summary>
    Slow = 1 << 7,
    /// <summary>First full lap on tyres fitted at the last stop.</summary>
    FreshTyres = 1 << 8,
    /// <summary>The track became clearly wetter or drier during the lap.</summary>
    TrackChanged = 1 << 9,
    /// <summary>Fuel was added during the lap.</summary>
    Refuelled = 1 << 10,
    /// <summary>The game says the lap does not count.</summary>
    Invalid = 1 << 11,
    /// <summary>Another car was within 1.5 seconds ahead for more than a tenth of the lap.</summary>
    Traffic = 1 << 12,
}

/// <summary>One finished lap of one car.</summary>
/// <param name="Time">Lap time in seconds as the game reports it, or measured by us when it does not. NaN when unknown.</param>
/// <param name="EndedAt">Session time of the line crossing, from <see cref="RaceState.Passed"/>. When it was not seen (Incomplete): when the game counted the lap.</param>
/// <param name="Tyre">What the game said, see <see cref="TyreMark"/>. Not checked: for wet against dry ask <see cref="TyreBook.Kind"/>.</param>
/// <param name="StintLap">1 for the first lap after a stop.</param>
/// <param name="TyreLaps">Laps on these tyres, 1 = first; not StintLap after a stop for fuel only. -1 when unknown.</param>
/// <param name="FuelUsed">Litres, own car only.</param>
/// <param name="FuelLeft">Litres in the tank at the end of the lap, own car only.</param>
/// <param name="EnergyUsed">Percent of virtual energy like in <see cref="ResourcePlan"/>, every car (LMU).</param>
/// <param name="TrafficCost">Seconds lost to other classes, estimated from the passes. Take it off before comparing laps, never before forecasting.</param>
public readonly record struct LapRecord(int Number, float Time, LapMarks Marks, double EndedAt, char Tyre, byte Wetness, short StintLap, short TyreLaps,
    float FuelUsed, float FuelLeft, float EnergyUsed, float TrackTemp, float TrafficCost)
{
    /// <summary>Everything that explains a slow lap.</summary>
    internal const LapMarks Explained = LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incident | LapMarks.OffTrack | LapMarks.First
        | LapMarks.Incomplete | LapMarks.Refuelled | LapMarks.Invalid;

    /// <summary>For the averages on display.</summary>
    public bool IsClean => (Marks & (Explained | LapMarks.Slow)) == 0 && Time > 0;

    /// <summary>For pace and forecasts: also without the slow first lap on new tyres and laps on a changing track.</summary>
    public bool CountsForPace => IsClean && (Marks & (LapMarks.FreshTyres | LapMarks.TrackChanged)) == 0;

    /// <summary>Usable for fuel and energy use: a lap with an incident, a slow or an invalid lap burns like any other.</summary>
    public bool CountsForFuel => (Marks & (LapMarks.In | LapMarks.Out | LapMarks.Neutralised | LapMarks.Incomplete | LapMarks.Refuelled)) == 0;
}

/// <summary>The laps of one car in this session.</summary>
public sealed class CarLaps
{
    /// <summary>AverageOf looks at the newest laps only: a race can have eight hundred, and the table asks five times a second.</summary>
    private const int LookBack = 60;
    private readonly List<LapRecord> _laps = new(64);

    /// <summary>
    /// Oldest first. A lap is added once, complete and for good, as soon as the game has published its time, after 4 seconds
    /// with our own; LapCompleted is raised then. An in-lap may take 5 seconds: until it is sure that the pit flag did not
    /// only flicker. Whoever records a trace of the lap keeps the finished one until that moment.
    /// </summary>
    public ReadOnlySpan<LapRecord> All => CollectionsMarshal.AsSpan(_laps);
    /// <summary>The newest finished lap with a known time, whatever its marks. NaN when none.</summary>
    public float Last { get; internal set; } = float.NaN;
    /// <summary>Fastest completed lap between 20 and 2000 seconds, also when the game calls it invalid, and also when it was driven before we came.</summary>
    public float Best { get; internal set; } = float.NaN;
    /// <summary>Session time at which the running lap began, NaN when we did not see it.</summary>
    public double RunningSince { get; internal set; } = double.NaN;
    /// <summary>Marks collected so far on the running lap.</summary>
    public LapMarks RunningMarks { get; internal set; }
    /// <summary>The car has taken the chequered flag of the race. Laps after that are not counted.</summary>
    public bool Finished { get; internal set; }

    /// <summary>Seconds the car has been off the track in one go, 0 when it is on it.</summary>
    internal float Off;

    /// <summary>
    /// Mean of the newest clean laps within 5% of the best one: the AVG column, normally over 5 laps. Only laps as wet and on
    /// the same kind of tyre as the newest one count, or the average would stay dry in the rain. NaN when there are none.
    /// </summary>
    public float AverageOf(int laps)
    {
        var from = Math.Max(0, _laps.Count - LookBack);
        var newest = _laps.Count - 1;
        while (newest >= from && !Fits(newest)) newest--;
        if (newest < from) return float.NaN;
        var best = float.MaxValue;
        for (var i = from; i <= newest; i++)
            if (Fits(i)) best = Math.Min(best, _laps[i].Time);
        var (sum, count) = (0f, 0);
        for (var i = newest; i >= from && count < laps; i--)
        {
            if (!Fits(i) || _laps[i].Time > best * 1.05f) continue;
            sum += _laps[i].Time;
            count++;
        }
        return sum / count;

        // The lap in which the track changed belongs to neither side.
        bool Fits(int lap) => _laps[lap].IsClean && (_laps[lap].Marks & LapMarks.TrackChanged) == 0 && SameConditions(_laps[lap], _laps[newest]);
    }

    /// <summary>The middle one of the newest nine laps in the same conditions that nothing explains. NaN when there are fewer than three.</summary>
    internal float Usual(in LapRecord like)
    {
        Span<float> times = stackalloc float[9];
        var count = 0;
        for (var i = _laps.Count - 1; i >= 0 && count < times.Length; i--)
            if ((_laps[i].Marks & LapRecord.Explained) == 0 && _laps[i].Time > 0 && SameConditions(_laps[i], like)) times[count++] = _laps[i].Time;
        if (count < 3) return float.NaN;
        times[..count].Sort();
        return times[count / 2];
    }

    private static bool SameConditions(in LapRecord a, in LapRecord b) => a.Wetness == b.Wetness && TyreMark.KindOf(a.Tyre) == TyreMark.KindOf(b.Tyre);

    internal void Add(in LapRecord lap) => _laps.Add(lap);

    internal void Clear()
    {
        _laps.Clear();
        Last = Best = float.NaN;
        RunningSince = double.NaN;
        RunningMarks = LapMarks.None;
        Finished = false;
        Off = 0;
    }
}

/// <summary>
/// Lap times of every car, with the reasons why a lap does not count. How many laps a car has done is what the game says:
/// it takes back the formation lap, the start and the lap after the flag, and adds one for a tow. When a lap began and
/// ended is measured by us.
/// </summary>
public sealed class LapBook : RaceModule
{
    /// <summary>Seconds. Counter and line belong together when they are closer than Together.</summary>
    private const double Together = 2, WaitForTime = 4, WaitForAnything = 6, LongestWait = 9, ShortestLap = 8, Unseen = 5, OffTrack = 1.5, LookEvery = 0.5;
    private const int Lines = 4;
    private readonly CarLaps[] _cars = new CarLaps[Frame.MaxCars];
    private readonly Watch[] _watches = new Watch[Frame.MaxCars];
    /// <summary>The newest four line crossings of every car.</summary>
    private readonly double[] _lines = new double[Frame.MaxCars * Lines];
    private readonly Dictionary<int, float> _classBest = [];
    private bool _started, _starting;
    private double _nextLook;

    public LapBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarLaps();
        Reset();
    }

    public CarLaps this[int car] => _cars[car];
    /// <summary>Fastest lap of the whole session in a class, without laps the game calls invalid. NaN when unknown.</summary>
    public float ClassBest(int classId) => _classBest.TryGetValue(classId, out var best) ? best : float.NaN;

    public override void Reset()
    {
        _classBest.Clear();
        (_started, _nextLook) = (false, 0);
        for (var car = 0; car < _cars.Length; car++) Forget(car);
    }

    public override void Forget(int car)
    {
        _cars[car].Clear();
        _watches[car] = Watch.New;
        _lines.AsSpan(car * Lines, Lines).Fill(double.NaN);
    }

    public override void Update()
    {
        var session = Race.Session;
        if (session.IsRace ? session.Phase < SessionPhase.Racing : session.Phase == SessionPhase.CoolDown) return;
        _starting = !_started && session.SawStart;
        _started = true;
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            if (Info.Driver(car) is not { IsPaceCar: false }) continue;
            ref readonly var sample = ref Frame.Cars[car];
            ref var watch = ref _watches[car];
            if (sample.InWorld && sample.SeenAt != watch.SeenAt) Follow(car, ref watch, sample);
            // Out of sight iRacing's results text goes on counting, but some seconds late: it can only add.
            else if (!sample.InWorld && watch.Known && sample.LapsCompleted > watch.Count) Count(car, ref watch, sample.LapsCompleted, Frame.SessionTime);
            if (watch.Known) Settle(car, _cars[car], ref watch, sample);
        }
        if (Race.Now < _nextLook) return;
        _nextLook = Race.Now + LookEvery;
        LookForTraffic();
    }

    private void Follow(int car, ref Watch watch, in CarSample sample)
    {
        var laps = _cars[car];
        if (!watch.Known) Meet(laps, ref watch, sample, car);
        else if (!(sample.SeenAt - watch.SeenAt < Unseen)) watch.Marks |= LapMarks.Incomplete;
        watch.SeenAt = sample.SeenAt;
        if (Race.Passed(car, 0, out var at)) Cross(car, ref watch, at);
        Count(car, ref watch, sample.LapsCompleted, sample.SeenAt);
        if (sample.LapsCompleted == 0 && !watch.Begun && sample.LapFraction < 0.5f) watch.Begun = true;
        Mark(car, laps, ref watch, sample);
        (laps.RunningSince, laps.RunningMarks) = (watch.Began, watch.Marks);
    }

    /// <summary>First sight of a car. A car the game has not counted a lap for has still to cross the line to begin.</summary>
    private void Meet(CarLaps laps, ref Watch watch, in CarSample sample, int car)
    {
        (watch.Known, watch.Count, watch.Begun, watch.From) = (true, sample.LapsCompleted, sample.LapsCompleted >= 0, sample.SeenAt);
        watch.Marks = watch.Begun && !_starting ? LapMarks.Incomplete : LapMarks.None;
        watch.Points = PointsOf(car, sample);
        TakeStock(car, ref watch, sample);
        laps.Last = watch.Shown = sample.LastLap;
        Improve(car, laps, sample.BestLap);
    }

    /// <summary>The car crosses the line: its lap is over, or its first one begins.</summary>
    private void Cross(int car, ref Watch watch, double at)
    {
        _lines[(car * Lines) + (watch.Crossings++ % Lines)] = at;
        var counted = at - watch.RoseAt < Together;
        (watch.Line, watch.RoseAt) = (at, double.NaN);
        if (_cars[car].Finished || (watch.Begun && at - watch.Began < ShortestLap)) return;
        if (watch.Begun) End(car, ref watch, at, counted ? watch.Count : watch.Count + 1, counted);
        else (watch.Begun, watch.Marks) = (true, LapMarks.None);
        TakeStock(car, ref watch, Frame.Cars[car]);
        (watch.Began, watch.From) = (at, at);
    }

    /// <summary>
    /// The game's own number of laps. It goes up at the line, for a tow while the car stands in its box, and in iRacing also
    /// where nothing ended: then it comes back by one a few seconds later.
    /// </summary>
    private void Count(int car, ref Watch watch, int count, double now)
    {
        if (count == watch.Count) return;
        var up = count > watch.Count;
        watch.Count = count;
        if (up && watch is { Waiting: true, Counted: false }) (watch.Counted, watch.Done) = (true, watch.Done with { Number = count });
        else if (_cars[car].Finished) return;
        else if (up && count > 0 && !(now - watch.Line < Together)) (watch.RoseAt, watch.RoseTime) = (now, watch.Shown);
        else if (!up) (watch.RoseAt, watch.Waiting) = (double.NaN, watch.Waiting && watch.Done.Number <= count);
    }

    /// <summary>Takes stock at the end of a lap. Its time comes later.</summary>
    private void End(int car, ref Watch watch, double at, int number, bool counted)
    {
        var pits = Race.Pits[car];
        var (fuel, energy) = (pits.FuelIn - watch.FuelIn, pits.EnergyIn - watch.EnergyIn);
        var marks = watch.Marks;
        if (Race.Session.IsRace && number <= 1) marks |= LapMarks.First;
        if (watch.Invalid) marks |= LapMarks.Invalid;
        if (fuel > 0.2f || energy > 0.5f) marks |= LapMarks.Refuelled;
        if (watch.Wetness > 0 && Frame.Weather.Wetness > 0 && watch.Wetness != Frame.Weather.Wetness) marks |= LapMarks.TrackChanged;
        if (watch.Traffic > (at - watch.From) / 10) marks |= LapMarks.Traffic;
        var (stint, tyres) = (pits.StintFrom < 0 ? -1 : number - pits.StintFrom, pits.TyresFrom < 0 ? -1 : number - pits.TyresFrom);
        if (stint == 2 && tyres == 2 && !double.IsNaN(pits.LeftAt)) marks |= LapMarks.FreshTyres;
        var left = car == Race.Me ? Frame.Player.FuelLitres : float.NaN;
        var isNew = number > (_cars[car].All is [.., var last] ? last.Number : 0);
        (watch.Waiting, watch.Counted, watch.DoneFrom, watch.Own, watch.OldTime) = (isNew, counted, watch.From, (float)(at - watch.Began), watch.Shown);
        watch.Done = new LapRecord(number, float.NaN, marks, at, watch.Tyre, Frame.Weather.Wetness, (short)stint, (short)tyres, watch.Fuel - left + fuel, left,
            ((watch.Energy - Frame.Cars[car].EnergyFraction) * 100) + energy, Frame.Weather.TrackTemp, 0);
        _cars[car].Finished = at >= Race.Session.WonAt;
        watch.Marks = (marks & LapMarks.Neutralised) != 0 && !Race.Session.Neutralised ? LapMarks.First : LapMarks.None;
    }

    /// <summary>What the car has on board when a lap begins.</summary>
    private void TakeStock(int car, ref Watch watch, in CarSample sample)
    {
        var pits = Race.Pits[car];
        (watch.Fuel, watch.Energy, watch.FuelIn, watch.EnergyIn) = (car == Race.Me ? Frame.Player.FuelLitres : float.NaN, sample.EnergyFraction, pits.FuelIn, pits.EnergyIn);
        (watch.Wetness, watch.Traffic) = (Frame.Weather.Wetness, 0);
    }

    private void Mark(int car, CarLaps laps, ref Watch watch, in CarSample sample)
    {
        if (sample.Spot != TrackSpot.OffTrack) watch.OffFrom = double.NaN;
        else if (double.IsNaN(watch.OffFrom)) watch.OffFrom = sample.SeenAt;
        laps.Off = double.IsNaN(watch.OffFrom) ? 0 : (float)(sample.SeenAt - watch.OffFrom);
        if (laps.Off >= OffTrack) watch.Marks |= LapMarks.OffTrack;
        if (Race.Session.Neutralised) watch.Marks |= LapMarks.Neutralised;
        var points = PointsOf(car, sample);
        if (points > watch.Points && watch.Points >= 0) watch.Marks |= LapMarks.Incident;
        watch.Points = points;
        watch.Invalid = (sample.Flags & CarFlags.LapInvalid) != 0 || (car == Race.Me && Frame.Player.LapInvalid);
        if (!sample.OnPitRoad && sample.Tyre != TyreMark.Unknown) watch.Tyre = sample.Tyre;
        watch.Marks |= PitMarks(Race.Pits[car], watch.From, sample.SeenAt);
        if (sample.Outcome == CarOutcome.Finished && Race.Session.IsRace) laps.Finished = true;
    }

    private int PointsOf(int car, in CarSample sample) => car == Race.Me ? Frame.Player.Incidents : sample.Incidents;

    private static LapMarks PitMarks(CarPits pits, double from, double to)
    {
        var marks = pits.EnteredAt > from && pits.EnteredAt <= to ? LapMarks.In : LapMarks.None;
        if ((pits.LeftAt > from && pits.LeftAt <= to) || (pits.Visiting && !(pits.EnteredAt > from))) marks |= LapMarks.Out;
        return marks;
    }

    private void Settle(int car, CarLaps laps, ref Watch watch, in CarSample sample)
    {
        var now = Frame.SessionTime;
        if (now - watch.RoseAt > Together)
        {
            // Counted, but nobody saw the line: a tow, or the car was out of sight.
            watch.Marks |= LapMarks.Incomplete;
            End(car, ref watch, watch.RoseAt, watch.Count, counted: true);
            TakeStock(car, ref watch, sample);
            (watch.Own, watch.OldTime) = (float.NaN, watch.RoseTime);
            (watch.Begun, watch.Began, watch.From, watch.RoseAt) = (true, double.NaN, watch.RoseAt, double.NaN);
            if (!(sample.LapFraction < 0.1f)) watch.Marks |= LapMarks.Incomplete;
        }
        if (watch.Waiting) Book(car, laps, ref watch, sample, now - watch.Done.EndedAt);
        if (IsNews(sample.LastLap, watch.Shown)) laps.Last = watch.Shown = sample.LastLap;
        if (!watch.Waiting && sample.BestLap > 0 && !(sample.BestLap >= laps.Best)) Improve(car, laps, sample.BestLap);
    }

    /// <summary>The same time read from the results text differs in the last digit.</summary>
    private static bool IsNews(float time, float shown) => time > 0 && !(MathF.Abs(time - shown) < 0.0006f);

    /// <summary>Adds the lap that waits for its time, when everything about it is known.</summary>
    private void Book(int car, CarLaps laps, ref Watch watch, in CarSample sample, double waited)
    {
        // After a long silence the game shows the time of a later lap.
        var published = IsNews(sample.LastLap, watch.OldTime) && watch.Count <= watch.Done.Number;
        if (!watch.Counted)
        {
            if (waited > Together) watch.Waiting = false;       // the game does not count it
            return;
        }
        if (!published && waited < (float.IsNaN(watch.Own) ? WaitForAnything : WaitForTime)) return;
        if (Race.Pits[car].Unsure && waited < LongestWait) return;
        watch.Waiting = false;
        // Two laps can take exactly the same time: then the number on show is right although it has not changed.
        var time = published || MathF.Abs(sample.LastLap - watch.Own) < 0.1f ? sample.LastLap : watch.Own;
        var lap = watch.Done with { Time = time, TrafficCost = TrafficCost(car, watch.DoneFrom, watch.Done.EndedAt), Marks = watch.Done.Marks | PitMarks(Race.Pits[car], watch.DoneFrom, watch.Done.EndedAt) };
        var usual = laps.Usual(lap);
        if (time > (float.IsNaN(usual) ? float.MinNumber(laps.Best, ClassBestOf(car)) * 1.25f : usual * 1.07f)) lap = lap with { Marks = lap.Marks | LapMarks.Slow };
        laps.Add(lap);
        Race.Events.Add(RaceEventKind.LapCompleted, car, value: time, lap: lap.Number);
        if (!(time > 0)) return;
        laps.Last = time;
        Improve(car, laps, time, valid: (lap.Marks & LapMarks.Invalid) == 0, tell: !Race.Session.IsRace || lap.Number > 2);
    }

    private float ClassBestOf(int car) => ClassBest(Info.Driver(car)?.ClassId ?? -1);

    /// <summary>Keeps the best laps. The lap after the start is always better than the start itself: that is no news. A lap that does not count is only the driver's own best.</summary>
    private void Improve(int car, CarLaps laps, float time, bool valid = true, bool tell = false)
    {
        if (time is not (>= 20 and <= 2000) || Info.Driver(car) is not { } driver) return;
        var (own, all) = (laps.Best, ClassBest(driver.ClassId));
        if (!(time >= own)) laps.Best = time;
        if (!valid) return;
        if (tell && time < own) Race.Events.Add(RaceEventKind.PersonalBest, car, value: time, before: own);
        if (tell && time < all) Race.Events.Add(RaceEventKind.ClassBest, car, value: time, before: all);
        if (!(time >= all)) _classBest[driver.ClassId] = time;
    }

    /// <summary>
    /// Who crossed the line how often during this lap tells who came past: a car that did not cross it was overtaken, a car
    /// that crossed it twice came past. Prices from 157 real endurance races: 0.24 s for the fastest class to pass a slower car,
    /// 0.14 s for the slowest to be passed, 0.35 s either way for those in between.
    /// </summary>
    private float TrafficCost(int car, double from, double to)
    {
        if (Info.Driver(car) is not { } mine) return float.NaN;
        var (faster, slower, passed, passedBy) = (false, false, 0, 0);
        for (var other = 0; other < Frame.CarCount; other++)
        {
            if (other == car || Info.Driver(other) is not { IsPaceCar: false, IsSpectator: false } theirs || theirs.ClassId == mine.ClassId || !Frame.Cars[other].InWorld) continue;
            var speed = theirs.ClassSpeed != mine.ClassSpeed ? theirs.ClassSpeed - mine.ClassSpeed : mine.ReferenceLap - theirs.ReferenceLap;
            faster |= speed > 0;
            slower |= speed < 0;
            if (Race.Pits[other] is { Visiting: true } || Race.Pits[other].LeftAt > from) continue;
            var (before, during) = (false, 0);
            foreach (var line in _lines.AsSpan(other * Lines, Lines))
            {
                before |= line <= from;
                if (line > from && line <= to) during++;
            }
            if (before && speed < 0 && during == 0) passed++;
            if (before && speed > 0 && during > 1) passedBy += during - 1;
        }
        return (passed * (faster ? 0.35f : 0.24f)) + (passedBy * (slower ? 0.35f : 0.14f));
    }

    /// <summary>Twice a second: who drives within 1.5 seconds behind another car?</summary>
    private void LookForTraffic()
    {
        Span<int> cars = stackalloc int[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            if (sample.InWorld && !sample.OnPitRoad && sample.Spot is TrackSpot.OnTrack or TrackSpot.OffTrack && Frame.SessionTime - sample.SeenAt < 1 && _watches[car].Known) cars[count++] = car;
        }
        cars = cars[..count];
        var near = 200 / (Race.Track.Length > 0 ? Race.Track.Length : 5000);
        foreach (var car in cars)
        {
            var (ahead, distance) = (-1, near);
            foreach (var other in cars)
            {
                var road = Frame.Cars[other].LapFraction - Frame.Cars[car].LapFraction;
                if (road < 0) road += 1;
                if (road < distance && other != car) (ahead, distance) = (other, road);
            }
            if (ahead >= 0 && Race.Curves.Gap(car, ahead).Value < 1.5f) _watches[car].Traffic += (float)LookEvery;
        }
    }

    /// <summary>What is remembered of a car from one measurement to the next.</summary>
    private struct Watch
    {
        public static readonly Watch New = new()
        {
            SeenAt = double.NaN, Line = double.NaN, RoseAt = double.NaN, Began = double.NaN, From = double.NaN, OffFrom = double.NaN, Shown = float.NaN, Points = -1, Count = -1,
        };

        public bool Known;
        public double SeenAt;
        /// <summary>The newest line crossing, and the moment the counter went up without one.</summary>
        public double Line, RoseAt;
        public int Count, Crossings, Points;
        /// <summary>The newest lap time the game has shown, and the one it showed at RoseAt.</summary>
        public float Shown, RoseTime;

        // ---- the running lap ----
        /// <summary>The car is on a lap that counts.</summary>
        public bool Begun;
        /// <summary>Began at the line, NaN when that was not seen; watched from.</summary>
        public double Began, From;
        public double OffFrom;
        public LapMarks Marks;
        public float Fuel, Energy, FuelIn, EnergyIn, Traffic;
        public byte Wetness;
        public char Tyre;
        public bool Invalid;

        // ---- the lap that waits for its time ----
        /// <summary>Counted = the game's counter has gone up for it.</summary>
        public bool Waiting, Counted;
        public LapRecord Done;
        public double DoneFrom;
        /// <summary>Our own time for it, and the time the game showed before it.</summary>
        public float Own, OldTime;
    }
}
