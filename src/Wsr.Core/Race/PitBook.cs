using System.Numerics;
using System.Runtime.InteropServices;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>One visit to the pit lane.</summary>
/// <param name="Lap">The lap the car was on when it turned in: it stopped at the end of this lap.</param>
/// <param name="LaneSeconds">From the pit entry line to the exit line. When the car was out of sight for a part of the visit, this and all other amounts are NaN: only that it stopped is certain.</param>
/// <param name="StandSeconds">Standing still in or near the box; 0 for a drive-through.</param>
/// <param name="Neutralised">Full-course yellow, safety car or red flag at any time of the visit.</param>
/// <param name="FuelAdded">Litres, own car only. With StandSeconds it gives the filling speed.</param>
/// <param name="EnergyAdded">Percent, every car (LMU).</param>
/// <param name="NewTyres">Certain for the player and when the compound changed. For others it only means that the car stood long enough. False when nobody saw how long.</param>
/// <param name="ApproachSeconds">From the pit entry line until the car stood, own car only.</param>
/// <param name="WaitSeconds">Standing after the crew had finished its work and the required repairs, own car only. NaN when it did no work.</param>
public readonly record struct PitStop(int Lap, double EnteredAt, float LaneSeconds, float StandSeconds, char TyreBefore, char TyreAfter, bool Neutralised, float FuelAdded, float EnergyAdded, bool NewTyres,
    float ApproachSeconds, float WaitSeconds)
{
    public bool DriveThrough => StandSeconds < 2;
}

public sealed class CarPits
{
    private readonly List<PitStop> _stops = new(8);

    /// <summary>Oldest first, drive-throughs included.</summary>
    public ReadOnlySpan<PitStop> Stops => CollectionsMarshal.AsSpan(_stops);
    /// <summary>Real stops so far: as the game counts them (LMU, rFactor 2), else what we saw. -1 when we did not see everything.</summary>
    public int Count { get; internal set; } = -1;
    /// <summary>Those of the <see cref="Stops"/> that were no drive-through: for whoever only asks whether there has been another one.</summary>
    public int RealStops { get; private set; }
    /// <summary>We have watched this car since the green flag. False = <see cref="Stops"/> is only what we saw, and <see cref="StintLaps"/> is -1 until its next stop.</summary>
    public bool Complete { get; internal set; }
    public bool InLane { get; internal set; }
    public bool Standing { get; internal set; }
    /// <summary>Session time of the current or latest pit entry, NaN when never or not seen.</summary>
    public double EnteredAt { get; internal set; } = double.NaN;
    /// <summary>Seconds in the pit lane: running while in it, then the length of the latest visit.</summary>
    public float LaneSeconds { get; internal set; } = float.NaN;
    /// <summary>Lap of the latest real stop, -1 when none.</summary>
    public int LastStopLap { get; private set; } = -1;
    /// <summary>Laps completed since the last stop, or since the start. A tow or a stay in the garage begins a new stint too, a drive-through does not.</summary>
    public int StintLaps { get; internal set; }

    /// <summary>Laps the car had done when this stint and these tyres began, -1 when unknown.</summary>
    internal int StintFrom = -1, TyresFrom = -1;
    /// <summary>Everything added in this session so far: the difference between two moments is what came in between.</summary>
    internal float FuelIn, EnergyIn;
    /// <summary>Session time the car left the lane after its latest visit, NaN while it is in or never was.</summary>
    internal double LeftAt = double.NaN;
    /// <summary>It has come in for certain, and this visit is not in the book yet. That happens a second after it has left the lane.</summary>
    public bool Visiting { get; internal set; }
    /// <summary>In the lane, or out of it so shortly that every plan still holds this stop.</summary>
    public bool IsIn => InLane || Visiting;
    /// <summary>The pit flag is on, but it may still be a flicker.</summary>
    internal bool Unsure;
    /// <summary>Seconds the car has not moved, 0 while it moves.</summary>
    internal float Still;

    internal void Add(in PitStop stop)
    {
        _stops.Add(stop);
        if (!stop.DriveThrough) (LastStopLap, RealStops) = (stop.Lap, RealStops + 1);
    }

    internal void Clear()
    {
        _stops.Clear();
        Count = -1;
        Complete = InLane = Standing = Unsure = Visiting = false;
        EnteredAt = LeftAt = double.NaN;
        LaneSeconds = float.NaN;
        LastStopLap = StintFrom = TyresFrom = -1;
        StintLaps = -1;
        RealStops = 0;
        FuelIn = EnergyIn = Still = 0;
    }
}

/// <summary>
/// Pit visits of every car. A flicker of the pit flag shorter than five seconds is not a visit. Driving to the garage in
/// practice or towing is not a stop: a stop is driven in and out. A car that blinks out of the world in its box, as at a
/// driver swap or a lost connection, is still in the same visit.
/// </summary>
public sealed partial class PitBook : RaceModule
{
    /// <summary>Seconds. A shorter visit is a flicker; a car seen again after longer than LongAway may have stopped unseen; what happens in a Hole has no exact time; no visit to the pits costs less than LeastLost, hardly one less than MostLost, and no tow less than Towed.</summary>
    private const double Flicker = 5, LeftForGood = 1, Blink = 10, Hole = 2, LeastLost = 8, MostLost = 15, Towed = 30;
    internal const double LongAway = 20;
    /// <summary>Metres. A car that has moved less stands; one that has moved more than it can drive was towed.</summary>
    private const float Standstill = 0.05f;
    /// <summary>Metres per second, where the game itself tells the speed: its place can stand still in the pit lane while the car drives.</summary>
    private const float Creeping = 0.3f;
    private readonly CarPits[] _cars = new CarPits[Frame.MaxCars];
    private readonly Watch[] _watches = new Watch[Frame.MaxCars];
    /// <summary>The player's visit: tread of the tyres at the pit entry, what he asked for, tyres the crew has begun to change (iRacing) and whether he was the driver when the car came in, when the car came to a stand, was ready and moved off.</summary>
    private readonly float[] _tread = new float[PlayerSample.Wheels];
    private PitService _wanted, _changed;
    private bool _wasDriver;
    private double _stoodAt, _readyAt, _movedAt, _workFrom;
    private bool _started, _watching;

    public PitBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarPits();
        Reset();
    }

    public CarPits this[int car] => _cars[car];

    /// <summary>The crew works on the player's car. iRacing can show the service as active until the car leaves: here it ends with the work he came for.</summary>
    public bool CrewAtWork { get; private set; }

    /// <summary>Tyres the crew has changed on the player's car at his newest visit, as far as the game tells it wheel by wheel: in iRacing, when he brings the car in and takes it out himself.</summary>
    public PitService TyresChanged => SeesCrew ? _changed : PitService.None;

    internal bool SeesCrew => _wasDriver && (Frame.Known & KnownFacts.PitRequest) != 0;

    /// <summary>
    /// Lane time without standing that a quarter of the class's stops in this session have beaten: what a clean way in and out
    /// takes here today. An estimate with fewer than four stops.
    /// </summary>
    public Reading BestDriven(int classId)
    {
        const int newest = 4;
        Span<float> driven = stackalloc float[Frame.MaxCars * newest];
        var count = 0;
        for (var car = 0; car < _cars.Length; car++)
        {
            if (Info.Driver(car)?.ClassId != classId) continue;
            var stops = _cars[car].Stops;
            for (var i = Math.Max(0, stops.Length - newest); i < stops.Length; i++)
                if (stops[i] is { DriveThrough: false, LaneSeconds: > 0 }) driven[count++] = stops[i].LaneSeconds - stops[i].StandSeconds;
        }
        if (count == 0) return Reading.Unknown;
        driven[..count].Sort();
        return count < 4 ? Reading.Estimated(driven[count / 4]) : Reading.Measured(driven[count / 4]);
    }

    public override void Reset()
    {
        _started = _watching = CrewAtWork = false;
        for (var car = 0; car < _cars.Length; car++) Forget(car);
        ForgetMine();
    }

    public override void Forget(int car)
    {
        _cars[car].Clear();
        _watches[car] = Watch.New;
    }

    public override void Update()
    {
        if (!_started && Race.Session is { IsRace: true, Racing: true }) StartRace();
        if (Race.Me >= 0) WatchCrew(Race.Me, Frame.Player);
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            if (Info.Driver(car) is not { IsPaceCar: false }) continue;
            ref readonly var sample = ref Frame.Cars[car];
            if (!sample.InWorld) Miss(_cars[car], ref _watches[car], sample);
            else if (sample.SeenAt != _watches[car].SeenAt) Follow(car, _cars[car], ref _watches[car], sample);
        }
        if (Race.Me >= 0) FollowMine(Race.Me, Frame.Player);
        else Mine = OwnStop.None;
    }

    /// <summary>Nothing before the green flag is a stop, and whoever stands in the pits then starts from there.</summary>
    private void StartRace()
    {
        _started = true;
        for (var car = 0; car < _cars.Length; car++)
        {
            _cars[car].Clear();
            _cars[car].Complete = Race.Session.SawStart;
            if (Race.Session.SawStart) _cars[car].StintFrom = _cars[car].TyresFrom = 0;
            (_watches[car].Driven, _watches[car].Blind, _watches[car].EnteredAt) = (false, false, double.NaN);
        }
    }

    private void Miss(CarPits pits, ref Watch watch, in CarSample sample)
    {
        // Who has gone while nobody looked may have stopped before. The game counts on also when it does not show the car.
        var stops = sample.PitStops;
        var isUnsure = _started && (stops < 0 ? Race.Session.Away > LongAway : stops != pits.Count && (!watch.Open || Race.Session.Away > LongAway));
        if (isUnsure) LoseTrack(pits, ref watch);
        if (isUnsure || stops >= 0) pits.Count = stops;
        if (pits.StintFrom >= 0) pits.StintLaps = Math.Max(pits.StintLaps, sample.LapsCompleted - pits.StintFrom);
        if (!(Frame.SessionTime - watch.SeenAt > Blink)) return;
        pits.InLane = pits.Standing = pits.Unsure = false;
        pits.Still = 0;
        // In practice the driver has gone to the garage. In a race the car is still in its box as far as we know.
        watch.Open &= Race.Session.IsRace;
        pits.Visiting &= watch.Open;
    }

    private void Follow(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        var now = sample.SeenAt;
        var gap = now - watch.SeenAt;
        // Cars are measured 5 to 60 times a second: what changed since the last time happened half way, as far as anybody knows.
        var between = gap is > 0 and < Hole ? now - (gap / 2) : now;
        var length = Race.Track.AboutLength;
        var lane = sample.OnPitRoad || sample.Spot == TrackSpot.PitStall;
        // Somebody who joins the race late has nothing behind him that we could have missed.
        var isNew = double.IsNaN(gap) && _started && Race.Session.SawStart && sample.LapsCompleted <= 0;
        if (isNew) (pits.Complete, pits.StintFrom, pits.TyresFrom) = (true, 0, 0);
        else if (MayHaveStopped(car, pits, watch, sample, gap, lane)) LoseTrack(pits, ref watch);

        var stood = watch.SeenAt - watch.StillFrom;
        var rolls = Frame.Sim != Sim.IRacing && sample.Speed > Creeping;
        if (rolls || watch.Rolled || !(LapPlace.Apart(sample.LapFraction, watch.StillPlace) * length < Standstill))
        {
            if (gap >= Hole && (lane ? watch.Open : watch.IsIn)) (watch.Blind, watch.Shown) = (true, Math.Max(watch.Shown, Flicker));
            if (watch.Open && stood >= 1)
            {
                watch.Stood += gap >= Hole ? stood : between - watch.StillFrom;
                if (car == Race.Me) _movedAt = between;
            }
            (watch.StillPlace, watch.StillFrom) = (sample.LapFraction, between);
        }
        watch.Rolled = rolls;
        pits.Still = (float)(now - watch.StillFrom);
        pits.InLane = lane;
        pits.Standing = lane && pits.Still >= 1;
        if (pits.Standing && car == Race.Me && double.IsNaN(_stoodAt)) _stoodAt = watch.StillFrom;

        if (lane && watch.Open) watch.Shown += Math.Min(gap, 1);
        else if (lane)
        {
            // Too far, too fast or too long out of sight: nobody saw it drive in.
            var moved = LapPlace.Apart(sample.LapFraction, watch.Place) * length;
            var drove = gap < Blink ? moved < (TrafficTrail.FastestCar * gap) + 20 && !(sample.Spot == TrackSpot.PitStall && gap < 3) : KeptGoing(car, watch, sample, lane);
            if (!drove && gap >= Blink && _started && !(sample.PitStops >= 0 && sample.PitStops == pits.Count)) LoseTrack(pits, ref watch);
            Enter(car, ref watch, sample, between, drove);
            watch.Blind = !(gap < Hole) && !isNew;
        }
        Fill(car, pits, ref watch, sample);
        if (lane) watch.OutAt = double.NaN;
        else if (watch.Open && double.IsNaN(watch.OutAt)) watch.OutAt = between;
        if (watch.Open) FollowVisit(car, pits, ref watch, sample);

        (watch.SeenAt, watch.Place, watch.Laps) = (now, sample.LapFraction, sample.LapsCompleted);
        if (sample.LapsCompleted >= 0) pits.StintLaps = pits.StintFrom < 0 ? -1 : Math.Max(0, sample.LapsCompleted - pits.StintFrom);
        pits.Count = sample.PitStops >= 0 ? sample.PitStops : pits.Complete ? pits.RealStops : -1;
    }

    /// <summary>
    /// The car is seen again. The visit it was in goes on or is over by now, see <see cref="Leave"/>, unless it has done another lap since.
    /// Out on the track it may have stopped when it was away for long. A game that counts the stops itself knows better.
    /// </summary>
    private bool MayHaveStopped(int car, CarPits pits, in Watch watch, in CarSample sample, double gap, bool lane)
    {
        if (gap < Hole || !_started) return false;
        // No pit lane is half a lap long: it has been out and is in again.
        var another = sample.LapsCompleted > watch.Lap || (lane && Way(watch, sample) > 0.5);
        if (watch.Open && lane) return another;
        if (watch.IsIn && !another) return false;
        return sample.PitStops >= 0 ? sample.PitStops != (watch.Open ? watch.Stops : pits.Count) : !(gap <= LongAway) && !KeptGoing(car, watch, sample, lane);
    }

    /// <summary>
    /// It has come as far as at its pace: there was no time for the pits. On a long straight a quarter of the road is no quarter of the lap time, so the
    /// piece of a lap goes by the curve. And whoever was away for long has lost a little on his best lap in every round.
    /// </summary>
    private bool KeptGoing(int car, in Watch watch, in CarSample sample, bool lane)
    {
        var (away, from, to, entry) = (sample.SeenAt - watch.SeenAt, watch.Place, sample.LapFraction, Race.Track.PitEntry);
        // The first line of a race ends no lap, and every other one is counted a moment late. Who sits in his box without a lap more was put there.
        var laps = Math.Max(lane ? -1 : 0, Math.Round(Way(watch, sample) - LapPlace.Ahead(from, to)));
        var late = away - Race.Curves.Seconds(car, from, to).Value - (laps == 0 ? 0 : laps * BestPace(car, sample));
        // Nearly everywhere the pits lie around the line. Whoever is out on the track and has only moved on in the same lap has not been there, unless he was towed.
        if (!lane && sample.LapsCompleted == watch.Laps && from <= to && !(from < entry && entry < to)) return !(late > Towed);
        return Math.Abs(late) < Math.Min(MostLost, LeastLost + (away * 0.02));
    }

    /// <summary>
    /// Its best lap may be one that nobody saw, so the word of the game counts too. The start and a stop can have made all of its first
    /// laps slow: then only the others of its class tell how fast it could have been.
    /// </summary>
    private float BestPace(int car, in CarSample sample)
    {
        const int oneOfThemIsClean = 4;
        var best = float.MinNumber(Race.Laps[car].Guess, sample.BestLap);
        if (sample.LapsCompleted >= oneOfThemIsClean) return best;
        for (var other = 0; other < Frame.CarCount; other++)
            if (Info.Driver(other)?.ClassId == Info.Driver(car)?.ClassId) best = float.MinNumber(best, Frame.Cars[other].BestLap);
        return best;
    }

    /// <summary>Laps since it was last seen.</summary>
    private static double Way(in Watch watch, in CarSample sample) => sample.LapsCompleted - watch.Laps + (double)sample.LapFraction - watch.Place;

    private static void LoseTrack(CarPits pits, ref Watch watch)
    {
        if (watch.Open) pits.LaneSeconds = float.NaN;
        pits.Complete = pits.Visiting = watch.Open = false;
        pits.StintFrom = pits.TyresFrom = pits.StintLaps = -1;
    }

    private void Enter(int car, ref Watch watch, in CarSample sample, double at, bool drove)
    {
        var seen = !double.IsNaN(watch.SeenAt);
        // After his own finish everybody drives to the pits. Before it the stop counts, also when the winner is home already.
        var open = Race.Session.IsRace ? Race.Session.Racing && !Race.Laps[car].Finished : Race.Session.Phase < SessionPhase.Checkered;
        (watch.Open, watch.Told, watch.Driven) = (true, false, drove && open);
        (watch.EnteredAt, watch.Shown, watch.OutAt) = (seen ? at : double.NaN, 0, double.NaN);
        // Who came in unseen can be behind the line by now. On nearly every track the way in lies before it: he came on the lap before. When he seems to have
        // gone backwards iRacing has not counted that lap yet, and still says the right one.
        var isBehindTheLine = !(sample.SeenAt - watch.SeenAt < Hole) && sample.LapFraction < 0.5f && !(Race.Track.PitEntry < sample.LapFraction) && !(Way(watch, sample) < 0);
        (watch.Lap, watch.Tyre, watch.Stood, watch.Neutralised) = (isBehindTheLine ? sample.Lap - 1 : sample.Lap, sample.Tyre, 0, false);
        watch.Stops = _cars[car].Count;
        (watch.FuelIn, watch.EnergyIn, watch.Penalties) = (float.IsNaN(watch.Fuel) ? float.NaN : _cars[car].FuelIn, float.IsNaN(watch.Energy) ? float.NaN : _cars[car].EnergyIn, sample.PenaltyCount);
        (watch.StillPlace, watch.StillFrom) = (sample.LapFraction, at);
        if (car != Race.Me) return;
        (_changed, _wasDriver) = (PitService.None, (Frame.Known & KnownFacts.PitRequest) != 0);
        _stoodAt = _readyAt = _movedAt = _tyresFrom = _lastPairFrom = double.NaN;
        for (var wheel = 0; wheel < _tread.Length; wheel++) _tread[wheel] = sample.SeenAt - watch.SeenAt < Hole ? Tread(wheel) : float.NaN;
    }

    /// <summary>Fuel and energy that came in since they were last known: while drivers swap nobody can read them. What was known before somebody else drove says nothing.</summary>
    private void Fill(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        var fuel = car == Race.Me ? Frame.Player.FuelLitres : float.NaN;
        if (watch.Open && fuel > watch.Fuel) pits.FuelIn += fuel - watch.Fuel;
        if (watch.Open && sample.EnergyFraction > watch.Energy) pits.EnergyIn += (sample.EnergyFraction - watch.Energy) * 100;
        if (!watch.Open || !float.IsNaN(fuel)) watch.Fuel = fuel;
        if (!watch.Open || !float.IsNaN(sample.EnergyFraction)) watch.Energy = sample.EnergyFraction;
    }

    private void FollowVisit(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        var now = sample.SeenAt;
        var until = double.IsNaN(watch.OutAt) ? now : watch.OutAt;
        watch.Neutralised |= Race.Session.Neutralised;
        if (!watch.Told && watch.Shown >= Flicker)
        {
            watch.Told = true;
            (pits.EnteredAt, pits.LeftAt) = (watch.EnteredAt, double.NaN);
            if (watch.Driven) Race.Events.Add(RaceEventKind.PitEntered, car);
        }
        if (watch.Told) pits.LaneSeconds = (float)(until - watch.EnteredAt);
        // Who stands has not left, whatever the flag says.
        if (now - watch.OutAt >= LeftForGood && pits.Still < 1) Leave(car, pits, ref watch, sample);
        (pits.Unsure, pits.Visiting) = (watch is { Open: true, Told: false }, watch is { Open: true, Told: true });
    }

    private void Leave(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        watch.Open = false;
        if (!watch.Told) return;
        pits.LeftAt = watch.OutAt;
        var (stood, fuel, energy) = ((float)watch.Stood, pits.FuelIn - watch.FuelIn, pits.EnergyIn - watch.EnergyIn);
        var mine = car == Race.Me;
        // What was not seen shows in what came into the car, or in the game's own count.
        var stopped = stood >= 2 || (watch.Blind && (fuel > 0.5f || energy > 0.5f || (watch.Stops >= 0 && sample.PitStops > watch.Stops) || (mine && SeesCrew && _changed != PitService.None)));
        if (watch.Blind && !stopped && (watch.Driven || Race.Session.IsRace))
        {
            // It drove through, or it stopped unseen: nobody knows, unless the game counts. In practice it comes from the garage.
            pits.LaneSeconds = float.NaN;
            if (sample.PitStops < 0) LoseTrack(pits, ref watch);
            return;
        }
        bool? tyres = stopped || watch.Blind ? NewTyres(car, watch, sample, stood, fuel, energy) : false;
        var stop = new PitStop(watch.Lap, watch.EnteredAt, pits.LaneSeconds, stood, watch.Tyre, sample.Tyre, watch.Neutralised, mine && !float.IsNaN(Frame.Player.FuelLitres) ? fuel : float.NaN,
            energy, tyres == true, mine ? (float)(_stoodAt - watch.EnteredAt) : float.NaN, mine ? (float)Math.Max(0, _movedAt - _readyAt) : float.NaN);
        if (watch.Blind)
        {
            stop = stop with { LaneSeconds = float.NaN, StandSeconds = float.NaN, FuelAdded = float.NaN, EnergyAdded = float.NaN, ApproachSeconds = float.NaN, WaitSeconds = float.NaN };
            (pits.LaneSeconds, stood) = (float.NaN, stopped ? Math.Max(2, stood) : stood);
        }
        if (mine && watch.Driven && !stop.DriveThrough) Lost = LossOf(stop);
        if (watch.Driven) pits.Add(stop);
        // A drive-through leaves fuel and tyres as they were. After a tow or a stay in the garage nobody knows: new ones are likely.
        if (!watch.Driven || !stop.DriveThrough)
        {
            // The lap it came in on is over, unless the line lies behind the pit exit.
            pits.StintFrom = Math.Clamp(sample.LapsCompleted, 0, Math.Max(0, watch.Lap));
            if (tyres is null) pits.TyresFrom = -1;
            else if (tyres.Value || !watch.Driven) pits.TyresFrom = pits.StintFrom;
        }
        // After the flag everybody drives in and out: only who came in before it is still worth a word.
        if (!watch.Driven && Race.Session.Phase >= SessionPhase.Checkered) return;
        Race.Events.Add(RaceEventKind.PitExited, car, value: pits.LaneSeconds, before: stood);
    }

    /// <summary>
    /// The player's car shows it. For the others only another compound is proof; else four tyres take 20 s in iRacing and
    /// 12 s in LMU, two take 10 and 4.5 s, and in LMU the time for the energy, 2.5% per second, comes on top. So does that for the fuel
    /// in iRacing, but only of the player's car anybody knows how much went in. Null when a part of the visit was not seen and the
    /// rest does not prove it. In practice such a car comes from the garage.
    /// </summary>
    private bool? NewTyres(int car, in Watch watch, in CarSample sample, float stood, float fuel, float energy)
    {
        var (unsure, seen) = (watch.Blind && Race.Session.IsRace, car == Race.Me && SeesCrew);
        // What it had when it came in nobody saw either.
        if (unsure && !watch.Driven) return seen && _changed != PitService.None ? true : null;
        if (sample.Tyre != watch.Tyre && sample.Tyre != TyreMark.Unknown && watch.Tyre != TyreMark.Unknown) return true;
        if (seen) return _changed != PitService.None ? true : unsure ? null : false;
        if (car == Race.Me && !float.IsNaN(Tread(0)) && !float.IsNaN(_tread[0]) && Frame.Sim != Sim.IRacing)
        {
            for (var wheel = 0; wheel < _tread.Length; wheel++)
                if (Tread(wheel) > _tread[wheel] + 0.002f) return true;
            return false;
        }
        if (sample.PenaltyCount < watch.Penalties) return false;
        var filling = car == Race.Me && fuel > 0 && !EventRules.BothAtOnce(Info.Rules.SeriesTag) && float.IsFinite(FillRate) ? fuel / FillRate : 0;
        var changed = Frame.Sim == Sim.IRacing ? stood - filling >= (filling > 0 ? 9 : 18) : float.IsNaN(energy) ? stood >= 12 : stood - (energy / 2.5f) >= 5;
        return changed || !unsure ? changed : null;
    }

    /// <summary>
    /// iRacing takes a tyre off the list of wishes when the crew begins with it, and the fuel when it is in. The work is done
    /// when the game says so, or when the list is empty and the wheels must be on, but never before a required repair is. While a
    /// teammate sits in the car we do not see the list: what is gone from it when the player is back has been done meanwhile.
    /// </summary>
    private void WatchCrew(int me, PlayerSample player)
    {
        var known = (Frame.Known & KnownFacts.PitRequest) != 0;
        if (!known && !player.Driving && Frame.Sim == Sim.IRacing)
        {
            // Nobody here can say that the work has begun or ended.
            CrewAtWork &= Frame.PlayerCar.Spot == TrackSpot.PitStall;
            return;
        }
        var wishes = player.PitRequest & (PitService.AllTyres | PitService.Fuel | PitService.Windscreen | PitService.FastRepair);
        if (known && player.PitServiceActive) _changed |= _wanted & ~wishes & PitService.AllTyres;
        _wanted = wishes;
        var begun = BitOperations.PopCount((uint)_changed);
        if (begun > 0 && double.IsNaN(_tyresFrom)) _tyresFrom = _lastPairFrom = Frame.SessionTime;
        if (begun > 2 && _lastPairFrom == _tyresFrom) _lastPairFrom = Frame.SessionTime;
        // The last wheels are off as the list runs empty, and when they are on again the game says. Where it goes on much longer than they can take it is for something he may leave.
        var wheels = _changed != PitService.None && TyresLeft(player) > (player.OptionalRepairSeconds > 0 ? 0 : -SlowerCrew);
        // A towed car stands in its box at once, but the crew waits until the time of the tow is over.
        var working = !(player.TowSeconds > 0) && (player is { InPitStall: true, RepairSeconds: > 0 } || (player is { PitServiceActive: true, StallStatus: not PitStallStatus.Complete } && (wishes != 0 || !known || wheels)));
        if (working) _readyAt = Frame.SessionTime;
        if (working && !CrewAtWork)
        {
            _workFrom = Frame.SessionTime;
            if (_watching) Race.Events.Add(RaceEventKind.ServiceStarted, me);
        }
        else if (!working && CrewAtWork) Race.Events.Add(RaceEventKind.ServiceFinished, me, value: (float)(Frame.SessionTime - _workFrom));
        (CrewAtWork, _watching) = (working, true);
    }

    /// <summary>Mean tread of one wheel.</summary>
    private float Tread(int wheel) => (Frame.Player.TyreWear[wheel * 3] + Frame.Player.TyreWear[(wheel * 3) + 1] + Frame.Player.TyreWear[(wheel * 3) + 2]) / 3;

    /// <summary>What is remembered of a car from one measurement to the next.</summary>
    private struct Watch
    {
        public static readonly Watch New = new()
        {
            SeenAt = double.NaN, StillFrom = double.NaN, EnteredAt = double.NaN, OutAt = double.NaN, Place = float.NaN, StillPlace = float.NaN, Fuel = float.NaN, Energy = float.NaN,
        };

        public double SeenAt, StillFrom;
        /// <summary>It was rolling when it was last measured.</summary>
        public bool Rolled;
        public float Place, StillPlace, Fuel, Energy;
        public int Laps;
        // ---- the visit ----
        /// <summary>A visit is going on; it is told when it is no flicker; it is driven when the car came in from the track by itself.</summary>
        public bool Open, Told, Driven, Neutralised;
        /// <summary>Seen there for long enough that a hole in the visit cannot hide a flicker.</summary>
        public readonly bool IsIn => Open && Shown >= 1;
        /// <summary>Nobody saw how the visit began, or the car was out of sight for a part of it and has moved meanwhile. That is no flicker.</summary>
        public bool Blind;
        public double EnteredAt, OutAt, Stood;
        /// <summary>Seconds for which we have really seen the car in the lane.</summary>
        public double Shown;
        public float FuelIn, EnergyIn;
        /// <summary>Stops is the game's own count when the car came in.</summary>
        public int Lap, Penalties, Stops;
        public char Tyre;
    }
}
