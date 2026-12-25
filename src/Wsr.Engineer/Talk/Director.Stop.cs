using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// Orders for the next stop by voice. He reads back in one short sentence what was ordered, and asks. Only a yes to this very question
/// sends it, or the button, and both only within ten seconds. Everything else changes it or lets it run out. "Set" he says when the game shows it.
/// </summary>
public sealed partial class Director
{
    /// <summary>
    /// Seconds: a yes counts so long after the question was heard; it may take so long until it is; a question back stays open; and so long he may
    /// still say "make it thirty".
    /// </summary>
    private const double YesWithin = 10, UntilHeard = 25, StillOrders = 120, LongestSpeech = 30;
    /// <summary>Seconds: he has begun to speak in time, and it takes so long until it is understood.</summary>
    private const double Understands = 5;
    /// <summary>Words: a longer sentence that nobody understands is no yes that was misheard.</summary>
    private const int ShortAnswer = 5;
    /// <summary>He reads it back; he does so once more because he has not understood the answer; its time is over without a yes.</summary>
    private const string ReadsBack = "pit.order", AsksAgain = "pit.again", RanOut = "pit.expired";
    /// <summary>What it is made of, one after the other.</summary>
    private static readonly string[] PartsOfStop = ["pit.part-all", "pit.part-fuel", "pit.part-tyres", "pit.part-screen", "pit.part-repair"];

    /// <summary>What he has ordered and not agreed to yet, and what has run out: a late yes brings the question back.</summary>
    private StopOrder? _order, _late;
    private double _orderUntil, _stopSpokenOf = double.NegativeInfinity;
    /// <summary>He was asked back which tyres, or how much; and once more because his answer was not understood, or because his yes was not clear.</summary>
    private bool _isAskedBack, _isAskedTwice, _isDoubted;
    /// <summary>What the question on the air is about, and the last one he has heard: when that was, and whether he has heard all that he would say yes to.</summary>
    private PitProposal? _put;
    private (PitProposal? Proposal, double At, bool IsWhole) _asked;
    /// <summary>What he has said yes to: he hears at once what has become of it.</summary>
    private PitProposal? _agreed;
    /// <summary>The one before is still on its way into the game.</summary>
    private StopWish? _heldWish;
    private PitDeskState _stopState;
    /// <summary>When he pressed the button for what he is saying, NaN when nobody has told.</summary>
    private double _spokeSince = double.NaN;

    /// <summary>Somebody understands what the driver says: then a yes does what else only the button can.</summary>
    public bool Hears { get; set; }

    private bool HasMyOrder => _pits is { State: PitDeskState.Waiting, Proposal.ByVoice: true };

    /// <summary>He hears the question about the stop, or thinks about his answer: what it is about must not change behind his back.</summary>
    private bool IsAskedAboutStop => AsksForPress(_call?.Name) || (_asked.Proposal is { } asked && ReferenceEquals(asked, _pits.Proposal) && _now - _asked.At < YesWithin + Understands);

    /// <summary>He waits for a yes or for the rest of an order. Nothing that has time is said now.</summary>
    private bool WaitsForOrder => HasMyOrder || (_isAskedBack && _now < _orderUntil);

    private void ForgetOrder() => (_order, _late, _isAskedBack, _isAskedTwice, _isDoubted, _put, _asked, _agreed, _heldWish, _stopSpokenOf, _spokeSince) = (null, null, false, false, false, null, default, null, null, double.NegativeInfinity, double.NaN);

    /// <summary>He has heard something. A yes that comes now answers it, and nothing that was asked before.</summary>
    private void HasHeard(Spoken? last)
    {
        if (last?.Call is { Line.Text: var text } call && AsksForPress(call.Name))
        {
            // Behind the row stands nothing but the question. Its first letter may be a capital one.
            var row = call.Facts.Facts.FirstOrDefault(fact => fact.Path == "pit.row").Text ?? "";
            var needed = row.Length > 1 && text.LastIndexOf(row[1..], StringComparison.Ordinal) is >= 0 and var at ? at + row.Length - 1 : text.Length - 2;
            _asked = (_put, _now, last.Whole || last.Text.Length >= needed);
            if (HasMyOrder) _orderUntil = _now + YesWithin;
        }
        // "Say again?" is no other subject.
        else if (last?.Call?.Name is "radio.say-again" or "radio.not-understood" or "radio.checking") _asked.At = _now;
        else _asked = default;
    }

    /// <summary>After every frame: what has become of the order, and whether its time is over.</summary>
    private void WatchOrder(RaceState race)
    {
        if (_pits.State != _stopState)
        {
            var before = _stopState;
            _stopState = _pits.State;
            if (_stopState is PitDeskState.Set or PitDeskState.Failed && _agreed is { } agreed && ReferenceEquals(agreed, _pits.Proposal)) HasBecome(race);
            else if (_order is not null && !_isAskedBack && before == PitDeskState.Waiting && _stopState == PitDeskState.Nothing)
            {
                // He stands in his box now.
                _order = null;
                Answer(race, "pit.too-late");
            }
        }
        if (_heldWish is { } wish && _pits.State != PitDeskState.Sent)
        {
            _heldWish = null;
            Order(race, wish);
        }
        if (!HasMyOrder) return;
        // As long as he speaks, and until it is understood, his time does not run out.
        if (_line.State is LineState.Listening or LineState.Thinking) _orderUntil = Math.Max(_orderUntil, _now + 1);
        if (_now <= _orderUntil) return;
        (_late, _order) = (_order, null);
        _pits.Dismiss();
        Answer(race, RanOut);
    }

    private void HasBecome(RaceState race)
    {
        var order = _order;
        (_order, _agreed, _stopSpokenOf) = (null, null, _now);
        if (_stopState == PitDeskState.Set)
        {
            if (order is not null) _card.Keep(race, order);
            Answer(race, "pit.set", new CallSubject(-1) { Facts = new FactSheet(default, sendNames: false).Block("pit").Word("voice", "yes") });
        }
        else if (order is not null && _pits.Result == PitOrderResult.NotThoseTyres)
        {
            // The rest of the order waits for his answer.
            (_order, _isAskedBack, _orderUntil) = (order with { Tyres = null, Kind = '\0' }, true, _now + UntilHeard);
            Answer(race, "pit.not-those");
        }
        else Answer(race, _pits.Result != PitOrderResult.NotNow ? "pit.failed" : race.Frame.Player.Driving ? "pit.too-late" : "pit.not-in-car");
    }

    /// <summary>A yes, a no, an order or a change of it. False = he speaks of something else.</summary>
    private bool TakeOrder(RaceState race, Heard heard)
    {
        var since = _now - _spokeSince < LongestSpeech ? _spokeSince : _now;
        _spokeSince = double.NaN;
        var isAsked = _pits.State == PitDeskState.Waiting && _asked.Proposal is { } asked && ReferenceEquals(asked, _pits.Proposal) && since - _asked.At <= YesWithin;
        // "Right." Nobody has asked for a side.
        if (heard.Wish is { MayBeYes: true } && !_isAskedBack) heard = heard with { Wish = new StopWish { Agrees = true }, IsSure = false };
        if (heard.Wish is not { } wish || (isAsked && !heard.IsSure && wish is { Names: true, IsOrder: false }))
        {
            // "Copy", "yes, and": he wants to answer, but that is no yes.
            if (!isAsked || _isAskedTwice || heard.Kind is not (HeardKind.Unsure or HeardKind.Noted) || heard.Said.Split(' ').Length > ShortAnswer || heard.Said.TrimEnd() is [.., '?']) return false;
            _isAskedTwice = true;
            ReadBack(race, isAgain: true);
            return true;
        }
        if (!wish.Names) return TakeYesOrNo(race, wish.Agrees == true, isAsked, heard.IsSure);
        var isOpen = isAsked || WaitsForOrder;
        if (!isOpen && _desk?.Expects(race) == true && wish.Fuel == StopFuel.Unsaid && (heard.Car is not null || !race.Frame.Player.Driving)) return false;
        if (!wish.IsOrder)
        {
            // "Thirty" is one when he was asked, or has just spoken of the stop. "One more lap" is his answer to something else.
            if (!isOpen && (_now - _stopSpokenOf > StillOrders || heard.Kind is HeardKind.Question or HeardKind.Order)) return false;
            if (wish is { Unit: StopUnit.Laps, Fuel: StopFuel.Amount } && !_isAskedBack) return false;
        }
        // "Yes, twenty litres": he says what he agrees to.
        if (wish.Agrees == true && isAsked && _order is { } mine && mine.With(wish, race, HisUnits).Order.ToOrder(race) == _pits.Proposal!.Order) return TakeYesOrNo(race, isYes: true, isAsked, heard.IsSure);
        Order(race, wish);
        return true;
    }

    private bool TakeYesOrNo(RaceState race, bool isYes, bool isAsked, bool isSure)
    {
        if (isAsked && !isYes)
        {
            var isMine = HasMyOrder;
            Refuse(race);
            if (isMine) return true;
            _stops.Answer();
            Answer(race, "radio.copy");
        }
        else if (isAsked)
        {
            // What he has not heard to its end is no yes to it. What we have not heard clearly has to be said twice.
            if (!_asked.IsWhole) ReadBack(race);
            else if (!isSure && !_isDoubted)
            {
                ReadBack(race, isAgain: true);
                _isDoubted = true;
            }
            else
            {
                _card.IsAgreedAloud = true;
                Agree();
            }
        }
        // Somebody else has spoken since, or it took too long: he hears once more what he would say yes to.
        else if (HasMyOrder && isYes) ReadBack(race);
        else if (HasMyOrder) Refuse(race);
        else if (isYes && _late is { } late && JustHeard == RanOut)
        {
            _order = late;
            ReadBack(race);
        }
        // It is about what the strategist has put on the card, and nobody has said anything else since. But it took him long, or the plan is another one by now.
        else if (_pits.State == PitDeskState.Waiting && AsksForPress(_last?.Call?.Name) && isYes) ReadBack(race);
        else return false;
        return true;
    }

    private Units HisUnits => new(_settings().Look.MetricUnits, _settings().Look.Celsius);

    private void Order(RaceState race, StopWish wish)
    {
        _stopSpokenOf = _now;
        var why = !race.Live ? "radio.old-data" : !_pits.TakesOrders ? "pit.no-orders" : PitState.Of(race) is not { CanSend: false } ? "" : race.Frame.Player.Driving ? "pit.too-late" : "pit.not-in-car";
        if (why.Length > 0)
        {
            Answer(race, why);
            return;
        }
        if (_pits.State == PitDeskState.Sent)
        {
            _heldWish = wish;
            return;
        }
        _stops.Answer();
        // "No, forty": what the strategist has proposed a moment ago, a little different.
        var before = _order ?? (_pits is { State: PitDeskState.Waiting, Proposal: { ByVoice: false } his } && ReferenceEquals(his, _asked.Proposal) ? StopOrder.Of(his.Order, race.Info.PlayerCar.TyreMarks) : new StopOrder());
        (var order, why) = before.With(wish, race, HisUnits);
        (_isAskedBack, _isAskedTwice, _isDoubted) = (why is StopOrder.WhichTyres or StopOrder.HowMuch, false, false);
        if (_isAskedBack || order.IsEmpty || order.IsSet(race))
        {
            if (HasMyOrder) _pits.Dismiss();
            (_order, _orderUntil) = (_isAskedBack ? order : null, _now + UntilHeard);
            Answer(race, why.Length > 0 ? why : "pit.already", new CallSubject(-1) { Facts = order.Facts(race, HisUnits) });
            return;
        }
        _order = order;
        ReadBack(race, why);
    }

    /// <summary>He says what he has understood, and asks.</summary>
    /// <param name="first">What he has to say before, empty = nothing.</param>
    /// <param name="isAgain">His answer was not understood, or not clearly.</param>
    private void ReadBack(RaceState race, string first = "", bool isAgain = false)
    {
        if (_order is not { } order)
        {
            Answer(race, AsksToConfirm);
            return;
        }
        var proposal = new PitProposal(order.ToOrder(race), order.Facts(race, HisUnits)) { ByVoice = true };
        (_order, _late, _isAskedBack, _orderUntil, _stopSpokenOf) = (order with { KnowsLimit = true }, null, false, _now + UntilHeard, _now);
        _pits.Propose(proposal);
        var asks = (isAgain ? AsksAgain : ReadsBack, new CallSubject(-1) { Facts = proposal.Facts });
        if (first.Length > 0) Answer(race, [(first, new CallSubject(-1) { Facts = proposal.Facts }), asks]);
        else Answer(race, [asks]);
    }

    /// <summary>He hears of the strategist's proposal what stands on the card. The plan may have moved a little since.</summary>
    private FactSheet AsOnTheCard(RaceState race, FactSheet sheet) =>
        _pits is { State: PitDeskState.Waiting, Proposal: { ByVoice: false, Order: var order } } ? PitCardNotice.AsOrdered(sheet, order, race.Info.PlayerCar.TyreMarks) : sheet;

    /// <summary>What is on the card in one row for the sentence, "twenty litres, no tyres", and whether his yes is enough.</summary>
    private FactSheet WithRow(FactSheet sheet)
    {
        if (Hears && !sheet.Facts.Any(fact => fact.Path == "pit.voice")) sheet.Block("pit").Word("voice", "yes");
        return _phrases!.Row(PartsOfStop, sheet) is { Length: > 0 } row ? sheet.Block("pit").Outside("row", row, 200) : sheet;
    }
}
