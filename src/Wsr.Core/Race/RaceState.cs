using System.Collections.Concurrent;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Race;

/// <summary>
/// Everything the app knows about the running session, worked out once per frame and shared by overlays, the engineer and
/// the recorder. Belongs to the race thread; other threads ask for copies through the loop.
/// </summary>
public sealed class RaceState
{
    /// <summary>After a reset the numbers of the game jump around for a moment. Nothing is learned or shown during this time.</summary>
    public const double SettleSeconds = 6;
    /// <summary>What a game hands out of a replay is calm at once.</summary>
    internal double Settles => IsFilm ? 0.5 : SettleSeconds;

    private readonly RaceModule[] _modules;
    private readonly (float Place, double At)[] _before = new (float, double)[Frame.MaxCars], _now = new (float, double)[Frame.MaxCars];
    private readonly long[] _entries = new long[Frame.MaxCars];
    /// <summary>
    /// The first laps of whoever came into the race with none, as we count them at the line: -1 before it, one more with every time over it, and when that was. Later, and
    /// for all others, the <see cref="GameCounts"/>.
    /// </summary>
    private readonly (int Laps, double At)[] _own = new (int, double)[Frame.MaxCars];
    private const int GameCounts = int.MinValue;
    /// <summary>The laps iRacing has counted for a car that is not as far: it has rolled back over the line, or was towed to a box before it. -1 for all others.</summary>
    private readonly int[] _oneTooMany = new int[Frame.MaxCars];
    private readonly ConcurrentQueue<(int Epoch, Action Take)> _finished = new();
    private readonly IWorker _worker;
    /// <summary>Jobs on the worker that have not answered yet.</summary>
    private int _open;
    private const int MostFailures = 20;
    private readonly int[] _failures;
    private long _sessionId;
    private int _begun = -1;

    public RaceState(IKnowledge knowledge, IWorker? worker = null)
    {
        _worker = worker ?? RunAtOnce.Instance;
        Knowledge = knowledge;
        _modules =
        [
            Session = new(this),
            Events = new(this),
            Pedals = new(this),
            Track = new(this),
            Pits = new(this),
            Laps = new(this),
            Curves = new(this),
            Field = new(this),
            Pace = new(this),
            Finish = new(this),
            Standings = new(this),
            Relative = new(this),
            Sectors = new(this),
            Status = new(this),
            Tyres = new(this),
            Fuel = new(this, ResourceKind.Fuel),
            Energy = new(this, ResourceKind.Energy),
            Weather = new(this),
            Delta = new(this),
            Driving = new(this),
            Damage = new(this),
            Target = new(this),
            Prices = new(this),
            Traffic = new(this),
            Incidents = new(this),
            Cockpit = new(this),
            Strategy = new(this),
            Orders = new(this),
            Moment = new(this),
            Entrants = new(this),
        ];
        _failures = new int[_modules.Length];
        Array.Fill(_now, (float.NaN, double.NaN));
        Array.Fill(_own, (GameCounts, 0));
        Array.Fill(_oneTooMany, -1);
    }

    public IKnowledge Knowledge { get; }
    /// <summary>The driver's choices, replaced on the race thread after every change.</summary>
    public RaceSettings Settings { get; set; } = new();
    /// <summary>Another setup is on trial and he has not said yet how it feels: so long no screen shows him his own lap times. The setup lab says so.</summary>
    public bool FeelsFirst { get; set; }
    public Frame Frame { get; private set; } = new();
    public RaceInfo Info { get; private set; } = RaceInfo.Empty;
    /// <summary>Goes up with every reset, so others notice that old numbers are gone.</summary>
    public int Epoch { get; private set; }
    /// <summary>Our own steady clock in seconds.</summary>
    public double Now => Frame.Clock;
    /// <summary>The car of the driver we work for, or -1.</summary>
    public int Me => Frame.HasPlayer ? Frame.PlayerIndex : -1;

    public SessionTracker Session { get; }
    public RaceEventLog Events { get; }
    public PedalTrace Pedals { get; }
    public TrackModel Track { get; }
    public LapBook Laps { get; }
    public PitBook Pits { get; }
    public PaceCurves Curves { get; }
    public FieldScout Field { get; }
    public PaceBook Pace { get; }
    public RaceFinish Finish { get; }
    public StandingsBoard Standings { get; }
    public RelativeBoard Relative { get; }
    public SectorBoard Sectors { get; }
    public CarStatusBoard Status { get; }
    public TyreBook Tyres { get; }
    public ResourcePlan Fuel { get; }
    public ResourcePlan Energy { get; }
    /// <summary>Of the two the one that runs out first.</summary>
    public ResourcePlan Scarcer => Energy.Limiting ? Energy : Fuel;
    /// <summary>
    /// Litres for one percent of virtual energy, so that both end together: "fuel ratio" in the garage and in the pit menu of LMU, which takes no litres for
    /// such a car. Rounded up to what can be set, because fuel that ends first costs a lap of the stint. NaN when the car has no energy or nobody knows yet.
    /// </summary>
    public float FuelRatio => Energy.Available && Fuel.PerLap > 0 && Energy.PerLap > 0 ? MathF.Ceiling((Fuel.PerLap / Energy.PerLap * 100) - 0.01f) / 100 : float.NaN;
    public WeatherTrend Weather { get; }
    public DeltaBoard Delta { get; }
    public DrivingAnalysis Driving { get; }
    public DamageBook Damage { get; }
    public TargetBoard Target { get; }
    public TrafficPrices Prices { get; }
    public TrafficRadar Traffic { get; }
    public IncidentBook Incidents { get; }
    public CockpitBook Cockpit { get; }
    public StrategyDesk Strategy { get; }
    public OrderBook Orders { get; }
    public NowBoard Moment { get; }
    public EntrantBook Entrants { get; }

    /// <summary>
    /// What the driver is looking at: this state, or that of the moment in the picture while the game shows a replay and we have a
    /// recording of it. Whoever tells him something takes this one; whoever does something for him takes the running session.
    /// </summary>
    public RaceState OnScreen { get => field ?? this; set; }

    /// <summary>It is fed from a recording: what it says was so then and is over.</summary>
    public bool IsPast { get; init; }

    /// <summary>He sits in the car and drives, now. In a replay he does not, whatever he did in the moment that it shows.</summary>
    public bool IsAtTheWheel => !IsPast && Frame.Player is { Driving: true, InReplay: false };

    /// <summary>The game plays a replay from a file and hands out the cars in the picture: no tank, no tyres, so there will never be a plan.</summary>
    public bool IsFilm { get; init; }

    /// <summary>Something is being worked out in the background, see <see cref="InBackground"/>.</summary>
    public bool IsThinking => Volatile.Read(ref _open) > 0;

    /// <summary>It is on its way through hours of the past: what can be asked for again later is not worked out now.</summary>
    public bool Hurries { get; set; }

    /// <summary>The game delivers data. False while it is closed or silent: show nothing, but forget nothing, the same race may go on in a minute.</summary>
    public bool Live { get; private set; }

    /// <summary>The loop calls it when the game is gone or has said nothing for a while.</summary>
    public void GoSilent() => Live = false;

    /// <summary>Takes in a new frame. It belongs to the loop and is overwritten by the next reading.</summary>
    public void Update(Frame frame, RaceInfo info)
    {
        var reset = frame.SessionId != _sessionId;
        _sessionId = frame.SessionId;
        Live = frame.SessionId != 0;
        Frame = frame;
        if (reset) Reset();
        if (info.SessionId != frame.SessionId) return;
        if (!ReferenceEquals(info, Info)) TakeInfo(info);
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            ref var sample = ref frame.Cars[car];
            _before[car] = _now[car];
            // A car that blinks for a second, a place that is no real one, and a new place without a new time (iRacing's clock
            // stalls for a step) are passed over, or the line gets lost.
            if (sample.InWorld && !sample.HeldAtLine && sample.SeenAt != _now[car].At) _now[car] = (sample.LapFraction, sample.SeenAt);
            sample.Miscount = MiscountOf(car, sample);
        }
        Session.Update();
        if (Session.Settling) return;
        if (_begun != Epoch)
        {
            _begun = Epoch;
            Each(static module => module.Begin());
        }
        TakeResults();
        for (var i = 1; i < _modules.Length; i++) UpdateOne(i);
    }

    /// <summary>Takes over what was worked out in the background. That comes with every frame; when the game has closed, whoever still asks for something calls it.</summary>
    public void TakeResults()
    {
        while (_finished.TryDequeue(out var done))
            if (done.Epoch == Epoch) Guard("result", done.Take);
    }

    /// <summary>
    /// iRacing's count of laps does not always fit to the place. It says "first lap" of whoever has just come into his box, and of a class that starts later, while they are
    /// still before the line; it says nothing yet of whoever is over it at the green flag; and after the first time over it some have a lap too many for five seconds. So the
    /// first laps we count ourselves. Who spins or rolls back over the line keeps the lap he has just begun, and who is towed stands in his box at once: where that lies
    /// before the line, each of them would lead the race by most of a lap. Our readers of the other games count by the place itself.
    /// </summary>
    private sbyte MiscountOf(int car, in CarSample sample)
    {
        const float roll = 0.01f, justOver = 0.2f, atOnce = 0.1f, metre = 1;
        const double unseen = 2, takenBack = 8;
        ref var own = ref _own[car];
        ref var counted = ref _oneTooMany[car];
        if (Frame.Sim != Sim.IRacing || Frame.Phase < SessionPhase.Racing) (own.Laps, counted) = (GameCounts, -1);
        if (Frame.Sim != Sim.IRacing || Frame.Phase < SessionPhase.Racing || !sample.InWorld) return 0;

        var ((from, since), (to, now)) = (_before[car], _now[car]);
        var (way, length) = (LapPlace.Way(from, to), Track.AboutLength);
        var rollsBack = from + 1 - to is >= 0 and < roll && now - since < unseen;
        if (!(MathF.Abs(way) < atOnce && (now - since < unseen || MathF.Abs(way) * length < metre))) own.Laps = GameCounts;
        else if (own.Laps != GameCounts && MathF.Round(from - to) is not 0 and var over) own = (own.Laps + (int)over, now);
        // Who was away at the green flag comes back on his first lap at once. So far nobody has come since then.
        var tooFar = sample is { LapsCompleted: 0, LapFraction: > 0.5f } && sample.LapFraction * length > TrafficTrail.FastestCar * Session.TimeGone;
        if (own.Laps == GameCounts && (sample.LapsCompleted < 0 || tooFar)) own = (sample.LapFraction < justOver ? 0 : -1, now);
        if (own.Laps >= 0 && now - own.At > takenBack && (own.Laps > 0 || sample.LapsCompleted > 0)) own.Laps = GameCounts;
        if (own.Laps != GameCounts)
        {
            counted = -1;
            return (sbyte)Math.Clamp(own.Laps - sample.LapsCompleted, -1, 1);
        }
        var isTowed = sample.Spot == TrackSpot.PitStall && (to - from) * length > (TrafficTrail.FastestCar * (now - since)) + 20;
        if (rollsBack || (isTowed && to > 0.5f)) counted = sample.LapsCompleted;
        else if (sample.LapFraction < 0.5f || sample.LapsCompleted != counted || (now - since > unseen && sample.Spot != TrackSpot.PitStall)) counted = -1;
        return (sbyte)(counted >= 0 ? -1 : 0);
    }

    /// <summary>
    /// A module that fails again and again must not leave its last numbers standing as if they were live: they become unknown,
    /// and it rests until the next session.
    /// </summary>
    private void UpdateOne(int i)
    {
        if (_failures[i] >= MostFailures) return;
        try
        {
            _modules[i].Update();
            _failures[i] = 0;
        }
        catch (Exception error)
        {
            Log.Error(_modules[i].GetType().Name, error);
            if (++_failures[i] == MostFailures) Guard("reset", _modules[i].Reset);
        }
    }

    /// <summary>What was learned goes to the knowledge store. The loop calls it when the game closes: nobody knows whether another session follows.</summary>
    public void Keep()
    {
        StoreLearned();
        if (Epoch > 0 && Kept is { } kept) Guard("keeping", () => kept(this));
    }

    private void StoreLearned()
    {
        if (_begun == Epoch) Each(static module => module.Store());
    }

    /// <summary>The app ends, and with it the last session of the evening.</summary>
    public void End()
    {
        StoreLearned();
        if (Epoch > 0 && Ending is { } ending) Guard("end of session", () => ending(this));
    }

    /// <summary>One broken module goes quiet and is written to the log; the others carry on.</summary>
    private void Each(Action<RaceModule> step)
    {
        foreach (var module in _modules)
        {
            try
            {
                step(module);
            }
            catch (Exception error)
            {
                Log.Error(module.GetType().Name, error);
            }
        }
    }

    private static void Guard(string name, Action step)
    {
        try
        {
            step();
        }
        catch (Exception error)
        {
            Log.Error(name, error);
        }
    }

    /// <summary>
    /// Works something out on the background thread. <paramref name="work"/> gets only copies, never this state or a frame.
    /// <paramref name="take"/> runs here on the race thread before the next frame; when the work failed, <paramref name="failed"/>
    /// runs instead, so that a module which waits for its answer can ask again. Neither runs when the session changed meanwhile.
    /// </summary>
    public void InBackground<T>(Func<T> work, Action<T> take, Action? failed = null)
    {
        var epoch = Epoch;
        if (Hurries && failed is not null)
        {
            _finished.Enqueue((epoch, failed));
            return;
        }
        Interlocked.Increment(ref _open);
        _worker.Run(() =>
        {
            try
            {
                var result = work();
                _finished.Enqueue((epoch, () => take(result)));
            }
            catch (Exception error)
            {
                Log.Error("background work", error);
                if (failed is not null) _finished.Enqueue((epoch, failed));
            }
            Interlocked.Decrement(ref _open);
        });
    }

    private void TakeInfo(RaceInfo info)
    {
        var isNewForecast = info.Forecast.Count > 0 && !ReferenceEquals(info.Forecast, Info.Forecast);
        Info = info;
        if (isNewForecast) Guard("forecast", () => Weather.Take(info.Forecast));
        for (var car = 0; car < Frame.MaxCars; car++)
        {
            // A car that drops out keeps its history: it may come back. Only another entry in its place ends it.
            if (info.Driver(car) is not { } driver || driver.EntryId == _entries[car]) continue;
            _entries[car] = driver.EntryId;
            _now[car] = (float.NaN, double.NaN);
            var gone = car;
            Each(module => module.Forget(gone));
        }
    }

    /// <summary>
    /// Did this car pass this place of the lap since it was last seen, and when (session time)? Everything that is timed
    /// uses this, so that laps, sectors, curves and stops fit together. False when it was not seen for two seconds or was moved.
    /// </summary>
    public bool Passed(int car, float place, out double at)
    {
        at = double.NaN;
        var ((from, since), (to, until)) = (_before[car], _now[car]);
        if (float.IsNaN(from) || float.IsNaN(to)) return false;
        var way = to - from;
        if (way < -0.5f) way += 1;
        var part = place - from;
        if (part <= 0) part += 1;
        if (way is <= 0 or > 0.1f || part > way || until - since is not (> 0 and < 2)) return false;
        at = since + ((until - since) * part / way);
        return true;
    }

    /// <summary>In a race before the green flag, and after his own flag or when it is over: the player only rolls.</summary>
    internal bool OnlyRolls => Session.IsRace && (Session.Phase is < SessionPhase.Racing or SessionPhase.CoolDown || Laps[Me].Finished);

    /// <summary>Same car class, both known.</summary>
    public bool SameClass(int a, int b) => Info.Driver(a) is { } one && Info.Driver(b) is { } two && one.ClassId == two.ClassId;

    /// <summary>
    /// Raised on the race thread just before a session is forgotten: the last moment to copy what the summary, the debrief
    /// and learning need. Modules and <see cref="Info"/> still belong to the finished session, the frame no longer does.
    /// </summary>
    public event Action<RaceState>? Ending;

    /// <summary>Raised on the race thread when the game has closed. The session may go on in a minute or never: whoever writes files makes them complete now.</summary>
    public event Action<RaceState>? Kept;

    public void Reset()
    {
        End();
        Clear();
    }

    /// <summary>Back to knowing nothing, and nothing of it is kept. The next frame begins a session, whatever its number is.</summary>
    public void Forget()
    {
        (_sessionId, Live) = (0, false);
        Clear();
        Events.Empty();
    }

    private void Clear()
    {
        Epoch++;
        Array.Clear(_failures);
        Info = RaceInfo.Empty;
        Array.Clear(_entries);
        Array.Fill(_now, (float.NaN, double.NaN));
        Array.Fill(_own, (GameCounts, 0));
        Array.Fill(_oneTooMany, -1);
        Each(static module => module.Reset());
    }
}
