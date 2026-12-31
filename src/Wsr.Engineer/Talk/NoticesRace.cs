using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>Push, hold or save: said when the word changes, but not with every mood. Only a danger from behind and a tank that does not reach the flag break in after three laps.</summary>
internal sealed class GoalNotice() : Notice("how-hard-to-drive")
{
    private const int LapsBetween = 3, LapsAhead = 10;
    private const double Between = 540;
    /// <summary>Who has to save so many times as much per lap as he was told has not saved enough. And litres (or percent of energy) to the flag that are not worth a word when they are in the reserve.</summary>
    private const float MuchMore = 1.5f, Hardly = 0.5f;
    private GoalKind _told;
    private int _toldOn;
    private double _toldAt;
    private float _toSave;

    public override void Reset() => (_told, _toldOn, _toldAt, _toSave) = (GoalKind.None, -LapsBetween, double.NegativeInfinity, 0);

    /// <summary>With another tank "save" is another matter than in the stint before.</summary>
    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (_told == GoalKind.Save && happened.Kind == RaceEventKind.PitExited && happened.Car == race.Me && !(happened.Before < 2)) (_told, _toSave) = (GoalKind.None, 0);
    }

    public override void Look(RaceState race)
    {
        var goal = race.Strategy.Goal;
        var isHair = goal.Reason == GoalReason.SavingReachesTheFlag && goal.Amount * race.Finish.LapsToGo < Hardly && race.Scarcer.Level >= race.Scarcer.PerLap * race.Finish.LapsToGo;
        var isSoon = LapOf(race) - _toldOn < LapsBetween || (goal.Reason is not (GoalReason.CarBehindIsAThreat or GoalReason.SavingReachesTheFlag) && race.Now - _toldAt < Between);
        var isNews = goal.Kind != _told || (goal.Reason == GoalReason.SavingReachesTheFlag && goal.Amount > MuchMore * _toSave);
        if (!IsRacing(race) || IsBetweenStints(race) || goal.Kind == GoalKind.None || !isNews || isSoon || isHair || !IsWhereHeSays(race, goal)) Drop();
        else if (goal.Kind == GoalKind.Hold) Want(race, "goal.hold", AsLongAsTrue, new(goal.Car), forecast: new(LapsAhead * LapTime(race), Low: race.Strategy.NetPosition));
        // Every lap that he drives as before makes it harder.
        else Want(race, goal.Kind == GoalKind.Push ? "goal.push" : "goal.save", AsLongAsTrue, new(goal.Car), urgency: goal.Reason == GoalReason.SavingReachesTheFlag ? 2 : -1);
    }

    /// <summary>
    /// The driver takes "the car behind" for the one in his mirror. The strategist counts everybody's stops: his can be one that is in the pits, or one
    /// with two others between. When only the stops bring the two together, the sentence says so.
    /// </summary>
    private static bool IsWhereHeSays(RaceState race, in PaceGoal goal) =>
        goal.Car < 0 || race.Strategy.MeetsAfterStops(goal) || (goal.Car == Neighbour(race, goal.Reason == GoalReason.CarBehindIsAThreat ? 1 : -1) && !race.Pits[goal.Car].InLane);

    protected override void Over(RaceState race, Remark remark) =>
        (_told, _toldOn, _toldAt, _toSave) = (remark.Call switch { "goal.push" => GoalKind.Push, "goal.hold" => GoalKind.Hold, _ => GoalKind.Save }, LapOf(race), race.Now, race.Strategy.Goal.Amount);

    /// <summary>"Hold" was right when nobody has taken his place meanwhile, all stops counted.</summary>
    public override Verdict? Judge(RaceState race, Remark remark)
    {
        var place = race.Strategy.NetPosition;
        return place > 0 && remark.Forecast!.Value.Low > 0 && place > remark.Forecast.Value.Low ? false : IsDue(race, remark) ? true : null;
    }
}

/// <summary>The car of his class that is close: not his race at all, somebody who still has to stop, or a fight, and where he is stronger. At most three an hour.</summary>
internal sealed class FightNotice() : Notice("fights")
{
    private const double PerCar = 1800, FightsFor = 20, NewsFor = 40;
    /// <summary>
    /// Seconds on the road to a car that is not his race: he hears of it while he comes closer to it, before he is there. Nearer than that he has made up his mind, and behind him it is no news at all.
    /// </summary>
    private const float ComesFrom = 3, IsThere = 1, Closer = 0.08f;
    private const double LooksEvery = 2, WordFor = 6;
    /// <summary>Seconds: the crowd of the first lap has sorted itself out, and he has heard of his place.</summary>
    private const double AfterTheStart = 60;
    private const int PerHour = 3, InSprint = 2;
    private const float StillNear = 2.5f;
    /// <summary>Laps to go: then he hears that it is the last one.</summary>
    private const float TooLate = 1.3f;
    /// <summary>Chance to be in front of him at the flag from which on nobody has to fight.</summary>
    private const float SureEnough = 0.75f;
    private readonly double[] _toldAt = new double[Frame.MaxCars], _newest = new double[PerHour];
    private int _rival, _oldest, _close;
    /// <summary>What he has said of the last one: "the car behind", and the place. The same words about another car would sound like a mistake.</summary>
    private (bool Behind, int Place) _said;
    private double _since;
    /// <summary>The car in front that is not his race, and how far it was at the last look.</summary>
    private (int Car, float Gap, double At) _reaches = (-1, float.NaN, 0);

    /// <summary>What a rival will probably do next.</summary>
    internal Func<RaceState, int, RivalPlan> PlanOf { get; init; } = static (race, car) => race.Strategy.PlanOf(car);

    public override bool IsAboutTraffic => true;
    public override TalkLevel From(int urgency) => Waits is { Call: "race.close" } ? TalkLevel.Normal : base.From(urgency);

    public override void Reset()
    {
        Array.Fill(_toldAt, double.NegativeInfinity);
        Array.Fill(_newest, double.NegativeInfinity);
        // (_rival, _oldest, _close, _said) = (-1, 0, 0, default);  // 261231-193552 CLA
        (_rival, _oldest, _close, _said, _reaches) = (-1, 0, 0, default, (-1, float.NaN, 0));  // 261231-193552 CLA
    }

    /// <summary>
    /// As <see cref="StrategyDesk.IsNotMyRace"/>, but early in a race too, when nobody can work out yet who will be in front at the flag: a lap is only won back when there are many left.
    /// </summary>
    private static bool IsLapsAway(RaceState race, in RelativeRow row)
    {
        const int aLapDecides = 30;
        return !(race.Strategy.PlanOf(row.Car).Threat >= 0.05f) && Math.Abs(row.LapsApart) * aLapDecides > race.Finish.LapsToGo;
    }

    /// <summary>He comes up behind a car that is laps away from him: a word before he is there.</summary>
    private void Reaches(RaceState race)
    {
        if (Waits is { Call: "race.not-yours" } waits && !(race.Relative.TryRow(waits.Subject.Car, out var now) && now.Interval is >= IsThere and <= ComesFrom)) Drop();
        // The next one of his class that is laps away. A car of another class may be between them.
        var next = new RelativeRow { Car = -1 };
        if (IsRacing(race))
            foreach (ref readonly var row in race.Relative.Ahead)
            {
                if (!(row.Interval <= ComesFrom)) break;
                if (row.Interval < IsThere || row.LapsApart == 0 || !race.SameClass(row.Car, race.Me) || race.Pits[row.Car].InLane) continue;
                next = row;
                break;
            }
        if (next.Car < 0)
        {
            _reaches = (-1, float.NaN, 0);
            return;
        }
        if (next.Car != _reaches.Car) _reaches = (next.Car, next.Interval, race.Now);
        if (race.Now - _reaches.At < LooksEvery) return;
        var isCloser = _reaches.Gap - next.Interval > Closer;
        _reaches = (next.Car, next.Interval, race.Now);
        if (!isCloser || race.Now - _toldAt[next.Car] < PerCar || race.Now - _newest[_oldest] < 3600 || !IsLapsAway(race, next)) return;
        Want(race, "race.not-yours", WordFor, new(next.Car, race.Moment.Topic.Place), forecast: new(4 * 3600, Low: (float)(race.Frame.Cars[next.Car].RaceDistance - race.Frame.PlayerCar.RaceDistance)));
    }

    public override void Look(RaceState race)
    {
        // if (Waits is { } waits && (!IsNear(race, waits.Subject.Car) || (waits.Call == "race.close" && race.Finish.LapsToGo < TooLate))) Drop();  // 261231-193552 CLA
        if (Waits is { Call: not "race.not-yours" } waits && (!IsNear(race, waits.Subject.Car) || (waits.Call == "race.close" && race.Finish.LapsToGo < TooLate))) Drop();  // 261231-193552 CLA
        // In a crowd others get in between. He may be the next one again a moment later: then it counts anew.
        if (Waits is { Call: "race.close" } crowd && !IsNextToHim(race, crowd.Subject.Car))
        {
            Drop();
            _rival = -1;
        }
        Reaches(race);
        var topic = race.Moment.Topic;
        // The board shows a fight for some seconds after it is over.
        // if (!IsRacing(race) || topic.Car < 0 || topic.Kind is not (NowKind.Fight or NowKind.NotYourRace) || !IsNear(race, topic.Car))  // 261231-193552 CLA
        if (!IsRacing(race) || topic.Car < 0 || topic.Kind != NowKind.Fight || !IsNear(race, topic.Car))  // 261231-193552 CLA
        {
            if (_rival >= 0 && !IsNear(race, _rival)) _rival = -1;
            return;
        }
        if (topic.Car != _rival) (_rival, _since) = (topic.Car, race.Now);
        if (race.Now - _toldAt[topic.Car] < PerCar || race.Now - _newest[_oldest] < 3600) return;
        var about = new Facts.CallSubject(topic.Car, topic.Place);
        // if (topic.Kind == NowKind.NotYourRace) Want(race, "race.not-yours", NewsFor, about, forecast: new(4 * 3600, Low: (float)(race.Frame.Cars[topic.Car].RaceDistance - race.Frame.PlayerCar.RaceDistance)));  // 261231-193552 CLA
        // removed  261231-193552 CLA
        // In a short race the next lap brings another one.
        // else if (race.Now - _since < (IsSprint(race) ? FightsFor / 2 : FightsFor)) return;  // 261231-193552 CLA
        if (race.Now - _since < (IsSprint(race) ? FightsFor / 2 : FightsFor)) return;  // 261231-193552 CLA
        else if (LosesItInThePits(race, topic.Car)) Want(race, "race.he-stops", NewsFor, about, forecast: new(4 * 3600, Low: race.Pits[topic.Car].RealStops));
        // That he fights for a place he knows himself. Only in the crowd of a short race he may not know which of them it is.
        else if (topic.Place.HasName()) Want(race, "race.yours", NewsFor, about);
        // else if (_close < InSprint && IsSprint(race) && IsNextToHim(race, topic.Car) && Words(race, topic.Car) != _said && race.Session.TimeGone > Math.Max(AfterTheStart, LapTime(race) * 1.5) && race.Finish.LapsToGo > TooLate) Want(race, "race.close", NewsFor, about);  // 261231-193552 CLA
        else if (_close < InSprint && IsSprint(race) && IsNextToHim(race, topic.Car) && ComesTogether(race, topic.Car) && Words(race, topic.Car) != _said && race.Session.TimeGone > Math.Max(AfterTheStart, LapTime(race) * 1.5) && race.Finish.LapsToGo > TooLate) Want(race, "race.close", NewsFor, about);  // 261231-193552 CLA
    }

    private static bool IsNear(RaceState race, int car) => race.Relative.TryRow(car, out var row) && MathF.Abs(row.Interval) < StillNear;

    private static (bool Behind, int Place) Words(RaceState race, int car) =>
        (race.Frame.Cars[car].RaceDistance < race.Frame.PlayerCar.RaceDistance, Math.Min(race.Standings.PlaceOf(car), race.Standings.PlaceOf(race.Me)));

    /// <summary>They come closer to each other from lap to lap. That somebody is there he sees himself.</summary>
    private static bool ComesTogether(RaceState race, int car) =>
        race.Relative.TryRow(car, out var row) && (row.Interval > 0 ? GapHistory.Trend(race, car, race.Me, row.Interval) : GapHistory.Trend(race, race.Me, car, -row.Interval)) < 0;

    /// <summary>The next one in front or behind: in a crowd the nearest one of his class can be three places away.</summary>
    private static bool IsNextToHim(RaceState race, int car) => car == Neighbour(race, -1) || car == Neighbour(race, 1);

    /// <summary>
    /// He has to stop and the driver has not, and we have watched him from the start. In a recorded race that was no comfort: he won three seconds on
    /// every lap, and was in front again after his stop.
    /// </summary>
    private bool LosesItInThePits(RaceState race, int car)
    {
        if (race.Strategy.Plan is not { Stops.Count: 0 } || !race.Pits[car].Complete || PlanOf(race, car) is not { MustStopIn: >= 0, Threat: var changes }) return false;
        return race.Frame.Cars[car].RaceDistance > race.Frame.PlayerCar.RaceDistance ? changes > SureEnough : changes < 1 - SureEnough;
    }

    protected override void Over(RaceState race, Remark remark)
    {
        _toldAt[remark.Subject.Car] = race.Now;
        if (remark.Fate != Fate.Said) return;
        if (remark.Call == "race.close") (_close, _said) = (_close + 1, Words(race, remark.Subject.Car));
        _newest[_oldest] = race.Now;
        _oldest = (_oldest + 1) % PerHour;
    }

    public override Verdict? Judge(RaceState race, Remark remark)
    {
        var (car, before) = (remark.Subject.Car, remark.Forecast!.Value.Low);
        if (remark.Call != "race.not-yours") return race.Pits[car].RealStops > before ? true : race.Laps[car].Finished ? false : null;
        var now = race.Frame.Cars[car].RaceDistance - race.Frame.PlayerCar.RaceDistance;
        return !race.Laps[race.Me].Finished || double.IsNaN(now) ? null : now > 0 == before > 0;
    }
}

/// <summary>What the next cars of his class do, when it changes his own race: at most twice per stint.</summary>
internal sealed class RivalNotice() : Notice("rivals")
{
    private const int PerStint = 2;
    /// <summary>Seconds to a car whose stop or damage matters, that comes back close, that he follows or that follows him, and that he sees right in front of him.</summary>
    private const float Matters = 25, Beside = 6, InTouch = 8, InSight = 1;
    private const float SoonOut = 5, LaterBy = 2;

    [Flags]
    private enum Known : byte { None = 0, Damaged = 1, MustStop = 2, Saves = 4 }

    /// <summary>Seconds: whoever stands beside the road is no neighbour any more, and it takes the game a while until it calls him out.</summary>
    private const double Remembered = 180;
    private readonly Known[] _known = new Known[Frame.MaxCars];
    /// <summary>When each car was last one of the next ones and within reach, and on which side of him.</summary>
    private readonly (double At, Side Side)[] _nextAt = new (double, Side)[Frame.MaxCars];
    private int _ahead, _behind, _told;

    /// <summary>What a rival will probably do next.</summary>
    internal Func<RaceState, int, RivalPlan> PlanOf { get; init; } = static (race, car) => race.Strategy.PlanOf(car);

    public override void Reset()
    {
        Array.Clear(_known);
        Array.Fill(_nextAt, (double.NegativeInfinity, Side.Unsaid));
        (_ahead, _behind, _told) = (-1, -1, 0);
    }

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (!IsRacing(race)) return;
        var car = happened.Car;
        if (car == race.Me)
        {
            if (happened.Kind == RaceEventKind.PitExited) _told = 0;
            return;
        }
        // In the pit lane places mean nothing: afterwards he hears where he is.
        if (car < 0 || _told >= PerStint || race.Pits[race.Me].InLane || !race.SameClass(car, race.Me)) return;
        if (happened.Kind == RaceEventKind.Retired ? race.Now - _nextAt[car].At > Remembered : !IsRival(race, car)) return;
        switch (happened.Kind)
        {
            case RaceEventKind.PitEntered when GapTo(race, car) < Matters: Want(race, "rival.pits", 30, Pitted(race, car, happened)); break;
            // Right in front of him he sees him himself, and on his own lap out of the pits he hears of his place.
            case RaceEventKind.PitExited when happened.Before >= 2 && race.Pits[race.Me].StintLaps != 0 && GapTo(race, car) is var gap and < Beside && (gap > InSight || car != _ahead):
                Want(race, "rival.back", 25, new(car, Event: happened));
                break;
            case RaceEventKind.Retired: Want(race, "rival.retired", 120, new(car, Event: happened with { Value = (float)_nextAt[car].Side })); break;
        }
    }

    /// <summary>The next one in front or behind, or the leader when he is that near to him.</summary>
    private bool IsRival(RaceState race, int car) => car == _ahead || car == _behind || (car == Neighbour(race, -2) && Neighbour(race, -3) < 0);

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Pits[race.Me].InLane)
        {
            Drop();
            return;
        }
        (_ahead, _behind) = (Neighbour(race, -1), Neighbour(race, 1));
        if (_ahead >= 0 && GapTo(race, _ahead) < Matters) _nextAt[_ahead] = (race.Now, Side.Ahead);
        if (_behind >= 0 && GapTo(race, _behind) < Matters) _nextAt[_behind] = (race.Now, Side.Behind);
        // What waits must still be true when it is said.
        if (Waits is { Subject.Car: var car } waits && waits.Call switch
        {
            "rival.pits" => !race.Pits[car].InLane,
            "rival.retired" or "rival.back" => false,
            _ => (car != _ahead && car != _behind) || NewsOf(race, car, PlanOf(race, car)) != waits.Call,
        }) Drop();
        if (Waits is not null || _told >= PerStint || race.Session.Neutralised) return;
        Watch(race, _ahead);
        Watch(race, _behind);
    }

    private void Watch(RaceState race, int car)
    {
        if (car < 0 || Waits is not null) return;
        var plan = PlanOf(race, car);
        var pits = race.Pits[car];
        switch (NewsOf(race, car, plan))
        {
            case "rival.damaged": Want(race, "rival.damaged", 180, new(car)); break;
            case "rival.must-stop": Want(race, "rival.must-stop", 90, new(car), forecast: new(1800, Low: pits.RealStops, High: race.Frame.Cars[car].LapsCompleted + MathF.Ceiling(plan.MustStopIn) + 1)); break;
            case "rival.saving": Want(race, "rival.saving", 180, new(car), forecast: new(7200, Low: pits.RealStops, High: pits.LastStopLap - (pits.Stops is [.., var before, _] ? before.Lap : 0))); break;
        }
    }

    /// <summary>What there is to say about him at this moment and has not been said yet.</summary>
    private string NewsOf(RaceState race, int car, in RivalPlan plan) =>
        plan.Damaged && GapTo(race, car) < Matters && (_known[car] & Known.Damaged) == 0 ? "rival.damaged"
        : plan.MustStopIn <= SoonOut && float.MinNumber(race.Fuel.LapsLeft, race.Energy.LapsLeft) - plan.MustStopIn > LaterBy && GapTo(race, car) < InTouch && (_known[car] & Known.MustStop) == 0 ? "rival.must-stop"
        : plan.SavingFuel && (_known[car] & Known.Saves) == 0 && race.Pits[car].RealStops > 0 ? "rival.saving" : "";

    /// <summary>Lifting before the corners can also be a tyre that he looks after.</summary>
    public override bool StartsSilent(Remark remark) => remark.Call == "rival.saving";

    /// <summary>He is there to be watched, so this is worth a word at every level.</summary>
    public override TalkLevel From(int urgency) => urgency <= 2 ? TalkLevel.Quiet : TalkLevel.Normal;

    protected override void Over(RaceState race, Remark remark)
    {
        _known[remark.Subject.Car] |= remark.Call switch { "rival.damaged" => Known.Damaged, "rival.must-stop" => Known.MustStop, "rival.saving" => Known.Saves, _ => Known.None };
        if (remark.Fate == Fate.Said) _told++;
    }

    /// <summary>Whoever must stop comes in in time; whoever saves gets further than on the stint before.</summary>
    public override Verdict? Judge(RaceState race, Remark remark)
    {
        var (car, forecast) = (remark.Subject.Car, remark.Forecast!.Value);
        var hasStopped = race.Pits[car].RealStops > forecast.Low;
        if (remark.Call == "rival.saving") return hasStopped && race.Pits[car].Stops is [.., var older, var newest] ? newest.Lap - older.Lap > forecast.High : null;
        return hasStopped || race.Pits[car].InLane ? true : race.Frame.Cars[car].LapsCompleted > forecast.High ? new Verdict(false, "he stayed out", 1) : null;
    }
}

/// <summary>A choice that is gone in two laps.</summary>
internal sealed class DoorNotice() : Notice("last-chances")
{
    private const int LapsBefore = 2, SameDoor = 4;
    private const float WorthTelling = 5;
    private readonly int[] _told = new int[(int)DoorKind.LongerStint + 1];

    public override void Reset() => Array.Fill(_told, -100);

    public override void Look(RaceState race)
    {
        var (doors, lap) = (race.Strategy.Doors, LapOf(race));
        for (var i = 0; i < doors.Count && IsRacing(race) && !IsBetweenStints(race); i++)
        {
            var door = doors[i];
            if (!(door.Worth > WorthTelling) || door.LastLap < lap || door.LastLap - lap > LapsBefore || Math.Abs(door.LastLap - _told[(int)door.Kind]) < SameDoor || IsTaken(race, door)) continue;
            if (door.Kind == DoorKind.LongerStint) continue;
            Want(race, door.Kind == DoorKind.SkipAStop ? "door.skip-stop" : "door.tyres", AsLongAsTrue);
            return;
        }
        Drop();
    }

    /// <summary>The plan goes through it: then he hears of the stop itself, or how much he has to save.</summary>
    private static bool IsTaken(RaceState race, in Door door) => door.Kind == DoorKind.SkipAStop ? race.Strategy.Plan is { Save: > 0 }
        : race.Strategy.Plan is { Stops: [var next, ..] } && next.Lap <= door.LastLap
            && (door.Kind != DoorKind.OtherTyres || (TyreMark.KindOf(next.Tyres) is not TyreKind.Unknown and var kind && kind != race.Tyres.Kind(race.Me)));

    protected override void Over(RaceState race, Remark remark) =>
        _told[(int)(remark.Call == "door.skip-stop" ? DoorKind.SkipAStop : DoorKind.OtherTyres)] = LapOf(race) + LapsBefore;
}

/// <summary>Whether saving fuel is worth it, and where it costs least.</summary>
internal sealed class SavingNotice() : Notice("saving")
{
    private const float InHisMirror = 1;
    private bool _asked, _tooDear, _where;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => _asked = _tooDear = _where = false;

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || IsBetweenStints(race) || race.Strategy.Saving is not { } bill)
        {
            Drop();
            return;
        }
        if (!_tooDear && bill.Trust == Trust.Measured && bill.IsTooDear(race.Finish.LapsToGo)) Want(race, "saving.too-dear", AsLongAsTrue);
        else if (!_asked && bill.NeedsNormalLaps) Want(race, "saving.unknown", AsLongAsTrue);
        else if (!_where && race.Strategy.Goal.Kind == GoalKind.Save && bill is { LiftMetres: > 0, LiftAt: [var first, ..] } && race.Track.PlaceOfCorner(first).HasName() && !(race.Relative.Behind is [{ Role: RelativeRole.Rival } rival, ..] && -rival.Interval < InHisMirror)) Want(race, "saving.where", AsLongAsTrue);
        else Drop();
    }

    protected override void Over(RaceState race, Remark remark)
    {
        _asked |= remark.Call == "saving.unknown";
        _tooDear |= remark.Call == "saving.too-dear";
        _where |= remark.Call == "saving.where";
    }
}

/// <summary>
/// Incident points, in LMU those for track limits, are a budget like fuel: once when they will probably run out, and when they nearly have: with four, two and one left.
/// The drive-through at the end of them was the greatest loss in three recorded races.
/// </summary>
internal sealed class PointsNotice() : Notice("points")
{
    private const float Likely = 0.6f;
    /// <summary>So few are gone with one trip over the grass, or with a spin.</summary>
    private const int NearlyNone = 2;
    private bool _likely;
    /// <summary>What is left, and what was left when he was told last.</summary>
    private float _left, _told;

    public override void Reset() => (_likely, _left, _told) = (false, float.NaN, float.MaxValue);

    public override void Look(RaceState race)
    {
        var points = race.Incidents;
        var left = points.Left >= 0 ? points.Left : points.TrackLimitLeft;
        // After a penalty the next limit counts, and LMU begins again.
        if (left > _left) (_likely, _told) = (false, float.MaxValue);
        _left = left;
        if (!IsRacing(race)) Drop();
        else if (points.IsNearlyGone && left > 0 && left * 2 <= _told) Want(race, "limits.count", AsLongAsTrue, urgency: points.Left is > 0 and <= NearlyNone ? 2 : 3);
        else if (!_likely && points.PenaltyChance > Likely) Want(race, "points.budget", AsLongAsTrue);
        else Drop();
    }

    protected override void Over(RaceState race, Remark remark)
    {
        // In LMU (-1) he hears it once: one more cut is a penalty then, or it is not.
        if (remark.Call == "limits.count") _told = race.Incidents.Left;
        _likely = true;
    }
}

/// <summary>His own pace when it has changed, and when he and the next car will meet.</summary>
internal sealed class PaceNotice() : Notice("pace")
{
    private const float WorthTelling = 0.3f, Likely = 0.6f, Together = 1.2f;
    private const int SoonIs = 8, Vague = 3, EnoughLaps = 5, EnoughInSprint = 3, StillToGo = 5;
    private readonly int[] _caught = new int[Frame.MaxCars];
    private bool _down;
    private int _stint;

    /// <summary>When a car reaches the one in front of it.</summary>
    internal Func<RaceState, int, int, CatchForecast> Catch { get; init; } = static (race, chaser, target) => race.Strategy.Catch(chaser, target);

    public override double Every => 1;

    public override void Reset()
    {
        Array.Fill(_caught, -1);
        (_down, _stint) = (false, 0);
    }

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || !IsRacing(race) || race.Session.Neutralised) return;
        switch (happened.Kind)
        {
            case RaceEventKind.PitExited: (_down, _stint) = (false, _stint + 1); break;
            // On a track that gets wetter everybody is slower, and who saves fuel wants to be. In the last laps nothing can be done about it.
            case RaceEventKind.PaceSlower when !_down && happened.Value > WorthTelling && race.Weather.Track is not TrackTrend.GettingWetter && race.Strategy.Goal.Kind != GoalKind.Save && race.Finish.LapsToGo > StillToGo: Want(race, "pace.down", 150, new(-1, Event: happened)); break;
            case RaceEventKind.PaceFaster when -happened.Value > WorthTelling && race.Weather.Track is not TrackTrend.Drying: Want(race, "pace.up", 150, new(-1, Event: happened)); break;
            case RaceEventKind.LapCompleted when Waits is null:
                Meet(race, Neighbour(race, -1));
                Meet(race, Neighbour(race, 1));
                break;
        }
    }

    public override void Look(RaceState race)
    {
        // It was worked out at the line: by now one of the two may have come in, or nobody can say any more when.
        if (Waits is { Call: "catch", Subject.Car: var other } && !IsNews(race, ForecastFor(race, other))) Drop();
    }

    private void Meet(RaceState race, int other)
    {
        if (other < 0 || Waits is not null || _caught[other] == _stint) return;
        var (forecast, lap) = (ForecastFor(race, other), race.Frame.PlayerCar.LapsCompleted);
        if (IsNews(race, forecast)) Want(race, "catch", 90, new(other), forecast: new((forecast.Latest + 2) * LapTime(race), lap + forecast.Earliest - 1, lap + forecast.Latest + 1));
    }

    /// <summary>When he and one of the next two will meet.</summary>
    private CatchForecast ForecastFor(RaceState race, int other) => other == Neighbour(race, -1) ? Catch(race, race.Me, other) : other == Neighbour(race, 1) ? Catch(race, other, race.Me) : default;

    /// <summary>Soon, likely, and sure enough to plan with. Who is there within a lap is in sight, and "in one to eight laps" says nothing.</summary>
    private static bool IsNews(RaceState race, in CatchForecast forecast) =>
        forecast is { Trust: not Trust.Unknown, Laps: <= SoonIs, Earliest: >= 1, Latest: > 1, Chance: >= Likely } && forecast.CleanLaps >= (IsSprint(race) ? EnoughInSprint : EnoughLaps) && forecast.Latest - forecast.Earliest <= Vague;

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Call == "catch") _caught[remark.Subject.Car] = _stint;
        _down |= remark.Call == "pace.down";
    }

    /// <summary>They are together, or have changed places, within the laps he gave.</summary>
    public override Verdict? Judge(RaceState race, Remark remark)
    {
        // It holds until the next stop of one of them.
        if (remark.Call != "catch" || HasPitted(race.Me) || HasPitted(remark.Subject.Car)) return null;
        var (lap, forecast) = (race.Frame.PlayerCar.LapsCompleted, remark.Forecast!.Value);
        if (!(GapTo(race, remark.Subject.Car) < Together)) return lap > forecast.High ? new Verdict(false, "it did not happen", 1) : null;
        var early = forecast.Low - lap;
        return early <= 0 ? true : new Verdict(false, $"{early:F0} laps too late", early);

        bool HasPitted(int car) => race.Pits[car].InLane || race.Pits[car].EnteredAt > race.Frame.SessionTime - (race.Now - remark.Clock);
    }
}

/// <summary>
/// The next car, but only when it becomes his business: the one behind comes closer and will be there in a few laps, or he will catch the one ahead in as many. A gap that stays or grows is nobody's
/// news: it stands on the overlay, and whoever wants to hear it asks.
/// </summary>
internal sealed class GapNotice() : Notice("gaps")
{
    /// <summary>
    /// Seconds: nearer than that he sees him himself, and what waits is dropped a little later; farther away nobody has to think of him.
    /// </summary>
    // private const float Beside = 1, StillBeside = 0.8f, Far = 20, OutOfReach = 60, Another = 0.25f, AtLeast = 0.5f, AtMost = 2;  // 261231-193552 CLA
    private const float Beside = 1, StillBeside = 0.8f, Far = 20;  // 261231-193552 CLA
    /// <summary>Laps until the two are together: beyond that nobody has to think of it yet. And the same car is worth another word when it is only half as far away as he has heard.</summary>
    private const float Soon = 5, MuchCloser = 0.5f;
    /// <summary>Laps from the start until the field has sorted itself out.</summary>
    private const int Sorted = 2;
    /// <summary>Seconds after another word in which this one is too much on the same lap, unless he comes closer or the last one was long ago.</summary>
    private const double JustSpoken = 25, OnceMore = 60;
    /// <summary>
    /// Laps between two of these about the same side, and until it comes also behind another word. Said on one line, it is due on the line so many laps later. Whoever wants to hear all
    /// he has hears one of the two on every lap, when there is something to tell.
    /// </summary>
    // private (float Between, float SameAgain, float LongAgo) Often => Level == TalkLevel.Talkative ? (0.7f, 1.7f, 0) : (1.7f, 3.7f, 2.7f);  // 261231-193552 CLA
    private (float Between, float LongAgo) Often => Level == TalkLevel.Talkative ? (0.7f, 0) : (1.7f, 2.7f);  // 261231-193552 CLA
    /// <summary>Laps after which nobody knows the last number any more.</summary>
    private const float Remembered = 6;
    /// <summary>What he has heard last of the car ahead and of the one behind, and which one that was. For him it is "the car behind", whoever drives it.</summary>
    private readonly (double At, int Car, float Gap)[] _told = new (double, int, float)[2];
    private int _side;
    private bool _isDue, _isClosing;
    private double _looked, _lineAt;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;
    public override bool AnyWords => false;

    public override void Reset()
    {
        Array.Fill(_told, (double.NegativeInfinity, -1, float.NaN));
        (_side, _isDue, _isClosing, _looked, _lineAt) = (0, false, false, 0, 0);
    }

    /// <summary>One of them on every lap at most.</summary>
    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind == RaceEventKind.LapCompleted && happened.Car == race.Me) (_isDue, _lineAt) = (race.Frame.PlayerCar.LapsCompleted >= Sorted, race.Now);
    }

    public override void Look(RaceState race)
    {
        // What waits must still be about the car next to him. Is it another one now, then perhaps about that.
        if (Waits is { Fate: Fate.Waits } waits && (!MayBeTold(race) || waits.Subject.Car != Neighbour(race, StepOf(waits)) || !(OnTheRoad(race, waits.Subject.Car, StepOf(waits)) > StillBeside)))
        {
            Drop();
            _isDue = true;
        }
        // Behind the line he has just heard something else: then this one has its turn on the next lap.
        if (Waits is { Fate: Fate.Waits } && !_isClosing && Silence < Math.Min(race.Now - _lineAt, JustSpoken) && race.Now - Math.Max(_told[0].At, _told[1].At) < Often.LongAgo * LongAsOne(race)) Drop();
        // On a long lap the line is far away.
        if (!_isDue && Waits is null && IsTooQuiet(race) && race.Now - _looked > OnceMore) _isDue = race.Frame.PlayerCar.LapsCompleted >= Sorted;
        if (!_isDue || !MayBeTold(race)) return;
        (_isDue, _looked) = (false, race.Now);
        var (ahead, behind) = (Weigh(race, -1, out var isAheadCloser), Weigh(race, 1, out var isBehindCloser));
        if (!(ahead > 0 || behind > 0)) return;
        var car = Neighbour(race, ahead > behind ? -1 : 1);
        _isClosing = ahead > behind ? isAheadCloser : isBehindCloser;
        Want(race, ahead > behind ? "gap.ahead" : "gap.behind", LapTime(race), new(car, Told: HeardOf(race, car, ahead > behind ? -1 : 1)), tries: true);
    }

    private static bool MayBeTold(RaceState race) => IsRacing(race) && !race.Session.Neutralised && !IsBetweenStints(race);

    /// <summary>How much this one matters now, 0 = not at all: closing from behind before closing on the car ahead.</summary>
    private float Weigh(RaceState race, int step, out bool isClosing)
    {
        isClosing = false;
        var car = Neighbour(race, step);
        // if (car < 0 || race.Pits[car].InLane || !(OnTheRoad(race, car, step) is > Beside and var gap && gap < (IsTooQuiet(race) ? OutOfReach : Far)) || race.Now - _told[IndexOf(step)].At < Often.Between * LongAsOne(race)) return 0;  // 261231-193552 CLA
        if (car < 0 || race.Pits[car].InLane || !(OnTheRoad(race, car, step) is > Beside and var gap && gap < Far) || race.Now - _told[IndexOf(step)].At < Often.Between * LongAsOne(race)) return 0;  // 261231-193552 CLA
        var told = HeardOf(race, car, step);
        // if (told is { } before && race.Now - _told[IndexOf(step)].At < Often.SameAgain * LongAsOne(race) && MathF.Abs(gap - before) < Math.Clamp(Another * before, AtLeast, AtMost)) return 0;  // 261231-193552 CLA
        // removed  261231-193552 CLA
        if (told is { } before && gap > MuchCloser * before) return 0;
        // isClosing = (step < 0 ? GapHistory.Trend(race, car, race.Me, gap, told) : GapHistory.Trend(race, race.Me, car, gap, told)) < 0;  // 261231-193552 CLA
        isClosing = -(step < 0 ? GapHistory.Trend(race, car, race.Me, gap, told) : GapHistory.Trend(race, race.Me, car, gap, told)) * Soon >= gap;  // 261231-193552 CLA
        // The other one has its turn too.
        // return (isClosing ? 3 : 1) * (step > 0 ? 1.2f : 1) * (_side == step ? 0.6f : 1) / (3 + gap);  // 261231-193552 CLA
        return !isClosing ? 0 : (step > 0 ? 1.2f : 1) * (_side == step ? 0.6f : 1) / (3 + gap);  // 261231-193552 CLA
    }

    /// <summary>Seconds as they are told: those of the road. The standings can still have those of the last corner.</summary>
    private static float OnTheRoad(RaceState race, int car, int step) => (step < 0 ? new RaceOrder(race).Gap(car, race.Me) : new RaceOrder(race).Gap(race.Me, car)).Seconds;

    /// <summary>
    /// The gap that he has heard last on this side. Null when that is long ago or was about another car, and when it is another gap now: one of the two has been in the pits since,
    /// or they have changed places. "Less than before" would be nonsense then.
    /// </summary>
    internal float? HeardOf(RaceState race, int car, int step)
    {
        var ((at, who, gap), other) = (_told[IndexOf(step)], _told[IndexOf(-step)]);
        return who == car && race.Now - at < Remembered * LongAsOne(race) && !(other.Car == car && other.At > at) && !HasStopped(car) && !HasStopped(race.Me) ? gap : null;

        bool HasStopped(int one) => race.Frame.SessionTime - race.Pits[one].EnteredAt < race.Now - at;
    }

    /// <summary>Whoever has told him a gap, he knows it now: "car behind is back out, five point two", or an answer.</summary>
    public void Heard(RaceState race, Call call)
    {
        foreach (var fact in call.Line?.Facts ?? [])
        {
            var step = fact.Path switch { "ahead.gap_s" => -1, "behind.gap_s" => 1, _ => 0 };
            if (step != 0) _told[IndexOf(step)] = (race.Now, call.Car >= 0 ? call.Car : Neighbour(race, step), fact.Value);
        }
    }

    private static int IndexOf(int step) => step < 0 ? 0 : 1;

    private static int StepOf(Remark remark) => remark.Call == "gap.ahead" ? -1 : 1;

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.Said) _side = StepOf(remark);
    }
}

/// <summary>A place won or lost that he has not seen himself, because the other one was far away.</summary>
internal sealed class PlaceNotice() : Notice("places")
{
    private const float SeesHim = 2;
    /// <summary>Seconds that a place has to hold before he hears of it later.</summary>
    private const double Holds = 15;
    /// <summary>The place that he has heard last. From there he counts: "P five" and then "P ten, down one place" would be a riddle.</summary>
    private float? _told;
    private int _place;
    private double _since;

    public override bool IsAboutTraffic => true;
    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => (_told, _place, _since) = (null, 0, 0);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind is not (RaceEventKind.PositionGained or RaceEventKind.PositionLost) || happened.Car != race.Me || !IsRacing(race) || race.Pits[race.Me].InLane || race.Session.Neutralised) return;
        if (happened.Value == _told) Drop();
        else if (!IsBeside(race.Relative.Ahead) && !IsBeside(race.Relative.Behind)) Want(race, happened.Kind == RaceEventKind.PositionGained ? "place.gained" : "place.lost", 60, new(-1, Event: happened, Told: _told));

        static bool IsBeside(ReadOnlySpan<RelativeRow> rows) => rows is [{ Role: RelativeRole.Rival } row, ..] && MathF.Abs(row.Interval) < SeesHim;
    }

    /// <summary>Whoever fights sees the cars that he passes, but not the number. And others go to the pits. When nobody has said anything for a lap he hears where he is now.</summary>
    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Session.Neutralised || race.Standings.PlaceOf(race.Me) is not (> 0 and var place)) return;
        if (place != _place) (_place, _since) = (place, race.Now);
        if (Waits is not null || _told is not { } told || place == told || race.Now - _since < Holds || IsBetweenStints(race) || !IsTooQuiet(race)) return;
        var (kind, call) = place < told ? (RaceEventKind.PositionGained, "place.gained") : (RaceEventKind.PositionLost, "place.lost");
        Want(race, call, 60, new(-1, Event: new RaceEvent { Kind = kind, Car = race.Me, Before = told, Value = place }, Told: told), tries: true);
    }

    /// <summary>After the start, out of the pits, as an answer: whoever has told it.</summary>
    public void Heard(Call call)
    {
        foreach (var fact in call.Line?.Facts ?? []) if (fact.Path == "me.place") _told = fact.Value;
    }
}

/// <summary>
/// His place when the start has sorted itself out: in a long race the first thing that he hears at all. And how much is left of a race that is over before strategy, fuel or tyres
/// have a say; a longer one has enough to tell without it.
/// </summary>
internal sealed class SprintNotice() : Notice("short-races")
{
    /// <summary>Seconds after the green flag. Before that a place holds until the next corner.</summary>
    private const double Sorted = 30;
    /// <summary>Said between these. After that comes the last lap, and that is said anyway.</summary>
    private const float LastLaps = 3, TooLate = 1.3f;
    private const float Sure = 0.9f;
    private bool _placed, _counted;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => _placed = _counted = false;

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Session.Neutralised || race.Pits[race.Me].InLane)
        {
            // Whoever starts from the pits, or comes in on the first lap, hears of his place when he drives out.
            _placed |= IsRacing(race) && race.Pits[race.Me].InLane;
            Drop();
            return;
        }
        var (toGo, isSprint, laps) = (race.Finish.LapsToGo, IsSprint(race), race.Frame.PlayerCar.LapsCompleted);
        if (isSprint && toGo is <= LastLaps and > TooLate)
        {
            if (!_counted && race.Finish.Certainty >= Sure && race.Finish.LapsTotal > race.Finish.LapsTotalOther - 1) Want(race, "laps.left", (toGo - TooLate) * LapTime(race));
        }
        else if (Waits is { Call: "laps.left" }) Drop();
        else if (!_placed && race.Session is { SawStart: true, TimeGone: >= Sorted } && laps >= 1 && (isSprint || laps == 1)) Want(race, "start.place", Math.Max(45, LapTime(race) * (isSprint ? 0.75 : 1.25)));
    }

    protected override void Over(RaceState race, Remark remark)
    {
        _placed = true;
        _counted |= remark.Call == "laps.left";
    }
}
