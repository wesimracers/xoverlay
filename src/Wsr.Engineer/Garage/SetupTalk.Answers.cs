using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;
using Measure = Wsr.Core.Setup.Measure;

namespace Wsr.Engineer.Garage;

/// <summary>What the driver answers and wants, with buttons and with words. The same words come from our own hearing and from the form of a brain.</summary>
internal sealed partial class SetupTalk
{
    /// <summary>Seconds after he began to speak in which what he says belongs to the corner before.</summary>
    private const double SaysItWithin = 60;
    /// <summary>More words that mean nothing to us than this, and a brain understands it better.</summary>
    private const int TooManyUnknown = 3;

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
            if (_asks == Asks.Instead) Close();
            else Later();
            return true;
        }
        switch (_asks)
        {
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
            case Asks.Offer when Pressed(command) is { } way: Agree(isSure: way < 0); return true;
            case Asks.Something when Pressed(command) is not null: GoOn(race); return true;
        }
        if (_test is not { } test) return false;
        return (command, test.Phase) switch
        {
            (CommandKind.Confirm, TestPhase.Choose) => Press(test.Suggested),
            (CommandKind.Confirm, TestPhase.Load) => IsDone(test),
            (CommandKind.Dismiss, TestPhase.Choose) => AskInstead(race),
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
        // A question that is ours has words of its own: "what should I change?", "did that help?".
        var isOurs = words.Any(Says.Test | Says.Compare | Says.Stop | Says.Next | Says.Try | Says.Helped);
        if (canThink && ((words.Any(Says.Question) && !isOurs) || words.Unknown > TooManyUnknown)) return false;
        if (words.Any(Says.Stop) && (_test is { Phase: not TestPhase.Done } || _lab.Trial is not null)) return End();
        if (_asks != Asks.Nothing && Answer(words, race)) return true;
        if (_test is { Phase: not TestPhase.Done } test && Answer(test, words, race)) return true;
        if (words.Any(Says.Helped))
        {
            TellClick();
            return true;
        }
        if (TakeTrial(words, race)) return true;
        if (words.Any(Says.Compare) || words.Any(Says.Test))
        {
            if (words.Any(Says.Compare) || _plan.Complaint is null) _plan = new Plan { Setups = words.Any(Says.Compare) };
            Fill(words, race);
            GoOn(race, isNew: true);
            return true;
        }
        return words.HasComplaint && Hear(words, race);
    }

    private bool End()
    {
        lab.Stop();
        Later("test.done");
        return true;
    }

    /// <summary>What he has told besides the answer is not asked again: "forty-five minutes, and it pushes on exit".</summary>
    private bool Fill(GarageWords words, RaceState race)
    {
        var minutes = float.IsNaN(words.Minutes) ? _asks == Asks.Time ? words.Bare : float.NaN : words.Minutes;
        var hasTold = minutes > 0;
        if (hasTold) _plan.Minutes = (int)Math.Clamp(MathF.Round(minutes), 1, MostMinutes);
        if (!words.HasComplaint) return hasTold;
        (_plan.Complaint, _plan.Where, _plan.KnowsWhere) = (words.Complaint, words.Where, false);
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
        {
            if (words.Turn > 0 && race.Track.PlaceAt(corner.Apex).Turn == words.Turn) return corner.Number;
            if (corner.Name.Length > 3 && Token.Fold(words.Text).Contains(Token.Fold(corner.Name), StringComparison.Ordinal)) return corner.Number;
        }
        return 0;
    }

    /// <summary>To a question of the plan.</summary>
    private bool Answer(GarageWords words, RaceState race)
    {
        // "What bothers you most: the front, the rear?" "The rear."
        if (_asks == Asks.Complaint && !words.HasComplaint && words.Any(Says.Front) != words.Any(Says.Rear)) words = words with { Complaint = words.Any(Says.Front) ? Feeling.Understeer : Feeling.Oversteer, Denies = false };
        var isMore = Fill(words, race);
        var no = words.Any(Says.No);
        switch (_asks)
        {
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
            case Asks.Offer when isMore: GoOn(race); return true;
            case Asks.Offer when words.Any(Says.Thorough): return Agree(isSure: true);
            case Asks.Offer when words.Any(Says.Quick | Says.Yes) && !no: return Agree(isSure: false);
            case Asks.Something when (words.Any(Says.Yes) && !no) || isMore: GoOn(race); return true;
            case Asks.Instead when words.Any(Says.Keep | Says.Repeat | Says.Back): return Choose(words);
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
        _plan.KnowsOrigin = true;
        if (origin != SetupOrigin.Unknown) lab.SetupIsFrom(origin);
        GoOn(race);
    }

    private bool Agree(bool isSure)
    {
        if ((isSure ? _plan.Sure : null) is { } sure) Start(sure);
        else if (_plan.Quick is { } quick) Start(quick);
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
        if (words.Any(Says.Next | Says.Helped)) return Repeat(test);
        switch (test.Phase)
        {
            case TestPhase.Load when words.Any(Says.Skip) || (words.Any(Says.No) && !words.HasComplaint): return Press(CommandKind.NextTestStep) && (test.Run == 1 || Press(CommandKind.NextTestStep));
            case TestPhase.Load when words.Any(Says.Done | Says.Yes): return IsDone(test);
            case TestPhase.Drive when words.Any(Says.Enough | Says.Skip | Says.Done): return Press(CommandKind.NextTestStep);
            case TestPhase.Drive or TestPhase.Ask when words.Compares is { } feels && !words.HasComplaint:
                lab.Feel(NoteOf(feels, words, race));
                // In the garage the next thing he says is the answer to it.
                if (race.Frame.Player.Driving) Say("radio.copy");
                return true;
            case TestPhase.Ask when words.Any(Says.Unsure): return Press(CommandKind.NextTestStep);
            case TestPhase.AskWhere when SideOf(test.Either, words) is { } first: return Press(first ? CommandKind.BetterThanBefore : CommandKind.WorseThanBefore);
            case TestPhase.AskWhere when words.Any(Says.Unsure | Says.Everywhere): return Press(CommandKind.NextTestStep);
            case TestPhase.Choose when words.Any(Says.Keep | Says.Repeat | Says.Back): return Choose(words);
            case TestPhase.Choose when words.Any(Says.No): return AskInstead(race);
            case TestPhase.Choose when words.Any(Says.Yes): return Press(test.Suggested);
        }
        if (!words.HasComplaint) return false;
        lab.Feel(NoteOf(words.Complaint, words, race));
        Say(("feel.noted", Where(Sheet().Feel(words.Complaint, words.Where), words, race)));
        // What he was asked is still open.
        if (test.Phase is TestPhase.Ask) _next.Enqueue(("test.feeling", Sheet(), 1, InPeace));
        return true;
    }

    private bool Choose(GarageWords words)
    {
        Close();
        return Press(words.Any(Says.Keep) ? CommandKind.BetterThanBefore : words.Any(Says.Repeat) ? CommandKind.SameAsBefore : CommandKind.WorseThanBefore);
    }

    /// <summary>"It's done." When the game shows that it is not, he says what is still open. The word of the driver counts where the game shows nothing.</summary>
    private bool IsDone(TestForAi test)
    {
        if (_lab.OnCar is null || test.ToDo is { Count: 0 }) return Press(CommandKind.NextTestStep);
        var facts = Sheet();
        if (test is { IsWhole: false, ToDo: [var open, ..] }) facts.Change("change", open);
        Say(("test.still-open", facts));
        return true;
    }

    /// <summary>"What's next?" The step he is at, once more.</summary>
    private bool Repeat(TestForAi test)
    {
        _told &= test.Phase switch { TestPhase.Load => ~Told.ToDo, TestPhase.Drive => ~Told.Ready, TestPhase.Ask => ~(Told.Feeling | Told.Enough), TestPhase.AskWhere => ~Told.Where, TestPhase.Choose => ~Told.Result, _ => ~Told.Nothing };
        return true;
    }

    /// <summary>"Did that help?" outside of a test: the last thing he has turned in the cockpit.</summary>
    private void TellClick()
    {
        var facts = Sheet("click");
        if (_lab.Clicks is not [.., var last]) facts.Word("verdict", "none");
        else facts.Found(Evidence.Nothing(Measure.LapTime) with { Gain = last.Gain, Verdict = last.Verdict });
        Say(("click.result", facts));
    }

    // ---- what he feels ----

    /// <summary>A complaint outside of a test: noted with its corner. In a race he hears what can be turned from the seat, in the garage the engineer wants to do something about it.</summary>
    private bool Hear(GarageWords words, RaceState race)
    {
        var note = NoteOf(words.Complaint, words, race);
        lab.Feel(note);
        var facts = Where(Sheet().Feel(words.Complaint, words.Where), words, race);
        if (race.Session.IsRace || _lab.IsFixed)
        {
            var turns = lab.InTheCar(words.Complaint, words.Where);
            if (turns is [var first, ..]) facts.Block("feel").Change("change", first);
            if (turns is [_, var second, ..]) facts.Change("second", second);
            Say(("feel.cockpit", facts));
        }
        else if (race.Frame.Player.Driving)
        {
            (_feeling, _feltAt) = (note, race.Now);
            Say(("feel.noted", facts));
        }
        else
        {
            _plan = new Plan { Complaint = words.Complaint, Where = words.Where };
            GoOn(race, isNew: true);
        }
        return true;
    }

    /// <summary>The corner he has named, or the one he has just driven, as he hears it.</summary>
    private FactSheet Where(FactSheet facts, GarageWords words, RaceState race) =>
        CornerIn(words, race) is > 0 and var corner && PlaceOfCorner(race, corner) is var place && HasName(place) ? facts.Block("feel").Where("where", place) : facts;
}
