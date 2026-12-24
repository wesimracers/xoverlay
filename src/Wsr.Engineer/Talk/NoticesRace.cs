using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Engineer.Talk;

/// <summary>Push, hold or save: said when the word changes, but not with every mood. Only a danger from behind and a tank that does not reach the flag break in after three laps.</summary>
internal sealed class GoalNotice() : Notice("how-hard-to-drive")
{
    private const int LapsBetween = 3, LapsAhead = 10;
    private const double Between = 540;
    private GoalKind _told;
    private int _toldOn;
    private double _toldAt;

    public override void Reset() => (_told, _toldOn, _toldAt) = (GoalKind.None, -LapsBetween, double.NegativeInfinity);

    public override void Look(RaceState race)
    {
        var goal = race.Strategy.Goal;
        var isSoon = LapOf(race) - _toldOn < LapsBetween || (goal.Reason is not (GoalReason.CarBehindIsAThreat or GoalReason.SavingReachesTheFlag) && race.Now - _toldAt < Between);
        if (!IsRacing(race) || IsBetweenStints(race) || goal.Kind == GoalKind.None || goal.Kind == _told || isSoon) Drop();
        else if (goal.Kind == GoalKind.Hold) Want(race, "goal.hold", AsLongAsTrue, new(goal.Car), forecast: new(LapsAhead * LapTime(race), Low: race.Strategy.NetPosition));
        else Want(race, goal.Kind == GoalKind.Push ? "goal.push" : "goal.save", AsLongAsTrue, new(goal.Car));
    }

    protected override void Over(RaceState race, Remark remark) =>
        (_told, _toldOn, _toldAt) = (remark.Call switch { "goal.push" => GoalKind.Push, "goal.hold" => GoalKind.Hold, _ => GoalKind.Save }, LapOf(race), race.Now);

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
    private const int PerHour = 3;
    private const float StillNear = 2.5f;
    private readonly double[] _toldAt = new double[Frame.MaxCars], _newest = new double[PerHour];
    private int _rival, _oldest;
    private double _since;

    public override bool IsAboutTraffic => true;

    public override void Reset()
    {
        Array.Fill(_toldAt, double.NegativeInfinity);
        Array.Fill(_newest, double.NegativeInfinity);
        (_rival, _oldest) = (-1, 0);
    }

    public override void Look(RaceState race)
    {
        if (Waits is { } waits && !IsNear(race, waits.Subject.Car)) Drop();
        var topic = race.Moment.Topic;
        // The board shows a fight for some seconds after it is over.
        if (!IsRacing(race) || topic.Car < 0 || topic.Kind is not (NowKind.Fight or NowKind.NotYourRace) || !IsNear(race, topic.Car))
        {
            if (_rival >= 0 && !IsNear(race, _rival)) _rival = -1;
            return;
        }
        if (topic.Car != _rival) (_rival, _since) = (topic.Car, race.Now);
        if (race.Now - _toldAt[topic.Car] < PerCar || race.Now - _newest[_oldest] < 3600) return;
        var about = new Facts.CallSubject(topic.Car, topic.Place);
        if (topic.Kind == NowKind.NotYourRace) Want(race, "race.not-yours", NewsFor, about, forecast: new(4 * 3600, Low: (float)(race.Frame.Cars[topic.Car].RaceDistance - race.Frame.PlayerCar.RaceDistance)));
        else if (race.Now - _since < FightsFor) return;
        else if (OwesAStop(race, topic.Car)) Want(race, "race.he-stops", NewsFor, about, forecast: new(4 * 3600, Low: race.Pits[topic.Car].Stops.Length));
        // That he fights for a place he knows himself.
        else if (HasName(topic.Place)) Want(race, "race.yours", NewsFor, about);
    }

    private static bool IsNear(RaceState race, int car) => race.Relative.TryRow(car, out var row) && MathF.Abs(row.Interval) < StillNear;

    /// <summary>He has to stop and the driver has not, and we have watched him from the start.</summary>
    private static bool OwesAStop(RaceState race, int car) => race.Strategy.Plan is { Stops.Count: 0 } && race.Pits[car].Complete && race.Strategy.PlanOf(car).StopsOwed >= 0.7f;

    protected override void Over(RaceState race, Remark remark)
    {
        _toldAt[remark.Subject.Car] = race.Now;
        if (remark.Fate != Fate.Said) return;
        _newest[_oldest] = race.Now;
        _oldest = (_oldest + 1) % PerHour;
    }

    public override Verdict? Judge(RaceState race, Remark remark)
    {
        var (car, before) = (remark.Subject.Car, remark.Forecast!.Value.Low);
        if (remark.Call != "race.not-yours") return race.Pits[car].Stops.Length > before ? true : race.Laps[car].Finished ? false : null;
        var now = race.Frame.Cars[car].RaceDistance - race.Frame.PlayerCar.RaceDistance;
        return !race.Laps[race.Me].Finished || double.IsNaN(now) ? null : now > 0 == before > 0;
    }
}

/// <summary>What the next cars of his class do, when it changes his own race: at most twice per stint.</summary>
internal sealed class RivalNotice() : Notice("rivals")
{
    private const int PerStint = 2;
    /// <summary>Seconds to a car whose stop matters, that comes back close, that he follows or that follows him, and that he sees right in front of him.</summary>
    private const float Matters = 25, Beside = 6, InTouch = 8, InSight = 1;
    private const float SoonOut = 5, LaterBy = 2;

    [Flags]
    private enum Known : byte { None = 0, Damaged = 1, MustStop = 2, Saves = 4 }

    private readonly Known[] _known = new Known[Frame.MaxCars];
    private int _told;

    public override void Reset()
    {
        Array.Clear(_known);
        _told = 0;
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
        if (car < 0 || _told >= PerStint || race.Pits[race.Me].InLane || !race.SameClass(car, race.Me) || !IsRival(race, car)) return;
        switch (happened.Kind)
        {
            case RaceEventKind.PitEntered when GapTo(race, car) < Matters: Want(race, "rival.pits", 30, Pitted(race, car, happened)); break;
            // Right in front of him he sees him himself, and on his own lap out of the pits he hears of his place.
            case RaceEventKind.PitExited when happened.Before >= 2 && race.Pits[race.Me].StintLaps != 0 && GapTo(race, car) is var gap and < Beside && (gap > InSight || car != Neighbour(race, -1)):
                Want(race, "rival.back", 25, new(car, Event: happened));
                break;
            case RaceEventKind.Retired: Want(race, "rival.retired", 120, new(car, Event: happened)); break;
        }
    }

    /// <summary>The next one in front or behind, or the leader when he is that near to him.</summary>
    private static bool IsRival(RaceState race, int car) => car == Neighbour(race, -1) || car == Neighbour(race, 1) || car == Neighbour(race, -2) && race.Frame.PlayerCar.ClassPosition == 3;

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Pits[race.Me].InLane)
        {
            Drop();
            return;
        }
        var (ahead, behind) = (Neighbour(race, -1), Neighbour(race, 1));
        // News of somebody who has left, or who is far from him by now.
        if (Waits is { } waits && waits.Subject.Car is var car && (waits.Call == "rival.pits" ? !race.Pits[car].InLane : waits.Call is not ("rival.retired" or "rival.back") && car != ahead && car != behind)) Drop();
        if (Waits is not null || _told >= PerStint || race.Session.Neutralised) return;
        Watch(race, ahead);
        Watch(race, behind);
    }

    private void Watch(RaceState race, int car)
    {
        if (car < 0 || Waits is not null) return;
        var plan = race.Strategy.PlanOf(car);
        var pits = race.Pits[car];
        var left = plan.EnergyLaps >= 0 ? plan.EnergyLaps : plan.LapsUntilStop;
        if (plan.Damaged && (_known[car] & Known.Damaged) == 0) Want(race, "rival.damaged", 180, new(car));
        else if (left <= SoonOut && race.Fuel.LapsLeft - left > LaterBy && GapTo(race, car) < InTouch && (_known[car] & Known.MustStop) == 0)
            Want(race, "rival.must-stop", 90, new(car), forecast: new(1800, Low: pits.Stops.Length, High: race.Frame.Cars[car].LapsCompleted + MathF.Ceiling(left) + 1));
        else if (plan.SavingFuel && (_known[car] & Known.Saves) == 0 && pits.Stops is [.., var last])
            Want(race, "rival.saving", 180, new(car), forecast: new(7200, Low: pits.Stops.Length, High: last.Lap - (pits.Stops is [.., var before, _] ? before.Lap : 0)));
    }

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
        var hasStopped = race.Pits[car].Stops.Length > forecast.Low;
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
            var call = door.Kind switch { DoorKind.SkipAStop => "door.skip-stop", DoorKind.OtherTyres => "door.tyres", DoorKind.Undercut => "door.undercut", DoorKind.CoverRival => "door.cover", _ => "" };
            if (call.Length == 0) continue;
            Want(race, call, AsLongAsTrue, new(door.Car));
            return;
        }
        Drop();
    }

    /// <summary>The plan goes through it: then he hears of the stop itself.</summary>
    private static bool IsTaken(RaceState race, in Door door) => race.Strategy.Plan is { Stops: [var next, ..] } && next.Lap <= door.LastLap && door.Kind switch
    {
        DoorKind.SkipAStop => false,
        DoorKind.OtherTyres => TyreMark.KindOf(next.Tyres) is not TyreKind.Unknown and var kind && kind != race.Tyres.Kind(race.Me),
        _ => true,
    };

    protected override void Over(RaceState race, Remark remark) =>
        _told[(int)(remark.Call switch { "door.skip-stop" => DoorKind.SkipAStop, "door.tyres" => DoorKind.OtherTyres, "door.undercut" => DoorKind.Undercut, _ => DoorKind.CoverRival })] = LapOf(race) + LapsBefore;
}

/// <summary>Whether saving fuel is worth it, and where it costs least.</summary>
internal sealed class SavingNotice() : Notice("saving")
{
    private const int EnoughSaving = 5, FewNormal = 2;
    private const float ClearBy = 5, InHisMirror = 1;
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
        if (!_tooDear && bill.Trust == Trust.Measured && bill.PerLap * race.Finish.LapsToGo > bill.ExtraStop + ClearBy) Want(race, "saving.too-dear", AsLongAsTrue);
        else if (!_asked && bill.SavingLaps >= EnoughSaving && bill.NormalLaps < FewNormal) Want(race, "saving.unknown", AsLongAsTrue);
        else if (!_where && race.Strategy.Goal.Kind == GoalKind.Save && bill is { LiftMetres: > 0, LiftAt: [var first, ..] } && HasName(PlaceOfCorner(race, first)) && !(race.Relative.Behind is [{ Role: RelativeRole.Rival } rival, ..] && -rival.Interval < InHisMirror)) Want(race, "saving.where", AsLongAsTrue);
        else Drop();
    }

    protected override void Over(RaceState race, Remark remark)
    {
        _asked |= remark.Call == "saving.unknown";
        _tooDear |= remark.Call == "saving.too-dear";
        _where |= remark.Call == "saving.where";
    }
}

/// <summary>Incident points are a budget like fuel: once when they will probably run out, once when they nearly have.</summary>
internal sealed class PointsNotice() : Notice("points")
{
    private const float Likely = 0.6f;
    private const int Few = 4;
    private bool _likely, _few;

    public override void Reset() => _likely = _few = false;

    public override void Look(RaceState race)
    {
        var points = race.Incidents;
        if (!IsRacing(race)) Drop();
        else if (!_few && points.Left is >= 0 and <= Few) Want(race, "limits.count", AsLongAsTrue);
        else if (!_likely && !_few && points.PenaltyChance > Likely) Want(race, "points.budget", AsLongAsTrue);
        else Drop();
    }

    protected override void Over(RaceState race, Remark remark)
    {
        _few |= remark.Call == "limits.count";
        _likely = true;
    }
}

/// <summary>His own pace when it has changed, and when he and the next car will meet.</summary>
internal sealed class PaceNotice() : Notice("pace")
{
    private const float WorthTelling = 0.3f, Likely = 0.6f, Together = 1.2f;
    private const int SoonIs = 8, Vague = 3, EnoughLaps = 5, StillToGo = 5;
    private readonly int[] _caught = new int[Frame.MaxCars];
    private bool _down;
    private int _stint;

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
                Meet(race, race.Me, Neighbour(race, -1));
                Meet(race, Neighbour(race, 1), race.Me);
                break;
        }
    }

    private void Meet(RaceState race, int chaser, int target)
    {
        if (chaser < 0 || target < 0 || Waits is not null) return;
        var other = chaser == race.Me ? target : chaser;
        var forecast = race.Strategy.Catch(chaser, target);
        // Who is there within a lap is in sight, and "in one to eight laps" says nothing.
        if (_caught[other] == _stint || forecast.Trust == Trust.Unknown || !(forecast.Laps <= SoonIs) || !(forecast.Earliest >= 1) || !(forecast.Latest > 1) || !(forecast.Latest - forecast.Earliest <= Vague) || !(forecast.Chance >= Likely) || forecast.CleanLaps < EnoughLaps) return;
        var lap = race.Frame.PlayerCar.LapsCompleted;
        Want(race, "catch", 90, new(other), forecast: new((forecast.Latest + 2) * LapTime(race), lap + forecast.Earliest - 1, lap + forecast.Latest + 1));
    }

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

/// <summary>A place won or lost that he has not seen himself, because the other one was far away.</summary>
internal sealed class PlaceNotice() : Notice("places")
{
    private const float SeesHim = 2;

    public override TalkLevel From(int urgency) => TalkLevel.Talkative;

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind is not (RaceEventKind.PositionGained or RaceEventKind.PositionLost) || happened.Car != race.Me || !IsRacing(race) || race.Pits[race.Me].InLane || race.Session.Neutralised) return;
        if (IsBeside(race.Relative.Ahead) || IsBeside(race.Relative.Behind)) return;
        Want(race, happened.Kind == RaceEventKind.PositionGained ? "place.gained" : "place.lost", 60, new(-1, Event: happened));

        static bool IsBeside(ReadOnlySpan<RelativeRow> rows) => rows is [{ Role: RelativeRole.Rival } row, ..] && MathF.Abs(row.Interval) < SeesHim;
    }
}
