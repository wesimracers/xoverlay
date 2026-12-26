using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Talk;

/// <summary>
/// When to come in. One owner for everything about it, so that "box" is never said twice and never against what he said before: then it is
/// a change of plan.
/// </summary>
internal sealed class StopNotice() : Notice("stops")
{
    /// <summary>Seconds to the pit entry: from when on he is told, how early the sentence must be over, and when it is too late for this lap.</summary>
    private const float CalledFrom = 75, OverBefore = 3, TooLate = 7;
    /// <summary>Once more, when he has not answered and so little is left: early enough for a quiet place before he brakes for the pits. And with an empty tank from when on it need not be a quiet one.</summary>
    private const float AgainFrom = 22, NowOrNever = 14;
    /// <summary>Whoever stays out two laps in a row knows what he is doing.</summary>
    private const int MostLaps = 2;
    private const int WorthTelling = 3, ChangesPerStint = 2;
    /// <summary>Laps: another lap for a stop that is farther away is no news yet. With every lap the use of fuel is known better, and the stop goes to and fro.</summary>
    private const int Nearby = 6;
    /// <summary>Seconds and laps a new plan has to stand before it is told. While the track changes, one car that tries other tyres can turn it round for a lap, and its next lap back again.</summary>
    private const double Stands = 20;
    private const int StandsLaps = 2;

    private int _told = -1, _times, _laps, _changes, _made;
    /// <summary>The laps he was given for the stop, (-1, -1) = none yet.</summary>
    private (int First, int Last) _window = (-1, -1);
    /// <summary>The first lap on which he expects the stop, as he has heard it. 0 = he has heard nothing.</summary>
    private int _expects;
    private double _toldAt;
    private string _toldAs = "";
    /// <summary>What he believes about the next stop: the lap, and how many stops are left. -1 = he has heard nothing yet.</summary>
    private (int Lap, int Left) _plan = (-1, -1);
    private char _letter;
    private double _planSince;

    public override bool MayBeSilenced(Remark remark) => remark.Urgency > 0;
    /// <summary>He was told to box and has not said that he heard it.</summary>
    public bool Waiting { get; private set; }

    /// <summary>On his way to the pits, and he has not said that he heard it.</summary>
    public bool IsCalling(RaceState race) => Waiting && _told == LapOf(race);

    /// <summary>He was told that the tank is empty.</summary>
    public bool IsEmpty => _toldAs == "box.empty";

    /// <summary>The driver has said "copy".</summary>
    public void Answer() => Waiting = false;

    public override void Reset() => (_told, _times, _laps, _window, _expects, _changes, _plan, _letter, _made, Waiting) = (-1, 0, 0, (-1, -1), 0, 0, (-1, -1), '\0', 0, false);

    public override void Look(RaceState race)
    {
        if (!IsRacing(race) || race.Pits[race.Me].InLane)
        {
            Drop();
            Waiting = false;
            if (race.Me >= 0 && race.Pits[race.Me].InLane) (_told, _laps) = (-1, 0);
            return;
        }
        // After a drive-through all he was told about the stop is still right.
        if (race.Pits[race.Me].RealStops is var made && made != _made) (_made, _window, _expects, _changes, _plan) = (made, (-1, -1), 0, 0, (-1, -1));
        var (lap, seconds) = (LapOf(race), SecondsToPits(race));
        var plan = IsOutLap(race) ? null : race.Strategy.Plan;
        var next = plan is { Stops: [var first, ..] } ? first.Lap : -1;
        // The strategist may plan into the reserve, also without any stop to the flag. He is overruled only when there is nothing left at all.
        var empty = race.Fuel.RunsDry(toTheLastDrop: true) || race.Energy.RunsDry(toTheLastDrop: true);
        // "Box this lap" says somebody else then, and it is for the penalty alone.
        if (ServesFirst(race) && !empty)
        {
            Drop();
            (Waiting, _told) = (false, -1);
            return;
        }
        var isDue = empty || (next >= 0 && next <= lap && race.Strategy.CallsIn) || (plan is null && (race.Fuel.RunsDry(toTheLastDrop: false) || race.Energy.RunsDry(toTheLastDrop: false)));
        // Whoever comes in while the pits are closed gets a penalty, also when he was told "next lap" a lap ago. There may still be time for them to open.
        var isOpen = race.Frame.PitsOpen;
        var comes = _told == lap || (!isOpen && _window == (lap, lap) && seconds < CalledFrom);
        if (isDue && isOpen) CallIn(race, lap, seconds, empty);
        else if (comes && race.Track.WayToPits > 0 && (plan is not null || !isOpen))
        {
            // He was told to come in on this lap, and that is not right any more.
            _told = -1;
            if (!isOpen) _window = (-1, -1);
            Waiting = false;
            if (seconds > TooLate) Want(race, "box.changed", seconds);
        }
        else if (!isOpen && Waits is { Urgency: 0, Call: not "box.changed" }) Drop("the pits were closed");
        else if (Waits is null or { Urgency: > 0 })
        {
            if (plan is null) Drop();
            else TellPlan(race, plan, lap, next);
        }
        if (Waits is not { Urgency: 0 } remark) return;
        // Whoever has heard it already is on his way in, most of the time: that is no reason to talk while he brakes.
        if (_told != lap || remark.Call == "box.changed") remark.Latest = race.Now + seconds - OverBefore - remark.Needs - Lead;
        else remark.Latest = empty && seconds < NowOrNever && race.Track.Load < 3 ? race.Now : double.PositiveInfinity;
    }

    /// <param name="empty">Another lap is impossible: he hears that, and he hears it as often as it takes.</param>
    private void CallIn(RaceState race, int lap, float seconds, bool empty)
    {
        // What he had to say about the plan is old now.
        if (Waits is { Urgency: > 0 } or { Call: "box.next" }) Drop();
        if (!(seconds < CalledFrom) || (_laps >= MostLaps && !empty)) return;
        if (_told != lap)
        {
            // Other words for what he is saying just now would be the same thing twice.
            if (seconds < TooLate || (!empty && Waits is { Fate: Fate.Speaks, Call: "box.now" or "box.clean-air" or "box.sooner" })) return;
            // Who has just heard "next lap" must not think that this is the same news.
            Want(race, empty ? "box.empty" : _expects > lap ? "box.sooner" : IsClean(race) ? "box.clean-air" : "box.now", seconds, orElse: "box.now");
        }
        else if (Waiting && _times < 2 && seconds is < AgainFrom and > TooLate && race.Now - _toldAt > AgainFrom / 2) Want(race, _toldAs == "box.empty" ? _toldAs : "box.now", seconds);
    }

    private static bool IsClean(RaceState race) => race.Strategy.Rejoin is [{ TrafficCost: < 0.5f }, ..];

    /// <summary>The window when it opens, the last lap before a stop he has heard nothing about, and a plan that is a new one.</summary>
    private void TellPlan(RaceState race, StopOption plan, int lap, int next)
    {
        var (first, last) = race.Strategy.Window;
        var now = (Lap: next, Left: plan.Stops.Count);
        // The plan they have agreed on before the race counts as told. Without one there is nothing that could be new.
        if (_plan.Left < 0 && race.Strategy.Letters.Count > 0) _plan = now;
        var isExpected = _window.Last > 0 && now.Lap >= _window.First && now.Lap <= _window.Last + 1;
        var isNew = _plan.Left >= 0 && (now.Left != _plan.Left || (Math.Abs(now.Lap - _plan.Lap) >= WorthTelling && Math.Min(now.Lap, _plan.Lap) - lap <= Nearby)) && !isExpected;
        var letter = LetterOf(race, plan);
        if (_letter == '\0') _letter = letter;
        if (!isNew && letter == _letter) _planSince = race.Now;
        var isSure = race.Now - _planSince > (race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter ? StandsLaps * LapTime(race) : Stands) && _changes < ChangesPerStint;
        // While the pits are closed nobody hears of a lap on which he may come in.
        var isOpen = race.Frame.PitsOpen && race.Strategy.KnowsTheLane;
        // Two words are enough for a plan they have agreed on before the race.
        if (letter != _letter && letter != '\0' && isSure) Want(race, "plan.letter", 120, new(-1, Event: new RaceEvent { Value = letter }), urgency: 2);
        // Behind the line it would be the lap after.
        else if (isOpen && next == lap + 1 && _window.Last < 0) Want(race, "box.next", float.MinNumber(60, SecondsTo(race, 0) - OverBefore));
        else if (isOpen && first > 0 && last > first && lap >= first - 1 && lap < last && _window.Last < 0) Want(race, "window.any", AsLongAsTrue);
        else if (isNew && isSure && (next < 0 || next > lap + 1)) Want(race, "plan.changed", 120);
        else if (Waits is not null) Drop();
    }

    private static char LetterOf(RaceState race, StopOption plan) => StrategyDesk.LetterOf(plan, race.Strategy.Letters, race.Pits[race.Me].Count);

    protected override void Over(RaceState race, Remark remark)
    {
        var plan = race.Strategy.Plan;
        if (plan is not null) (_plan, _letter) = ((plan.Stops is [var next, ..] ? next.Lap : -1, plan.Stops.Count), LetterOf(race, plan));
        if (remark.Fate == Fate.Said) _expects = remark.Call switch { "window.any" => race.Strategy.Window.First, "plan.changed" or "plan.letter" => _plan.Lap, "box.next" or "box.changed" => LapOf(race) + 1, _ => _expects };
        switch (remark.Call)
        {
            case "window.any": _window = race.Strategy.Window; break;
            case "box.next": _window = (LapOf(race) + 1, LapOf(race) + 1); break;
            case "plan.changed" or "plan.letter": _changes++; break;
            case "box.changed": break;
            default:
                if (_told != LapOf(race)) (_told, _times, _laps) = (LapOf(race), 0, _laps + 1);
                (_toldAt, _toldAs, _times, Waiting) = (race.Now, remark.Call, _times + 1, remark.Fate == Fate.Said);
                break;
        }
    }
}

/// <summary>
/// The settings for the next stop: put on the card one lap before, and said once, because nothing is set until the driver has pressed. Said
/// again only when it has to be the other kind of tyre or clearly more or less fuel: whoever has pressed for something else must not miss that.
/// Then he hears whether the game has taken it. Where the game takes no such orders he hears the numbers. And when he comes in with too little
/// for the flag, he hears that on his way to the pits, and once more in the lane.
/// </summary>
/// <param name="isAsked">He hears the question about it just now, or thinks about it.</param>
internal sealed class PitCardNotice(IPitDesk pits, Func<string, RaceState, FactSheet> facts, Func<bool> isAsked) : Notice("stops")
{
    /// <summary>He comes in with too little for the flag, and the same for who has no button to say yes with.</summary>
    internal const string TooLittle = "pit.short";
    private const string TooLittleTold = "pit.short-tell";
    private const float WorthChanging = 2;
    /// <summary>
    /// Share of a tank, and seconds for which it has to be so. In a recorded race he was asked for 43 litres, a minute later the plan spared him a stop
    /// with 87, and nobody said that he has to press once more.
    /// </summary>
    private const float ClearlyOther = 0.1f;
    private const double Stands = 20;
    /// <summary>
    /// Seconds: the automatic fuel of iRacing goes to and fro by a litre, and what it has made of our order shows after a while. Seconds to the pit entry from when on
    /// he is on his way in, and nearer than that he brakes for it.
    /// </summary>
    private const double Settled = 3;
    private const float OnHisWay = 75, TooNear = 8;
    private PitOrder? _order;
    private PitDeskState _state;
    /// <summary>
    /// By the stops before it: for which stop he has said it, for which one on the way in and once more on the way to the box, for which one the driver has said no, and for
    /// which one the game has taken an order.
    /// </summary>
    private int _toldFor, _warnedFor, _remindedFor, _refusedFor, _setFor;
    /// <summary>How much that was.</summary>
    private float _setFuel;
    /// <summary>When the order of the game was last enough for the flag, and when it was last what he has confirmed.</summary>
    private double _enoughAt, _asSetAt;
    /// <summary>On what and with how much he believes he goes out again, and since when that is not clearly wrong any more.</summary>
    private TyreKind _toldKind;
    private float _toldFuel;
    private double _fuelIsRight;

    /// <summary>What was proposed when the game took it: by the time he hears of it other numbers may be right.</summary>
    public FactSheet? Taken { get; private set; }

    public override double Every => 1;
    public override bool Counts => false;
    public override bool AnyWords => false;
    /// <summary>What becomes of his press he must hear, and that the tank will be empty before the flag.</summary>
    public override bool MayBeSilenced(Remark remark) => remark.Urgency > 1 && remark.Call is not (TooLittle or TooLittleTold);

    /// <summary>
    /// What he has ordered himself for this stop, by voice: about that the plan has nothing to say any more, unless the road wants another kind of tyre than it did then.
    /// And whether he knows that his fuel is not enough.
    /// </summary>
    private (int Stop, float? Fuel, PitOrder? Tyres, TyreKind Kind, bool KnowsShort) _own;

    public override void Reset()
    {
        (_own, IsAgreedAloud) = ((-1, null, null, TyreKind.Unknown, false), false);
        (_order, _state, _toldFor, _warnedFor, _remindedFor, _refusedFor, _setFor, _toldKind, _toldFuel, _setFuel, _fuelIsRight, _enoughAt, _asSetAt) = (null, PitDeskState.Nothing, -1, -1, -1, -1, -1, TyreKind.Unknown, 0, 0, 0, 0, 0);
    }

    /// <summary>The game has taken what he has ordered by voice.</summary>
    public void Keep(RaceState race, StopOrder order)
    {
        if (race.Me < 0) return;
        if (_own.Stop != race.Pits[race.Me].RealStops) _own = (race.Pits[race.Me].RealStops, null, null, TyreKind.Unknown, false);
        if (order.Fuel is not null) (_own.Fuel, _own.KnowsShort) = (order.Fuel, order.Limit == FuelLimit.TooLittle);
        if (order.Tyres is not null) (_own.Tyres, _own.Kind) = (order.ToOrder(race), PlannedKind(race));
    }

    /// <summary>He has said yes to the question, and waits for an answer.</summary>
    public bool IsAgreedAloud { get; set; }

    private bool HasHis(RaceState race) => race.Me >= 0 && _own.Stop == race.Pits[race.Me].RealStops;
    private PitOrder? HisTyres(RaceState race) => HasHis(race) && _own.Kind == PlannedKind(race) ? _own.Tyres : null;
    private static TyreKind PlannedKind(RaceState race) => race.Strategy.Plan is { Stops: [var next, ..] } ? KindAfter(race, next) : race.Tyres.Kind(race.Me);

    /// <summary>The facts of the question as the order on the card has them: he hears all that his yes sets, and nothing else.</summary>
    /// <param name="marks">The kinds of tyres that this car can have.</param>
    public static FactSheet AsOrdered(FactSheet sheet, PitOrder order, IReadOnlyList<char> marks)
    {
        sheet.Drop("pit.add_l").Drop("pit.add_gal").Drop("pit.tyres").Block("pit");
        if (order.FuelLitres is > 0 and var litres) sheet.Add("add", litres, FactKind.Litres);
        else if (order.Services is not null) sheet.Word("fuel", "none");
        return order.Services is { } services ? sheet.Word("tyres", StopOrder.WordOf(services & PitService.AllTyres, order.TyreIndex is { } index && (uint)index < (uint)marks.Count ? marks[index] : '\0')) : sheet;
    }

    /// <summary>The driver does not want it: for this stop he is not asked again.</summary>
    public void Refuse(RaceState race) => _refusedFor = race.Me < 0 ? -1 : race.Pits[race.Me].RealStops;

    public override void Look(RaceState race)
    {
        if (pits.State != _state)
        {
            _state = pits.State;
            // The desk is cleared some seconds later, and he may hear of it only then.
            Taken = pits.Proposal?.Facts ?? Taken;
            // He has pressed and waits for it, however long it takes until there is a place for it.
            // What becomes of an order by voice, or of his yes, he hears as the answer to it.
            var isHis = IsAgreedAloud || pits.Proposal is { ByVoice: true };
            if (_state is not (PitDeskState.Waiting or PitDeskState.Sent)) IsAgreedAloud = false;
            if (_state == PitDeskState.Set) (_setFor, _setFuel) = pits.Proposal?.Order.FuelLitres is { } litres && race.Me >= 0 ? (race.Pits[race.Me].RealStops, litres) : (-1, 0);
            if (_state == PitDeskState.Set && !isHis) Want(race, "pit.set", 90, urgency: 1);
            if (_state == PitDeskState.Failed && !isHis) Want(race, "pit.failed", 90, urgency: 1);
        }
        if (Waits is { Call: "pit.set" or "pit.failed" }) return;
        if (pits is { State: PitDeskState.Waiting or PitDeskState.Sent, Proposal.ByVoice: true })
        {
            Drop();
            return;
        }
        var stop = race.Me < 0 ? -1 : race.Pits[race.Me].RealStops;
        if (_refusedFor != stop && AsksOnTheWay(race, stop)) return;
        if (!IsRacing(race) || race.Pits[race.Me].InLane || IsOutLap(race) || race.Strategy.Plan is not { Stops: [var next, ..] } || next.Lap - LapOf(race) > (_order is null ? 1 : 2))
        {
            Drop();
            _order = null;
            return;
        }
        var order = OrderFor(race, next);
        if (!(MathF.Abs(order.Fuel - _toldFuel) > ClearlyOther * race.Fuel.Capacity)) _fuelIsRight = race.Now;
        var isNews = _toldFor != stop || KindAfter(race, next) != _toldKind || race.Now - _fuelIsRight > Stands;
        if (!pits.Supported)
        {
            if (isNews) Want(race, "pit.tell", 100);
            return;
        }
        if (IsTakenBack(race, stop))
        {
            _setFor = -1;
            Want(race, "pit.failed", 90, urgency: 1);
            return;
        }
        if (IsSet(race, order) || _refusedFor == stop)
        {
            // He has set it himself: then there is nothing to press.
            if (pits.State == PitDeskState.Waiting) pits.Dismiss();
            Drop();
            return;
        }
        // His yes is for what he has heard: until then the card stands still, whatever the plan makes of the last lap.
        if (pits.State == PitDeskState.Waiting && isAsked()) return;
        // The card changes only while he has eyes for it.
        if (!race.Track.Busy && (pits.State == PitDeskState.Nothing || (pits.State == PitDeskState.Waiting && (_order is null || _order.Services != order.Services || (_order.TyreIndex ?? -1) != order.Tyre || MathF.Abs((_order.FuelLitres ?? 0) - order.Fuel) >= WorthChanging))))
            Propose(race, order);
        if (pits.State == PitDeskState.Waiting && isNews) Want(race, "pit.ask", 100);
        else Drop();
    }

    /// <summary>
    /// He comes in with too little for the flag: while he is still on the track there is time to put it right, and on the way to the box, also with neither fuel nor tyres,
    /// it is the last moment for one press.
    /// </summary>
    private bool AsksOnTheWay(RaceState race, int stop)
    {
        if (HasHis(race) && _own.KnowsShort) return false;
        var (isIn, isEnough) = (race.Pits.Mine.Step == StopStep.In, !OrdersTooLittle(race));
        if (isEnough) _enoughAt = race.Now;
        if (race.Strategy.Plan is not { Stops: [var now, ..] } || now.Lap - LapOf(race) > (isIn ? 1 : 0) || DrivesThrough(race)) return false;
        if (isIn ? _remindedFor == stop || (isEnough && !race.Pits.NothingOrdered) : _warnedFor == stop || race.Now - _enoughAt < Settled || SecondsToPits(race) is not (> TooNear and < OnHisWay)) return false;
        if (!isEnough && !(now.Fuel > 0)) return false;
        // What was on the card was right until now, or it has gone meanwhile. "Too little fuel" speaks of fuel, so nothing else goes with his yes to it.
        if (!isEnough && (pits.State == PitDeskState.Nothing || pits is { State: PitDeskState.Waiting, Proposal.Order.Services: not null })) Propose(race, new PitOrder(now.Fuel, null, null) { About = 0 });
        else if (pits.State == PitDeskState.Nothing) Propose(race, OrderFor(race, now));
        if (pits.Supported ? pits.State != PitDeskState.Waiting : isEnough) return false;
        var call = isEnough ? "pit.ask" : pits.Supported ? TooLittle : TooLittleTold;
        if (isIn) Want(race, call, 10, latest: 0, urgency: 0);
        else Want(race, call, SecondsToPits(race) - TooNear, urgency: 2);
        return true;
    }

    /// <summary>After he has pressed the automatic fuel of iRacing has put its own amount back, and he believes that all is set.</summary>
    private bool IsTakenBack(RaceState race, int stop)
    {
        var player = race.Frame.Player;
        if (_setFor != stop || MathF.Abs(player.PitFuelRequest - _setFuel) < WorthChanging) _asSetAt = race.Now;
        return race.Now - _asSetAt > Settled && (player.PitRequest & PitService.AutoFuel) != 0;
    }

    /// <summary>The windscreen and a fast repair are his: what he has ticked there stays, also when he does so while he is asked.</summary>
    private void Propose(RaceState race, (float Fuel, PitService Services, int Tyre) order) =>
        Propose(race, new PitOrder(order.Fuel > 0 ? order.Fuel : null, order.Services, order.Tyre < 0 ? null : order.Tyre) { About = PitService.AllTyres | PitService.Fuel });

    private void Propose(RaceState race, PitOrder order) => pits.Propose(new PitProposal(_order = order, AsOrdered(facts("pit.ask", race), order, race.Info.PlayerCar.TyreMarks)));

    private static TyreKind KindAfter(RaceState race, in PlannedStop stop) => TyreMark.KindOf(stop.Tyres) is not TyreKind.Unknown and var kind ? kind : race.Tyres.Kind(race.Me);

    /// <summary>
    /// The last stop, and with what he has ordered he does not see the flag, although the tank holds enough, or nearly enough for who saves. In a
    /// recorded race he turned it down by three litres in the pit lane: that cost him another stop and six places. It was the automatic fuel of iRacing
    /// that he turned down there, as in all his races: with its margin gone it is a litre or two short now and then.
    /// </summary>
    private static bool OrdersTooLittle(RaceState race)
    {
        const float clearly = 0.1f;
        var (player, fuel) = (race.Frame.Player, race.Fuel);
        return (race.Frame.Known & KnownFacts.PitRequest) != 0 && (player.PitRequest & PitService.Fuel) != 0 && race.Strategy.Plan is { Stops.Count: 1 }
            && Math.Min(fuel.Level + player.PitFuelRequest, fuel.Capacity) / fuel.PerLap < Math.Min(race.Finish.LapsToGo, fuel.Capacity / fuel.PerLap) - clearly;
    }

    /// <summary>What the plan wants, or the driver has ordered for this stop.</summary>
    private (float Fuel, PitService Services, int Tyre) OrderFor(RaceState race, in PlannedStop stop)
    {
        var fuel = HasHis(race) && _own.Fuel is { } litres ? litres : float.MaxNumber(stop.Fuel, 0);
        var his = HisTyres(race);
        var tyres = his is { Services: { } wheels } ? wheels & PitService.AllTyres : race.Strategy.TakesTyres(stop) ? PitService.AllTyres : 0;
        var services = (fuel > 0 ? PitService.Fuel : 0) | tyres;
        if (his is not null) return (fuel, services, his.TyreIndex ?? -1);
        var marks = race.Info.PlayerCar.TyreMarks;
        var index = -1;
        for (var i = 0; i < marks.Count && index < 0 && stop.Tyres != TyreMark.Unknown; i++)
            if (marks[i] == stop.Tyres) index = i;
        return (fuel, services, index);
    }

    /// <summary>The driver has it like that already.</summary>
    private static bool IsSet(RaceState race, (float Fuel, PitService Services, int Tyre) order)
    {
        const PitService asked = PitService.AllTyres | PitService.Fuel;
        var player = race.Frame.Player;
        return (race.Frame.Known & KnownFacts.PitRequest) != 0 && (player.PitRequest & asked) == (order.Services & asked) && !(order.Fuel > 0 && MathF.Abs(player.PitFuelRequest - order.Fuel) >= WorthChanging)
            && (order.Tyre < 0 || player.PitTyreRequest < 0 || order.Tyre == player.PitTyreRequest);
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Call is not ("pit.ask" or "pit.tell" or TooLittle or TooLittleTold)) return;
        _toldFor = race.Pits[race.Me].RealStops;
        if (race.Strategy.Plan is { Stops: [var next, ..] }) (_toldKind, _toldFuel, _fuelIsRight) = (KindAfter(race, next), OrderFor(race, next).Fuel, race.Now);
        if (remark.Urgency == 0) _remindedFor = _toldFor;
        else if (remark.Call is TooLittle or TooLittleTold) _warnedFor = _toldFor;
    }
}

/// <summary>From the pit entry until the car drives again: every word at its second.</summary>
internal sealed class PitWorkNotice() : Notice("pit-work")
{
    private const double Again = 4, Settled = 0.4;
    /// <summary>Litres that have run in since he was sent away: then the crew has really worked once more.</summary>
    private const float MoreFuel = 1;
    private StopStep _step;
    private double _since, _toldAt;
    private int _counted;
    private bool _worked;
    /// <summary>He was sent away at this visit: the litres in the tank then, and how many tyres were on. NaN = not yet.</summary>
    private (float Litres, int Tyres) _sentAway;

    public override double Every => 0;
    public override bool Counts => false;

    public override void Reset() => (_step, _since, _toldAt, _counted, _worked, _sentAway) = (StopStep.None, 0, double.NegativeInfinity, 3, false, (float.NaN, 0));

    /// <summary>
    /// Once at every visit, and again only when more fuel or other tyres have gone in since. Le Mans Ultimate says "the crew works" and "done" in turn for as long as a car stands in
    /// its box: a driver who had parked there heard "go, go, go" eleven times in a minute.
    /// </summary>
    private bool IsSentAway(RaceState race)
    {
        var now = (Litres: race.Frame.Player.FuelLitres, Tyres: System.Numerics.BitOperations.PopCount((uint)race.Pits.TyresChanged));
        if (!float.IsNaN(_sentAway.Litres) && !(now.Litres > _sentAway.Litres + MoreFuel) && now.Tyres <= _sentAway.Tyres) return false;
        _sentAway = (float.IsNaN(now.Litres) ? 0 : now.Litres, now.Tyres);
        return true;
    }

    public override void Look(RaceState race)
    {
        var stop = race.Pits.Mine;
        if (race.Me < 0 || !race.Pits[race.Me].InLane) _sentAway.Litres = float.NaN;
        if (stop.Step != _step)
        {
            Drop();
            if (stop.Step == StopStep.In) (_counted, _worked) = (3, false);
            _worked |= stop.Step is StopStep.Work or StopStep.Optional;
            // A penalty is served without a crew: nobody waves him off. In practice he may stand as long as he likes.
            if (stop.Step == StopStep.Go && _worked && race.Session.IsRace && IsSentAway(race)) Want(race, stop.Enough ? "stop.enough" : "stop.go", 3, latest: 0);
            if (stop.Step == StopStep.Optional) Want(race, PaysOff(race) ? "repair.do" : "repair.skip", 15);
            (_step, _since, _toldAt) = (stop.Step, race.Now, double.NegativeInfinity);
        }
        if (stop.Step == StopStep.In && _counted > 0 && stop.ToBrake <= _counted - 1 + Lead && !DrivesThrough(race))
        {
            _counted = Math.Min(_counted - 1, Math.Max(0, (int)MathF.Ceiling(stop.ToBrake - Lead)));
            Want(race, "stop.count", 0.5, new(-1, Event: new RaceEvent { Number = _counted + 1, Value = _counted + 1 }), latest: 0);
        }
        if (stop.Step != StopStep.Misplaced || race.Now - _since < Settled || race.Now - _toldAt < Again) return;
        var call = race.Frame.Player.StallStatus switch
        {
            PitStallStatus.TooFarLeft => "stall.left", PitStallStatus.TooFarRight => "stall.right", PitStallStatus.TooFarForward => "stall.forward", PitStallStatus.TooFarBack => "stall.back",
            PitStallStatus.BadAngle => "stall.angle", _ => "",
        };
        if (call.Length > 0) Want(race, call, 2, latest: 0);
    }

    private static bool PaysOff(RaceState race) => race.Frame.Player.OptionalRepairSeconds < race.Driving.Health.SecondsPerLap * race.Finish.LapsToGo;

    protected override void Over(RaceState race, Remark remark) => _toldAt = race.Now;
}

/// <summary>While the crew works he has time for the race: who has stopped already, and how much is still to go.</summary>
internal sealed class BoxNotice() : Notice("talk-in-the-box")
{
    /// <summary>Seconds of work that must be left, and how long he tries: when there is nothing to tell the next one comes.</summary>
    private const float LongEnough = 15, Tries = 3;
    private static readonly string[] Talks = ["missed.stops", "answer.laps"];
    private int _next;

    public override bool Counts => false;

    public override void Reset() => _next = 0;

    public override void Look(RaceState race)
    {
        var stop = race.Pits.Mine;
        if (stop.Step != StopStep.Work || !IsRacing(race))
        {
            Drop();
            _next = 0;
        }
        // Where the game does not tell how long it takes, "go" cuts him off when it must.
        else if (Waits is null && _next < Talks.Length && !(stop.WorkLeft < LongEnough))
            Want(race, Talks[_next++], Tries, new(-1, Event: new RaceEvent { Kind = RaceEventKind.PitExited, Car = -1, Clock = LastOut(race) }), urgency: 3, tries: true);
    }

    /// <summary>On our clock: since he drove out of his last stop, or since the start.</summary>
    private static double LastOut(RaceState race) =>
        race.Pits[race.Me].Stops is [.., var last] ? race.Now - race.Frame.SessionTime + last.EnteredAt + last.LaneSeconds : double.NegativeInfinity;
}

/// <summary>Back on the track: where he is now, and what the stop has cost. Once per stop, so it needs no share of the calls.</summary>
internal sealed class AfterStopNotice() : Notice("after-the-stop")
{
    private const float WorthTelling = 3;
    /// <summary>Seconds to somebody of his class who flies by while he is still slow, and until then: his place is not the one he comes out in. In a recorded race he heard that he was sixth, and was seventh.</summary>
    private const float Comes = 3;
    private const double Passes = 3;
    private bool _review;

    public override bool Counts => false;

    public override void Reset() => _review = false;

    public override void Hear(RaceState race, in RaceEvent happened)
    {
        if (happened.Car != race.Me || !IsRacing(race)) return;
        if (happened.Kind == RaceEventKind.PitEntered) Drop();
        if (happened.Kind != RaceEventKind.PitExited || !(happened.Before >= 2)) return;
        _review = race.Pits.Lost.Total > WorthTelling;
        Want(race, "stop.out", 90, new(-1, Event: happened));
        foreach (ref readonly var row in race.Relative.Behind)
            if (Waits is { } remark && row is { Role: RelativeRole.Rival, Interval: > -Comes } && !race.Pits[row.Car].InLane) remark.NotBefore = race.Now + Passes;
    }

    protected override void Over(RaceState race, Remark remark)
    {
        if (_review) Want(race, "stop.review", 150);
        _review = false;
    }
}
