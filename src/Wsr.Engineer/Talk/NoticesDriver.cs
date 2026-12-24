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

/// <summary>What the driver has done well: his own best laps, and a long run without a mistake. In qualifying his place and his time, when the fast laps are over.</summary>
internal sealed class PraiseNotice() : Notice("praise")
{
    private const int CleanLaps = 10;
    /// <summary>The first laps on a track are always the best so far; and in a race every lap is a little faster while the tank gets empty.</summary>
    private const int FirstLaps = 2, LapsBetween = 5;
    /// <summary>Seconds. In qualifying he waits until the driver slows down, comes in or gets out.</summary>
    private const double Fresh = 100, UntilHeSlows = 1500;
    private int _clean, _praised;
    private bool _flying, _racing;

    public override TalkLevel From(int urgency) => _racing ? TalkLevel.Talkative : TalkLevel.Normal;
    public override bool Counts => !_flying;
    public override bool InGarage => _flying;

    public override void Reset() => (_clean, _praised, _flying, _racing) = (0, -LapsBetween, false, false);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || race.Me < 0) return;
        (_flying, _racing) = (race.Session.Kind == SessionKind.Qualifying, race.Session.IsRace);
        switch (happened.Kind)
        {
            case RaceEventKind.PersonalBest or RaceEventKind.ClassBest when _flying: Want(race, "lap.qualifying", UntilHeSlows); break;
            case RaceEventKind.PersonalBest when race.Laps[race.Me].All.Length > FirstLaps && (!_racing || LapOf(race) - _praised >= LapsBetween): Want(race, "lap.best", Fresh, new(-1, Event: happened)); break;
            case RaceEventKind.ClassBest: Want(race, "lap.class-best", Fresh, new(-1, Event: happened)); break;
            case RaceEventKind.LapCompleted when race.Session.IsRace && race.Laps[race.Me].All is [.., var last]:
                _clean = last.IsClean ? _clean + 1 : 0;
                if (_clean == CleanLaps && Waits is null) Want(race, "praise.clean", 100);
                if (_clean == CleanLaps) _clean = 0;
                break;
        }
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.Said) _praised = LapOf(race);
    }
}

/// <summary>The corner in which he loses most against himself. In a race only for those who want to hear a lot.</summary>
internal sealed class CoachNotice() : Notice("coaching")
{
    private const float WorthTelling = 0.15f;
    private const int EnoughPasses = 5, LapsBetween = 4, SameCornerAfter = 12;
    private readonly int[] _told = new int[64];
    private int _last;
    private bool _race;

    public override TalkLevel From(int urgency) => _race ? TalkLevel.Talkative : TalkLevel.Normal;

    public override void Reset()
    {
        Array.Fill(_told, -SameCornerAfter);
        _last = -LapsBetween;
    }

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Kind != RaceEventKind.LapAnalysed) return;
        _race = race.Session.IsRace;
        var lap = LapOf(race);
        if (race.Session.Kind == SessionKind.Qualifying || race.Session.Neutralised || lap - _last < LapsBetween || lap >= race.Finish.LapsTotal - 1 && _race) return;
        CornerSummary? worst = null;
        foreach (var corner in race.Driving.Corners)
            if (corner.Passes >= EnoughPasses && corner.TypicalLoss >= WorthTelling && !(corner.TypicalLoss <= worst?.TypicalLoss) && (uint)corner.Corner < (uint)_told.Length && lap - _told[corner.Corner] >= SameCornerAfter) worst = corner;
        foreach (var known in race.Track.Corners)
            if (known.Number == worst?.Corner && HasName(race.Track.PlaceAt(known.Apex))) Want(race, "coach", 150, new(-1, race.Track.PlaceAt(known.Apex), new RaceEvent { Number = known.Number }));
    }

    protected override void Over(RaceState race, Remark remark) => _told[remark.Subject.Event.Number] = _last = LapOf(race);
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

    public override bool InGarage => true;
    public override bool Counts => false;
    public override bool AnyWords => false;
    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset() => (_outSince, _played, _asked, _looked, Missing) = (double.NaN, false, false, false, null);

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
        if (race.Now - _outSince < Settled) return;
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
    }
}

/// <summary>
/// The settings for the next stop: put on the card one lap before, and said once, because nothing is set until the driver has pressed.
/// Then he hears whether the game has taken it. Where the game takes no such orders he hears the numbers.
/// </summary>
internal sealed class PitCardNotice(IPitDesk pits, Func<string, RaceState, FactSheet> facts) : Notice("stops")
{
    private const float WorthChanging = 2;
    private PitOrder? _order;
    private PitDeskState _state;
    /// <summary>For which stop he has said it, and for which one the driver has said no. By the stops before it.</summary>
    private int _toldFor, _refusedFor;

    /// <summary>What was proposed when the game took it: by the time he hears of it other numbers may be right.</summary>
    public FactSheet? Taken { get; private set; }

    public override double Every => 1;
    public override bool Counts => false;
    public override bool AnyWords => false;
    /// <summary>What becomes of his press he must hear.</summary>
    public override bool MayBeSilenced(Remark remark) => remark.Urgency > 1;

    public override void Reset() => (_order, _state, _toldFor, _refusedFor) = (null, PitDeskState.Nothing, -1, -1);

    /// <summary>The driver does not want it: for this stop he is not asked again.</summary>
    public void Refuse(RaceState race) => _refusedFor = race.Me < 0 ? -1 : race.Pits[race.Me].Stops.Length;

    public override void Look(RaceState race)
    {
        if (pits.State != _state)
        {
            _state = pits.State;
            Taken = pits.Proposal?.Facts;
            // He has pressed and waits for it, however long it takes until there is a place for it.
            if (_state == PitDeskState.Set) Want(race, "pit.set", 90, urgency: 1);
            if (_state == PitDeskState.Failed) Want(race, "pit.failed", 90, urgency: 1);
        }
        if (Waits is { Call: "pit.set" or "pit.failed" }) return;
        if (!IsRacing(race) || race.Pits[race.Me].InLane || race.Strategy.Plan is not { Stops: [var next, ..] } || next.Lap - LapOf(race) > (_order is null ? 1 : 2))
        {
            Drop();
            _order = null;
            return;
        }
        var stop = race.Pits[race.Me].Stops.Length;
        var isNews = _toldFor != stop;
        if (!pits.Supported)
        {
            if (isNews) Want(race, "pit.tell", 100);
            return;
        }
        var (fuel, services, tyre) = OrderFor(race, next);
        if (IsSet(race, fuel, services, tyre) || _refusedFor == stop)
        {
            // He has set it himself: then there is nothing to press.
            if (pits.State == PitDeskState.Waiting) pits.Dismiss();
            Drop();
            return;
        }
        // The card changes only while he has eyes for it.
        if (!race.Track.Busy && (pits.State == PitDeskState.Nothing || (pits.State == PitDeskState.Waiting && (_order is null || _order.Services != services || (_order.TyreIndex ?? -1) != tyre || MathF.Abs((_order.FuelLitres ?? 0) - fuel) >= WorthChanging))))
        {
            _order = new PitOrder(fuel > 0 ? fuel : null, services, tyre < 0 ? null : tyre);
            pits.Propose(new PitProposal(_order, facts("pit.ask", race)));
        }
        if (pits.State == PitDeskState.Waiting && isNews) Want(race, "pit.ask", 100);
        else if (pits.State != PitDeskState.Waiting) Drop();
    }

    /// <summary>What the plan wants, and beside it only what the driver has ticked himself: the windscreen and a fast repair.</summary>
    private static (float Fuel, PitService Services, int Tyre) OrderFor(RaceState race, in PlannedStop stop)
    {
        var fuel = stop.Fuel > 0 ? MathF.Ceiling(stop.Fuel) : 0;
        var tyres = stop.Tyres != TyreMark.Unknown || race.Strategy.FreeTyres == 4;
        var services = (race.Frame.Player.PitRequest & (PitService.Windscreen | PitService.FastRepair)) | (fuel > 0 ? PitService.Fuel : 0) | (tyres ? PitService.AllTyres : 0);
        var marks = race.Info.PlayerCar.TyreMarks;
        var index = -1;
        for (var i = 0; i < marks.Count && index < 0 && stop.Tyres != TyreMark.Unknown; i++)
            if (marks[i] == stop.Tyres) index = i;
        return (fuel, services, index);
    }

    /// <summary>The driver has it like that already.</summary>
    private static bool IsSet(RaceState race, float fuel, PitService services, int tyre)
    {
        const PitService asked = PitService.AllTyres | PitService.Fuel;
        var player = race.Frame.Player;
        return (race.Frame.Known & KnownFacts.PitRequest) != 0 && (player.PitRequest & asked) == (services & asked) && !(fuel > 0 && MathF.Abs(player.PitFuelRequest - fuel) >= WorthChanging)
            && (tyre < 0 || player.PitTyreRequest < 0 || tyre == player.PitTyreRequest);
    }

    protected override void Over(RaceState race, Remark remark) => _toldFor = remark.Call is "pit.ask" or "pit.tell" ? race.Pits[race.Me].Stops.Length : _toldFor;
}
