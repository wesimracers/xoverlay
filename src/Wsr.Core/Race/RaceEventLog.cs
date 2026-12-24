using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>What can happen. The text says what <see cref="RaceEvent.Value"/> and <see cref="RaceEvent.Before"/> hold; NaN when it says nothing.</summary>
public enum RaceEventKind : byte
{
    None,
    // Session
    /// <summary>We follow a session from here on, also when it was already running.</summary>
    SessionStarted,
    /// <summary>Races only, and only when we saw it.</summary>
    GreenFlag,
    CautionStarted, CautionEnded,
    /// <summary>The player has begun the last lap.</summary>
    LastLap,
    /// <summary>The chequered flag is out. iRacing shows it up to 7 s before the winner is there, see <see cref="SessionTracker.WonAt"/>.</summary>
    Checkered,
    PlayerFinished,
    // Every car
    /// <summary>Value = lap time; Lap = the finished lap, not the running one. The whole record is the newest in <see cref="CarLaps.All"/>.</summary>
    LapCompleted,
    /// <summary>Value and Before = lap times. Not for the first two laps of a race: they always beat the start.</summary>
    PersonalBest, ClassBest,
    /// <summary>Value and Before = class position, once the new one has lasted two seconds.</summary>
    PositionGained, PositionLost,
    /// <summary>The car turned in from the track. Comes when it is sure, at most 5 s later.</summary>
    PitEntered,
    /// <summary>The car drove out, also after a tow or from the garage. Value = seconds in the lane, NaN when we did not see it come in or go out; Before = seconds standing, at least 2 when it certainly stopped.</summary>
    PitExited,
    /// <summary>From wet to dry tyres or back at a stop we saw, told by <see cref="TyreBook"/>. Value and Before = <see cref="TyreKind"/>.</summary>
    TyreKindChanged,
    /// <summary>A lasting change, confirmed by several laps. Value = seconds per lap, positive = slower; Before = the normal lap until then.</summary>
    PaceSlower, PaceFaster,
    /// <summary>Value = seconds when the game says it. Kind and reason: <see cref="CarStatusBoard.LastPenalty"/>.</summary>
    PenaltyGiven, PenaltyServed,
    /// <summary>Out of the race: the game says so, or the car has been away for two minutes. One in eight comes back: then BackUnderway.</summary>
    Retired,
    /// <summary>Standing on the track, not in the pits.</summary>
    CarStopped,
    /// <summary>After CarStopped or Retired.</summary>
    BackUnderway,
    /// <summary>Another person drives the same car.</summary>
    DriverChanged,
    // The player
    /// <summary>An incident of the player. Value = points added, NaN where the game has none (LMU, rFactor 2); Other = the other car when the game says it. In iRacing one incident can cost points several times. The whole record: <see cref="IncidentBook.Session"/>.</summary>
    IncidentPoints,
    /// <summary>A close call, told when it is over: some seconds later. It is the newest record in <see cref="IncidentBook.Session"/>.</summary>
    NearMiss,
    /// <summary>The player has been off the track for 0.3 s.</summary>
    OffTrack,
    DriverMark, BlueFlag,
    /// <summary>The alarm begins: once, also when several cars are in it. Other = the car ahead, Value = seconds to it.</summary>
    ClosingFast,
    SetupChanged,
    /// <summary>Other = (int)<see cref="InCarControl"/>, Value and Before = its setting. Once when the driver has stopped turning.</summary>
    ControlChanged,
    /// <summary>Less than two laps left and the flag is farther away. Other = (int)<see cref="ResourceKind"/>, Value = laps.</summary>
    TankLow,
    ServiceStarted,
    /// <summary>The crew is done: the driver can go. Value = seconds it worked.</summary>
    ServiceFinished,
    // Conditions
    /// <summary>Value and Before = <see cref="WeatherSample.Wetness"/>.</summary>
    WetnessChanged,
    RainStarted, RainStopped, DeclaredWet, DeclaredDry,
    // Conclusions
    StrategyChanged,
    /// <summary>The other kind of tyre is faster now. Value = <see cref="TyreKind"/>, Before = seconds per lap.</summary>
    CrossoverNear,
    /// <summary>Once per set. Value = laps until the worst tyre costs real time.</summary>
    TyresAging,
    /// <summary>Corner passes and driving numbers of the player's last lap are ready.</summary>
    LapAnalysed,
    /// <summary>One of the driver's orders is due. Value = its place in the list when it fired.</summary>
    OrderDue,
}

/// <summary>Something that happened. Small on purpose: whoever reads it looks up the details in the race state.</summary>
/// <param name="Number">Counts up from 1 and never repeats within a run of the app.</param>
/// <param name="Clock">Our steady clock.</param>
/// <param name="Car">The car it happened to, or -1.</param>
/// <param name="Other">A second car, or -1.</param>
/// <param name="Value">Meaning depends on the kind: seconds, points, places, laps, wetness step.</param>
/// <param name="Before">The value before, when that makes sense.</param>
public readonly record struct RaceEvent(long Number, RaceEventKind Kind, double Clock, double SessionTime, int Car, int Other, float Value, float Before, int Lap, float Fraction);

/// <summary>
/// The story of the session as a list of events. The newest 1024 stay in memory. Readers keep the last number they saw
/// and ask for everything after it, so nobody needs to subscribe. It watches the player's cockpit and the weather itself;
/// everything else is told by the module that knows it.
/// </summary>
public sealed class RaceEventLog(RaceState race) : RaceModule(race)
{
    private const int Size = 1024;
    private readonly RaceEvent[] _ring = new RaceEvent[Size];
    private readonly Steady<float>[] _controls = new Steady<float>[(int)InCarControl.Count];
    private Steady<bool> _blue, _rain, _wet;
    private Steady<byte> _wetness;
    private RaceInfo? _info;
    private double _drivingSince = double.NaN;
    private bool _mark, _started;

    public long LastNumber { get; private set; }
    /// <summary>Everything up to this number was taken back.</summary>
    private long _gone;

    /// <param name="lap">The lap it belongs to when that is not the running one.</param>
    public void Add(RaceEventKind kind, int car = -1, int other = -1, float value = float.NaN, float before = float.NaN, int lap = -1)
    {
        var known = (uint)car < (uint)Frame.CarCount;
        LastNumber++;
        _ring[LastNumber % Size] = new RaceEvent(LastNumber, kind, Race.Now, Frame.SessionTime, car, other, value, before,
            lap >= 0 || !known ? lap : Frame.Cars[car].Lap, known ? Frame.Cars[car].LapFraction : float.NaN);
    }

    /// <summary>The next event after <paramref name="number"/>; false when there is none yet.</summary>
    public bool TryNext(ref long number, out RaceEvent next)
    {
        number = Math.Max(number, Math.Max(_gone, LastNumber - Size));
        if (number >= LastNumber)
        {
            next = default;
            return false;
        }
        next = _ring[++number % Size];
        return true;
    }

    /// <summary>As if nothing had ever happened. Only the numbers go on.</summary>
    internal void Empty() => _gone = LastNumber;

    /// <summary>The list goes on: readers may be behind. Only what we compare with is forgotten.</summary>
    public override void Reset()
    {
        Array.Clear(_controls);
        (_blue, _rain, _wet, _wetness) = (default, default, default, default);
        _info = null;
        (_drivingSince, _mark, _started) = (double.NaN, false, false);
    }

    public override void Update()
    {
        WatchWeather();
        if (Race.Me >= 0) WatchCockpit(Race.Me, Frame.Player);
        if (!ReferenceEquals(_info, Info)) CompareInfo();
        _started = true;
    }

    private void WatchWeather()
    {
        var weather = Frame.Weather;
        if (weather.Wetness > 0 && _wetness.Take(weather.Wetness, Race.Now, 10, out var before)) Add(RaceEventKind.WetnessChanged, value: weather.Wetness, before: before);
        if (_wet.Take(weather.DeclaredWet, Race.Now, 2, out _)) Add(weather.DeclaredWet ? RaceEventKind.DeclaredWet : RaceEventKind.DeclaredDry);
        if (float.IsNaN(weather.Rain)) return;
        // A shower comes and goes: it has stopped only after a minute without a drop.
        var rain = weather.Rain > (_rain.Value ? 0.001f : 0.01f);
        if (_rain.Take(rain, Race.Now, rain ? 5 : 60, out _)) Add(rain ? RaceEventKind.RainStarted : RaceEventKind.RainStopped);
    }

    private void WatchCockpit(int me, PlayerSample player)
    {
        if (player.DriverMark && !_mark && _started) Add(RaceEventKind.DriverMark, me);
        _mark = player.DriverMark;
        // At the start iRacing takes a car that is not over the line yet for a lapping one.
        var blue = (Frame.Flags & TrackFlags.Blue) != 0 && !(Race.Session.TimeGone < 30);
        // One car that comes past is one event, also when the flag blinks.
        if (_blue.Take(blue, Race.Now, blue ? 0.5 : 5, out _) && blue) Add(RaceEventKind.BlueFlag, me);
        WatchControls(me, player);
    }

    /// <summary>In the garage the games show other numbers and a new setup brings its own, so we compare only what is seen from five seconds of driving on.</summary>
    private void WatchControls(int me, PlayerSample player)
    {
        if (!player.Driving) _drivingSince = double.NaN;
        else if (double.IsNaN(_drivingSince))
        {
            _drivingSince = Race.Now;
            Array.Clear(_controls);
        }
        if (!(Race.Now - _drivingSince > 5)) return;
        for (var i = 0; i < _controls.Length; i++)
        {
            var now = player.Controls[i];
            if (!float.IsNaN(now) && _controls[i].Take(now, Race.Now, 1, out var before)) Add(RaceEventKind.ControlChanged, me, i, now, before);
        }
    }

    private void CompareInfo()
    {
        var (old, now) = (_info, Info);
        _info = now;
        if (old is null) return;
        if (old.Setup is { } was && now.Setup is { } setup && (was.UpdateCount != setup.UpdateCount || was.Name != setup.Name)) Add(RaceEventKind.SetupChanged, Race.Me);
        for (var car = 0; car < now.Drivers.Count; car++)
        {
            if (now.Driver(car) is not { } driver || old.Driver(car) is not { } earlier || driver.EntryId != earlier.EntryId || driver.Name.Length == 0 || earlier.Name.Length == 0) continue;
            if (driver.DriverId > 0 && earlier.DriverId > 0 ? driver.DriverId != earlier.DriverId : driver.Name != earlier.Name) Add(RaceEventKind.DriverChanged, car);
        }
    }
}

/// <summary>A value that counts as changed only after it has stayed the same for a while: flags and dials flicker.</summary>
internal struct Steady<T> where T : struct, IEquatable<T>
{
    private T _next;
    private double _since;

    /// <summary>A value has been taken.</summary>
    public bool Known { get; private set; }
    public T Value { get; private set; }

    /// <summary>True once when the value has really changed. The first value is no change.</summary>
    public bool Take(T value, double clock, double seconds, out T before)
    {
        before = Value;
        if (!Known) (Known, Value, _next, _since) = (true, value, value, clock);
        if (!value.Equals(_next)) (_next, _since) = (value, clock);
        if (value.Equals(Value) || clock - _since < seconds) return false;
        Value = value;
        return true;
    }
}
