using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>What the driver wants from him: buttons, questions that need no AI, and what a short touch of the talk button means.</summary>
public sealed partial class Director
{
    /// <summary>Seconds: the driver has asked, so he waits at most this long for a free hand, and a car gets its frame within the same time.</summary>
    private const double AnswerWithin = 3, PointWithin = 3, PointsFor = 3;
    private const double ProofFor = 6;
    private const int ProofLines = 3;
    /// <summary>Seconds: a new meaning of the button counts only after the driver could have read it; how long something wants an explanation; how long he may have missed something; how long the last sentence is worth repeating.</summary>
    private const double Readable = 1, Unexplained = 60, Missed = 90, Repeatable = 30, NotAgain = 2, JustCut = 1;
    private const double NoteWithin = 60, HalfAnOrder = 15, NotNow = 180, SpokenOf = 600;
    /// <summary>So few laps before the flag, "last lap?" asks whether this is it.</summary>
    private const float NearlyOver = 3.5f;
    /// <summary>The sentences that ask for the button, the name for the same words once more, and what is always true.</summary>
    private const string AsksToConfirm = "pit.ask", AsksForNote = "note.ask", SayItAgain = "radio.say-again", Unknown = "radio.unknown";

    /// <summary>Why he stops himself for a new answer.</summary>
    private const string MakesRoom = "the driver has asked something";

    private static bool AsksForPress(string? call) => call is AsksToConfirm or PitCardNotice.TooLittle or ReadsBack or AsksAgain;

    private readonly Queue<(string Call, CallSubject Subject)> _answers = new(4);
    private double _askedAt;
    private bool _quiet;
    /// <summary>He has said "not now": until then he hears only what he must know.</summary>
    private double _quietUntil = double.NegativeInfinity;
    private Order? _halfOrder;
    private double _halfOrderAt;

    private int _point = -1;
    private double _pointBy, _proofUntil, _noteAsked = double.NegativeInfinity;
    /// <summary>Where on the lap he was when he pressed the talk button, NaN when he stood; and the place that the engineer has spoken of last, and when.</summary>
    private float _spokeAt = float.NaN;
    private (float Fraction, double At) _spokenPlace = (float.NaN, double.NegativeInfinity);
    private (string Track, string Car) _notesFor;

    /// <summary>His sentence that the driver has cut off with the button, and how many seconds of it he had heard; and the last one he has heard to its end.</summary>
    private (Notice? Notice, Remark? Remark, double At, float Heard) _cut;
    private (Notice? Notice, Remark? Remark, double At) _spokenOf;
    private double _orderedAt = double.NegativeInfinity;
    private static readonly Order Drink = new(OrderWhen.CanDrink);
    /// <summary>Something has happened to him and nobody has said what. A blue flag comes fifty times in a race: it is explained when he asks, and that is all.</summary>
    private RaceEvent _puzzle, _blue;
    /// <summary>He was away or busy: since when, with his class place then, and until when.</summary>
    private (double Clock, double SessionTime, int Place) _away;
    private double _backAt = double.NegativeInfinity;
    /// <summary>His class place every half minute, for whoever asks what he has missed without having been away.</summary>
    private readonly (double Clock, double SessionTime, int Place)[] _places = new (double, double, int)[12];
    private int _placesNoted;
    private double _duelSince = double.NaN;

    private TapMeaning _tap, _tapBefore;
    private double _tapSince;

    private enum TapMeaning : byte { Mark, Confirm, Copy, WhatWasThat, WhatDidIMiss, SayAgain }

    /// <summary>
    /// What a short press of the talk button does now, for the card: only while the engineer speaks or waits for an answer. After a spin and after a break it asks "what was that" and "what did
    /// I miss" too, but there nothing is shown: to a driver who had said nothing it looked as if he had.
    /// </summary>
    public string Tap => _call is { } call && !(AsksForPress(call.Name) && _tap == TapMeaning.Confirm) ? _now - _saidAt < NotAgain + _lead && CanForget(_for, _remark) ? "not this again" : "stop"
        : _tap switch { TapMeaning.Confirm => "confirm", TapMeaning.Copy => "copy", TapMeaning.SayAgain => "say again", _ => "" };

    /// <summary>The same for whoever wants to know all of it.</summary>
    internal string TapMeans => _tap switch { TapMeaning.WhatWasThat => "what was that", TapMeaning.WhatDidIMiss => "what did I miss", _ => Tap };

    /// <summary>What the last sentence rests on, in up to three short lines, for some seconds after the driver has asked for it. Else empty.</summary>
    public IReadOnlyList<string> Proof { get; private set; } = [];

    /// <summary>The next thing the driver says into the button is a note for himself: nobody listens to it but the recorder. From the first word of the question on: many press before it is over.</summary>
    public bool ListensForNote => _call?.Name == AsksForNote || _now - _noteAsked < NoteWithin;

    /// <summary>Where his notes are kept, null = nowhere.</summary>
    public VoiceNotes? Notes { get; init => (field, _garage.CanKeep) = (value, value is not null); }

    private void ForgetAnswers()
    {
        _answers.Clear();
        (_quiet, _halfOrder, _point, _proofUntil, _noteAsked, Proof) = (false, null, -1, 0, double.NegativeInfinity, []);
        (_cut, _spokenOf, _puzzle, _blue, _away, _backAt, _placesNoted, _duelSince) = (default, default, default, default, default, double.NegativeInfinity, 0, double.NaN);
        (_orderedAt, _quietUntil, _spokeAt, _spokenPlace) = (double.NegativeInfinity, double.NegativeInfinity, float.NaN, (float.NaN, double.NegativeInfinity));
        (_tap, _tapBefore, _tapSince, _notesFor, _garage.Note) = (TapMeaning.Mark, TapMeaning.Mark, _now, default, null);
        ForgetOrder();
    }

    // ---- buttons ----

    /// <summary>Buttons: quick questions, say again, quiet, prove it, a tap, agree, no. On the race thread. False = not for him.</summary>
    /// <param name="tapped">The talk button was held for less than a quarter of a second.</param>
    public bool Handle(AppCommand command, RaceState race, bool tapped = false)
    {
        if (!ReferenceEquals(_race, race)) return false;
        _now = race.Now;
        Listen(race);
        switch (command.Kind)
        {
            case CommandKind.Talk when tapped: return HandleTap(race);
            case CommandKind.QuickAsk when command.Argument == "drink": return race.Orders.Open.Contains(Drink) || Take(race, Drink);
            case CommandKind.QuickAsk: return Ask(race, command.Argument);
            case CommandKind.RepeatLast: SayAgain(race); return true;
            case CommandKind.QuietEngineer: BeQuiet(race, !_quiet); return true;
            case CommandKind.ProveIt: ProveIt(); return true;
            case CommandKind.Mark:
                if (race.Me >= 0 && race.Frame.Player.Driving && race.Track.PlaceAt(race.Frame.PlayerCar.LapFraction) is { Kind: not PlaceKind.Unknown } place) _garage.Marked = (race.Frame.PlayerCar.Lap, place);
                Answer(race, "radio.marked");
                return true;
            case CommandKind.Confirm: return Agree() || AskDesk(command.Kind, race);
            case CommandKind.Dismiss: return (_pits.State != PitDeskState.Waiting && AskDesk(command.Kind, race)) || Refuse(race);
            default: return AskDesk(command.Kind, race);
        }
    }

    /// <summary>Questions with one short answer that stands in the data.</summary>
    private static readonly string[] JustNumbers = ["gap-ahead", "gap-behind", "gap-leader", "gaps", "who-ahead", "who-behind", "who-leads", "position", "lap-now", "laps", "last-lap", "best-lap", "fuel", "energy", "battery", "incidents", "temperature"];

    /// <summary>What the driver has said, understood without an AI. On the race thread. False = the AI has to answer.</summary>
    public bool Handle(Heard heard, RaceState race)
    {
        var isDone = Understand(heard, race);
        if (!isDone && CanThink) _desk?.IsInTalk(race);
        return isDone;
    }

    private bool Understand(Heard heard, RaceState race)
    {
        if (!ReferenceEquals(_race, race)) return false;
        _now = race.Now;
        LearnWords(race, _settings().Engineer);
        Listen(race);
        heard = CornerWords.WithNumber(heard, race.Track, _words.Language);
        // What he orders for the stop, and his yes to it, come before everything else that they could mean.
        if (TakeOrder(race, heard)) return true;
        // "Better, the same or worse?" In the garage his words belong to the talk about the car first. A clear question or order goes its
        // ordinary way, unless he was asked something.
        // "Enough" right after a word about the setup is about that.
        var isOfSetup = heard.Kind == HeardKind.StopOrder && JustHeard.StartsWith("lead.", StringComparison.Ordinal);
        var isClear = !isOfSetup && heard.Kind is HeardKind.Question or HeardKind.Order or HeardKind.StopOrder;
        // With an AI there is somebody who understands more of it than a list of words can. Only what a word of his own means is asked for here: then it is known for good.
        if ((heard.Car ?? Named(heard, race)) is { } words && _desk is { } desk && (isOfSetup || desk.Expects(race) || !(isClear || (CanThink && words.Puzzle.Length == 0))) && desk.Take(words, race, CanThink))
        {
            Reply(race);
            return true;
        }
        if (CanThink && heard.Car is { HasComplaint: true } told) _desk?.HasTold(told, race);
        if (heard.Kind == HeardKind.Reply)
        {
            if (TakeReply(race, heard.Topic)) return true;
            heard = heard with { Kind = HeardKind.Unsure };
        }
        // "How was it?" "Good." There is nothing in it to understand, but it is an answer. A longer one is better off with a brain.
        if (heard.Kind is HeardKind.Noted or HeardKind.Unsure && _desk?.TakeAnything(heard, race, CanThink) == true)
        {
            Reply(race);
            return true;
        }
        // "Ahead or behind?" "Behind."
        if (_halfOrder is { } half && _now - _halfOrderAt < HalfAnOrder && heard is { Kind: HeardKind.Question, Topic: "gap-ahead" or "gap-behind" or "gap-leader" or "gaps" })
            return Take(race, half with { Side = heard.Topic switch { "gap-ahead" => Side.Ahead, "gap-behind" => Side.Behind, "gap-leader" => Side.Leader, _ => Side.Unsaid }, Topic = heard.Topic });
        _halfOrder = null;
        switch (heard.Kind)
        {
            // One number needs no AI. Whatever has to be weighed does.
            case HeardKind.Question when CanThink && !heard.IsLast && !JustNumbers.Contains(heard.Topic): return false;
            case HeardKind.Question: return Ask(race, heard.Topic, float.IsNaN(heard.At) ? heard.Corner > 0 ? race.Track.PlaceOf(heard.Corner) : default : race.Track.PlaceAt(heard.At));
            case HeardKind.NameCorner: NameCorner(race, heard.Corner, heard.Topic); return true;
            case HeardKind.SayAgain: SayAgain(race); return true;
            case HeardKind.Quiet: BeQuiet(race, true); return true;
            case HeardKind.Talk: BeQuiet(race, false); return true;
            case HeardKind.RadioCheck: Answer(race, "radio.check"); return true;
            // Right after our call it is his answer to it.
            case HeardKind.Coming when !_stops.Waiting: Answer(race, "radio.copy"); return true;
            // Nobody has spoken of a stop: "vale en esta vuelta" was "¿paro en esta vuelta?", and only its first word was misheard.
            case HeardKind.Noted when heard.Topic == "pit" && !IsAboutStop: return Ask(race, heard.Topic);
            case HeardKind.Noted or HeardKind.Coming: _stops.Answer(); return true;
            case HeardKind.Order: return heard.Order is { } order && Take(race, order);
            case HeardKind.StopOrder: StopTelling(race, heard.Topic); return true;
            default: return false;
        }
    }

    /// <summary>The name of what he has heard last, as long as he may still be speaking of it.</summary>
    private string JustHeard => _now - _silentSince < HalfAnOrder ? _last?.Call?.Name ?? "" : "";
    private bool IsAsked => AsksForPress(JustHeard) && _pits.State == PitDeskState.Waiting;
    /// <summary>What he says now can be his answer to something about the stop.</summary>
    private bool IsAboutStop => _stops.Waiting || IsAsked || JustHeard is var heard && (heard == "answer.pit" || heard.Split('.')[0] is "box" or "window" or "plan");

    /// <summary>What he says back to "box this lap" and "press confirm". False = he was asked nothing of that kind, and it can mean anything.</summary>
    private bool TakeReply(RaceState race, string reply)
    {
        switch (reply)
        {
            // He was asked long ago, or something else since: he hears the same once more.
            case "confirm" when _pits.State == PitDeskState.Waiting: Answer(race, AsksToConfirm); return true;
            case "no" when IsAsked: Refuse(race); break;
            case "no" when JustHeard == "order.set" && race.Orders.Newest is { } order:
                race.Orders.Remove(order);
                Answer(race, "order.stopped");
                return true;
            case "later" when !IsAboutStop: _quietUntil = _now + NotNow; break;
            case "stay" when !IsAboutStop && (CanThink || _desk?.Expects(race) == true): case "no" when !_stops.Waiting: case "confirm": return false;
        }
        // It is his decision, but not when the tank is empty.
        var isEmpty = _stops is { Waiting: true, IsEmpty: true };
        _stops.Answer();
        Answer(race, isEmpty ? "box.empty" : "radio.copy");
        return true;
    }

    /// <summary>"In which corner?" "Karussell."</summary>
    private GarageWords? Named(Heard heard, RaceState race) => _desk?.Expects(race) == true && CornerWords.Find(heard.Said, race.Track) is not null ? new GarageWords { Text = heard.Said } : null;

    /// <summary>The driver presses the talk button: what he says about the car or a corner now belongs to the place where he is. On the race thread.</summary>
    public void BeginsToSpeak(RaceState race)
    {
        _spokeAt = race.Frame.Player is { Driving: true, InPitStall: false } ? race.Frame.PlayerCar.LapFraction : float.NaN;
        _spokeSince = race.Now;
        _desk?.BeginsToSpeak(race);
    }

    /// <summary>
    /// "Turn five is Karussell", "call this corner Karussell": the one he has just driven, and when he stands the one that was spoken of last. He hears what has become of it,
    /// also when it is still called as before because the circuit has numbers of its own.
    /// </summary>
    private void NameCorner(RaceState race, int turn, string name)
    {
        var facts = new FactSheet(default, sendNames: false);
        // One long turn can be two corners of ours: both are called so.
        var places = turn > 0 ? [.. race.Track.Corners.Where(corner => corner.Official == turn).Select(corner => corner.Apex)]
            : !float.IsNaN(_spokeAt) ? [_spokeAt] : _now - _spokenPlace.At < SpokenOf ? (float[])[_spokenPlace.Fraction] : [];
        var place = default(Place);
        for (var i = 0; i < places.Length; i++) place = race.Track.Call(places[i], name, moves: i == 0);
        _spokenPlace = (place.Fraction, _now);
        if (place.Kind == PlaceKind.Unknown)
        {
            if (race.Track.Corners.Count == 0) facts.Block("corner").Word("known", "no");
            Answer(race, "corner.which", new CallSubject(-1) { Facts = facts });
            return;
        }
        // The number tells him when it was another corner than he thought.
        if ((place.Name.Length > 0 && turn > 0 ? turn : place.Turn) is > 0 and var number) facts.Block("corner").Add("turn", number, FactKind.Corner);
        if (place.Name.Length > 0) facts.Block("word").Outside("said", place.Name, OwnText.Longest);
        Answer(race, "corner.named", new CallSubject(-1) { Facts = facts });
    }

    /// <param name="corner">The corner it is about, else unknown.</param>
    private bool Ask(RaceState race, string topic, Place corner = default)
    {
        var known = NearAnswers.For(topic, race, Him);
        if (known.Count == 0) return false;
        if (!race.Live) Answer(race, "radio.old-data");
        else switch (topic)
        {
            case "what-was-that":
                Answer(race, "answer.what-was-that", new CallSubject(-1, Event: IsFresh(_puzzle) ? _puzzle : IsFresh(_blue) ? _blue : default));
                _puzzle = _blue = default;
                break;
            case "what-did-i-miss":
                Answer(race, "answer.what-did-i-miss", new CallSubject(-1, Event: SinceWhen(race)));
                break;
            // First he feels, then he hears times.
            // case "last-lap" or "best-lap" or "losing-time" or "target" or "target-corner" or "pace" when _desk?.FeelsFirst == true: Answer(race, "test.no-times"); break;  // 261226-201731 CLA
            case "last-lap" or "best-lap" or "losing-time" or "sectors" or "target" or "target-corner" or "pace" when _desk?.FeelsFirst == true: Answer(race, "test.no-times"); break;  // 261226-201731 CLA
            // "Last lap, thirty-five two" would sound like a yes.
            case "last-lap" when race.Session.IsRace && race.Finish.LapsToGo is > 0 and < NearlyOver: Answer(race, [("answer.laps", new CallSubject(-1)), ("answer.last-lap", new CallSubject(-1))]); break;
            default: Answer(race, [.. known.Select(answer => (answer.Call, corner.Kind != PlaceKind.Unknown ? new CallSubject(-1, corner) : new CallSubject(answer.Car)))]); break;
        }
        return true;
    }

    /// <summary>Whom he means with "he": the car that was spoken of last, "ahead", "behind" or "leader". Empty when there was none, or more than one.</summary>
    private string Him
    {
        get
        {
            if (JustHeard is not { Length: > 0 } heard) return "";
            string[] sides = ["ahead", "behind", "leader"];
            return sides.FirstOrDefault(side => heard.Contains(side, StringComparison.Ordinal))
                ?? (sides.Where(side => _last!.Facts.Any(fact => fact.Path.StartsWith(side + ".", StringComparison.Ordinal))).ToList() is [var one] ? one : "");
        }
    }

    private bool AskDesk(CommandKind command, RaceState race)
    {
        if (_desk?.Handle(command, race) != true) return false;
        Reply(race);
        return true;
    }

    /// <summary>What the talk in the garage says to that at once. Whatever takes some thought comes a moment later, as something of his own.</summary>
    private void Reply(RaceState race)
    {
        if (_desk!.TakeReplies() is { Count: > 0 } replies) Answer(race, [.. replies.Select(reply => (reply.Call, new CallSubject(-1) { Facts = reply.Facts }))]);
    }

    private void Answer(RaceState race, string call, CallSubject? subject = null) => Answer(race, [(call, subject ?? new CallSubject(-1))]);

    /// <summary>What he answers now, one after the other, instead of what he was saying or has not answered yet.</summary>
    private void Answer(RaceState race, ReadOnlySpan<(string Call, CallSubject Subject)> answers)
    {
        _answers.Clear();
        foreach (var answer in answers) _answers.Enqueue(answer);
        _askedAt = _now;
        if (_remark is not { Urgency: 0 } && (_call is not null || _line.State == LineState.Speaking)) Stop(MakesRoom);
        if (_phrases is not null) SpeakAnswer(race, _settings());
    }

    /// <summary>True as long as an answer is on its way: it comes before anything he wants to say himself.</summary>
    private bool SpeakAnswer(RaceState race, AppSettings settings)
    {
        if (_answers.Count == 0) return false;
        if (_call is not null || _line.State is LineState.Listening or LineState.Speaking) return true;
        if (_moment.Busy && _now - _askedAt < AnswerWithin) return true;
        var (name, subject) = _answers.Dequeue();
        if (name == SayItAgain)
        {
            // What was to be said once more because it was cut off is said with this.
            foreach (var notice in _notices)
                if (notice.Waits is { Again: true } cut && cut.Call == _again!.Name) notice.Close(race, cut, Fate.Said, _again.Line!.Text);
            Say(race, _again!);
            return false;
        }
        var room = _moment.Free ? float.PositiveInfinity : _moment.Next(1, 1) is { StartsIn: <= 0 } now ? now.Seconds - _lead : 0;
        // Beside a replay he asks about its moment. What he has heard or missed belongs to the running race, and so does his target lap.
        // var isOfToday = subject.Event.Kind != RaceEventKind.None || name is "answer.losing-time" or "answer.target" or "answer.target-corner";  // 261226-201731 CLA
        var isOfToday = subject.Event.Kind != RaceEventKind.None || name is "answer.losing-time" or "answer.sectors" or "answer.target" or "answer.target-corner";  // 261226-201731 CLA
        var shown = name.StartsWith("answer.", StringComparison.Ordinal) && !isOfToday ? race.OnScreen : race;
        try
        {
            if (name == "answer.what-did-i-miss" && Sentence(race, settings, "missed.stops", subject, room, null) is not null)
            {
                // "You missed nothing" would be wrong when the leader has stopped: then only that.
                _answers.Enqueue(("missed.stops", subject));
                if (!HasFact(Facts(name, race, Rules(settings), subject), "missed.from_place")) return true;
            }
            if (Sentence(shown, settings, name, subject, room, null) is { } call) Say(race, call with { Room = Math.Max(0, room) });
        }
        catch (Exception error)
        {
            // He has asked, so he hears something.
            Log.Error($"director, {name}", error);
            if (name != Unknown) _answers.Enqueue((Unknown, new CallSubject(-1)));
        }
        return _answers.Count > 0;
    }

    private static bool HasFact(FactSheet sheet, string path)
    {
        foreach (var fact in sheet.Facts)
            if (fact.Path == path && fact.Kind != FactKind.NotReported) return true;
        return false;
    }

    /// <summary>The same words once more, also those of the AI. No new thought and no cost.</summary>
    private void SayAgain(RaceState race)
    {
        if (_call is not null) return;
        // The question about the stop, and by now it is about something else.
        if (AsksForPress(_again?.Name) && _pits.State == PitDeskState.Waiting && !ReferenceEquals(_asked.Proposal, _pits.Proposal)) ReadBack(race);
        else Answer(race, _again is null ? "radio.nothing-said" : SayItAgain);
    }

    private void BeQuiet(RaceState race, bool quiet)
    {
        (_quiet, _quietUntil) = (quiet, double.NegativeInfinity);
        if (quiet) _desk?.LeaveAlone();
        Answer(race, quiet ? "radio.quiet" : "radio.talk");
    }

    private bool Agree()
    {
        if (_pits.State != PitDeskState.Waiting) return false;
        _stops.Answer();
        if (HasMyOrder || _card.IsAgreedAloud) _agreed = _pits.Proposal;
        _pits.Confirm();
        return true;
    }

    /// <summary>A proposal, his own voice that is being played, or an order.</summary>
    private bool Refuse(RaceState race)
    {
        if (HasMyOrder)
        {
            _order = null;
            _pits.Dismiss();
            Answer(race, "pit.dropped");
        }
        else if (_pits.State == PitDeskState.Waiting)
        {
            _pits.Dismiss();
            _card.Refuse(race);
        }
        else if (_call?.Note is { } note)
        {
            Stop("the driver has deleted it");
            Notes?.Delete(note);
            _garage.Note = null;
        }
        else if (MeantBy(race) is { } order)
        {
            race.Orders.Remove(order);
            Answer(race, "order.stopped");
        }
        else return false;
        return true;
    }

    // ---- orders ----

    /// <summary>Notes it and reads it back. An order about "the gap" without a side is asked back first.</summary>
    private bool Take(RaceState race, Order order)
    {
        _halfOrder = null;
        var isBoth = order.Topic == "gaps";
        if (!isBoth && order is { Side: Side.Unsaid, When: OrderWhen.GapUnder or OrderWhen.GapOver } or { Topic: "gap" })
        {
            (_halfOrder, _halfOrderAt) = (order, _now);
            Answer(race, "order.which-side");
        }
        else if (isBoth ? race.Orders.Add(order with { Side = Side.Behind, Topic = "gap-behind" }) & race.Orders.Add(order with { Side = Side.Ahead, Topic = "gap-ahead" }) : race.Orders.Add(order))
        {
            _orderedAt = _now;
            Answer(race, "order.set", isBoth ? null : new CallSubject(-1, Order: order));
        }
        else if (race.Orders.IsFull) Answer(race, "order.full");
        else return false;
        return true;
    }

    /// <summary>The order he has just heard of, else the one he gave last. What he wants to hear in every race is never meant before he has heard it.</summary>
    private Order? MeantBy(RaceState race) => HeardLast is { Subject.Order: { } heard } && race.Orders.Open.Contains(heard) ? heard : race.Orders.Newest;

    /// <summary>What was said to him after his newest order, null when nothing was.</summary>
    private Remark? HeardLast => _spokenOf.At > _orderedAt ? _spokenOf.Remark : null;

    /// <summary>"Stop telling me that": the orders about it, or the kind of thing he has just spoken of. "About the tyres" without such an order is what he says about them by himself.</summary>
    private void StopTelling(RaceState race, string topic)
    {
        var isSpokenOf = topic.Length == 0 && CanForget(_spokenOf.Notice, _spokenOf.Remark);
        // "Gap" is both gaps.
        var meant = topic.Length > 0 ? race.Orders.Open.Where(order => Broad(order.Topic).StartsWith(Broad(topic), StringComparison.Ordinal)).ToList()
            : !(isSpokenOf && HeardLast is { Subject.Order: null }) && MeantBy(race) is { } order ? [order] : [];
        if (isSpokenOf && meant.Count == 0)
        {
            SwitchOff(race, _spokenOf.Notice!, _spokenOf.Remark!);
            return;
        }
        foreach (var one in meant) race.Orders.Remove(one);
        string[] kinds = meant.Count > 0 ? [] : KindsAbout(topic);
        foreach (var kind in kinds) Mute(race, kind);
        Answer(race, meant.Count + kinds.Length > 0 ? "order.stopped" : "order.none");
    }

    /// <summary>"Tell me when it rains" is about the weather, "nothing more about the rain" about the forecast.</summary>
    private static string Broad(string topic) => topic == "forecast" ? "weather" : topic;

    /// <summary>What the engineer says about a topic by himself. Of what he must hear nothing is silenced by this.</summary>
    private static string[] KindsAbout(string topic) => topic switch
    {
        "fuel" or "energy" => ["fuel", "saving"], "tyres" => ["tyres"], "weather" or "forecast" or "temperature" => ["weather"], "damage" => ["damage"], "position" => ["places"], "incidents" => ["points"],
        // "last-lap" or "best-lap" => ["praise", TipNotice.LapTimes], "losing-time" or "target" => ["coaching"], "gap" or "gap-ahead" or "gap-behind" or "gap-leader" => ["gaps", "fights", "pace"], _ => [],  // 261226-201731 CLA
        "last-lap" or "best-lap" => ["praise", TipNotice.LapTimes], "losing-time" or "sectors" or "target" => ["coaching"], "gap" or "gap-ahead" or "gap-behind" or "gap-leader" => ["gaps", "fights", "pace"], _ => [],  // 261226-201731 CLA
    };

    // ---- one touch ----

    private bool HandleTap(RaceState race)
    {
        // Whatever it means: he has heard that he is to come in.
        _stops.Answer();
        var cut = _cut;
        _cut = default;
        if (_now - cut.At < JustCut && cut is { Remark: { } remark, Notice: { } notice } && !(AsksForPress(remark.Call) && _tap == TapMeaning.Confirm))
        {
            if (cut.Heard < NotAgain && CanForget(notice, remark)) SwitchOff(race, notice, remark);
            else if (ReferenceEquals(notice.Waits, remark)) notice.Close(race, remark, Fate.CutOff, "", "the driver cut him off");
            return true;
        }
        // An answer that he has silenced.
        if (cut.Remark is null && _last is { Whole: false } && _now - _silentSince < JustCut) return true;
        // A press that has slipped off was to become a "no" as well as a yes. What he orders by voice is set by a word or by Confirm: he hears the question once more.
        if (HasMyOrder)
        {
            ReadBack(race, isAgain: true);
            return true;
        }
        // What he sees on the panel for less than a second he has not read yet.
        switch (_now - _tapSince < Readable ? _tapBefore : _tap)
        {
            case TapMeaning.Confirm: return race.Track.Load >= 3 || Agree() || AskDesk(CommandKind.Confirm, race);
            case TapMeaning.Copy: break;
            case TapMeaning.WhatWasThat: Ask(race, "what-was-that"); break;
            case TapMeaning.WhatDidIMiss: Ask(race, "what-did-i-miss"); break;
            case TapMeaning.SayAgain: SayAgain(race); break;
            default: return false;
        }
        return true;
    }

    private static bool CanForget(Notice? notice, Remark? remark) => notice is not null && remark is not null && notice.MayBeSilenced(remark);

    /// <summary>Quiet about this kind until the session ends; the second time for good.</summary>
    private void SwitchOff(RaceState race, Notice notice, Remark remark)
    {
        if (!notice.Forget(remark)) Mute(race, notice.KindOf(remark));
        if (ReferenceEquals(notice.Waits, remark)) notice.Close(race, remark, Fate.CutOff, "", "the driver cut him off");
        Answer(race, "radio.not-again");
    }

    private void Mute(RaceState race, string kind)
    {
        if (race.Orders.Muted.Contains(kind)) return;
        race.Orders.Mute(kind);
        if (Calls.SwitchOff(kind)) SwitchedOff?.Invoke(kind);
    }

    /// <summary>The panel changes only while the driver has eyes for it, and so does the meaning.</summary>
    private void ChooseTap(RaceState race)
    {
        if (Proof.Count > 0 && _now > _proofUntil) Proof = [];
        if (race.Track.Busy && !_moment.Free) return;
        var meaning = HasMyOrder ? TapMeaning.SayAgain
            : _pits.State == PitDeskState.Waiting || _desk?.WantsYes == true ? TapMeaning.Confirm
            : _stops.Waiting ? TapMeaning.Copy
            : IsFresh(_puzzle) ? TapMeaning.WhatWasThat
            : _now - _backAt < Missed ? TapMeaning.WhatDidIMiss
            : _again is not null && _now - _silentSince < Repeatable ? TapMeaning.SayAgain
            : TapMeaning.Mark;
        if (meaning != _tap) (_tapBefore, _tap, _tapSince) = (_tap, meaning, _now);
    }

    // ---- what is worth remembering for his next question ----

    private bool IsFresh(in RaceEvent happened) => happened.Kind != RaceEventKind.None && _now - happened.Clock < Unexplained;

    private void NoteOwn(RaceState race, in RaceEvent happened)
    {
        switch (happened.Kind)
        {
            case RaceEventKind.OffTrack: _moment.Trouble(_now); break;
            case RaceEventKind.IncidentPoints:
                _moment.Trouble(_now);
                _puzzle = happened;
                break;
            case RaceEventKind.PenaltyGiven: _puzzle = happened; break;
            // On the lap out of the pits it is the stop that has cost them.
            case RaceEventKind.PositionLost when race.Pits[race.Me] is { InLane: false, StintLaps: not 0 }: _puzzle = happened; break;
            case RaceEventKind.PositionGained when _puzzle.Kind == RaceEventKind.PositionLost && happened.Value <= _puzzle.Before: _puzzle = default; break;
            case RaceEventKind.BlueFlag: _blue = happened; break;
            case RaceEventKind.PitEntered: _away = Here(race); break;
            case RaceEventKind.PitExited: _backAt = _now; break;
        }
    }

    private static (double, double, int) Here(RaceState race) => (race.Now, race.Frame.SessionTime, race.Standings.PlaceOf(race.Me));

    /// <summary>Once per second: his place now and then, a fight that begins or ends, and the note he has left for this track.</summary>
    private void KeepAnEye(RaceState race)
    {
        const double every = 30, realFight = 20;
        // The game sends new texts all the time: only another track or car has another note.
        if (Notes is not null && (race.Info.Track.Key, race.Info.PlayerCar.Path) != _notesFor) LookForNote(race, Notes);
        if (race.Me < 0 || !race.Session.IsRace) return;
        if (_placesNoted == 0 || _now - _places[(_placesNoted - 1) % _places.Length].Clock > every) _places[_placesNoted++ % _places.Length] = Here(race);
        if (race.Moment.Topic.Kind == NowKind.Fight)
        {
            if (double.IsNaN(_duelSince)) (_duelSince, _away) = (_now, Here(race));
        }
        else if (!double.IsNaN(_duelSince) && race.Moment.Topic.Kind is not (NowKind.FasterBehind or NowKind.SlowerAhead))
        {
            if (_now - _duelSince > realFight) _backAt = _now;
            _duelSince = double.NaN;
        }
    }

    private void LookForNote(RaceState race, VoiceNotes notes)
    {
        var info = race.Info;
        _notesFor = (info.Track.Key, info.PlayerCar.Path);
        race.InBackground(() => notes.Newest(info), found => _garage.Note = found);
    }

    /// <summary>Since when he may have missed something: since he came in or began to fight, else the last minutes.</summary>
    private RaceEvent SinceWhen(RaceState race)
    {
        var since = _now - _backAt < 2 * Missed ? _away : _placesNoted == 0 ? Here(race) : _places[_placesNoted <= _places.Length ? 0 : _placesNoted % _places.Length];
        var place = race.Me < 0 ? 0 : race.Standings.PlaceOf(race.Me);
        return new RaceEvent(0, place > since.Item3 ? RaceEventKind.PositionLost : RaceEventKind.PositionGained, since.Item1, since.Item2, race.Me, -1, place, since.Item3, -1, float.NaN);
    }

    /// <summary>The recorder of the talk button has got a note for next time.</summary>
    public void KeepNote(ReadOnlyMemory<byte> pcm, int sampleRate)
    {
        if (_race is not { } race) return;
        _noteAsked = double.NegativeInfinity;
        Notes?.Keep(race.Info, pcm, sampleRate, DateTime.Now);
        Answer(race, "radio.copy");
    }

    // ---- he says it, the screen shows it ----

    /// <summary>The car he speaks of gets its frame as soon as the driver has eyes for it.</summary>
    private void Point(RaceState race)
    {
        if (_point < 0) return;
        if (!race.Track.Busy) Pointed = new PointedCar(_point, _now + PointsFor);
        else if (_now < _pointBy) return;
        _point = -1;
    }

    private void ProveIt()
    {
        var lines = new List<string>(ProofLines);
        if (_last is { Facts.Count: > 0 } last) Take(last.Facts);
        else if (_again is { } call)
        {
            Take(call.Line!.Facts);
            // "Push. The car behind is a threat." names no number, but it rests on some.
            if (lines.Count == 0) Take(call.Facts.Facts.Where(fact => Phrases.Speaks(call.Name, fact.Path)));
            if (lines.Count == 0) Take(call.Facts.Facts.Where(fact => !float.IsNaN(fact.Value) && fact.Path.Split('.')[0] is "goal" or "fuel" or "energy" or "stop"));
        }
        (Proof, _proofUntil) = (lines, _now + ProofFor);

        void Take(IEnumerable<Fact> facts)
        {
            foreach (var fact in facts)
                if (lines.Count < ProofLines && ProofLine.Of(fact) is { Length: > 0 } line && !lines.Contains(line)) lines.Add(line);
        }
    }
}
