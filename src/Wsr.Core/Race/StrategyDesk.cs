using System.IO.Compression;
using System.Text.Json;

namespace Wsr.Core.Race;

/// <summary>Where a car would come back on track after a stop, and who would be around it.</summary>
public readonly record struct RejoinForecast
{
    public static readonly RejoinForecast Unknown = new() { CarAhead = -1, CarBehind = -1, GapAhead = float.NaN, GapBehind = float.NaN, TrafficCost = float.NaN, PitLoss = float.NaN };

    /// <summary>Class position after the stop, 0 when unknown.</summary>
    public int ClassPosition { get; init; }
    public int CarAhead { get; init; }
    public float GapAhead { get; init; }
    /// <summary>Cars of the same class as <see cref="CarAhead"/> that follow each other within 1.5 seconds and begin with it: "behind 4 GT3". 0 = not counted.</summary>
    public int TrainAhead { get; init; }
    public int CarBehind { get; init; }
    public float GapBehind { get; init; }
    /// <summary>Seconds lost to traffic in the first three laps out, an estimate.</summary>
    public float TrafficCost { get; init; }
    /// <summary>Total time the stop costs.</summary>
    public float PitLoss { get; init; }
    public Trust Trust { get; init; }
}

public enum HingeKind : byte { None, CautionWithinLaps, RainWithinMinutes, DryWithinMinutes, SaveLitresPerLap, SlowerThanSecondsPerLap }

/// <summary>What would have to happen to make another option better, for example a caution within the next 6 laps.</summary>
public readonly record struct Hinge(HingeKind Kind, float Value);

/// <param name="Lap">Stop at the end of this lap.</param>
/// <param name="Fuel">Litres to add, whole ones as every game fills them, 0 = none.</param>
/// <param name="Energy">Percent of virtual energy to add (LMU), whole ones too, NaN when the car has none.</param>
/// <param name="Tyres">Compound to fit, see <see cref="Model.TyreMark"/>; Unknown = keep the old ones.</param>
public readonly record struct PlannedStop(int Lap, float Fuel, float Energy, char Tyres)
{
    /// <summary>What shall be in the car when it leaves, whole litres and percent too.</summary>
    public float FuelAfter { get; init; }
    public float EnergyAfter { get; init; }

    /// <summary>
    /// What the driver sets in the pit menu of his game, 0 = fill nothing, NaN = it does not ask for this. LMU wants the level after the stop, and of a
    /// car with virtual energy no litres at all: they follow from <see cref="RaceState.FuelRatio"/>.
    /// </summary>
    public (float Litres, float Percent) InMenuOf(Model.Sim sim)
    {
        if (!Model.Names.FillsUpTo(sim)) return (Fuel, Energy);
        var fills = Fuel > 0 || Energy > 0;
        return float.IsNaN(Energy) ? (fills ? FuelAfter : 0, float.NaN) : (float.NaN, fills ? EnergyAfter : 0);
    }
}

/// <summary>One way to drive the rest of the race.</summary>
public sealed record StopOption
{
    public IReadOnlyList<PlannedStop> Stops { get; init; } = [];
    /// <summary>Seconds slower than the best option.</summary>
    public float Cost { get; init; }
    /// <summary>Expected class position at the finish.</summary>
    public float Position { get; init; } = float.NaN;
    /// <summary>Chance that this is better than <see cref="StrategyDesk.Plan"/>, 0..1.</summary>
    public float Chance { get; init; } = float.NaN;
    public Hinge Hinge { get; init; }
    /// <summary>What has to be saved on every lap for this plan: litres, or percent of energy when that is the scarcer one. 0 = drive normally.</summary>
    public float Save { get; init; }
    /// <summary>
    /// Why it costs what it does, in seconds of the race that is most likely: at all its stops together, on tyres that get older, by the fuel that is carried along, and by driving slower
    /// to save some. Put beside the same numbers of another plan they say what is won and what is lost. NaN when nobody has worked it out.
    /// </summary>
    public float InPits { get; init; } = float.NaN;
    public float OnOldTyres { get; init; } = float.NaN;
    public float ByWeight { get; init; } = float.NaN;
    public float BySaving { get; init; } = float.NaN;
}

/// <summary>A plan the driver asks about. Null = the strategist chooses.</summary>
/// <param name="StopInLaps">0 = at the end of this lap, -1 = no more stop.</param>
/// <param name="Fuel">Litres as he sets them in the pit menu: to add, or in LMU what shall be in the tank afterwards.</param>
/// <param name="Energy">The same in percent of virtual energy (LMU).</param>
public readonly record struct PlanQuestion(int StopInLaps, float? Fuel, float? Energy, Model.TyreKind? Tyres);

/// <summary>Will one car catch another? Honest about how fast such forecasts lose their value.</summary>
/// <param name="Gap">Seconds the chaser is behind the target in the race now, whole laps included. Negative = already in front.</param>
/// <param name="PerLap">Seconds per lap the chaser gains (+) or loses (-).</param>
/// <param name="Laps">Most likely number of laps until contact, NaN when it is not expected before the next stop.</param>
/// <param name="Earliest">Contact comes between Earliest and Latest in 8 of 10 cases. Never say Laps without them.</param>
/// <param name="Expected">Gap after <paramref name="Horizon"/> laps, between Low and High in 8 of 10 cases.</param>
/// <param name="Chance">Chance that the chaser is in front at the end of the forecast, 0..1.</param>
/// <param name="CleanLaps">Clean laps behind it, of the car that has fewer.</param>
public readonly record struct CatchForecast(float Gap, float PerLap, float Laps, float Earliest, float Latest, int Horizon, float Expected, float Low, float High, float Chance, int CleanLaps, Trust Trust);

public enum GoalKind : byte { None, Push, Hold, Save }

public enum GoalReason : byte { None, CarBehindIsAThreat, CarAheadIsInReach, NobodyNear, SavingSkipsAStop, SavingReachesTheFlag, PointsNearlyGone }

/// <summary>How hard to drive now, with its reason. None while nobody can know: early, in short races, in changing weather, under yellow.</summary>
/// <param name="Car">The car that decides it, -1 when none.</param>
/// <param name="Ahead">Net gaps in seconds to the next car of the class in front and behind, all stops counted.</param>
/// <param name="Amount">Save: litres (or percent of energy) per lap.</param>
public readonly record struct PaceGoal(GoalKind Kind, GoalReason Reason, int Car, float Ahead, float Behind, float Amount, int SinceLap)
{
    public static readonly PaceGoal None = new(GoalKind.None, GoalReason.None, -1, float.NaN, float.NaN, float.NaN, -1);
}

/// <summary>What saving fuel or energy has cost so far, beside the price of one more stop. Said as "while saving", never "because of saving".</summary>
/// <param name="PerLap">Seconds a saving lap costs against the driver's own normal laps.</param>
/// <param name="ExtraStop">Seconds one more stop would cost.</param>
/// <param name="LiftMetres">Metres to lift earlier on each of the straights in <paramref name="LiftAt"/> (number of the corner that follows).</param>
public sealed record SavingBill(float PerLap, float SoFar, float ExtraStop, int SavingLaps, float LiftMetres, IReadOnlyList<int> LiftAt, Trust Trust)
{
    /// <summary>He has saved for some laps, and only a few normal ones could tell what that costs.</summary>
    public bool NeedsNormalLaps => Trust == Trust.Unknown && SavingLaps >= 5;

    /// <summary>What is lost already is lost: only the laps to come decide. A few seconds are worth no word.</summary>
    public bool IsTooDear(float lapsToGo) => PerLap * lapsToGo > ExtraStop + 5;
}

public enum DoorKind : byte { SkipAStop, OtherTyres, LongerStint }

/// <summary>A choice that will soon be gone.</summary>
/// <param name="LastLap">The last lap on which it can still be taken.</param>
/// <param name="Worth">Seconds.</param>
/// <param name="Need">What it asks for: saving per lap as a share (0.03 = 3%), else NaN.</param>
public readonly record struct Door(DoorKind Kind, int LastLap, float Worth, float Need);

public enum NextKind : byte { StopWindow, PlannedStop, RivalStop, LeaderLapsMe, LastLap, LowSun }

/// <summary>Something to come within the next laps, for the strip. Only what is at least 70% sure.</summary>
/// <param name="At">Share of the lap: the corner before which the low sun stands in his eyes. NaN for everything else.</param>
public readonly record struct NextMark(NextKind Kind, int FirstLap, int LastLap, int Car, float At = float.NaN);

/// <summary>What a rival will probably do next.</summary>
/// <param name="LapsUntilStop">Most likely laps until the next stop, NaN when none is expected.</param>
/// <param name="StopSoon">Chance of a stop within the next three laps.</param>
/// <param name="StopsOwed">Stops the car still needs, as a decimal number.</param>
/// <param name="NetGap">Seconds between him and the player with everybody's remaining stops counted, positive = he is ahead.</param>
/// <param name="Threat">Chance that the order between the two still changes before the flag, 0..1.</param>
/// <param name="EnergyLaps">Laps his virtual energy lasts (LMU), NaN elsewhere.</param>
/// <param name="Damaged">Repair flag, a fast repair used, or a confirmed loss of pace.</param>
/// <param name="Trust">Of what is said about his stops. Unknown also while he makes one.</param>
public readonly record struct RivalPlan(float LapsUntilStop, float StopSoon, float StopsOwed, bool SavingFuel, float NetGap, float Threat, float EnergyLaps, bool Damaged, Trust Trust)
{
    /// <summary>Laps after which he has come in for sure: then his tank is empty, whatever he has in mind. NaN when nobody knows his tank, or when he may get home without another stop.</summary>
    public float MustStopIn { get; init; } = float.NaN;

    /// <summary>The order between the two may still change before the flag.</summary>
    public bool IsMyRace => Threat >= 0.1f;

    public static RivalPlan Unknown { get; } = new(float.NaN, float.NaN, float.NaN, false, float.NaN, float.NaN, float.NaN, false, Trust.Unknown);
}

/// <summary>
/// The strategist. Finds the best stops with exact search, compares options with the same random events for all of them,
/// and says how sure it is. Runs on a worker with a copy of the numbers; results appear here when they are ready.
/// </summary>
public sealed partial class StrategyDesk : RaceModule
{
    /// <summary>
    /// Seconds between two looks at the field and two runs of the search. One lap brings several reasons to think again, and at the line
    /// the length of the race is known a moment after the lap: so he waits until everything has settled, and says one thing instead of three.
    /// </summary>
    private const double LookEvery = 2, RunEvery = 5, Settles = 1, WhileUnknown = 15;
    /// <summary>Seconds a new thought has to stand before anybody acts on it.</summary>
    internal const double Stands = 20;
    private readonly StrategyPits _pits;
    private readonly StrategyField _field;
    private StrategyBrain _brain = new();
    private readonly StrategySaving _saving;
    private AgreedPlan[] _agreed = [];
    private GoalWish _wish;
    private double _nextLook, _lastRun, _dueAt;
    /// <summary>When the plan has called him in for a lap on which nobody expected a stop, NaN when it has not.</summary>
    private double _sudden;
    private long _seen;
    private Steady<int> _lap;
    private int _total, _safe, _yellows, _made, _stopLap;
    private bool _running, _begun, _closed;

    public StrategyDesk(RaceState race) : base(race)
    {
        _pits = new StrategyPits(race);
        _field = new StrategyField(race, _pits);
        _saving = new StrategySaving(race);
        Reset();
    }

    /// <summary>Total time a full stop costs under green, learned for this track.</summary>
    public Reading PitLoss { get; private set; } = Reading.Unknown;
    /// <summary>What the crew of a car usually needs for a whole tank and for four tyres.</summary>
    internal (float Fill, float Four) UsualCrew(int car) => _pits.UsualCrew(car);
    /// <summary>Best option first, for every idea (how many stops, wet or dry) only its best one. Empty until the race has enough data.</summary>
    public IReadOnlyList<StopOption> Options { get; private set; } = [];
    /// <summary>
    /// The plan we stand by. Replaced only by one that is better by more than 2 s with a chance of at least 70%, so advice does not
    /// jump from lap to lap. A stop leaves it in the frame in which it is counted (<see cref="CarPits.Count"/>), without waiting
    /// for the next look: else everybody who reads it would call the driver in once more. One of <see cref="Options"/>. Null until there is one.
    /// </summary>
    public StopOption? Plan { get; private set; }
    /// <summary>
    /// The plan wants him in on this lap, and the pits are open. When it has just thought of that, it has to stand for a while: in a recorded race the comparison of wet and dry
    /// tyres turned round for nine seconds, he was called in just before the pits, and half a minute later he heard "next lap".
    /// </summary>
    public bool CallsIn => Race.Me >= 0 && Frame.PitsOpen && Plan is { Stops: [var next, ..] } && next.Lap <= Frame.PlayerCar.Lap && !(Race.Now - _sudden < Stands);
    /// <summary>The plan was made for the pits as they are now. In the seconds after they have opened it still is the one from behind the closed lane: "next lap".</summary>
    public bool KnowsTheLane => _input?.Closed != Frame.PitsOpen;
    /// <summary>
    /// The other kind of tyre is faster now, but the track goes the other way and the plan does not take it: some laps later it is slower again.
    /// Whoever hears "wets are faster now" as the first one on slicks comes in, and three laps later all the others have slicks.
    /// </summary>
    public bool OtherTyresPass => Race.Weather is { Crossover.Better: var better, Track: var track } && (track, better) is (TrackTrend.Drying, Model.TyreKind.Wet) or (TrackTrend.GettingWetter, Model.TyreKind.Dry)
        && !(Plan is { Stops: [var next, ..] } && Model.TyreMark.KindOf(next.Tyres) == better);
    /// <summary>First and last lap of the stop window in which every lap costs less than two seconds more than the best. (0, 0) when no stop is needed, (-1, -1) while unknown.</summary>
    public (int First, int Last) Window { get; private set; } = (-1, -1);
    /// <summary>What happens if the player stops at the end of this lap.</summary>
    public RejoinForecast IfStopNow => Rejoin is [var now, ..] ? now : RejoinForecast.Unknown;
    /// <summary>The same for each of the next laps, index 0 = this lap, at most 8. Empty when unknown.</summary>
    public IReadOnlyList<RejoinForecast> Rejoin { get; private set; } = [];
    /// <summary>Tyres that cost no time at the next stop, because filling takes longer: 0, 2 or 4.</summary>
    public int FreeTyres { get; private set; }
    /// <summary>New tyres go on at this stop: the plan wants them, or they cost no time. For the order on the card and for the words about it.</summary>
    public bool TakesTyres(in PlannedStop stop) => stop.Tyres != Model.TyreMark.Unknown || FreeTyres == 4;
    /// <summary>Seconds that the car stands for a stop of the plan. The way through the lane comes on top.</summary>
    public float StandOf(in PlannedStop stop) => _pits.Stand(WorkOf(stop));
    /// <summary>What that stop costs in all: against a car that drives by on the road.</summary>
    public float LossOf(in PlannedStop stop) => _pits.Loss(WorkOf(stop));
    private Model.StopWork WorkOf(in PlannedStop stop) => new(stop.Fuel, stop.Energy > 0 ? stop.Energy / 100 : 0, TakesTyres(stop) ? 4 : 0);
    /// <summary>Push, hold or save.</summary>
    public PaceGoal Goal { get; private set; } = PaceGoal.None;
    /// <summary>
    /// How much less a lap has to use, in litres or percent of energy: one answer for the fuel overlay, the panel and the engineer. It is that of
    /// the plan, which weighs how likely a lap more is and what the reserve is there for; 0 = nothing. Without a plan, and when he stops anyway, it
    /// is what the tank alone would need to reach the flag, NaN when saving is not enough for that.
    /// </summary>
    public float SavePerLap(ResourcePlan tank) => Plan is null || (Plan.Stops.Count > 0 && !(Plan.Save > 0 && tank.Limiting)) ? tank.PerLap - tank.SaveTarget : tank.Limiting ? Plan.Save : 0;
    /// <summary>Null while the driver does not save, or when nothing can be said.</summary>
    public SavingBill? Saving { get; private set; }
    /// <summary>Choices about to disappear, the most urgent first, at most three.</summary>
    public IReadOnlyList<Door> Doors { get; private set; } = [];
    public IReadOnlyList<NextMark> Next { get; private set; } = [];
    /// <summary>
    /// Plan A, B and C as agreed before the race, with all their stops: those made already on the laps on which they were made, the
    /// others where they fit best now. The letter stays with the idea while its laps move, see <see cref="LetterOf"/>.
    /// </summary>
    public IReadOnlyList<(char Letter, StopOption Plan)> Letters { get; private set; } = [];
    /// <summary>Class position with everybody's remaining stops counted, 0 when unknown.</summary>
    public int NetPosition { get; private set; }
    /// <summary>What the newest plan was made from, as packed JSON of about two kilobytes: enough to work it out again after the race. Empty before the first one.</summary>
    public byte[] Reasons
    {
        get
        {
            if (_input is null) return [];
            using var packed = new MemoryStream();
            using (var gzip = new GZipStream(packed, CompressionLevel.Fastest)) gzip.Write(JsonSerializer.SerializeToUtf8Bytes(_input, StrategyJson.Default.StrategyInput));
            return packed.ToArray();
        }
    }

    /// <summary>
    /// The letter of the idea that a plan follows: as many stops in the whole race, and from now on on the same kinds of tyres.
    /// '\0' when it is none of those agreed on. The one answer for screen and voice.
    /// </summary>
    /// <param name="made">Real stops so far, see <see cref="CarPits.Count"/>: a plan holds only those that are still to come.</param>
    public static char LetterOf(StopOption plan, IReadOnlyList<(char Letter, StopOption Plan)> letters, int made)
    {
        // A stop that keeps the tyres fits to any kind, but only when no other idea says exactly the same.
        for (var exact = 1; exact >= 0; exact--)
        {
            for (var i = 0; i < letters.Count; i++)
            {
                var agreed = letters[i].Plan.Stops;
                var same = made >= 0 && agreed.Count == made + plan.Stops.Count;
                for (var stop = 0; same && stop < plan.Stops.Count; stop++)
                {
                    var (one, other) = (Model.TyreMark.KindOf(agreed[made + stop].Tyres), Model.TyreMark.KindOf(plan.Stops[stop].Tyres));
                    same = one == other || (exact == 0 && (one == Model.TyreKind.Unknown || other == Model.TyreKind.Unknown));
                }
                if (same) return letters[i].Letter;
            }
        }
        return '\0';
    }

    /// <summary>Forecast for two cars of any class, over the given number of laps.</summary>
    public CatchForecast Catch(int chaser, int target, int laps = 10) => _field.Catch(chaser, target, laps);

    /// <summary>
    /// Compares the driver's own plan with the best one, with the same random events. Call it on the race thread; the worker
    /// answers. Null when the race has too little data.
    /// </summary>
    public Task<StopOption?> TryAsync(PlanQuestion plan, CancellationToken stop)
    {
        if (LookAround() is not { } input) return Task.FromResult<StopOption?>(null);
        var answer = new TaskCompletionSource<StopOption?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Race.InBackground(() =>
        {
            var found = stop.IsCancellationRequested ? null : _brain.Try(input, plan);
            answer.TrySetResult(found);
            return found;
        }, static _ => { }, () => answer.TrySetResult(null));
        return stop.CanBeCanceled ? answer.Task.WaitAsync(stop) : answer.Task;
    }

    public RivalPlan PlanOf(int car) => _field.PlanOf(car);

    /// <summary>
    /// The order between the player and this car will not change any more. Of a car one lap away nobody can say that long before the flag: in a recorded
    /// race five of six such cars with more than thirty laps to go were on the other side of him at the flag, one of them told as "P six, a lap down.
    /// Not your race".
    /// </summary>
    public bool IsNotMyRace(int car)
    {
        const int aLapDecides = 30;
        return PlanOf(car).Threat < 0.05f && Race.Relative.TryRow(car, out var row) && Math.Abs(row.LapsApart) * aLapDecides > Race.Finish.LapsToGo;
    }

    /// <summary>Full tanks a car still has to take when it drives so many laps more, 0 when it gets home without, NaN when nobody knows its tank.</summary>
    internal float OwedFor(int car, float laps) => _field.OwedFor(car, laps);

    /// <summary>
    /// The goal counts everybody's stops, so on the road its car may be on the other side of the player: far behind him it "is in reach", ahead of
    /// him it "is coming". Only the stops bring the two together, and whoever tells the goal has to say so.
    /// </summary>
    public bool MeetsAfterStops(in PaceGoal goal)
    {
        if (goal is not { Kind: GoalKind.Push, Car: >= 0 } || Race.Me < 0) return false;
        var (his, mine) = (Race.Standings.PlaceOf(goal.Car), Race.Standings.PlaceOf(Race.Me));
        return his > 0 && mine > 0 && his < mine != (goal.Reason == GoalReason.CarAheadIsInReach) && (Plan is { Stops.Count: > 0 } || PlanOf(goal.Car).StopsOwed > 0);
    }

    public override void Reset()
    {
        // The old one may still be thinking, and it keeps some megabytes for that.
        _brain = new StrategyBrain();
        _pits.Reset();
        _field.Reset();
        _saving.Reset();
        _sun.Clear();
        (_agreed, _input, _nextLook, _lastRun, _dueAt, _sudden, _seen, _sunSeen) = ([], null, 0, double.NegativeInfinity, double.NaN, double.NaN, Race.Events.LastNumber, double.NegativeInfinity);
        (_lap, _total, _safe, _yellows, _made, _stopLap, _running, _begun, _closed) = (default, -1, -1, 0, -1, -1, false, false, false);
        (_reckoned, _likelierSince) = (-1, int.MaxValue);
        (PitLoss, Saving, Letters, _kind, _kindSince) = (Reading.Unknown, null, [], Model.TyreKind.Unknown, double.NegativeInfinity);
        Take(new StrategyAnswer());
    }

    public override void Forget(int car) => _field.Forget(car);

    public override void Begin()
    {
        _pits.Begin();
        _field.Ranges.Begin();
    }

    public override void Store()
    {
        _pits.Store();
        _field.Ranges.Store();
        _saving.Store();
    }

    public override void Update()
    {
        Listen();
        // The app was gone, or the game stood still: anything may have happened.
        if (Race.Session.Away > 0) ThinkAgain();
        // Behind the safety car the pits open in the middle of a lap.
        if (_closed == Frame.PitsOpen) ThinkAgain();
        _closed = !Frame.PitsOpen;
        var me = Race.Me;
        if (me >= 0 && Race.Pits[me].InLane) _pits.Watch();
        _field.Lifts.Watch();
        if (Race.Now >= _nextLook)
        {
            _nextLook = Race.Now + LookEvery;
            _pits.FindCrew();
            PitLoss = me >= 0 && (Race.Fuel.Available || Info.PlayerCar.TankLitres > 0) ? new Reading(_pits.Loss(_pits.FullStop), _pits.Trust) : Reading.Unknown;
            _field.Look();
            NetPosition = Race.Session.IsRace ? _field.CountPlaces() : 0;
            WatchSun();
            if (Race.Finish.LapsTotal != _total || Race.Finish.LapsTotalSafe != _safe) ThinkAgain();
            (_total, _safe) = (Race.Finish.LapsTotal, Race.Finish.LapsTotalSafe);
        }
        if (me < 0) return;
        // Under a yellow and while the track changes nobody can know how hard to drive: the word goes at once, not with the next lap. A tank that is short is short in the rain, too.
        var nobodyKnows = Race.Session.Neutralised || (Goal.Kind != GoalKind.Save && Race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter);
        // And what he had to save he has saved when his crew fills the tank.
        var isServed = Goal.Kind == GoalKind.Save && Race.Pits.Mine.Step >= StopStep.Work;
        if (Goal.Kind != GoalKind.None && (nobodyKnows || isServed)) (Goal, _wish) = (PaceGoal.None, default);
        CountStops(Race.Pits[me]);
        Think(me);
    }

    /// <summary>A stop that is made leaves the plan at once, or it would call him in again on the lap out: the next run comes only when he is out of the lane.</summary>
    private void CountStops(CarPits pits)
    {
        var isMade = pits.Count >= 0 ? pits.Count > _made && _made >= 0 : pits.LastStopLap > _stopLap;
        (_made, _stopLap) = (pits.Count, pits.LastStopLap);
        if (!isMade || Plan is not { Stops.Count: > 0 } plan) return;
        var options = new StopOption[Options.Count];
        for (var i = 0; i < options.Length; i++)
        {
            options[i] = Options[i] with { Stops = [.. Options[i].Stops.Skip(1)] };
            if (ReferenceEquals(Options[i], plan)) Plan = options[i];
        }
        (Options, Window, Doors) = (options, Plan.Stops.Count == 0 ? (0, 0) : (-1, -1), []);
        _field.OwnStops = [.. _field.OwnStops?.Skip(1) ?? []];
        Next = [.. Next.Where(mark => mark.Kind is not (NextKind.StopWindow or NextKind.PlannedStop))];
    }

    /// <summary>What has happened since the last frame, and is it a reason to think again?</summary>
    private void Listen()
    {
        while (Race.Events.TryNext(ref _seen, out var news))
        {
            var isMine = news.Car >= 0 && news.Car == Race.Me;
            switch (news.Kind)
            {
                // The last stop in the book is this visit, unless the car came from the garage. How long it stood may be unknown.
                case RaceEventKind.PitExited when Race.Pits[news.Car].Stops is [.., var stop] && stop.EnteredAt.Equals(Race.Pits[news.Car].EnteredAt):
                    var stops = Race.Pits[news.Car].Stops;
                    _pits.TakeStop(news.Car, stop, _field.TakeStop(news.Car, stop, stop.Lap - (stops.Length > 1 ? stops[^2].Lap : 0)));
                    if (isMine || Race.SameClass(news.Car, Race.Me)) ThinkAgain();
                    break;
                case RaceEventKind.LapCompleted:
                    if ((Race.Laps[news.Car].All[^1].Marks & LapMarks.Out) != 0) _pits.TakeOutLap(news.Car);
                    if (Race.Session is { IsRace: true, Racing: true }) _field.TakeLap(news.Car, news.Lap);
                    if (!isMine) break;
                    _saving.TakeLap(Race.Laps[news.Car].All[^1]);
                    ThinkAgain();
                    break;
                case RaceEventKind.LapAnalysed: _saving.TakeDriving(Race.Driving.LastLap); break;
                case RaceEventKind.CautionStarted:
                    _yellows++;
                    ThinkAgain();
                    break;
                case RaceEventKind.PenaltyGiven or RaceEventKind.PenaltyServed when isMine:
                case RaceEventKind.PitEntered or RaceEventKind.Retired when Race.SameClass(news.Car, Race.Me):
                case RaceEventKind.GreenFlag or RaceEventKind.CautionEnded or RaceEventKind.WetnessChanged or RaceEventKind.RainStarted or RaceEventKind.RainStopped or RaceEventKind.CrossoverNear: ThinkAgain(); break;
            }
        }
    }

    private void ThinkAgain() => _dueAt = double.IsNaN(_dueAt) ? Race.Now + Settles : _dueAt;

    /// <summary>
    /// Once per lap at the line, and when something important has happened. Not before the car is out of the pits and its stop is counted: until
    /// then that stop is still in the plan. And not while the game does not show the car: nobody knows then which lap it is on.
    /// </summary>
    private void Think(int me)
    {
        if (Race.Session is { IsRace: true, Racing: true } && (!Frame.PlayerCar.InWorld || Race.Pits[me].IsIn)) return;
        if (Race.Laps[me].Finished)
        {
            if (Plan is not null) Take(new StrategyAnswer());
            return;
        }
        // The counter of a game can go wild for a moment.
        if (_lap.Take(Frame.PlayerCar.Lap, Race.Now, Settles, out _)) _dueAt = double.MinNumber(_dueAt, Race.Now);
        if (_running || Race.Now - _lastRun < RunEvery || !(Race.Now >= _dueAt || (Plan is null && Race.Now - _lastRun > WhileUnknown))) return;
        (_dueAt, _lastRun) = (double.NaN, Race.Now);
        if (LookAround() is { } input) Ask(input);
        else Take(new StrategyAnswer());
    }

    /// <summary>Apart from <see cref="Think"/>: what the worker is given would else be made on every frame.</summary>
    private void Ask(StrategyInput input)
    {
        _running = true;
        Race.InBackground(() => _brain.Solve(input), answer =>
        {
            _running = false;
            _input = input;
            Take(answer);
        }, () => _running = false);
    }

    private void Take(StrategyAnswer answer)
    {
        var changed = Plan is { } old && answer.Plan is { } now && (old.Stops.Count != now.Stops.Count || (now.Stops is [var next, ..] && Math.Abs(next.Lap - old.Stops[0].Lap) > 1));
        // Outside of races there is only the plan for the race to come.
        var isRace = Race.Session is { IsRace: true };
        var lap = Race.Me < 0 ? 0 : Frame.PlayerCar.Lap;
        if (answer.Plan is not { Stops: [{ Lap: var first }, ..] } || first > lap) _sudden = double.NaN;
        else if (double.IsNaN(_sudden)) _sudden = Plan is { Stops: [{ Lap: var expected }, ..] } && expected <= lap + 1 ? double.NegativeInfinity : Race.Now;
        (Options, Plan, Window) = isRace ? (answer.Options, answer.Plan, answer.Window) : ([], null, (-1, -1));
        _wish = answer.Wish;
        (Rejoin, FreeTyres, Goal, Doors) = isRace ? (answer.Rejoin, answer.FreeTyres, answer.Goal, answer.Doors) : ([], 0, PaceGoal.None, []);
        if (answer.Letters.Count > 0 || !_begun) Letters = answer.Letters;
        if (!_begun) _agreed = [.. answer.Letters.Select(letter => new AgreedPlan(letter.Letter, StrategyBrain.KindsOf(letter.Plan)))];
        _field.OwnStops = isRace && answer.Plan is not null ? answer.StopSeconds : null;
        if (answer.Plan is { Stops: [var stop, ..] }) _field.TakesTyres = stop.Tyres != Model.TyreMark.Unknown;
        Saving = isRace ? _saving.BillOf(answer) : null;
        Next = isRace && answer.Plan is not null && _input is { } input ? ComingUp(input) : [];
        if (changed && isRace) Race.Events.Add(RaceEventKind.StrategyChanged, Race.Me, value: Plan!.Stops.Count, before: Plan.Stops is [var stopNow, ..] ? stopNow.Lap : float.NaN);
        _begun |= isRace && Race.Session.Racing && Frame.HasPlayer && Frame.PlayerCar.LapsCompleted >= 1;
    }
}
