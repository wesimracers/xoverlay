using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>The one thing that matters in this minute, most important first.</summary>
public enum NowKind : byte
{
    None,
    /// <summary>
    /// A penalty to serve, a repair flag, a warning for cutting: <see cref="CarStatusBoard"/> says which. Count = open penalties,
    /// Value = seconds to stand when the game says it.
    /// </summary>
    Penalty,
    /// <summary>
    /// From the pit entry to the exit, see <see cref="PitBook.Mine"/>. Value = metres to the box, then seconds of work left, then metres to the end of the lane.
    /// Measured = metres of a way he has driven before.
    /// </summary>
    PitLane,
    /// <summary>The plan says so (Estimated), or the tank does not last another lap (Measured). Seconds until the pit entry, Value = litres to add, Before = percent of energy (LMU).</summary>
    BoxThisLap,
    /// <summary>Cars that the player meets. Count = how many together, Value = 1 when they are of one class, else 2: then they are "three cars".</summary>
    FasterBehind,
    SlowerAhead,
    /// <summary>Place = where the stretch begins, Value = lap fraction where it ends, Count = cars that felt it. Seconds 0 = in it.</summary>
    Slippery,
    /// <summary>A fight for position. Seconds = the gap, positive = he is ahead. Value = his place in class. Place = where the driver is quicker.</summary>
    Fight,
    /// <summary>As Fight, but whoever is in front makes no difference at the flag. Before = laps he is ahead (+) or behind (-).</summary>
    NotYourRace,
    /// <summary>For some seconds after a stop or a yellow. Before and Value = class position. Car = the class leader when he has stopped meanwhile.</summary>
    Changed,
    /// <summary>Value = seconds per lap the other kind of tyre would bring, Before = (float)<see cref="TyreKind"/> of it, Count = cars on it.</summary>
    OtherTyres,
    /// <summary>Any lap from Before to Value is as good as the other. Told for some seconds when it opens.</summary>
    StopWindow,
}

/// <param name="Count">Cars in the group.</param>
/// <param name="Seconds">Until it happens, or the gap. NaN when it makes no sense.</param>
/// <param name="Place">Kind Unknown when we do not know it well enough to name it.</param>
public readonly record struct NowTopic(NowKind Kind, int Car, int Count, float Seconds, Place Place, float Value, float Before, Trust Trust)
{
    public static readonly NowTopic None = new(NowKind.None, -1, 0, float.NaN, default, float.NaN, float.NaN, Trust.Unknown);

    /// <summary>It tells the driver to do something. Such a topic goes at the moment it is not true any more.</summary>
    internal bool IsOrder => Kind is NowKind.Penalty or NowKind.PitLane or NowKind.BoxThisLap;
}

/// <summary>
/// Chooses what the driver should know right now. The panel shows it and the engineer takes his subject from it, so voice
/// and screen never disagree. A topic stays at least five seconds; only penalty, pit lane, box and faster cars cut in. Its
/// numbers change once per second at most, in corners every other second, and while the driver brakes only orders change anything.
/// </summary>
public sealed class NowBoard(RaceState race) : RaceModule(race)
{
    /// <summary>Seconds. A topic stays Shortest, and its numbers change once in NumbersEvery or InCorners.</summary>
    private const double Every = 0.2, Shortest = 5, NumbersEvery = 1, InCorners = 2, ShowChange = 8;
    /// <summary>
    /// Seconds. A duel is one from DuelFrom on and ends after DuelBreak. Two cars can drive behind each other for an hour, and the
    /// gap is in the Relative all the time: here the duel is told when it begins, and with the same car again only much later.
    /// </summary>
    private const double DuelFrom = 8, DuelBreak = 2, ShowFight = 20, ShowNotYours = 10, SameDuel = 180;
    /// <summary>
    /// Seconds. What stays true for many laps is told when it begins. It counts as told when it has stood there so long in one
    /// piece: a faster car that cuts in makes it begin again.
    /// </summary>
    private const double ToldAfter = 20;
    /// <summary>
    /// Seconds before a meeting, a slippery stretch and the pit entry. A call for the box later than LastCall would only cause an
    /// accident, and slower cars nearer than InSight he sees himself.
    /// </summary>
    private const float FasterFrom = 12, SlowerFrom = 8, InSight = 3, SlipperyFrom = 20, BoxFrom = 40, LastCall = 6;
    /// <summary>What is on the panel stays until the number is this much past its limit, or it would come and go.</summary>
    private const float Play = 2;
    private const float Close = 1, StillClose = 1.3f, QuickerBy = 0.05f;
    /// <summary>Seconds a lap. From here other tyres are news, and again when they pay so much more: he may have good reasons to stay out until his stop.</summary>
    private const float WorthChanging = 0.3f, PayMore = 1;
    /// <summary>Until when each car was told as a duel.</summary>
    private readonly double[] _toldUntil = new double[Frame.MaxCars];
    private double _next, _changedAt, _changeUntil, _duelSince, _duelSeen;
    private long _seen;
    private int _duel = -1, _quickerSince = -1;
    private Place _quicker;
    private float _standFor = float.NaN, _gainTold = float.NaN;
    private bool _windowTold;
    private (int Place, int Leader, double At) _beforeStop, _beforeYellow, _before;

    public NowTopic Topic { get; private set; } = NowTopic.None;
    /// <summary>Our clock when this topic began.</summary>
    public double Since { get; private set; }

    public override void Reset()
    {
        Topic = NowTopic.None;
        (Since, _next, _changedAt, _changeUntil, _duelSince, _duelSeen) = (0, 0, 0, 0, 0, 0);
        (_seen, _duel, _quickerSince, _quicker, _standFor, _gainTold, _windowTold) = (Race.Events.LastNumber, -1, -1, default, float.NaN, float.NaN, false);
        _beforeStop = _beforeYellow = _before = default;
        Array.Fill(_toldUntil, double.NegativeInfinity);
    }

    public override void Forget(int car) => _toldUntil[car] = double.NegativeInfinity;

    public override void Update()
    {
        var me = Race.Me;
        Listen(me);
        if (me < 0 || !Frame.Player.Driving || !Frame.PlayerCar.InWorld)
        {
            if (Topic.Kind != NowKind.None) Show(NowTopic.None);
            return;
        }
        // In the pit lane every metre counts.
        if (Race.Now < _next && Race.Pits.Mine.Step == StopStep.None && Topic.Kind != NowKind.PitLane) return;
        _next = Race.Now + Every;
        WatchDuel(me);
        Consider(Choose(me));
    }

    private void Show(in NowTopic topic) => (Topic, Since, _changedAt) = (topic, Race.Now, Race.Now);

    /// <summary>
    /// While he brakes, slides or steers hard nothing moves in the corner of his eye. In corners he spends half of every lap, up to twenty
    /// seconds in a row: a number that stands through all of them would be wrong at the end, so it may change now and then.
    /// </summary>
    private bool KeepsStill => Race.Track.Load > TrackModel.BusyFrom || (Race.Track.Busy && Race.Now - _changedAt < InCorners);

    private void Consider(in NowTopic wanted)
    {
        if (KeepsStill && !wanted.IsOrder)
        {
            if (Topic.IsOrder) Show(NowTopic.None);
            return;
        }
        if (IsSame(wanted, Topic))
        {
            if (wanted == Topic || (wanted.Kind != NowKind.PitLane && Race.Now - _changedAt < NumbersEvery)) return;
            (Topic, _changedAt) = (wanted, Race.Now);
            return;
        }
        var cutsIn = wanted.Kind is > NowKind.None and <= NowKind.FasterBehind && wanted.Kind < Topic.Kind;
        if (cutsIn || Topic.Kind == NowKind.None || Topic.IsOrder || Race.Now - Since >= Shortest) Show(wanted);
    }

    /// <summary>The same story with newer numbers.</summary>
    private static bool IsSame(in NowTopic one, in NowTopic other) => one.Kind == other.Kind && one.Kind switch
    {
        // The first car of a group has passed and the next one becomes the first. Another group is some seconds further away.
        NowKind.FasterBehind or NowKind.SlowerAhead => one.Car == other.Car || one.Seconds < other.Seconds + Play,
        NowKind.Fight or NowKind.NotYourRace => one.Car == other.Car,
        NowKind.Slippery => MathF.Abs(one.Place.Fraction - other.Place.Fraction) < 0.05f,
        _ => true,
    };

    private NowTopic Choose(int me)
    {
        // The race is over for him: whoever is behind him now does not matter.
        if (Race.Laps[me].Finished) return NowTopic.None;
        _ = IsPenalty(me, out var topic) || IsPitLane(out topic) || IsBox(me, out topic) || IsFaster(out topic) || IsSlower(out topic) || IsSlippery(me, out topic)
            || IsDuel(out topic) || IsChange(out topic) || IsOtherTyres(me, out topic) || IsWindow(out topic);
        return topic;
    }

    // ---- what he has to do ----

    private bool IsPenalty(int me, out NowTopic topic)
    {
        topic = NowTopic.None;
        var status = Race.Status[me];
        if (status is not (CarStatus.Disqualified or CarStatus.Penalty or CarStatus.MustRepair or CarStatus.CutWarning)) return false;
        // Whoever comes in for a repair or to stand needs to find his box.
        if (Race.Pits.Mine.Step != StopStep.None && (status == CarStatus.MustRepair || Race.Status.LastPenalty(me).Kind == PenaltyKind.StopAndGo)) return false;
        topic = topic with { Kind = NowKind.Penalty, Car = me, Count = Math.Max(0, Race.Status.OpenPenalties(me)), Value = _standFor, Trust = Trust.Measured };
        return true;
    }

    private bool IsPitLane(out NowTopic topic)
    {
        topic = NowTopic.None;
        var stop = Race.Pits.Mine;
        // In practice nobody hurries him out of his box.
        if (stop.Step == StopStep.None || (stop.Step is StopStep.Go or StopStep.Optional && Race.Session.Kind is not (SessionKind.Race or SessionKind.Qualifying))) return false;
        var value = stop.Step switch { StopStep.In => InSteps(stop.ToBox), StopStep.Out => InSteps(stop.ToExit), _ => MathF.Ceiling(stop.WorkLeft) };
        topic = topic with { Kind = NowKind.PitLane, Car = Race.Me, Value = value, Trust = stop.Step == StopStep.In && Race.Pits.KnowsTheWay ? Trust.Measured : Trust.Estimated };
        return true;

        static float InSteps(float metres) => MathF.Ceiling(metres / 5) * 5;
    }

    private bool IsBox(int me, out NowTopic topic)
    {
        topic = NowTopic.None;
        ref readonly var car = ref Frame.PlayerCar;
        // Until the first car has shown the way into the pits: the line.
        var entry = Race.Track.PitEntry is >= 0 and var seen ? seen : 1;
        var way = entry - car.LapFraction;
        if (!Race.Session.Racing || !Frame.PitsOpen || !(way > 0)) return false;
        var seconds = Race.Curves.Seconds(me, car.LapFraction, entry).Value;
        if (!(seconds <= BoxFrom) || (Topic.Kind != NowKind.BoxThisLap && seconds < LastCall)) return false;
        var planned = Race.Strategy is { CallsIn: true, Plan.Stops: [var first, ..] } && first.Lap == car.Lap ? first : default;
        if (planned == default && !RunsDry(way)) return false;
        topic = topic with
        {
            Kind = NowKind.BoxThisLap, Car = me, Seconds = MathF.Ceiling(seconds), Trust = planned == default ? Trust.Measured : Trust.Estimated,
            Value = Amount(planned.Fuel, Race.Fuel), Before = Amount(planned.Energy, Race.Energy),
        };
        return true;

        static float Amount(float planned, ResourcePlan plan) => planned > 0 ? planned : plan.ToAdd > 0 ? plan.ToAdd : float.NaN;
    }

    /// <summary>
    /// Fuel or energy lasts to the pits at the end of this lap, but not once more round, and the flag is further away than that. The strategist
    /// may count with a driver who saves; without him the reserve stays in the tank. On the last lap the flag is as near as the pits.
    /// In qualifying it is that way on purpose, and a call at the end of a fast lap would cost just that lap.
    /// </summary>
    private bool RunsDry(float way)
    {
        return Race.Session.Kind != SessionKind.Qualifying && (Ends(Race.Fuel) || Ends(Race.Energy));

        bool Ends(ResourcePlan plan) => plan.Available && (Race.Strategy.Plan is null ? plan.LapsLeft : plan.LapsAtMost) is var laps && laps < way + 1
            && !(Race.Finish.LapsToGo <= Math.Max(laps, 1.05f - Frame.PlayerCar.LapFraction));
    }

    // ---- what comes towards him ----

    private bool IsFaster(out NowTopic topic)
    {
        topic = NowTopic.None;
        foreach (ref readonly var item in Race.Traffic.FasterBehind)
            if (item.MeetsIn <= FasterFrom + (Topic.Kind == NowKind.FasterBehind ? Play : 0)) return Meets(NowKind.FasterBehind, item, out topic);
        return false;
    }

    /// <summary>A single slower car on a straight is no news for anybody.</summary>
    private bool IsSlower(out NowTopic topic)
    {
        topic = NowTopic.None;
        foreach (ref readonly var item in Race.Traffic.SlowerAhead)
        {
            var isOn = Topic.Kind == NowKind.SlowerAhead && Topic.Car == item.Car && item.MeetsIn <= SlowerFrom + Play;
            if (isOn || (item.MeetsIn is >= InSight and <= SlowerFrom && (item.GroupSize > 1 || Race.Track.CornerAt(item.MeetsAt) is not null))) return Meets(NowKind.SlowerAhead, item, out topic);
        }
        return false;
    }

    private bool Meets(NowKind kind, in TrafficItem item, out NowTopic topic)
    {
        topic = NowTopic.None with
        {
            Kind = kind, Car = item.Car, Count = item.GroupSize, Seconds = MathF.Round(item.MeetsIn), Place = item.PlaceSure ? Race.Track.PlaceAt(item.MeetsAt) : default,
            Value = item.Mixed ? 2 : 1, Trust = Trust.Estimated,
        };
        return true;
    }

    private bool IsSlippery(int me, out NowTopic topic)
    {
        topic = NowTopic.None;
        var (here, nearest) = (Frame.PlayerCar.LapFraction, SlipperyFrom);
        foreach (ref readonly var stretch in Race.Field.Slippery)
        {
            var (length, into) = (stretch.To - stretch.From, here - stretch.From);
            var seconds = into - MathF.Floor(into) < length - MathF.Floor(length) ? 0 : Race.Curves.Seconds(me, here, stretch.From).Value;
            if (!(seconds <= nearest)) continue;
            nearest = seconds;
            topic = new(NowKind.Slippery, -1, stretch.Cars, MathF.Round(seconds), Race.Track.PlaceAt(stretch.From), stretch.To, float.NaN, Trust.Measured);
        }
        return topic.Kind != NowKind.None;
    }

    // ---- who is close ----

    /// <summary>A car of the own class within a second for eight seconds, not in the crowd of the first lap. One that was there stays the one until it is clearly gone.</summary>
    private void WatchDuel(int me)
    {
        var car = Race.Session is { IsRace: true, Phase: SessionPhase.Racing, Neutralised: false } && Frame.PlayerCar.LapsCompleted > 0 && !Race.Pits[me].InLane ? Closest() : -1;
        if (car >= 0) _duelSeen = Race.Now;
        if (car != _duel && (car >= 0 || Race.Now - _duelSeen >= DuelBreak)) (_duel, _duelSince, _quickerSince) = (car, Race.Now, -1);
    }

    private int Closest()
    {
        var (ahead, gapAhead) = Rival(Race.Relative.Ahead);
        var (behind, gapBehind) = Rival(Race.Relative.Behind);
        if ((ahead == _duel && gapAhead <= StillClose) || (behind == _duel && gapBehind <= StillClose)) return _duel;
        return gapAhead <= Close && !(gapBehind < gapAhead) ? ahead : gapBehind <= Close ? behind : -1;

        (int Car, float Gap) Rival(ReadOnlySpan<RelativeRow> rows)
        {
            foreach (ref readonly var row in rows)
                if (row.Role is RelativeRole.Rival or RelativeRole.SameClassOtherLap && !Race.Pits[row.Car].InLane) return (row.Car, MathF.Abs(row.Interval));
            return (-1, float.NaN);
        }
    }

    private bool IsDuel(out NowTopic topic)
    {
        topic = NowTopic.None;
        if (_duel < 0 || Race.Now - _duelSince < DuelFrom || !Race.Relative.TryRow(_duel, out var row)) return false;
        var place = Race.Standings.PlaceOf(_duel);
        var threat = Race.Strategy.PlanOf(_duel).Threat;
        topic = topic with { Kind = NowKind.Fight, Car = _duel, Seconds = row.Interval, Value = place > 0 ? place : float.NaN, Before = row.LapsApart, Trust = row.Trust };
        // Without the strategist only the next car for position is sure to be his race, and of nobody can be said that he is not.
        if (threat >= 0.1f || (float.IsNaN(threat) && row.LapsApart == 0 && place > 0 && Math.Abs(place - Race.Standings.PlaceOf(Race.Me)) == 1))
        {
            topic = topic with { Place = Quicker(_duel) };
            if (IsNews(_duel, ShowFight)) return true;
        }
        if (threat < 0.05f && row.LapsApart != 0)
        {
            topic = topic with { Kind = NowKind.NotYourRace };
            if (IsNews(_duel, ShowNotYours)) return true;
        }
        topic = NowTopic.None;
        return false;
    }

    /// <summary>The time for telling runs from the moment at which he can read it.</summary>
    private bool IsNews(int car, double seconds)
    {
        ref var until = ref _toldUntil[car];
        if (Race.Now - until > SameDuel && !Race.Track.Busy) until = Race.Now + seconds;
        return Race.Now < until;
    }

    /// <summary>The twentieth of the lap where he beats the other by most on their last laps. Looked at once per lap.</summary>
    private Place Quicker(int car)
    {
        const int piece = PaceCurves.Cells / 20;
        var lap = Frame.PlayerCar.LapsCompleted;
        if (_quickerSince == lap) return _quicker;
        (_quickerSince, _quicker) = (lap, default);
        var mine = Race.Curves.CellTimes(Race.Me);
        var his = Race.Curves.CellTimes(car);
        if (mine.IsEmpty || his.IsEmpty) return default;
        var most = QuickerBy;
        for (var from = 0; from < PaceCurves.Cells; from += piece / 2)
        {
            var gain = 0f;
            for (var i = 0; i < piece; i++) gain += his[(from + i) % PaceCurves.Cells] - mine[(from + i) % PaceCurves.Cells];
            if (gain < most) continue;
            (most, _quicker) = (gain, Race.Track.PlaceAt((from + (piece / 2)) % PaceCurves.Cells / (float)PaceCurves.Cells));
        }
        return _quicker;
    }

    // ---- what he has missed, and what he may decide ----

    /// <summary>Notes the places before a stop and before a yellow, because after it the driver asks what has changed.</summary>
    private void Listen(int me)
    {
        while (Race.Events.TryNext(ref _seen, out var news))
        {
            var mine = news.Car >= 0 && news.Car == me;
            switch (news.Kind)
            {
                case RaceEventKind.PenaltyGiven when mine: _standFor = news.Value > 0 ? news.Value : float.NaN; break;
                case RaceEventKind.PitEntered when mine: _beforeStop = Places(news.SessionTime); break;
                case RaceEventKind.CautionStarted: _beforeYellow = Places(news.SessionTime); break;
                case RaceEventKind.CautionEnded: Tell(ref _beforeYellow); break;
            }
        }
        // The news that he has left the pits comes a second late: another topic would have taken the panel by then.
        if (_beforeStop.Place > 0 && me >= 0 && !Race.Pits[me].InLane) Tell(ref _beforeStop);

        (int, int, double) Places(double at)
        {
            if (me < 0 || !Race.Session.IsRace) return default;
            var leader = Race.Standings.Mine is { Rows: [var first, ..] } ? first.Car : -1;
            return (Race.Standings.PlaceOf(Race.Me), leader == me ? -1 : leader, at);
        }

        void Tell(ref (int, int, double) before)
        {
            (_before, before) = (before, default);
            if (_before.Place > 0) _changeUntil = Race.Now + ShowChange;
        }
    }

    private bool IsChange(out NowTopic topic)
    {
        topic = NowTopic.None;
        if (Race.Now >= _changeUntil || Race.Standings.PlaceOf(Race.Me) <= 0) return false;
        var hasStopped = _before.Leader >= 0 && Race.Pits[_before.Leader].EnteredAt > _before.At - ShowChange;
        topic = topic with { Kind = NowKind.Changed, Car = hasStopped ? _before.Leader : -1, Value = Race.Standings.PlaceOf(Race.Me), Before = _before.Place, Trust = Trust.Measured };
        return true;
    }

    private bool IsOtherTyres(int me, out NowTopic topic)
    {
        topic = NowTopic.None;
        var tyres = Race.Weather.Crossover;
        // For some laps after a change nobody believes the game what the car is on; whoever has just taken these tyres knows better.
        var hasThem = tyres.Better == Race.Tyres.Kind(me) || tyres.Better == TyreMark.KindOf(Frame.PlayerCar.Tyre);
        if (hasThem) _gainTold = float.NaN;
        if (hasThem || tyres.Better == TyreKind.Unknown || Race.Strategy.OtherTyresPass) return false;
        if (IsTold(NowKind.OtherTyres)) _gainTold = tyres.Gain;
        if (!(tyres.Gain > (Topic.Kind == NowKind.OtherTyres ? 0 : WorthChanging)) || tyres.Gain < _gainTold + PayMore) return false;
        topic = topic with { Kind = NowKind.OtherTyres, Count = tyres.Cars, Value = MathF.Round(tyres.Gain, 1), Before = (float)tyres.Better, Trust = tyres.Trust };
        return true;
    }

    private bool IsTold(NowKind kind) => Topic.Kind == kind && Race.Now - Since >= ToldAfter;

    private bool IsWindow(out NowTopic topic)
    {
        topic = NowTopic.None;
        var (first, last) = Race.Strategy.Window;
        // On its last lap there is nothing to choose any more: "any lap 27–27" beside "box this lap" would be two answers.
        var isOpen = first > 0 && Frame.PlayerCar.Lap >= first && Frame.PlayerCar.Lap < last;
        // Until it closes it stands in the quiet line.
        _windowTold = isOpen && (_windowTold || IsTold(NowKind.StopWindow));
        if (!isOpen || _windowTold) return false;
        topic = topic with { Kind = NowKind.StopWindow, Value = last, Before = first, Trust = Trust.Estimated };
        return true;
    }
}
