using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>What the driver answers and wants, with buttons and with words. The same words come from our own hearing and from the form of a brain.</summary>
internal sealed partial class SetupTalk
{
    /// <summary>Seconds after he began to speak in which what he says belongs to the corner before.</summary>
    private const double SaysItWithin = 60;

    /// <summary>Where the driver was when he pressed the talk button.</summary>
    private (int Corner, int Lap, double At) _spokeAt = (0, 0, double.NegativeInfinity);

    /// <summary>The driver begins to speak: what he says now is about the corner he has just driven.</summary>
    public void BeginsToSpeak(RaceState race)
    {
        var here = SetupLab.PlaceOf(new FeelingNote(default, 0, FeelingPhase.Middle, Feeling.Good, 2, 0, ""), race);
        _spokeAt = (here.Corner, here.Lap, race.Now);
    }

    // ---- buttons ----

    /// <summary>Yes, no, and the four buttons for tests while a question of the plan is open. False = not for him.</summary>
    public bool Handle(CommandKind command, RaceState race)
    {
        if (command == CommandKind.Dismiss && _asks != Asks.Nothing)
        {
            if (_asks == Asks.Word) return LeaveWord(race);
            if (_asks == Asks.Instead) Close();
            else Later();
            return true;
        }
        switch (_asks)
        {
            case Asks.Feels when Pressed(command) is { } way:
                var isSeen = _seen.What != Feeling.Good;
                if (isSeen ? way < 0 : way == 0) EndLead(isLater: false);
                else if (isSeen) Take(_seen.What, _seen.Where, race);
                else Take(way > 0 ? Feeling.Understeer : Feeling.Oversteer, FeelingPhase.Everywhere, race);
                return true;
            case Asks.Time when command is CommandKind.BetterThanBefore or CommandKind.WorseThanBefore:
                _longer = Math.Clamp(PlannedMinutes + (command == CommandKind.BetterThanBefore ? OneMore : -OneMore), OneMore, MostMinutes) - UsualMinutes;
                _plan.Minutes = 0;
                (_askedAt, _shownFor.Minutes) = (race.Now, -1);
                return true;
            case Asks.Time when command is CommandKind.Confirm or CommandKind.NextTestStep or CommandKind.SameAsBefore:
                _plan.Minutes = PlannedMinutes;
                GoOn(race);
                return true;
            case Asks.Complaint when Pressed(command) is { } way:
                _plan.Complaint = way switch { > 0 => Feeling.Understeer, < 0 => Feeling.Oversteer, _ => Feeling.Good };
                GoOn(race);
                return true;
            case Asks.Where when Pressed(command) is { } way: KnowWhere(race, way == 0 ? null : way > 0); return true;
            case Asks.Origin when Pressed(command) is { } way: KnowOrigin(race, way switch { > 0 => SetupOrigin.Own, < 0 => SetupOrigin.Bought, _ => SetupOrigin.Unknown }); return true;
            case Asks.Offer when Pressed(command) is { } way: return Agree(isSure: way < 0, race);
            case Asks.Word when Pressed(command) is { } way: PressWord(way, race); return true;
        }
        if (_dial is { } dial) return PressDial(dial, command, race);
        if (_test is not { } test) return false;
        return (command, test.Phase) switch
        {
            (CommandKind.Confirm, TestPhase.Choose) => Press(test.Suggested),
            // By feel it only says that he will do it: the game shows when it is done.
            (CommandKind.Confirm, TestPhase.Load) => (test.IsByFeel && _lab.OnCar is not null) || IsDone(test, race),
            (CommandKind.Dismiss, TestPhase.Load) => LeaveOut(test),
            (CommandKind.Dismiss, TestPhase.Choose) => test.IsByFeel ? Press(CommandKind.SameAsBefore) : AskInstead(race),
            _ => false,
        };
    }

    /// <summary>1 for "better", -1 for "worse", 0 for the two in between and for "yes".</summary>
    private static int? Pressed(CommandKind command) => command switch
    {
        CommandKind.BetterThanBefore => 1, CommandKind.WorseThanBefore => -1, CommandKind.SameAsBefore or CommandKind.NextTestStep or CommandKind.Confirm => 0, _ => null,
    };

    private bool Press(CommandKind command) => lab.Handle(new AppCommand(command));

    private bool AskInstead(RaceState race)
    {
        Ask(race, Asks.Instead, "test.instead");
        return true;
    }

    // ---- words ----

    /// <summary>What the driver has said, as far as it is about his car or a test. False = it is not, or somebody else understands it better.</summary>
    /// <param name="canThink">There is a brain that can answer what he wants to know.</param>
    public bool Take(GarageWords words, RaceState race, bool canThink)
    {
        // "What do you mean by floaty?" "Sleepy." Then they speak of the other word.
        var isAnswer = AsksForWord;
        var isTaken = TakeWord(words, race, canThink) ?? TakeClear(words, race, canThink);
        if (isTaken && !isAnswer && words is { Own: { } own, HasComplaint: true }) Use(own, words, race);
        return isTaken;
    }

    private bool TakeClear(GarageWords words, RaceState race, bool canThink)
    {
        // A question that is ours has words of its own: "what should I change?", "did that help?".
        var isOurs = words.Any(Says.Test | Says.Compare | Says.Stop | Says.Next | Says.Try | Says.Helped);
        if (canThink && ((words.Any(Says.Question) && !isOurs) || words.Unknown > GarageWords.TooManyUnknown)) return false;
        if (words.Any(Says.Stop) && (_test is { Phase: not TestPhase.Done } || _lab.Trial is not null)) return End();
        // "Give me a minute." A real answer in it counts more.
        if (Expects && words.Any(Says.Wait) && (words.Has & ~(Says.Wait | Says.Not | Says.No)) == 0 && !(words.Minutes > 5) && float.IsNaN(words.Bare))
        {
            _askedAt = race.Now;
            Say("radio.copy");
            return true;
        }
        if (AnswerLate(words, race) || (_asks != Asks.Nothing && Answer(words, race))) return true;
        if ((_dial is { } dial && AnswerDial(dial, words, race)) || EndsLead(words, race)) return true;
        // "I have 45 minutes for the setup": he wants a proof now, and what is on trial by feel is over.
        if (_test is { IsByFeel: true } && (words.Any(Says.Compare) || (words.Any(Says.Test) && !float.IsNaN(words.Minutes)))) lab.Stop();
        else if (_test is { Phase: not TestPhase.Done } test && Answer(test, words, race)) return true;
        if (words.Any(Says.Helped))
        {
            TellClick();
            return true;
        }
        if (TakeTrial(words, race) || GoesOn(words, race)) return true;
        if (words.Any(Says.Compare) || words.Any(Says.Test))
        {
            if (words.Any(Says.Compare) || _plan.Complaint is null) _plan = new Plan { Setups = words.Any(Says.Compare) };
            Fill(words, race);
            GoOn(race, isNew: true);
            return true;
        }
        // "Okay, let's try it": what it is against he has said before.
        if (words is { Chosen: not null, HasComplaint: false } && _against.What != Feeling.Good) words = words with { Complaint = _against.What, Where = _against.Where, Speed = _against.Speed, Denies = false };
        return words.HasComplaint && Hear(words, race, canThink);
    }

    /// <summary>The question was taken back some minutes ago, but he still means it. On the track only how much time he has, right after he was asked in the car: there minutes may soon be about something else.</summary>
    private bool AnswerLate(GarageWords words, RaceState race)
    {
        if (_asks != Asks.Nothing || _unanswered == Asks.Nothing || race.Now - _askedAt > IsLate) return false;
        if (race.Frame.Player.Driving && _unanswered != Asks.Feels && (_unanswered != Asks.Time || race.Now - _askedAt > StaysOpen)) return false;
        var late = _unanswered;
        _asks = late;
        if (Answer(words, race)) return true;
        (_asks, _unanswered) = (Asks.Nothing, late);
        return false;
    }

    /// <summary>In the middle of it. What is on trial may still be on the car: before a race he should know.</summary>
    private bool End()
    {
        var isStillOn = _test is { Run: > 1, IsWayBack: false, Phase: not TestPhase.Load };
        lab.Stop();
        Later("test.done", isStillOn ? Sheet().Word("still_on", "yes") : null);
        return true;
    }

    /// <summary>What he has told besides the answer is not asked again: "forty-five minutes, and it pushes on exit".</summary>
    private bool Fill(GarageWords words, RaceState race)
    {
        // "Until nine" is no nine minutes.
        var minutes = !float.IsNaN(words.Minutes) ? words.Minutes : _asks != Asks.Time ? float.NaN : words.Laps > 0 ? words.Laps * LapTime(race) / 60 : words.Any(Says.Long) ? LongEvening : words.Unknown == 0 ? words.Bare : float.NaN;
        var hasTold = minutes > 0;
        if (hasTold) _plan.Minutes = (int)Math.Clamp(MathF.Round(minutes), 1, MostMinutes);
        if (!words.HasComplaint) return hasTold;
        (_plan.Complaint, _plan.Where, _plan.Speed, _plan.Chosen, _plan.KnowsWhere) = (words.Complaint, words.Where, SpeedIn(words, race), words.Chosen, false);
        lab.Feel(NoteOf(words.Complaint, words, race));
        return true;
    }

    private FeelingNote NoteOf(Feeling feeling, GarageWords words, RaceState race)
    {
        var isFresh = race.Now - _spokeAt.At < SaysItWithin && race.Frame.Player.Driving;
        var corner = CornerIn(words, race) is > 0 and var named ? named : isFresh && words.Where != FeelingPhase.Everywhere ? _spokeAt.Corner : 0;
        return new FeelingNote(DateTimeOffset.UtcNow, corner, words.Where, feeling, words.Strength, isFresh ? _spokeAt.Lap : 0, words.Text);
    }

    /// <summary>Our own number of the corner he has named, by its number or by its name. 0 when he has named none.</summary>
    private static int CornerIn(GarageWords words, RaceState race)
    {
        foreach (var corner in race.Track.Corners)
            if (words.Turn > 0 && corner.Official == words.Turn) return corner.Number;
        return CornerWords.Find(words.Text, race.Track)?.Corner.Number ?? 0;
    }

    /// <summary>How fast the corners are that he speaks of: in his words, or of the one that he has named. Null when nobody can say.</summary>
    private static CornerSpeed? SpeedIn(GarageWords words, RaceState race)
    {
        if (words.Speed is { } said) return said;
        var named = CornerIn(words, race);
        return named > 0 && race.Track.Corners.FirstOrDefault(corner => corner.Number == named) is { Slows: true } corner ? corner.Speed : null;
    }

    /// <summary>To a question of the plan.</summary>
    private bool Answer(GarageWords words, RaceState race)
    {
        // "How does the car feel?" "I want to test the setup, I have an hour." That is more than one thing to try.
        if (_asks == Asks.Feels && (words.Any(Says.Compare | Says.Test) || !float.IsNaN(words.Minutes))) return false;
        // "Before or after you touch the throttle?" "Let me try braking ten metres later in turn five."
        if (_asks == Asks.Where && words.Any(Says.Try) && words.Turn > 0) return false;
        // "What bothers you most: the front, the rear?" "The rear." And a question later: "No, the front."
        if (_asks is Asks.Feels or Asks.Complaint or Asks.Where or Asks.Origin or Asks.Offer && !words.HasComplaint && words.Any(Says.Front) != words.Any(Says.Rear))
            words = words with { Complaint = words.Any(Says.Front) ? Feeling.Understeer : Feeling.Oversteer, Denies = false };
        // "Both."
        else if (_asks is Asks.Feels or Asks.Complaint && !words.HasComplaint && words.Any(Says.Both)) words = words with { Complaint = Feeling.NoGrip, Denies = false };
        // He was only asked how long he has. "Let's test the setup, I have an hour and it pushes" is more than the answer: then he wants a proof.
        if (_asks == Asks.Time && _plan.IsLed && words.HasComplaint && words.Any(Says.Test | Says.Compare)) _plan = new Plan { Setups = words.Any(Says.Compare) };
        var isMore = Fill(words, race);
        var no = words.Any(Says.No | (_asks == Asks.Instead ? Says.None : Says.Stay));
        switch (_asks)
        {
            case Asks.Feels: return AnswerFeel(words, isMore, no, race);
            case Asks.Time when isMore: GoOn(race, isNew: _plan.Minutes == 0); return true;
            case Asks.Time when words.Any(Says.Yes | Says.Unsure):
                _plan.Minutes = PlannedMinutes;
                GoOn(race);
                return true;
            case Asks.Complaint when isMore && _plan.Complaint is not null: GoOn(race); return true;
            case Asks.Complaint when words.Any(Says.Nothing | Says.No | Says.Unsure | Says.Yes | Says.Same):
                _plan.Complaint = Feeling.Good;
                GoOn(race);
                return true;
            case Asks.Where when SideOf(EitherOr.For(_plan.Complaint ?? Feeling.Good, FeelingPhase.Everywhere), words) is { } side: KnowWhere(race, side); return true;
            case Asks.Where when words.Any(Says.Unsure | Says.Everywhere): KnowWhere(race, null); return true;
            case Asks.Origin when words.Any(Says.Own | Says.Bought | Says.Default | Says.Unsure):
                KnowOrigin(race, words.Any(Says.Bought) ? SetupOrigin.Bought : words.Any(Says.Default) ? SetupOrigin.Game : words.Any(Says.Own) ? SetupOrigin.Own : SetupOrigin.Unknown);
                return true;
            case Asks.Where or Asks.Origin or Asks.Offer when isMore: GoOn(race); return true;
            case Asks.Offer when words.Any(Says.Thorough): return Agree(isSure: true, race);
            case Asks.Offer when words.Any(Says.Quick) || (words.Any(Says.Yes) && !no): return Agree(isSure: false, race);
            case Asks.Instead when _test is { } test && Decision(test, words) is { } decision: return Choose(decision);
            case Asks.TrialWhere when CornerIn(words, race) is > 0 and var corner: return StartTrial(race, corner);
        }
        if (!no) return isMore;
        if (_asks == Asks.Instead) Close();
        else Later();
        return true;
    }

    private void KnowWhere(RaceState race, bool? first)
    {
        _plan.KnowsWhere = true;
        if (first is { } known && EitherOr.For(_plan.Complaint ?? Feeling.Good, FeelingPhase.Everywhere) is { } either) _plan.Where = known ? either.FirstPhase : either.SecondPhase;
        GoOn(race);
    }

    /// <summary>Only his own word or button says whose setup it is: it decides what may leave this PC.</summary>
    private void KnowOrigin(RaceState race, SetupOrigin origin)
    {
        // He has loaded another one since he was asked: then he is asked about that one.
        if (_lab.OnCar?.Label == _plan.AskedAbout)
        {
            _plan.KnowsOrigin = true;
            if (origin != SetupOrigin.Unknown) lab.SetupIsFrom(origin);
        }
        GoOn(race);
    }

    private bool Agree(bool isSure, RaceState race)
    {
        if ((isSure ? _plan.Sure : null) is { } sure) Start(sure);
        else if (_plan.Quick is { } quick) Start(quick);
        // What to do comes at the next quiet place.
        if (race.Frame.Player.Driving) Say("radio.copy");
        return true;
    }

    /// <summary>True for the first of the two things he was asked about, null when he has said neither.</summary>
    private static bool? SideOf(EitherOr? either, GarageWords words)
    {
        if (either is null) return null;
        if (words.Any(Says.Before) != words.Any(Says.After)) return words.Any(Says.Before);
        if (words.Where == FeelingPhase.Everywhere) return null;
        return either.FirstPhase == words.Where || (either.SecondPhase != words.Where && words.Where switch
        {
            FeelingPhase.Braking or FeelingPhase.Entry or FeelingPhase.Middle => either.SecondPhase == FeelingPhase.Exit,
            FeelingPhase.Straight => either.FirstPhase == FeelingPhase.Braking,
            _ => false,
        });
    }

    /// <summary>In the running test.</summary>
    private bool Answer(TestForAi test, GarageWords words, RaceState race)
    {
        if (test.IsByFeel && AnswerLead(test, words, race) is { } taken) return taken;
        // "Something else?" only asks whether there is more to do. And in the first run nothing was changed yet.
        var refuses = words.WantsOther && test is { Run: > 1, Phase: TestPhase.Load or TestPhase.Ask } && !words.Any(Says.Question);
        if (words.Any(Says.Next | Says.Helped) && !refuses) return Repeat(test);
        switch (test.Phase)
        {
            case TestPhase.Load when words.Any(Says.Skip) || refuses || (words.Any(Says.No) && !words.HasComplaint): return LeaveOut(test);
            case TestPhase.Load when words.Any(Says.Done | Says.Yes): return IsDone(test, race);
            case TestPhase.Drive when words.Any(Says.Enough | Says.Skip) || (test.Laps > 0 && words.Any(Says.Done | Says.Coming)): return Press(CommandKind.NextTestStep);
            // The change is on the car, and he only says so.
            case TestPhase.Drive when words.Any(Says.Done): return Repeat(test);
            // "Better on entry, worse on exit", "the understeer is gone": and what does all of it feel like?
            case TestPhase.Drive or TestPhase.Ask when words.IsTorn || (words.Denies && words.Compares(test.IsWayBack) is null): Say("test.overall"); return true;
            case TestPhase.Drive or TestPhase.Ask when words.Compares(test.IsWayBack) is { } feels && !words.HasComplaint:
                lab.Feel(NoteOf(feels, words, race));
                // In the garage the next thing he says is the answer to it.
                if (race.Frame.Player.Driving) Say("radio.copy");
                return true;
            case TestPhase.Ask when words.Any(Says.Unsure) || refuses: return Press(CommandKind.NextTestStep);
            case TestPhase.AskWhere when SideOf(test.Either, words) is { } first: return Press(first ? CommandKind.BetterThanBefore : CommandKind.WorseThanBefore);
            case TestPhase.AskWhere when words.Any(Says.Unsure | Says.Everywhere): return Press(CommandKind.NextTestStep);
            case TestPhase.Choose when Decision(test, words) is { } decision: return Choose(decision);
            case TestPhase.Choose when words.Any(Says.No | Says.Skip | Says.Keep | Says.Back): return AskInstead(race);
            case TestPhase.Choose when words.Any(Says.Yes): return Press(test.Suggested);
        }
        if (!words.HasComplaint) return false;
        lab.Feel(NoteOf(words.Complaint, words, race));
        Say(("feel.noted", Where(Sheet().Feel(words.Complaint, words.Where), words, race)));
        // What he was asked is still open.
        if (test.Phase is TestPhase.Ask) _next.Enqueue(("test.feeling", Sheet(), 1, InPeace));
        return true;
    }

    /// <summary>The new one, once more, or the one from before: as the buttons mean it. Null when he has said none of them, or more than one.</summary>
    private static CommandKind? Decision(TestForAi test, GarageWords words) => (words.Has & (Says.Keep | Says.Repeat | Says.Back | Says.Stay)) switch
    {
        Says.Keep => CommandKind.BetterThanBefore, Says.Repeat => CommandKind.SameAsBefore, Says.Back => CommandKind.WorseThanBefore,
        // What is on the car now: on the way back that is the old one.
        Says.Stay => test.IsWayBack ? CommandKind.WorseThanBefore : CommandKind.BetterThanBefore, _ => null,
    };

    private bool Choose(CommandKind decision)
    {
        Close();
        return Press(decision);
    }

    /// <summary>He does not want that change, or not the way back. The first run is no change: there he only says that he is ready.</summary>
    private bool LeaveOut(TestForAi test)
    {
        if (test.Run == 1) return Press(CommandKind.NextTestStep);
        Say("radio.copy");
        lab.LeaveOut();
        return true;
    }

    /// <summary>"It's done." When the game shows that it is not, he says what is still open. The word of the driver counts where the game shows nothing.</summary>
    private bool IsDone(TestForAi test, RaceState race)
    {
        if (_lab.OnCar is null || test.ToDo is { Count: 0 }) return Press(CommandKind.NextTestStep);
        // LMU shows it only when the car has left the garage: until then nobody can say that something is open.
        if (race.Info.Sim == Sim.LeMansUltimate)
        {
            Say("test.seen-later");
            return true;
        }
        var facts = Sheet();
        if (test is { IsWhole: false, ToDo: [var open, ..] }) facts.Change("change", open);
        Say(("test.still-open", facts));
        return true;
    }

    /// <summary>"What's next?" The step he is at, once more.</summary>
    private bool Repeat(TestForAi test)
    {
        _told &= ~(test.Phase switch
        {
            TestPhase.Load => Told.ToDo, TestPhase.Drive => Told.Ready, TestPhase.Ask => Told.Feeling | Told.Enough, TestPhase.AskWhere => Told.Where, TestPhase.Choose => Told.Result, _ => Told.Nothing,
        });
        return true;
    }

    /// <summary>"Did that help?" outside of a test: the last thing he has turned in the cockpit.</summary>
    private void TellClick()
    {
        var facts = Sheet("click");
        if (_lab.Clicks is not [.., var last]) facts.Word("verdict", "none");
        else facts.Found(GarageLookups.OfClick(last));
        Say(("click.result", facts));
    }

    // ---- what he feels ----

    /// <summary>A complaint outside of a test: noted with its corner. In a race he hears what can be turned from the seat or changed at the next stop, in the garage the engineer wants to do something about it.</summary>
    /// <returns>False: a brain can say more about it.</returns>
    private bool Hear(GarageWords words, RaceState race, bool canThink)
    {
        var note = NoteOf(words.Complaint, words, race);
        var isRacing = race.Session.IsRace && !RaceTalk.IsOver(race);
        // In a race it is not the setup when nothing grips any more, but the tyres or the road. Who sees the race knows which.
        var isForBrain = isRacing && canThink && words.Complaint == Feeling.NoGrip;
        if (!isForBrain || !words.FromBrain) lab.Feel(note);
        if (isForBrain) return false;
        var facts = Where(Sheet().Feel(words.Complaint, words.Where), words, race);
        var isPractice = race.Session.Kind is SessionKind.Practice or SessionKind.Testing;
        if (isRacing || (_lab.IsFixed && !(isPractice && _lab.IsReady)))
        {
            var turns = lab.InTheCar(words.Complaint, words.Where, race.Frame.Player.Controls);
            if (turns is [var first, ..]) facts.Block("feel").Change("change", first);
            if (turns is [_, var second, ..]) facts.Change("second", second);
            if (isRacing && !_lab.IsFixed && lab.AtTheStop(words.Complaint, words.Where, SpeedIn(words, race)) is [var stop, ..]) facts.Block("feel").Change("at_stop", stop);
            if (isRacing) facts.Block("feel").Word("racing", "yes");
            Say(("feel.cockpit", facts));
        }
        else if (!isPractice) Say(("feel.noted", facts));
        else
        {
            // "I have half an hour, and it pushes on exit" asks for a test. Who only says how it feels gets one thing to try.
            var hasTime = !float.IsNaN(words.Minutes);
            _plan = new Plan { IsLed = !hasTime || _lab.IsFixed, Complaint = words.Complaint, Where = words.Where, Speed = SpeedIn(words, race), Chosen = words.Chosen, Minutes = hasTime ? (int)Math.Clamp(MathF.Round(words.Minutes), 1, MostMinutes) : 0 };
            GoOn(race, isNew: true);
        }
        return true;
    }

    /// <summary>
    /// A brain answers him what he has said about his car: nobody asks him for it a moment later as if he had not spoken. And when he has changed something then, he is asked after the next run
    /// whether it has helped, as everybody does who gives advice.
    /// </summary>
    public void HasTold(GarageWords words, RaceState race)
    {
        if (race.Session.Kind is not (SessionKind.Practice or SessionKind.Testing)) return;
        lab.Feel(NoteOf(words.Complaint, words, race));
        (_hasSpoken, _against, _advised) = (true, (words.Complaint, words.Where, SpeedIn(words, race)), (lab.OnTheCar, -1));
    }

    /// <summary>The corner he has named, or the one he has just driven, as he hears it.</summary>
    private FactSheet Where(FactSheet facts, GarageWords words, RaceState race) =>
        CornerIn(words, race) is > 0 and var corner && race.Track.PlaceOfCorner(corner) is var place && place.HasName() ? facts.Block("feel").Where("where", place) : facts;
}
