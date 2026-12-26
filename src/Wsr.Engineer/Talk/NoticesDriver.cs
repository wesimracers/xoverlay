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
    /// <summary>The best laps he has heard of, as they are spoken: a hundredth less is no news.</summary>
    private float _best, _bestOfClass;
    private bool _flying, _racing;

    public override TalkLevel From(int urgency) => _racing ? TalkLevel.Talkative : TalkLevel.Normal;
    public override bool Counts => !_flying;
    public override bool InGarage => _flying;

    public override void Reset() => (_clean, _praised, _best, _bestOfClass, _flying, _racing) = (0, -LapsBetween, float.MaxValue, float.MaxValue, false, false);

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || race.Me < 0) return;
        (_flying, _racing) = (race.Session.Kind == SessionKind.Qualifying, race.Session.IsRace);
        switch (happened.Kind)
        {
            case RaceEventKind.PersonalBest or RaceEventKind.ClassBest when _flying: Want(race, "lap.qualifying", UntilHeSlows); break;
            case RaceEventKind.PersonalBest when race.Laps[race.Me].All.Length > FirstLaps && (!_racing || LapOf(race) - _praised >= LapsBetween) && Tenths(happened.Value) < _best: Want(race, "lap.best", Fresh, new(-1, Event: happened)); break;
            // Alone on the track every best lap of his is the best of his class.
            case RaceEventKind.ClassBest when race.Standings.Mine is { Count: > 1 } && Tenths(happened.Value) < _bestOfClass: Want(race, "lap.class-best", Fresh, new(-1, Event: happened)); break;
            case RaceEventKind.LapCompleted when race.Session.IsRace && race.Laps[race.Me].All is [.., var last]:
                _clean = last.IsClean ? _clean + 1 : 0;
                if (_clean == CleanLaps && Waits is null) Want(race, "praise.clean", 100);
                if (_clean == CleanLaps) _clean = 0;
                break;
        }
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate != Fate.Said) return;
        _praised = LapOf(race);
        if (remark.Call is "lap.best" or "lap.class-best") _best = Tenths(remark.Subject.Event.Value);
        if (remark.Call == "lap.class-best") _bestOfClass = _best;
    }

    private static float Tenths(float time) => MathF.Round(time, 1);
}

/// <summary>Where he loses time: in a race to the leaders of his class, and in one corner against himself. In a race that corner is only for those who want to hear a lot.</summary>
internal sealed class CoachNotice() : Notice("coaching")
{
    private const string ToTheLeaders = "coach.leaders";
    /// <summary>Seconds in one corner, and a lap in both places together. The other one is a share of the lap.</summary>
    private const float WorthTelling = 0.15f, WorthTellingInAll = 0.2f, SamePlace = 0.04f;
    private const int EnoughPasses = 5, LapsBetween = 4, SameCornerAfter = 12, Nice = 4;
    private readonly int[] _told = new int[64];
    private int _last, _toldLeaders;
    /// <summary>The places where he loses most to them: those he heard of last, and those he is to hear of now.</summary>
    private IReadOnlyList<(Place Where, float Lost)> _toldPlaces = [], _places = [];
    private bool _race;

    public override TalkLevel From(int urgency) => _race && urgency >= Nice ? TalkLevel.Talkative : TalkLevel.Normal;

    public override void Reset()
    {
        Array.Fill(_told, -SameCornerAfter);
        (_last, _toldLeaders) = (-LapsBetween, -SameCornerAfter);
    }

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        _race = race.Session.IsRace;
        if (happened.Kind == RaceEventKind.LapCompleted && happened.Car == race.Me && IsRacing(race)) LookAtTheLeaders(race);
        if (happened.Kind != RaceEventKind.LapAnalysed || Waits is { Call: ToTheLeaders }) return;
        var lap = LapOf(race);
        // Against a target lap somebody else speaks of the corners: two teachers are one too many.
        if (!_race && race.Target.Corners.Count > 0) return;
        if (race.Session.Kind == SessionKind.Qualifying || race.Session.Neutralised || lap - _last < LapsBetween || lap >= race.Finish.LapsTotal - 1 && _race) return;
        CornerSummary? worst = null;
        foreach (var corner in race.Driving.Corners)
            if (corner.Passes >= EnoughPasses && corner.TypicalLoss >= WorthTelling && !(corner.TypicalLoss <= worst?.TypicalLoss) && (uint)corner.Corner < (uint)_told.Length && lap - _told[corner.Corner] >= SameCornerAfter) worst = corner;
        if (worst is { } found && race.Track.PlaceOfCorner(found.Corner) is var place && place.HasName()) Want(race, "coach", 150, new(-1, place, new RaceEvent { Number = found.Corner }));
    }

    private void LookAtTheLeaders(RaceState race)
    {
        var lap = LapOf(race);
        if (race.Session.Neutralised || lap - _last < LapsBetween || lap >= race.Finish.LapsTotal - 1) return;
        // Of two that cost him about the same now one is the worst and now the other.
        if (Blocks.LostToTheLeaders(race) is [var worst, ..] places && places.Sum(place => place.Lost) >= WorthTellingInAll && places.All(place => place.Where.HasName())
            && !(lap - _toldLeaders < SameCornerAfter && _toldPlaces.Any(told => IsSame(told.Where, worst.Where))))
        {
            _places = places;
            Want(race, ToTheLeaders, 150, new(-1, worst.Where));
        }
        // It was news a lap ago, and nobody had time for it.
        else if (Waits is { Call: ToTheLeaders }) Drop();
    }

    /// <summary>One twentieth of the lap can be the end of a straight on this lap and the corner on the next.</summary>
    private static bool IsSame(Place one, Place other) => LapPlace.Apart(one.Fraction, other.Fraction) <= SamePlace || one with { Fraction = 0 } == other with { Fraction = 0 };

    protected override void Over(RaceState race, Remark remark)
    {
        _last = LapOf(race);
        if (remark.Call == ToTheLeaders) (_toldLeaders, _toldPlaces) = (_last, _places);
        else _told[remark.Subject.Event.Number] = _last;
    }
}

/// <summary>In practice: the corner that clearly costs him more than the others against his target lap, and what the target does otherwise there.</summary>
internal sealed class TargetNotice() : Notice("target-lap")
{
    private const int LapsBetween = 2, SameCornerAfter = 8;
    private readonly int[] _told = new int[64];
    private int _last;
    private IReadOnlyList<TargetCorner>? _seen;

    public override TalkLevel From(int urgency) => TalkLevel.Normal;

    public override void Reset()
    {
        Array.Fill(_told, -SameCornerAfter);
        (_last, _seen) = (-LapsBetween, null);
    }

    /// <summary>After every lap there is a new comparison, a moment later.</summary>
    public override void Look(RaceState race)
    {
        // While the road is wet nothing is compared, and once it has dried the last comparison is no news.
        if (race.Target.IsTooWet || ReferenceEquals(race.Target.Corners, _seen)) return;
        _seen = race.Target.Corners;
        var lap = LapOf(race);
        if (race.Session.Kind is not (SessionKind.Practice or SessionKind.Testing) || lap - _last < LapsBetween) return;
        foreach (var corner in race.Target.Worst)
        {
            var number = corner.Corner.Number;
            if (!corner.Clear || (uint)number >= (uint)_told.Length || lap - _told[number] < SameCornerAfter || race.Track.PlaceOfCorner(number) is var place && !place.HasName()) continue;
            Want(race, "target.corner", 150, new(-1, place, new RaceEvent { Number = number }));
            return;
        }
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
