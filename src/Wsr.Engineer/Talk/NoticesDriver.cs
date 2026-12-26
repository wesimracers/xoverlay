using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>What the driver has asked to be told. It never uses up his share, and nothing silences it.</summary>
internal sealed class OrderNotice() : Notice("orders")
{
    private readonly Queue<Order> _due = new(OrderBook.Most);

    public override double Every => 0;
    public override bool Counts => false;
    public override bool AnyWords => false;
    public override bool IsAboutTraffic => true;
    public override bool MayBeSilenced(Remark remark) => false;

    public override void Reset() => _due.Clear();

    public override void Look(RaceState race)
    {
        var due = race.Orders.Due;
        for (var i = 0; i < due.Count; i++) _due.Enqueue(due[i]);
        if (Waits is not null || !_due.TryDequeue(out var order)) return;
        var (ahead, behind) = (Neighbour(race, -1), Neighbour(race, 1));
        var car = order.Side switch { Side.Ahead => ahead, Side.Behind => behind, Side.Leader => race.Standings.Mine is { Rows: [var leader, ..] } ? leader.Car : -1, _ => -1 };
        var about = new CallSubject(car, Event: new RaceEvent { Number = race.Events.LastNumber });
        if (order.When == OrderWhen.RivalPits)
        {
            // "When he pits": whoever of the two came in first.
            if (order.Side == Side.Unsaid) car = ahead >= 0 && race.Pits[ahead].InLane ? ahead : behind;
            if (car >= 0) about = Pitted(race, car, about.Event);
        }
        // Drinking and a turn have their moment, a gap is another one soon, the rest has some time.
        var lasts = order.When switch { OrderWhen.CanDrink or OrderWhen.AtTurn => 4, OrderWhen.GapUnder or OrderWhen.GapOver or OrderWhen.RivalPits => 45, _ => 90 };
        Want(race, CallFor(order), lasts, about with { Order = order }, orElse: "order.due", urgency: 1);
    }

    private static string CallFor(Order order) => order.When switch
    {
        OrderWhen.CanDrink => "drink.now",
        OrderWhen.LastLap => "flag.last-lap",
        OrderWhen.RainStarts => "rain.start",
        OrderWhen.RivalPits => "rival.pits",
        _ => order.Words.Length == 0 && Phrases.Calls.Contains("answer." + order.Topic) ? "answer." + order.Topic : "order.due",
    };
}

/// <summary>
/// A word of a person now and then, about what was measured: laps that lie close together, or a long run without a mistake. Of the laps themselves somebody else speaks, see
/// <see cref="TipNotice"/>. In qualifying his place and his time, when the fast laps are over.
/// </summary>
internal sealed class PraiseNotice() : Notice("praise")
{
    /// <summary>Laps in a row: without a mistake, and so close together that he has found his rhythm. Between two such words there are ten.</summary>
    private const int CleanLaps = 10, Rhythm = 3, LapsBetween = 10;
    private const float CloseTogether = 0.15f;
    /// <summary>Seconds: so near to his best laps they have to be, and so much no corner may cost him by habit. Three slow laps alike are no rhythm, and praise is no place to hide a tip.</summary>
    private const float NearHisBest = 0.3f, Costs = 0.2f;
    /// <summary>Seconds. In qualifying he waits until the driver slows down, comes in or gets out.</summary>
    private const double UntilHeSlows = 1500;
    private int _clean, _even, _praised;
    /// <summary>The slowest and the quickest of the laps that lie together.</summary>
    private float _slowest, _quickest;
    private bool _flying;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;
    public override bool Counts => !_flying;
    public override bool InGarage => _flying;

    public override void Reset() => (_clean, _even, _praised, _slowest, _quickest, _flying) = (0, 0, -LapsBetween, 0, 0, false);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || race.Me < 0) return;
        _flying = race.Session.Kind == SessionKind.Qualifying;
        switch (happened.Kind)
        {
            case RaceEventKind.PersonalBest or RaceEventKind.ClassBest when _flying: Want(race, "lap.qualifying", UntilHeSlows); break;
            case RaceEventKind.LapCompleted when !_flying && race.Laps[race.Me].All is [.., var last]: Count(race, last); break;
        }
    }

    private void Count(RaceState race, in LapRecord lap)
    {
        _clean = lap.IsClean ? _clean + 1 : 0;
        if (!lap.IsClean) _even = 0;
        else if (_even > 0 && Math.Max(_slowest, lap.Time) - Math.Min(_quickest, lap.Time) <= CloseTogether) (_even, _slowest, _quickest) = (_even + 1, Math.Max(_slowest, lap.Time), Math.Min(_quickest, lap.Time));
        else (_even, _slowest, _quickest) = (1, lap.Time, lap.Time);
        if (LapOf(race) - _praised < LapsBetween) return;
        if (_clean >= CleanLaps) Want(race, "praise.clean", LapTime(race), tries: true);
        else if (_even >= Rhythm && !(_quickest - race.Laps[race.Me].Best > NearHisBest) && !race.Target.Newest.Corners.Any(static loss => !loss.IsSlip && loss.Corner.Worth >= Costs)) Want(race, "praise.rhythm", LapTime(race), new(-1, Lap: new LapTalk { Turn = _even, Off = _slowest - _quickest }), tries: true);
    }

    /// <summary>"Same again" is nothing for somebody who has seen the flag.</summary>
    public override void Look(RaceState race)
    {
        if (race.Session.IsRace && race.Finish.Finished) Drop();
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.Said && remark.Call != "lap.qualifying") (_praised, _clean, _even) = (LapOf(race), 0, 0);
    }
}

/// <summary>At half distance: ahead of or behind his own last race here.</summary>
internal sealed class LastRaceNotice() : Notice("last-race")
{
    private bool _told;

    public override void Reset() => _told = false;

    public override void Look(RaceState race)
    {
        if (_told || !IsRacing(race) || !race.Delta.AgainstLastRace.IsKnown || race.Finish.LapsToGo > race.Frame.PlayerCar.LapsCompleted) return;
        Want(race, "last-race", 300);
    }

    protected override void Over(RaceState race, Remark remark) => _told = true;
}

/// <summary>In the garage: a note from himself before a race, a question for the next one after it, and what the plan still lacks.</summary>
internal sealed class GarageNotice() : Notice("notes")
{
    private const int EnoughLaps = 10;
    private const double Settled = 8;
    private double _outSince;
    private bool _played, _asked, _looked;

    /// <summary>Set by the director when it has read the files.</summary>
    public VoiceNote? Note { get; set; }
    /// <summary>What would help the plan for the race most.</summary>
    public Need? Missing { get; private set; }
    public bool CanKeep { get; set; }
    /// <summary>The moment he has marked last, until he was asked about it.</summary>
    public (int Lap, Place Place)? Marked { get; set; }
    /// <summary>Somebody understands what he answers.</summary>
    public bool CanListen { get; set; }
    /// <summary>He and the engineer are working on the setup.</summary>
    public bool HasToWait { get; set; }

    public override bool InGarage => true;
    public override bool Counts => false;
    public override bool AnyWords => false;
    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => (_outSince, _played, _asked, _looked, Missing, Marked) = (double.NaN, false, false, false, null, null);

    public override void Look(RaceState race)
    {
        var (player, session) = (race.Frame.Player, race.Session);
        if (race.Me < 0 || player.InReplay) return;
        var laps = race.Laps[race.Me].All.Length;
        if (!_played && Note is not null && session.IsRace && session.Phase < SessionPhase.Racing && laps == 0)
        {
            Want(race, "note.play", 300);
            return;
        }
        if (player.Driving)
        {
            _outSince = double.NaN;
            if (Waits is { Call: not "note.play" }) Drop();
            return;
        }
        if (double.IsNaN(_outSince)) _outSince = race.Now;
        if (race.Now - _outSince < Settled || HasToWait) return;
        if (Marked is var (lap, place) && CanListen)
        {
            Want(race, "mark.ask", 120, new CallSubject(-1) { Facts = new FactSheet(default, sendNames: false).Block("marked").Add("on_lap", lap, FactKind.LapNumber).Where("where", place) });
            return;
        }
        if (!_asked && CanKeep && laps > (session.IsRace ? 0 : EnoughLaps) && (!session.IsRace || race.Laps[race.Me].Finished || session.Phase >= SessionPhase.Checkered)) Want(race, "note.ask", 120);
        else if (!_looked && session.Kind is SessionKind.Practice or SessionKind.Testing)
        {
            _looked = true;
            Missing = Readiness.Of(race) is [{ IsOpen: true } first, ..] ? first : null;
            if (Missing is not null) Want(race, "need.first", 120);
        }
    }

    protected override void Over(RaceState race, Remark remark)
    {
        _played |= remark.Call == "note.play";
        _asked |= remark.Call == "note.ask";
        if (remark.Call == "mark.ask") Marked = null;
    }
}
