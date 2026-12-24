using System.Runtime.InteropServices;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>One visit to the pit lane.</summary>
/// <param name="Lap">The lap the car was on when it turned in: it stopped at the end of this lap.</param>
/// <param name="LaneSeconds">From the pit entry line to the exit line.</param>
/// <param name="StandSeconds">Standing still in or near the box; 0 for a drive-through.</param>
/// <param name="Neutralised">Full-course yellow, safety car or red flag at any time of the visit.</param>
/// <param name="FuelAdded">Litres, own car only. With StandSeconds it gives the filling speed.</param>
/// <param name="EnergyAdded">Percent, every car (LMU).</param>
/// <param name="NewTyres">Certain for the player and when the compound changed. For others it only means that the car stood long enough.</param>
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
    /// <summary>We have watched this car since the green flag. False = <see cref="Stops"/> is only what we saw, and <see cref="StintLaps"/> is -1 until its next stop.</summary>
    public bool Complete { get; internal set; }
    public bool InLane { get; internal set; }
    public bool Standing { get; internal set; }
    /// <summary>Session time of the current or latest pit entry, NaN when never or not seen.</summary>
    public double EnteredAt { get; internal set; } = double.NaN;
    /// <summary>Seconds in the pit lane: running while in it, then the length of the latest visit.</summary>
    public float LaneSeconds { get; internal set; } = float.NaN;
    /// <summary>Lap of the latest real stop, -1 when none.</summary>
    public int LastStopLap { get; internal set; } = -1;
    /// <summary>Laps completed since the last stop, or since the start. A tow or a stay in the garage begins a new stint too, a drive-through does not.</summary>
    public int StintLaps { get; internal set; }

    /// <summary>Laps the car had done when this stint and these tyres began, -1 when unknown.</summary>
    internal int StintFrom = -1, TyresFrom = -1;
    /// <summary>Everything added in this session so far: the difference between two moments is what came in between.</summary>
    internal float FuelIn, EnergyIn;
    /// <summary>Session time the car left the lane after its latest visit, NaN while it is in or never was.</summary>
    internal double LeftAt = double.NaN;
    /// <summary>The pit flag is on: Unsure = it may still be a flicker, Visiting = it is not.</summary>
    internal bool Unsure, Visiting;
    /// <summary>Seconds the car has not moved, 0 while it moves.</summary>
    internal float Still;

    internal void Add(in PitStop stop) => _stops.Add(stop);

    internal void Clear()
    {
        _stops.Clear();
        Count = -1;
        Complete = InLane = Standing = Unsure = Visiting = false;
        EnteredAt = LeftAt = double.NaN;
        LaneSeconds = float.NaN;
        LastStopLap = StintFrom = TyresFrom = -1;
        StintLaps = -1;
        FuelIn = EnergyIn = Still = 0;
    }
}

/// <summary>
/// Pit visits of every car. A flicker of the pit flag shorter than five seconds is not a visit. Driving to the garage in
/// practice or towing is not a stop: a stop is driven in and out. A car that blinks out of the world in its box, as at a
/// driver swap or a lost connection, is still in the same visit.
/// </summary>
public sealed class PitBook : RaceModule
{
    /// <summary>Seconds. A shorter visit is a flicker; a car seen again after longer than LongAway may have stopped unseen.</summary>
    private const double Flicker = 5, LeftForGood = 1, Blink = 10;
    internal const double LongAway = 20;
    /// <summary>Metres. A car that has moved less stands; one that has moved more than it can drive was towed.</summary>
    private const float Standstill = 0.05f, FastestCar = 130;
    private readonly CarPits[] _cars = new CarPits[Frame.MaxCars];
    private readonly Watch[] _watches = new Watch[Frame.MaxCars];
    /// <summary>The player's visit: tread of the tyres at the pit entry, what he asked for and which tyres the crew has begun to change (iRacing), when the car came to a stand, was ready and moved off, and whether he himself drove it in.</summary>
    private readonly float[] _tread = new float[PlayerSample.Wheels];
    private PitService _wanted, _changed;
    private double _stoodAt, _readyAt, _movedAt, _workFrom;
    private bool _started, _watching, _droveIn;

    public PitBook(RaceState race) : base(race)
    {
        for (var i = 0; i < _cars.Length; i++) _cars[i] = new CarPits();
        Reset();
    }

    public CarPits this[int car] => _cars[car];

    /// <summary>The crew works on the player's car. iRacing shows the service as active until the car leaves: here it ends with the work.</summary>
    public bool CrewAtWork { get; private set; }

    /// <summary>Tyres the crew has changed on the player's car at his newest visit, as far as the game tells it wheel by wheel (iRacing, only while the driver sits in the car).</summary>
    public PitService TyresChanged => WishesAreKnown ? _changed : PitService.None;

    private bool WishesAreKnown => (Frame.Known & KnownFacts.PitRequest) != 0;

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
                if (!stops[i].DriveThrough) driven[count++] = stops[i].LaneSeconds - stops[i].StandSeconds;
        }
        if (count == 0) return Reading.Unknown;
        driven[..count].Sort();
        return count < 4 ? Reading.Estimated(driven[count / 4]) : Reading.Measured(driven[count / 4]);
    }

    public override void Reset()
    {
        _started = _watching = CrewAtWork = false;
        for (var car = 0; car < _cars.Length; car++) Forget(car);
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
            if (!sample.InWorld) Miss(_cars[car], ref _watches[car]);
            else if (sample.SeenAt != _watches[car].SeenAt) Follow(car, _cars[car], ref _watches[car], sample);
        }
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
            (_watches[car].Driven, _watches[car].EnteredAt) = (false, double.NaN);
        }
    }

    private void Miss(CarPits pits, ref Watch watch)
    {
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
        var between = gap is > 0 and < 2 ? now - (gap / 2) : now;
        var length = Race.Track.Length > 0 ? Race.Track.Length : 5000;
        var lane = sample.OnPitRoad || sample.Spot == TrackSpot.PitStall;
        if (gap > LongAway && !(watch.Open && lane)) LoseTrack(pits, ref watch, sample);
        // Somebody who joins the race late has nothing behind him that we could have missed.
        if (double.IsNaN(gap) && _started && Race.Session.SawStart && sample.LapsCompleted <= 0) (pits.Complete, pits.StintFrom, pits.TyresFrom) = (true, 0, 0);

        var stood = watch.SeenAt - watch.StillFrom;
        if (!(Apart(sample.LapFraction, watch.StillPlace) * length < Standstill))
        {
            if (watch.Open && stood >= 1)
            {
                watch.Stood += between - watch.StillFrom;
                if (car == Race.Me) _movedAt = between;
            }
            (watch.StillPlace, watch.StillFrom) = (sample.LapFraction, between);
        }
        pits.Still = (float)(now - watch.StillFrom);
        pits.InLane = lane;
        pits.Standing = lane && pits.Still >= 1;
        if (pits.Standing && car == Race.Me && double.IsNaN(_stoodAt)) _stoodAt = watch.StillFrom;

        if (lane && !watch.Open)
        {
            // Too far, too fast or too long out of sight: nobody saw it drive in.
            var moved = Apart(sample.LapFraction, watch.Place) * length;
            Enter(car, ref watch, sample, between, drove: gap < Blink && moved < (FastestCar * gap) + 20 && !(sample.Spot == TrackSpot.PitStall && gap < 3));
        }
        if (watch.Open) Fill(car, pits, ref watch, sample);
        if (lane) watch.OutAt = double.NaN;
        else if (watch.Open && double.IsNaN(watch.OutAt)) (watch.OutAt, watch.OutLaps) = (between, sample.LapsCompleted);
        if (watch.Open) FollowVisit(car, pits, ref watch, sample);

        (watch.SeenAt, watch.Place, watch.Energy) = (now, sample.LapFraction, sample.EnergyFraction);
        // The driver may get out while the crew fills up: when he is back, everything since then has come in.
        if (car == Race.Me && (!watch.Open || Frame.Player.FuelLitres >= 0)) watch.Fuel = Frame.Player.FuelLitres;
        if (sample.LapsCompleted >= 0) pits.StintLaps = pits.StintFrom < 0 ? -1 : Math.Max(0, sample.LapsCompleted - pits.StintFrom);
        pits.Count = sample.PitStops >= 0 ? sample.PitStops : pits.Complete ? watch.RealStops : -1;
    }

    /// <summary>The car was out of sight for so long that it may have stopped. A game that counts the stops itself knows better.</summary>
    private void LoseTrack(CarPits pits, ref Watch watch, in CarSample sample)
    {
        if (!_started || (sample.PitStops >= 0 && sample.PitStops == pits.Count)) return;
        pits.Complete = pits.Visiting = watch.Open = false;
        pits.StintFrom = pits.TyresFrom = -1;
    }

    private void Enter(int car, ref Watch watch, in CarSample sample, double at, bool drove)
    {
        var seen = !double.IsNaN(watch.SeenAt);
        var open = Race.Session.IsRace ? Race.Session.Phase == SessionPhase.Racing : Race.Session.Phase < SessionPhase.Checkered;
        (watch.Open, watch.Told, watch.Driven) = (true, false, drove && open);
        (watch.EnteredAt, watch.Since, watch.OutAt) = (seen ? at : double.NaN, at, double.NaN);
        (watch.Lap, watch.Tyre, watch.Stood, watch.Neutralised) = (sample.Lap, sample.Tyre, 0, false);
        (watch.FuelBefore, watch.FuelIn, watch.EnergyIn, watch.Penalties) = (watch.Fuel, _cars[car].FuelIn, _cars[car].EnergyIn, sample.PenaltyCount);
        (watch.StillPlace, watch.StillFrom) = (sample.LapFraction, at);
        if (car != Race.Me) return;
        (_wanted, _changed, _droveIn) = (PitService.None, PitService.None, WishesAreKnown);
        _stoodAt = _readyAt = _movedAt = double.NaN;
        for (var wheel = 0; wheel < _tread.Length; wheel++) _tread[wheel] = Tread(wheel);
    }

    /// <summary>Fuel and energy that came in since the last look.</summary>
    private void Fill(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        if (sample.EnergyFraction > watch.Energy) pits.EnergyIn += (sample.EnergyFraction - watch.Energy) * 100;
        if (car == Race.Me && Frame.Player.FuelLitres > watch.Fuel) pits.FuelIn += Frame.Player.FuelLitres - watch.Fuel;
        watch.Neutralised |= Race.Session.Neutralised;
    }

    private void FollowVisit(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        var now = sample.SeenAt;
        var until = double.IsNaN(watch.OutAt) ? now : watch.OutAt;
        if (!watch.Told && (until - watch.Since >= Flicker || pits.Standing))
        {
            watch.Told = true;
            (pits.EnteredAt, pits.LeftAt) = (watch.EnteredAt, double.NaN);
            if (watch.Driven) Race.Events.Add(RaceEventKind.PitEntered, car);
        }
        if (watch.Told) pits.LaneSeconds = (float)(until - watch.EnteredAt);
        if (now - watch.OutAt >= LeftForGood) Leave(car, pits, ref watch, sample);
        (pits.Unsure, pits.Visiting) = (watch is { Open: true, Told: false }, watch is { Open: true, Told: true });
    }

    private void Leave(int car, CarPits pits, ref Watch watch, in CarSample sample)
    {
        watch.Open = false;
        if (!watch.Told) return;
        pits.LeftAt = watch.OutAt;
        var (stood, fuel, energy) = ((float)watch.Stood, pits.FuelIn - watch.FuelIn, pits.EnergyIn - watch.EnergyIn);
        var tyres = stood >= 2 && NewTyres(car, watch, sample, stood, energy);
        var mine = car == Race.Me;
        var stop = new PitStop(watch.Lap, watch.EnteredAt, pits.LaneSeconds, stood, watch.Tyre, sample.Tyre, watch.Neutralised, mine && !float.IsNaN(watch.FuelBefore + Frame.Player.FuelLitres) ? fuel : float.NaN,
            float.IsNaN(watch.Energy) ? float.NaN : energy, tyres, mine ? (float)(_stoodAt - watch.EnteredAt) : float.NaN, mine ? (float)Math.Max(0, _movedAt - _readyAt) : float.NaN);
        if (watch.Driven) pits.Add(stop);
        if (watch.Driven && !stop.DriveThrough)
        {
            pits.LastStopLap = watch.Lap;
            watch.RealStops++;
        }
        // A drive-through leaves fuel and tyres as they were. After a tow or a stay in the garage nobody knows: new ones are likely.
        if (!watch.Driven || !stop.DriveThrough)
        {
            pits.StintFrom = Math.Max(0, watch.OutLaps);
            if (tyres || !watch.Driven) pits.TyresFrom = pits.StintFrom;
        }
        // After the flag everybody drives in and out: only who came in before it is still worth a word.
        if (!watch.Driven && Race.Session.Phase >= SessionPhase.Checkered) return;
        Race.Events.Add(RaceEventKind.PitExited, car, value: pits.LaneSeconds, before: stood);
    }

    /// <summary>
    /// The player's car shows it. For the others only another compound is proof; else four tyres take 20 s in iRacing and
    /// 12 s in LMU, two take 10 and 4.5 s, and in LMU the time for the energy, 2.5% per second, comes on top.
    /// </summary>
    private bool NewTyres(int car, in Watch watch, in CarSample sample, float stood, float energy)
    {
        if (sample.Tyre != watch.Tyre && sample.Tyre != TyreMark.Unknown && watch.Tyre != TyreMark.Unknown) return true;
        if (car == Race.Me && WishesAreKnown && _droveIn) return _changed != PitService.None;
        if (car == Race.Me && !float.IsNaN(Tread(0)) && !float.IsNaN(_tread[0]) && Frame.Sim != Sim.IRacing)
        {
            for (var wheel = 0; wheel < _tread.Length; wheel++)
                if (Tread(wheel) > _tread[wheel] + 0.002f) return true;
            return false;
        }
        if (sample.PenaltyCount < watch.Penalties) return false;
        if (Frame.Sim == Sim.IRacing) return stood >= 18;
        return float.IsNaN(sample.EnergyFraction) ? stood >= 12 : stood - (energy / 2.5f) >= 5;
    }

    /// <summary>
    /// iRacing takes a tyre off the list of wishes when the crew begins with it, and the fuel when it is in. An empty list = the
    /// work is done. A driver who gets out meanwhile does not see the list: what is gone from it when he is back was done.
    /// </summary>
    private void WatchCrew(int me, PlayerSample player)
    {
        var wishes = player.PitRequest & (PitService.AllTyres | PitService.Fuel | PitService.Windscreen | PitService.FastRepair);
        if (WishesAreKnown) _wanted = player.PitServiceActive ? _wanted | wishes : wishes;
        if (WishesAreKnown && player.PitServiceActive) _changed = _wanted & ~wishes & PitService.AllTyres;
        var working = _cars[me].InLane && (player.RepairSeconds > 0 || (player.PitServiceActive && (wishes != 0 || !WishesAreKnown)));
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

    /// <summary>Distance between two places as a share of the lap, the short way round.</summary>
    private static float Apart(float a, float b)
    {
        var way = MathF.Abs(a - b);
        return MathF.Min(way, 1 - way);
    }

    /// <summary>What is remembered of a car from one measurement to the next.</summary>
    private struct Watch
    {
        public static readonly Watch New = new()
        {
            SeenAt = double.NaN, StillFrom = double.NaN, EnteredAt = double.NaN, OutAt = double.NaN, Place = float.NaN, StillPlace = float.NaN, Fuel = float.NaN, Energy = float.NaN,
        };

        public double SeenAt, StillFrom;
        public float Place, StillPlace, Fuel, Energy;
        public int RealStops;
        // ---- the visit ----
        /// <summary>A visit is going on; it is told when it is no flicker; it is driven when the car came in from the track by itself.</summary>
        public bool Open, Told, Driven, Neutralised;
        public double EnteredAt, Since, OutAt, Stood;
        public float FuelBefore, FuelIn, EnergyIn;
        public int Lap, OutLaps, Penalties;
        public char Tyre;
    }
}
