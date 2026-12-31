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
/// <param name="EndedAt">Session time of the line crossing, from <see cref="RaceState.Passed"/>. When it was not seen (Incomplete): worked out from where the car was when its lap was found counted.</param>
/// <param name="Tyre">The compound it was driven on as far as we believe the game, see <see cref="TyreBook.Mark"/>.</param>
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
    /// <summary>Fastest completed lap, also when the game calls it invalid, and also when it was driven before we came. In iRacing without the first lap of a race.</summary>
    public float Best { get; internal set; } = float.NaN;
    /// <summary>Fastest lap that he has really driven, those that the game does not count too. For whoever wants to see how quick somebody is, and not how the game ranks him.</summary>
    public float BestOfAll { get; internal set; } = float.NaN;
    /// <summary>The newest lap is known and counts. Else its time says nothing about who is quick.</summary>
    public bool LastCounts => Last > 0 && !(_laps is [.., var newest] && (newest.Marks & LapMarks.Invalid) != 0 && newest.Time.Equals(Last));
    /// <summary>What a lap takes, for guesses: the best one, and until there is one the first lap of the race.</summary>
    internal float Guess => Best > 0 ? Best : FirstLap;
    internal float FirstLap = float.NaN;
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

    /// <summary>More than 7% slower than the car's usual lap or, as long as nobody knows that one, a quarter slower than the best lap.</summary>
    internal bool IsSlow(in LapRecord lap, float best) => lap.Time > (Usual(lap) is > 0 and var usual ? usual * 1.07f : best * 1.25f);

    /// <summary>The middle one of the newest nine laps in the same conditions that nothing explains. NaN when there are fewer than three.</summary>
    private float Usual(in LapRecord like)
    {
        Span<float> times = stackalloc float[9];
        var count = 0;
        for (var i = _laps.Count - 1; i >= 0 && count < times.Length; i--)
            if ((_laps[i].Marks & LapRecord.Explained) == 0 && _laps[i].Time > 0 && SameConditions(_laps[i], like)) times[count++] = _laps[i].Time;
        return count < 3 ? float.NaN : PaceBook.MedianOf(times[..count]);
    }

    private static bool SameConditions(in LapRecord a, in LapRecord b) => a.Wetness == b.Wetness && TyreMark.KindOf(a.Tyre) == TyreMark.KindOf(b.Tyre);

    internal void Add(in LapRecord lap) => _laps.Add(lap);

    internal void Clear()
    {
        _laps.Clear();
        // Last = Best = FirstLap = float.NaN;  // 261227-120102 CLA
        Last = Best = BestOfAll = FirstLap = float.NaN;  // 261227-120102 CLA
        RunningSince = double.NaN;
        RunningMarks = LapMarks.None;
        Finished = false;
        Off = 0;
    }
}

/// <summary>
/// Lap times of every car, with the reasons why a lap does not count. Whether a lap is over is for the game to say: its
/// counter takes back the formation lap, the start and the lap after the flag, and adds one for a tow. When it was over is
/// measured by us at the line.
/// </summary>
public sealed class LapBook : RaceModule
{
    /// <summary>
    /// Seconds. Line and counter belong together when they are closer than Patience; what was no lap, iRacing takes back after
    /// five. The time of a lap can appear a little before the line (LMU) or up to WaitForTime after it.
    /// </summary>
    private const double Patience = 7, EarlyTime = 3, WaitForTime = 4, LongestWait = 9, ShortestLap = 8, Unexplained = 15, OffTrack = 1.5, OldSign = 2, LookEvery = 0.5;
    /// <summary>Seconds. Whoever was out of sight for so long may have done anything.</summary>
    internal const double Unseen = 5;
    private readonly CarLaps[] _cars = new CarLaps[Frame.MaxCars];
    private readonly Watch[] _watches = new Watch[Frame.MaxCars];
    private readonly Dictionary<int, float> _classBest = [];
    private bool _started, _starting;
    private double _nextLook;

    public LapBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarLaps();
        Reset();
    }

    public CarLaps this[int car] => _cars[car];
    /// <summary>The best lap that counts, the one the game ranks by. <see cref="CarLaps.Best"/> also keeps a better one that was cut.</summary>
    public float BestOf(int car) => Frame.Cars[car].BestLap is > 0 and var best ? best : _cars[car].Best;
    /// <summary>The best of all his laps, valid or not.</summary>
    public float BestOfAll(int car) => float.MinNumber(BestOf(car), _cars[car].BestOfAll);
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
            if (!sample.InWorld && watch.Known)
            {
                // Out of sight iRacing's results text goes on counting, but some seconds late: it can only add.
                Count(car, ref watch, sample, Math.Max(watch.Count, sample.LapsCompleted), Frame.SessionTime);
                LookForEnd(car, ref watch, sample, Frame.SessionTime);
            }
            else if (sample.InWorld && sample.SeenAt != watch.SeenAt) Follow(car, ref watch, sample);
            if (watch.Known) Settle(car, _cars[car], ref watch, sample);
        }
        if (Race.Now < _nextLook) return;
        _nextLook = Race.Now + LookEvery;
        LookForTraffic();
    }

    private void Follow(int car, ref Watch watch, in CarSample sample)
    {
        var now = sample.SeenAt;
        if (!watch.Known) Meet(car, ref watch, sample);
        else if (!(now - watch.SeenAt < Unseen)) (watch.Marks, watch.BackAt) = (watch.Marks | LapMarks.Incomplete, now);
        watch.SeenAt = now;
        if (Race.Passed(car, 0, out var at)) Cross(car, ref watch, sample, at);
        else if (sample.LapsCompleted == 0 && !watch.Begun && sample.LapFraction < 0.5f) watch.Begun = true;
        Count(car, ref watch, sample, sample.LapsCompleted, now);
        LookForEnd(car, ref watch, sample, now);
        Mark(car, ref watch, sample);
        watch.Held = sample.HeldAtLine;
    }

    /// <summary>First sight of a car. A car the game has not counted a lap for has still to cross the line to begin.</summary>
    private void Meet(int car, ref Watch watch, in CarSample sample)
    {
        Begin(ref watch, sample.SeenAt, double.NaN, LoadOf(car, sample), sample.LapsCompleted >= 0 && !_starting ? LapMarks.Incomplete : LapMarks.None);
        (watch.Known, watch.Count, watch.Begun, watch.Done) = (true, sample.LapsCompleted, sample.LapsCompleted >= 0, watch.Done with { Number = Math.Max(0, sample.LapsCompleted) });
        watch.Points = Race.Status.PointsOf(car);
        _cars[car].Last = watch.Shown = sample.LastLap;
        Improve(car, sample.BestLap);
    }

    /// <summary>The car crosses the line. That ends no lap yet, but the first one begins here.</summary>
    private void Cross(int car, ref Watch watch, in CarSample sample, double at)
    {
        if (!watch.Begun) Begin(ref watch, at, at, LoadOf(car, sample), LapMarks.None);
        else if (!(at - watch.Began < ShortestLap) && !(at - watch.Line < ShortestLap)) (watch.Line, watch.EndLoad) = (at, LoadOf(car, sample));
    }

    private void Begin(ref Watch watch, double from, double began, in Load load, LapMarks marks) =>
        (watch.Begun, watch.From, watch.Began, watch.Load, watch.Marks, watch.Wetness, watch.Traffic, watch.Line, watch.RoseAt) = (true, from, began, load, marks, Frame.Weather.Wetness, 0, double.NaN, double.NaN);

    /// <summary>The game's own number of laps. It can waver at the line, and at the start it goes up where a lap only begins.</summary>
    private void Count(int car, ref Watch watch, in CarSample sample, int count, double now)
    {
        if (count == watch.Count) return;
        var isNew = count > watch.Count && count > watch.Done.Number && !(now - watch.Began < ShortestLap) && !(now - watch.FinishedAt > Patience);
        watch.Count = count;
        watch.RoseAt = isNew ? now : double.NaN;
        if (isNew && !(now - watch.Line < Patience)) (watch.RisePlace, watch.EndLoad) = (sample.LapFraction, LoadOf(car, sample));
    }

    private void LookForEnd(int car, ref Watch watch, in CarSample sample, double now)
    {
        if (double.IsNaN(watch.RoseAt)) return;
        if (Math.Abs(watch.RoseAt - watch.Line) < Patience) End(car, ref watch, watch.Line);
        // The place stands still at the line, so the counter is all there is. In iRacing it only does for a single picture.
        // Whoever comes back into sight there has perhaps been past it long ago.
        else if (sample.HeldAtLine ? now - watch.RoseAt > 1 : watch.Held) End(car, ref watch, watch.RoseAt, watch.RoseAt.Equals(watch.BackAt) ? LapMarks.Incomplete : LapMarks.None);
        // Nobody saw the line: a tow, or the car was out of sight.
        else if (now - watch.RoseAt > Patience) End(car, ref watch, Math.Max(watch.From, watch.RoseAt - float.MaxNumber(0, watch.RisePlace * _cars[car].Guess)), LapMarks.Incomplete);
    }

    /// <summary>Closes the lap and begins the next one. Its time comes later.</summary>
    private void End(int car, ref Watch watch, double at, LapMarks more = LapMarks.None)
    {
        var seen = at.Equals(watch.Line);
        var (session, pits, weather) = (Race.Session, Race.Pits[car], Frame.Weather);
        var (number, marks, before, now) = (watch.Count, watch.Marks | more, watch.Load, watch.EndLoad);
        var (fuel, energy) = (now.FuelIn - before.FuelIn, now.EnergyIn - before.EnergyIn);
        var (stint, tyres) = (now.StintFrom < 0 ? -1 : number - now.StintFrom, now.TyresFrom < 0 ? -1 : number - now.TyresFrom);
        if (session.IsRace && number <= 1) marks |= LapMarks.First;
        if (fuel > 0.2f || energy > 0.5f) marks |= LapMarks.Refuelled;
        if (watch.Wetness > 0 && weather.Wetness > 0 && watch.Wetness != weather.Wetness) marks |= LapMarks.TrackChanged;
        if (watch.Traffic > (at - watch.From) / 10) marks |= LapMarks.Traffic;
        if (stint == 2 && tyres == 2 && !double.IsNaN(pits.LeftAt)) marks |= LapMarks.FreshTyres;
        (watch.Waiting, watch.DoneFrom, watch.Own) = (true, watch.From, seen ? (float)(at - watch.Began) : float.NaN);
        watch.Done = new LapRecord(number, float.NaN, marks, at, watch.Tyre, weather.Wetness, (short)stint, (short)tyres, before.Fuel - now.Fuel + fuel, now.Fuel,
            ((before.Energy - now.Energy) * 100) + energy, weather.TrackTemp, now.TrafficCost);
        Begin(ref watch, at, seen ? at : double.NaN, now, (marks & LapMarks.Neutralised) != 0 && !session.Neutralised ? LapMarks.First : LapMarks.None);
        if (!(watch.RisePlace < 0.05f)) watch.Marks |= more;
    }

    /// <summary>What traffic has cost is one frame old here: at the line it is still that of the lap before.</summary>
    private Load LoadOf(int car, in CarSample sample) => new(car == Race.Me ? Frame.Player.FuelLitres : float.NaN, sample.EnergyFraction, Race.Pits[car].FuelIn, Race.Pits[car].EnergyIn,
        Race.Pits[car].StintFrom, Race.Pits[car].TyresFrom, Race.Prices.OnThisLap(car));

    private void Mark(int car, ref Watch watch, in CarSample sample)
    {
        var (now, session) = (sample.SeenAt, Race.Session);
        if (sample.Spot != TrackSpot.OffTrack) watch.OffFrom = double.NaN;
        else if (double.IsNaN(watch.OffFrom)) watch.OffFrom = now;
        var off = double.IsNaN(watch.OffFrom) ? 0 : (float)(now - watch.OffFrom);
        _cars[car].Off = off;
        if (off >= OffTrack) watch.Marks |= LapMarks.OffTrack;
        if (session.Neutralised) watch.Marks |= LapMarks.Neutralised;
        var points = Race.Status.PointsOf(car);
        if (points > watch.Points && watch.Points >= 0) watch.Marks |= LapMarks.Incident;
        watch.Points = points;
        // Around the line the sign can still belong to the lap before, or be gone already.
        if (((sample.Flags & CarFlags.LapInvalid) != 0 || (car == Race.Me && Frame.Player.LapInvalid)) && now - watch.From > OldSign) watch.Marks |= LapMarks.Invalid;
        if (!sample.OnPitRoad && Race.Tyres.Mark(car) is not TyreMark.Unknown and var tyre) watch.Tyre = tyre;
        watch.Marks |= PitMarks(Race.Pits[car], watch.From, now);
    }

    private static LapMarks PitMarks(CarPits pits, double from, double to)
    {
        var marks = pits.EnteredAt > from && pits.EnteredAt <= to ? LapMarks.In : LapMarks.None;
        if ((pits.LeftAt > from && pits.LeftAt <= to) || (pits.Visiting && !(pits.EnteredAt > from))) marks |= LapMarks.Out;
        return marks;
    }

    private void Settle(int car, CarLaps laps, ref Watch watch, in CarSample sample)
    {
        var session = Race.Session;
        if (sample.LastLap > 0)
        {
            // The same time read from the results text differs in the last digit.
            if (!(MathF.Abs(sample.LastLap - watch.Shown) < 0.0006f)) (laps.Last, watch.ShownAt) = (sample.LastLap, Frame.SessionTime);
            watch.Shown = sample.LastLap;
        }
        if (watch.Waiting) Book(car, laps, ref watch, sample);
        // The game's best lap gets here with the lap itself. Only one that no lap explains was driven while we did not look.
        if (!(sample.BestLap > 0) || sample.BestLap >= laps.Best) watch.BetterFrom = Frame.SessionTime;
        else if (Frame.SessionTime - watch.BetterFrom > Unexplained) Improve(car, sample.BestLap);
        if (session.IsRace && double.IsNaN(watch.FinishedAt) && HasFinished(watch, sample)) watch.FinishedAt = Frame.SessionTime;
        (laps.RunningSince, laps.RunningMarks, laps.Finished) = (watch.Began, watch.Marks, !double.IsNaN(watch.FinishedAt));
    }

    /// <summary>LMU and rFactor 2 say it for every car, a moment late. In iRacing whoever crosses the line after the winner has. Who was first while nobody looked is only worked out: there the others know better.</summary>
    private bool HasFinished(in Watch watch, in CarSample sample)
    {
        if (sample.Outcome == CarOutcome.Finished) return true;
        var (session, last) = (Race.Session, watch.Done);
        return Frame.Sim == Sim.IRacing ? last.EndedAt >= session.WonAt || (session.WonLaps > 0 && sample.LapsCompleted >= session.WonLaps) : last.EndedAt >= session.WonAt && (last.Marks & LapMarks.Incomplete) == 0;
    }

    /// <summary>Adds the lap that waits for its time, when everything about it is known.</summary>
    private void Book(int car, CarLaps laps, ref Watch watch, in CarSample sample)
    {
        var waited = Frame.SessionTime - watch.Done.EndedAt;
        if (watch.Count < watch.Done.Number)
        {
            // The game has taken it back.
            if (waited > Patience) (watch.Waiting, watch.Done) = (false, watch.Done with { Number = laps.All is [.., var last] ? Math.Max(last.Number, watch.Count) : watch.Count });
            return;
        }
        // A time from before the line must fit: it can still be that of the lap before. After a long silence it is that of a later lap.
        var since = watch.ShownAt - watch.Done.EndedAt;
        var published = watch.Count == watch.Done.Number && (since >= 0 || (since > -EarlyTime && Frame.Sim != Sim.IRacing && MathF.Abs(watch.Shown - watch.Own) <= 0.5f));
        if (!published && waited < (float.IsNaN(watch.Own) ? Patience : WaitForTime)) return;
        if (Race.Pits[car].Unsure && waited < LongestWait) return;
        watch.Waiting = false;
        // Two laps can take exactly the same time: then the number on show is right although it has not changed.
        var time = published || MathF.Abs(watch.Shown - watch.Own) < 0.02f ? watch.Shown : watch.Own;
        var lap = watch.Done with { Time = time, Marks = watch.Done.Marks | PitMarks(Race.Pits[car], watch.DoneFrom, watch.Done.EndedAt) };
        // For a lap that does not count, for example with a corner cut, iRacing shows no time, or one that it does not take for the best.
        var counts = Frame.Sim != Sim.IRacing || !sample.InWorld || !(time > 0) || (sample.LastLap > 0 && !(time < sample.BestLap - 0.001f));
        if (!counts) lap = lap with { Marks = lap.Marks | LapMarks.Invalid };
        if (laps.IsSlow(lap, float.MinNumber(laps.Guess, ClassBest(Info.Driver(car)?.ClassId ?? -1)))) lap = lap with { Marks = lap.Marks | LapMarks.Slow };
        laps.Add(lap);
        Race.Events.Add(RaceEventKind.LapCompleted, car, value: time, lap: lap.Number);
        if (!(time > 0)) return;
        laps.Last = time;
        // iRacing counts the first lap from the green flag: where that falls behind the line it is seconds shorter than any other and would be the best one of the whole race. The game never takes it for one.
        // if (Frame.Sim == Sim.IRacing && Race.Session.IsRace && lap.Number <= 1) laps.FirstLap = time;  // 261227-120102 CLA
        if (Frame.Sim == Sim.IRacing && Race.Session.IsRace && lap.Number <= 1)  // 261227-120102 CLA
        {
            laps.FirstLap = time;
            return;
        }
        if (HasDrivenAll(lap, Info.Driver(car)?.ClassId ?? -1)) laps.BestOfAll = float.MinNumber(laps.BestOfAll, time);
        // Nor a lap with points: as long as a car has no other it has no best lap at all.
        // else if (counts) Improve(car, time, valid: (lap.Marks & LapMarks.Invalid) == 0 && (Frame.Sim != Sim.IRacing || !sample.InWorld || sample.BestLap > 0), tell: !Race.Session.IsRace || lap.Number > 2);  // 261227-120102 CLA
        if (counts) Improve(car, time, valid: (lap.Marks & LapMarks.Invalid) == 0 && (Frame.Sim != Sim.IRacing || !sample.InWorld || sample.BestLap > 0), tell: !Race.Session.IsRace || lap.Number > 2);  // 261227-120102 CLA
    }

    /// <summary>Whoever leaves out a part of the track, is towed to his box or is not seen for a while, has no best lap. A corner cut saves a second or two, never a tenth of the lap.</summary>
    private bool HasDrivenAll(in LapRecord lap, int classId) => (lap.Marks & (LapMarks.Incomplete | LapMarks.In | LapMarks.Out)) == 0 && lap.Time >= ShortestLap && !(lap.Time < ClassBest(classId) * 0.9f);

    /// <summary>Keeps the best laps. The lap after the start is always better than the start itself: that is no news. A lap that does not count is only the driver's own best.</summary>
    private void Improve(int car, float time, bool valid = true, bool tell = false)
    {
        if (time is not (>= (float)ShortestLap and <= 2000) || Info.Driver(car) is not { } driver) return;
        var (own, all) = (_cars[car].Best, ClassBest(driver.ClassId));
        if (!(time >= own)) _cars[car].Best = time;
        if (!valid) return;
        if (tell && time < own) Race.Events.Add(RaceEventKind.PersonalBest, car, value: time, before: own);
        if (tell && time < all) Race.Events.Add(RaceEventKind.ClassBest, car, value: time, before: all);
        if (!(time >= all)) _classBest[driver.ClassId] = time;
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
        var near = 200 / Race.Track.AboutLength;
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

    /// <summary>How a car goes over the line: what it has on board, what came in at stops so far, laps done when stint and tyres began, what traffic has cost since the last line.</summary>
    private readonly record struct Load(float Fuel, float Energy, float FuelIn, float EnergyIn, int StintFrom, int TyresFrom, float TrafficCost);

    /// <summary>What is remembered of a car from one measurement to the next.</summary>
    private struct Watch
    {
        public static readonly Watch New = new()
        {
            SeenAt = double.NaN, Line = double.NaN, RoseAt = double.NaN, Began = double.NaN, From = double.NaN, OffFrom = double.NaN, ShownAt = double.NaN, FinishedAt = double.NaN, Shown = float.NaN, Points = -1, Count = -1,
        };

        public bool Known, Held;
        public double SeenAt, FinishedAt, BetterFrom;
        /// <summary>When it was in sight again after a hole.</summary>
        public double BackAt;
        public int Count, Points;
        /// <summary>The newest lap time the game has shown.</summary>
        public float Shown;
        public double ShownAt;

        // ---- the running lap ----
        /// <summary>The car is on a lap that counts.</summary>
        public bool Begun;
        /// <summary>Began at the line, NaN when that was not seen; watched from.</summary>
        public double Began, From;
        public double OffFrom;
        public LapMarks Marks;
        public Load Load;
        public float Traffic;
        public byte Wetness;
        public char Tyre;
        /// <summary>The half of its end that has come so far, the line or the counter, NaN when none; and how the car was at that moment.</summary>
        public double Line, RoseAt;
        public float RisePlace;
        public Load EndLoad;

        // ---- the lap that waits for its time ----
        public bool Waiting;
        /// <summary>Keeps the number of the newest lap that has ended.</summary>
        public LapRecord Done;
        public double DoneFrom;
        /// <summary>Our own time for it.</summary>
        public float Own;
    }
}
