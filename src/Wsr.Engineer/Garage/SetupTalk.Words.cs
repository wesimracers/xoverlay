using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The driver's own words for his car. One that nobody understands is asked about once, in the garage and only there: "sleepy" can be a car that
/// reacts slowly or one without grip, and against each of them something else helps. What he answers is kept, and from then on the word is understood.
/// </summary>
internal sealed partial class SetupTalk
{
    /// <summary>Seconds in which "no, I mean ..." is about the word that was explained or understood last.</summary>
    private const double CorrectsWithin = 60;
    /// <summary>So many questions about a word without an answer, and he has understood that the driver does not want them.</summary>
    private const int MostIgnored = 2;

    /// <summary>What belongs to where and how much. Beside anything else that he says, the strange word does not matter.</summary>
    private const Says Beside = Says.Not | Says.Little | Says.Much | Says.Front | Says.Rear | Says.Both | Says.Everywhere | Says.Braking | Says.Entry | Says.Middle | Says.Exit | Says.Straight | Says.Kerbs | Says.Test,
        OtherWishes = Says.Question | Says.Compare | Says.Stop | Says.Next | Says.Try | Says.Helped | Says.Race | Says.Manual;

    /// <summary>The word he was asked about, the sentence it stood in, what he was asked before, and what a brain takes the word for.</summary>
    /// <param name="IsAgain">He was asked for other words already.</param>
    private sealed record WordQuestion(string Word, GarageWords? Said, Asks Before, Feeling Guess = Feeling.Good, FeelingPhase Where = FeelingPhase.Everywhere, bool IsAgain = false);

    private WordQuestion? _word;
    /// <summary>The last word that he has explained or used for the first time, in which sentence and when: right after it he can correct it.</summary>
    private (string Word, GarageWords? Said, double At) _explained = ("", null, double.NegativeInfinity);
    private readonly List<string> _askedAbout = [];
    private int _ignored;

    /// <summary>He waits to hear what a word means.</summary>
    public bool AsksForWord => _asks == Asks.Word;

    /// <summary>Everything about the words themselves.</summary>
    /// <returns>Null = there is nothing of that in it. False = somebody else may understand it.</returns>
    private bool? TakeWord(GarageWords words, RaceState race, bool canThink)
    {
        if (words.Defines.Length > 0) return !IsName(words.Defines, race) && Learn(words.Defines, words.Complaint, words.Where, words.About == GarageWords.Of.Nobody ? null : words, race);
        if (race.Now - _explained.At < CorrectsWithin && (words.DeniesSide || words.Any(Says.No | Says.Mean)))
        {
            // "No, the rear."
            if ((words.HasComplaint || words.Any(Says.Front | Says.Rear | Says.Both)) && words.Meant is not Feeling.Good and var means) return Learn(_explained.Word, means, words.Where, _explained.Said, race);
            // "That's wrong", or "the front is fine". Not "I mean, I have ten minutes".
            if (words.Unknown == 0 && !words.HasNumber && (words.Has & ~(Beside | Says.No | Says.Mean)) == 0 && (words.DeniesSide || words.Any(Says.Mean))) return AskInOtherWords(race, new WordQuestion(_explained.Word, _explained.Said, _asks));
        }
        if (_asks == Asks.Word && _word is { } open) return AnswerWord(open, words, race);
        // A brain takes a word that nobody knows for something: only the driver can say whether that is so. When he cannot be asked, it counts for nothing.
        if (words is { FromBrain: true, Puzzle.Length: > 0, HasComplaint: true }) return MayAsk(words.Puzzle, race) && AskWord(race, new WordQuestion(words.Puzzle, words, _asks, words.Complaint, words.Where));
        return IsPuzzling(words, canThink) && MayAsk(words.Puzzle, race) ? AskWord(race, new WordQuestion(words.Puzzle, words, _asks)) : null;
    }

    /// <summary>He has said something about his car, and the deciding word means nothing to us. "It was brutal" and long stories are for a brain, when there is one.</summary>
    private bool IsPuzzling(GarageWords words, bool canThink)
    {
        if (words is not { Puzzle.Length: > 0, HasComplaint: false, FromBrain: false } || words.Any(OtherWishes) || (canThink && words.Unknown > GarageWords.TooManyUnknown)) return false;
        if (!Expects) return words.About == GarageWords.Of.Car || (words.About == GarageWords.Of.It && !canThink);
        // "What bothers you most?" "Sleepy." But a strange word that says how long he has, whose setup it is or how much better it was ("marginally") has nothing to do with the car.
        var isAboutCar = words.About == GarageWords.Of.Car || _asks == Asks.Complaint || (words.About == GarageWords.Of.It && _asks == Asks.Nothing && _test is { Phase: TestPhase.Ask });
        return isAboutCar && (words.Has & ~(Beside | Says.Unsure | Says.Before | Says.After)) == 0;
    }

    private bool MayAsk(string word, RaceState race) => Hears && !race.Frame.Player.Driving && _ignored < MostIgnored && !WasAsked(word) && !IsName(word, race);

    private bool WasAsked(string word) => _askedAbout.Exists(known => GarageWords.IsSame(known, word));

    private bool AskWord(RaceState race, WordQuestion question)
    {
        if (!WasAsked(question.Word)) _askedAbout.Add(question.Word);
        _word = question;
        _shownFor.Minutes = -1;
        var isGuess = question.Guess != Feeling.Good;
        Ask(race, Asks.Word, isGuess ? "word.guess" : "word.ask", isGuess ? Meaning(question.Word, question.Guess, question.Where) : Meaning(question.Word));
        return true;
    }

    /// <summary>It is none of the two that he has named, or not what he has understood. Whoever cannot say it in other words either is left alone.</summary>
    private bool AskInOtherWords(RaceState race, WordQuestion question)
    {
        if (question.IsAgain) return LeaveWord(race);
        (_word, _explained.At, _shownFor.Minutes) = (question with { Guess = Feeling.Good, IsAgain = true }, double.NegativeInfinity, -1);
        Ask(race, Asks.Word, "word.other", Sheet());
        return true;
    }

    /// <summary>What he says to "what do you mean by sleepy?", with words of any kind.</summary>
    private bool? AnswerWord(WordQuestion open, GarageWords words, RaceState race)
    {
        // "Are the rear tyres worn?"
        if (!words.HasComplaint && words.Asks) return false;
        if (words.Meant is not Feeling.Good and var means) return words.FromBrain ? AskWord(race, open with { Guess = means, Where = words.Where }) : Learn(open.Word, means, words.Where, open.Said, race);
        // "Yes, but on entry."
        if (open.Guess != Feeling.Good && words.Any(Says.Yes) && !words.Any(Says.No)) return Learn(open.Word, open.Guess, words.Where == FeelingPhase.Everywhere ? open.Where : words.Where, open.Said, race);
        if (words.Any(Says.Wait)) return null;
        if (words.Any(Says.Leave)) return LeaveWord(race);
        if (words.Any(Says.Unsure) || words.DeniesSide || (open.Guess != Feeling.Good && words.Any(Says.No))) return AskInOtherWords(race, open);
        // A "no" among words that nobody knows belongs to an explanation.
        if (words.Any(Says.No | Says.Nothing | Says.Skip)) return words.Unknown == 0 && LeaveWord(race);
        // He has something else in mind, or nobody here understands what he has said.
        if (!words.Any(OtherWishes | Says.Test) && float.IsNaN(words.Minutes)) return false;
        CloseWord();
        return null;
    }

    /// <summary>He was asked what a word means, and nothing in his answer means anything to us. The second time he is left alone, and hears that nobody here knows it.</summary>
    public bool TakeAnything(RaceState race)
    {
        if (_asks != Asks.Word || _word is not { } open) return false;
        if (!open.IsAgain) return AskInOtherWords(race, open);
        _ignored++;
        CloseWord();
        return false;
    }

    /// <summary>With the buttons: the front, the rear or something else, and to what a brain has understood yes or no.</summary>
    private void PressWord(int way, RaceState race)
    {
        var open = _word!;
        var isGuess = open.Guess != Feeling.Good;
        if (isGuess ? way < 0 : way == 0) AskInOtherWords(race, open);
        else Learn(open.Word, isGuess ? open.Guess : way > 0 ? Feeling.Understeer : Feeling.Oversteer, open.Where, open.Said, race);
    }

    /// <summary>"Forget it." What else he has said beside the word still counts, and the question before it is open again.</summary>
    private bool LeaveWord(RaceState race)
    {
        var said = _word?.Said;
        _ignored++;
        CloseWord();
        if (said is not null && TakeClear(said with { Puzzle = "", Complaint = Feeling.Good }, race, canThink: false)) return true;
        if (_asks is Asks.Time or Asks.Complaint or Asks.Where or Asks.Origin) GoOn(race);
        else Say("radio.copy");
        return true;
    }

    private void CloseWord() => (_asks, _word) = (_word?.Before ?? Asks.Nothing, null);

    /// <summary>Keeps it, says what he has understood, and then goes on as if the sentence it stood in had been clear from the beginning.</summary>
    /// <param name="said">Null: he has only explained the word.</param>
    private bool Learn(string word, Feeling means, FeelingPhase where, GarageWords? said, RaceState race)
    {
        // As long as a question of the plan is open, the plan rests on what the word meant so far.
        var isCorrected = GarageWords.IsSame(_explained.Word, word) && (race.Now - _explained.At < CorrectsWithin || _asks != Asks.Nothing);
        var isOnlyWord = said is null;
        if (isOnlyWord && isCorrected) said = _explained.Said;
        if (_asks == Asks.Word) CloseWord();
        _ignored = 0;
        var before = lab.Words.LastOrDefault(own => GarageWords.IsSame(own.Word, word));
        word = before?.Word ?? word;
        lab.LearnWord(word, means, where);
        _next.Clear();
        // What is on trial was chosen for what the word meant so far. By feel, and as long as it is not on the car, something else takes its place.
        var isForOldMeaning = _test is { Phase: not TestPhase.Done } running && before is { } old && old.Means != means && old.Means == running.Complaint;
        var isNotOnCar = _test is { IsByFeel: true, Phase: TestPhase.Load };
        var clear = said?.As(means, where);
        if (isForOldMeaning && isNotOnCar)
        {
            lab.Stop();
            Take(clear?.Complaint ?? means, clear?.Where ?? where, race, clear);
        }
        else if (clear is not null)
        {
            // What he has told about the time meanwhile stays.
            if (isCorrected && _asks != Asks.Nothing && _plan.Complaint is not null)
            {
                (_plan.Complaint, _plan.Where, _plan.Speed, _plan.Chosen, _plan.KnowsWhere) = (clear.Complaint, clear.Where, SpeedIn(clear, race), clear.Chosen, false);
                lab.Feel(NoteOf(clear.Complaint, clear, race));
                GoOn(race);
            }
            else if (isOnlyWord) lab.Feel(NoteOf(clear.Complaint, clear, race));
            else TakeClear(clear, race, canThink: false);
        }
        _explained = (word, said, race.Now);
        SayFirst("word.learned", Meaning(word, means, where));
        if (isForOldMeaning && !isNotOnCar) _next.Enqueue(("word.test", Sheet().Feel(before!.Means, FeelingPhase.Everywhere), 1, InPeace));
        return true;
    }

    /// <summary>A word of his was understood. The first time he says what he takes it for, so that a wrong meaning is noticed.</summary>
    private void Use(OwnWord own, GarageWords words, RaceState race)
    {
        lab.UseWord(own.Word);
        _explained = (own.Word, words, own.Uses > 0 ? double.NegativeInfinity : race.Now);
        if (own.Uses > 0) return;
        SayFirst("word.used", Meaning(own.Word, own.Means == Feeling.NoGrip ? GarageWords.At(own.Means, words.Has) : own.Means, words.Where));
    }

    /// <summary>In front of what he says now. The meaning stands in it, so nothing after it says that again.</summary>
    private void SayFirst(string call, FactSheet facts)
    {
        var rest = _next.ToArray();
        _next.Clear();
        _next.Enqueue((call, facts, 1, InPeace));
        foreach (var line in rest)
            if (line.Call != "feel.noted") _next.Enqueue(line.Call == "setup.heard" ? line with { Call = "setup.time", Facts = Sheet() } : line);
    }

    private FactSheet Meaning(string word, Feeling means = Feeling.Good, FeelingPhase where = FeelingPhase.Everywhere) => Sheet("word").Outside("said", word, Wsr.Core.Util.OwnText.Longest).Feel(means, where);

    /// <summary>A driver, a car, a class, the track or a corner. What is called so is no word for what a car does.</summary>
    private static bool IsName(string word, RaceState race)
    {
        var (folded, info) = (Token.Fold(word), race.Info);
        return info.Drivers.OfType<DriverEntry>().SelectMany(driver => (string[])[driver.Name, driver.TeamName, driver.CarName, driver.ClassName]).Concat(race.Track.Corners.SelectMany(corner => (string[])[corner.Name, corner.Own]))
            .Append(info.Track.Name).Append(info.PlayerCar.Name).Any(name => name.Split([' ', '-', '.', ',', '_', '/']).Any(part => Token.Fold(part) == folded));
    }
}
