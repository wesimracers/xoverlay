using System.Numerics;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Where the driver is in his own stop.</summary>
public enum StopStep : byte
{
    /// <summary>Not in the pit lane, or parked in it without a stop.</summary>
    None,
    /// <summary>On the way to the box.</summary>
    In,
    /// <summary>Stands, but not so that the crew can work: <see cref="PlayerSample.StallStatus"/> says how to correct it (iRacing).</summary>
    Misplaced,
    Work,
    /// <summary>Only an optional repair is left, <see cref="OwnStop.WorkLeft"/> is its length: the driver may stay for it or go.</summary>
    Optional,
    /// <summary>There is nothing to wait for any more and the car still stands.</summary>
    Go,
    /// <summary>On the way out, up to the line where the lane ends.</summary>
    Out,
}

/// <summary>The driver's own stop at this moment. NaN = not known, or not the time for it.</summary>
/// <param name="ToBox">Metres to the box. Unknown when he stands in it.</param>
/// <param name="ToBrake">Seconds until he has to brake for it, below 0 when he should be on the brakes. A count of three ends at 0.</param>
/// <param name="WorkLeft">Seconds until the crew is done, an estimate. Unknown where the game does not tell what was ordered, and when they need longer than we thought.</param>
/// <param name="ToExit">Metres to the end of the lane.</param>
/// <param name="Enough">Go although the crew still fills: it is the last stop, the tank is good for the flag and the tyres are on.</param>
public readonly record struct OwnStop(StopStep Step, float ToBox, float ToBrake, float WorkLeft, float ToExit, bool Enough)
{
    public static readonly OwnStop None = new(StopStep.None, float.NaN, float.NaN, float.NaN, float.NaN, false);
}

/// <summary>What a stop has cost more than a clean one, in seconds.</summary>
/// <param name="Approach">On the way to the box: braked too early or crept.</param>
/// <param name="Wait">Stood after the work was done.</param>
/// <param name="Exit">On the way out.</param>
public readonly record struct StopLoss(float Approach, float Wait, float Exit)
{
    public static readonly StopLoss Unknown = new(float.NaN, float.NaN, float.NaN);

    public float Total => Approach + Wait + Exit;
}

/// <summary>The driver's own stop, second by second.</summary>
public sealed partial class PitBook
{
    /// <summary>m/s2: how hard he brakes for the box as long as he has not shown it, and what we believe of what he shows.</summary>
    private const float UsualBraking = 6, SoftestBraking = 4, HardestBraking = 12;
    /// <summary>Metres per second. Slower stands; faster is on the track, whatever the flag says.</summary>
    private const float Stands = 0.5f, OnTheTrack = 45;
    /// <summary>Metres: so far past the box he is on his way out. The way to the box is noted in steps of PointEvery.</summary>
    private const float Past = 12, PointEvery = 10;
    /// <summary>Seconds that slowing for the box and pulling away cost at best, measured in recorded races; the first half of it is the braking.</summary>
    private const float StopCosts = 2, BrakingCosts = 1;
    /// <summary>Seconds that he still stands after the crew was done: then he has parked. And litres that have to run in before there is work again.</summary>
    private const float HasParked = 20, WorkAgain = 1;
    /// <summary>Seconds that a crew may need for the wheels beyond the usual time, as long as the game says that it works.</summary>
    private const float SlowerCrew = 5;
    /// <summary>
    /// The way to the box as it was at the last stop: share of the lap still to go and the metres it really took. A pit lane is up
    /// to a fifth shorter than the track beside it. The second list is the way he drives now, with the place and the metres driven.
    /// </summary>
    private readonly (float Share, float Metres)[] _way = new (float, float)[128];
    private readonly (float Place, float Metres)[] _drive = new (float, float)[128];
    private int _wayPoints, _drivePoints;
    private float _box, _braking, _toBox, _metres, _metresIn, _cruise, _brakedAt, _tankBefore, _fuelBegan, _litres, _litresDone;
    private double _frameAt, _laneFrom, _tyresFrom, _lastPairFrom, _fuelFrom, _fuelAt, _doneAt;
    /// <summary>Litres per second, seen at his own stops today. NaN before.</summary>
    private float _fillRate;
    private bool _drove, _worked, _spoiled;
    private DriverEntry? _driver;

    public OwnStop Mine { get; private set; } = OwnStop.None;

    /// <summary>The driver's latest stop against the best quarter of his class today. Unknown after one with a repair, a penalty or a change of drivers.</summary>
    public StopLoss Lost { get; private set; } = StopLoss.Unknown;

    /// <summary><see cref="OwnStop.ToBox"/> is measured on a way he has driven before. Else it is taken from the track beside the lane.</summary>
    internal bool KnowsTheWay => _wayPoints > 0;

    /// <summary>iRacing tells what is ordered, and it is neither fuel nor tyres.</summary>
    public bool NothingOrdered => (Frame.Known & KnownFacts.PitRequest) != 0 && (Frame.Player.PitRequest & (PitService.AllTyres | PitService.Fuel | PitService.AutoFuel)) == 0;

    private void ForgetMine()
    {
        (Mine, Lost) = (OwnStop.None, StopLoss.Unknown);
        (_box, _braking, _fillRate, _wayPoints) = (float.NaN, UsualBraking, float.NaN, 0);
        _frameAt = _laneFrom = double.NaN;
    }

    private void FollowMine(int me, PlayerSample player)
    {
        ref readonly var sample = ref Frame.Cars[me];
        var elapsed = Frame.SessionTime - _frameAt;
        var moved = elapsed is > 0 and < 1.5 ? player.Speed * (float)elapsed : 0;
        _frameAt = Frame.SessionTime;
        // The metres of a hole are missing: what was noted before it says nothing about the way to the box.
        if (!(elapsed < 1.5)) _drivePoints = 0;
        if (!_watches[me].Open) _laneFrom = double.NaN;
        if (!player.Driving || !sample.InWorld || !_cars[me].InLane || !(player.Speed < OnTheTrack))
        {
            Mine = OwnStop.None;
            return;
        }
        if (double.IsNaN(_laneFrom)) TurnIn(me, player.Speed);
        _metres += moved;
        // A driver who comes in a little too fast is not at the speed of the lane yet.
        if (Frame.SessionTime - _laneFrom > 1) _cruise = Math.Max(_cruise, player.Speed);
        if (player.Speed > _cruise - 1) _brakedAt = _metres;
        if (CrewAtWork && !_worked) Arrive(player, sample);
        FindBox(sample, moved);
        WatchWork(me, player, sample);
        var step = StepNow(player) is var now && HasStopped(now, player) ? StopStep.None : now;
        Mine = OwnStop.None with
        {
            Step = step, Enough = step == StopStep.Go && CrewAtWork,
            ToBox = step == StopStep.In && !(player.InPitStall && player.Speed < Stands) ? Math.Max(0, _toBox) : float.NaN,
            ToBrake = step == StopStep.In && player.Speed > 3 ? (_toBox / player.Speed) - (player.Speed / (2 * _braking)) : float.NaN,
            WorkLeft = step switch { StopStep.Work => WorkLeft(player), StopStep.Optional => player.OptionalRepairSeconds, _ => float.NaN },
            ToExit = step == StopStep.Out ? LapPlace.Ahead(sample.LapFraction, Race.Track.PitExit) * Race.Track.Length : float.NaN,
        };
    }

    private void TurnIn(int me, float speed)
    {
        (_laneFrom, _drove, _driver) = (Frame.SessionTime, speed > 3, Info.Driver(me));
        (_metres, _cruise, _brakedAt, _drivePoints) = (0, 0, 0, 0);
        _toBox = _metresIn = _tankBefore = _litres = float.NaN;
        _fuelFrom = _fuelAt = _doneAt = double.NaN;
        _worked = _spoiled = false;
    }

    /// <summary>The crew begins: here is the box, and this was the way to it.</summary>
    private void Arrive(PlayerSample player, in CarSample sample)
    {
        (_worked, _metresIn, _tankBefore, _litres) = (true, _metres, player.FuelLitres, player.FuelLitres);
        if (!_drove) return;
        if (_cruise * _cruise / (2 * (_metres - _brakedAt)) is var braking && float.IsFinite(braking)) _braking = Math.Clamp(braking, SoftestBraking, HardestBraking);
        if (sample.HeldAtLine) return;
        (_box, _wayPoints) = (sample.LapFraction, 0);
        foreach (var (place, metres) in _drive.AsSpan(0, _drivePoints))
            if (LapPlace.Way(place, _box) is > 0 and var share) _way[_wayPoints++] = (share, _metres - metres);
    }

    /// <summary>
    /// How far it still is. LMU stops the place of a car at the line until it has counted the lap, and many boxes are behind the
    /// line: until then the metres driven are taken off.
    /// </summary>
    private void FindBox(in CarSample sample, float moved)
    {
        if (sample.HeldAtLine)
        {
            _toBox -= moved;
            return;
        }
        if (!_worked && _drivePoints < _drive.Length && _metres >= _drivePoints * PointEvery) _drive[_drivePoints++] = (sample.LapFraction, _metres);
        var share = LapPlace.Way(sample.LapFraction, float.IsNaN(_box) ? Info.Track.PitStallFraction : _box);
        _toBox = share * Race.Track.Length;
        // Between two points of the last stop, or on from the first one in the same proportion.
        for (var i = 0; i < _wayPoints; i++)
        {
            var (from, to) = (_way[i], i + 1 < _wayPoints ? _way[i + 1] : default);
            if (share <= to.Share) continue;
            if (share > 0) _toBox = to.Metres + ((from.Metres - to.Metres) * (share - to.Share) / (from.Share - to.Share));
            return;
        }
    }

    private void WatchWork(int me, PlayerSample player, in CarSample sample)
    {
        // Who repairs, serves a penalty or hands the car over has a good reason to stand.
        _spoiled |= player.RepairSeconds > 0 || player.OptionalRepairSeconds > 0 || (sample.Flags & CarFlags.Black) != 0
            || (Info.Driver(me) is { } driver && _driver is not null && driver.Name != _driver.Name);
        // Only while it runs in: a pause says nothing about how fast it does.
        if (!(player.FuelLitres > _litres)) return;
        (_litres, _fuelAt) = (player.FuelLitres, Frame.SessionTime);
        if (double.IsNaN(_fuelFrom)) (_fuelFrom, _fuelBegan) = (_fuelAt, _litres);
        else if (_fuelAt - _fuelFrom is > 1 and var seconds) _fillRate = (_litres - _fuelBegan) / (float)seconds;
    }

    /// <summary>
    /// He stays in his box although there is nothing to wait for any more. Le Mans Ultimate says "the crew works" and "done" in turn for as long as a car stands there: "GO" was on the
    /// screen for an hour, and the engineer sent a driver away eleven times in a minute who had parked.
    /// </summary>
    private bool HasStopped(StopStep step, PlayerSample player)
    {
        if (player.FuelLitres > _litresDone + WorkAgain) _doneAt = double.NaN;
        if (step == StopStep.Go && double.IsNaN(_doneAt)) (_doneAt, _litresDone) = (Frame.SessionTime, player.FuelLitres);
        return step is StopStep.Go or StopStep.Work && player.Speed < Stands && Frame.SessionTime - _doneAt > HasParked;
    }

    private StopStep StepNow(PlayerSample player)
    {
        var stands = player.Speed < Stands;
        if (CrewAtWork) return HasEnough(player) ? StopStep.Go : StopStep.Work;
        if (stands && player.StallStatus is >= PitStallStatus.TooFarLeft and <= PitStallStatus.BadAngle) return StopStep.Misplaced;
        // Who was towed to his box, or starts the race from it, is sent away only when the crew has done something.
        if (stands && (_worked ? _drove || Race.Session.Racing : _drove && player.StallStatus == PitStallStatus.Complete))
            return player.OptionalRepairSeconds > 0 ? StopStep.Optional : StopStep.Go;
        if (_worked || !_drove || _toBox < -Past) return stands ? StopStep.None : StopStep.Out;
        return StopStep.In;
    }

    /// <summary>The last stop, enough in the tank for the longest race that is still likely, and the tyres have been on for a second.</summary>
    private bool HasEnough(PlayerSample player) =>
        Race.Session.IsRace && (Frame.Known & KnownFacts.PitRequest) != 0 && player.FuelLitres > _tankBefore + 1 && !(player.RepairSeconds > 0) && Race.Fuel.ToAdd == 0
            && (!Race.Energy.Available || Race.Energy.ToAdd == 0) && (player.PitRequest & PitService.AllTyres) == 0 && !(Frame.SessionTime - _lastPairFrom < PairSeconds + 1);

    /// <summary>
    /// iRacing: what was ordered, less what is done. Its rules for the series say whether fuel and tyres go together, and how long
    /// an empty tank takes, whatever its size: 40 seconds in most cars, until he has seen it himself. When the time is over and the
    /// crew still works, nobody knows.
    /// </summary>
    private float WorkLeft(PlayerSample player)
    {
        var repair = float.MaxNumber(0, player.RepairSeconds);
        if ((Frame.Known & KnownFacts.PitRequest) == 0) return repair > 0 ? repair : float.NaN;
        var fuel = 0f;
        // For a second nothing has run in any more: the tank is as full as it gets.
        if ((player.PitRequest & PitService.Fuel) != 0 && !(Frame.SessionTime - _fuelAt > 1))
        {
            fuel = Math.Max(0, float.MinNumber(Info.PlayerCar.TankLitres, _tankBefore + player.PitFuelRequest) - player.FuelLitres) / FillRate;
        }
        var tyres = Math.Max(0, TyresLeft(player));
        return repair + (EventRules.BothAtOnce(Info.Rules.SeriesTag) ? Math.Max(fuel, tyres) : fuel + tyres) is > 0 and var left ? left : float.NaN;
    }

    /// <summary>Seconds in iRacing until all wheels are on that were ordered or begun with, below 0 when they should be on already.</summary>
    private float TyresLeft(PlayerSample player)
    {
        var wheels = BitOperations.PopCount((uint)(_changed | (player.PitRequest & PitService.AllTyres)));
        var tyres = (wheels + 1) / 2 * PairSeconds;
        return double.IsNaN(_tyresFrom) ? tyres : tyres - (float)(Frame.SessionTime - _tyresFrom);
    }

    /// <summary>Litres per second in iRacing: as the driver has seen it, else as usual for a whole tank, however much of it is allowed.</summary>
    private float FillRate => _fillRate > 0 ? _fillRate : float.MaxNumber(Info.PlayerCar.TankLitres, Info.PlayerCar.WholeTankLitres) / Race.Strategy.UsualCrew(Race.Me).Fill;

    /// <summary>Seconds for two tyres in iRacing. A car that needs longer shows it when the crew goes to the second pair.</summary>
    private float PairSeconds => float.MaxNumber(Race.Strategy.UsualCrew(Race.Me).Four / 2, (float)(_lastPairFrom - _tyresFrom));

    /// <summary>
    /// What this stop has cost more than a clean one. A clean one is what a quarter of the class has done today, or the way at the
    /// speed limit and two seconds, whichever is quicker.
    /// </summary>
    private StopLoss LossOf(in PitStop stop)
    {
        var limit = Info.Track.PitSpeedLimit > 0 ? Info.Track.PitSpeedLimit : _cruise;
        if (_spoiled || !_drove || float.IsNaN(stop.WaitSeconds) || !(limit > 0)) return StopLoss.Unknown;
        var clean = float.MinNumber((_metres / limit) + StopCosts, BestDriven(Info.Driver(Race.Me)?.ClassId ?? -1).Value);
        var driving = Math.Max(0, stop.LaneSeconds - stop.StandSeconds - clean);
        var approach = Math.Clamp(stop.ApproachSeconds - (_metresIn / limit) - BrakingCosts, 0, driving);
        return new StopLoss(approach, stop.WaitSeconds, driving - approach);
    }
}
