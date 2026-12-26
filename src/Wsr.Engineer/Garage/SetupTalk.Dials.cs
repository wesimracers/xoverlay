using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>
/// With a fixed setup he leads as well, with the dials in the cockpit: one after the other, and he says it on the track, because there it is turned. After two
/// laps he asks how it is. What is better stays, everything else is turned back with the next one.
/// </summary>
internal sealed partial class SetupTalk
{
    /// <summary>Laps: so many are enough to feel it. And so long he waits for the driver to turn the dial, or to say how it is: then he does not want to.</summary>
    private const int ToFeel = 2, Patience = 2;

    private enum DialState : byte
    {
        Told, Turned, Asked,
        /// <summary>It is better, and he was asked whether he wants to try one more.</summary>
        Liked,
    }

    /// <summary>What is on trial.</summary>
    /// <param name="Back">The one before was no better and goes back.</param>
    /// <param name="Since">When this state began, in laps of this session.</param>
    private sealed record DialTrial(DialTurn Turn, DialTurn? Back, DialState State, double Since)
    {
        public double AskedAt { get; init; }
        public bool IsBackDone { get; init; }
        /// <summary>When he wants more, it is one step more of this one.</summary>
        public bool HasFurther { get; init; }
    }

    private DialTrial? _dial;
    /// <summary>The last one was no better and nothing comes after it: until it is turned back it stays on the card, and since when, in laps.</summary>
    private Tuple<DialTurn, double>? _goesBack;
    /// <summary>In this session, and against which complaint.</summary>
    private readonly HashSet<(Feeling Complaint, string Setting)> _dialsTried = [];

    private bool AsksForDial => _dial is { State: DialState.Asked or DialState.Liked };

    /// <summary>NaN in the garage.</summary>
    private static double LapsOf(RaceState race) => race.Me < 0 ? double.NaN : race.Frame.PlayerCar.RaceDistance;

    private IEnumerable<DialTurn> DialsLeft(RaceState race) =>
        lab.AtTheDials(_plan.Complaint!.Value, _plan.Where, race.Frame.Player.Controls).Where(turn => !_dialsTried.Contains((_plan.Complaint!.Value, turn.Change.SettingId)));

    /// <summary>The next dial against what bothers him, or that there is none.</summary>
    /// <param name="back">What was tried last, when it was no better.</param>
    private void TurnNext(RaceState race, DialTurn? back = null)
    {
        Close();
        var complaint = _plan.Complaint!.Value;
        if (DialsLeft(race).FirstOrDefault() is not { } next)
        {
            Say(back is null ? ("feel.cockpit", Sheet().Feel(complaint, _plan.Where)) : ("lead.dials-done", TurnedBack(back)));
            LeaveDials();
            if (back is not null) _goesBack = new(back, LapsOf(race));
            return;
        }
        var isFurther = _dial is { State: DialState.Liked, Turn.Change.SettingId: var liked } && liked == next.Change.SettingId;
        _dialsTried.Add((complaint, next.Change.SettingId));
        (_dial, _goesBack) = (new DialTrial(next, back, DialState.Told, LapsOf(race)), null);
        var (what, why) = (("lead.try", Sheet().Dial(next)), ("lead.why", Sheet().Add("run", ToFeel, FactKind.Laps).Block("feel").Word("helps", "against_" + GarageFacts.NameOf(complaint))));
        if (back is not null) Say(("lead.off", TurnedBack(back)), what, why);
        else if (isFurther) Say(("lead.further", Sheet("lead")), what, why);
        else Say(what, why);
    }

    private FactSheet TurnedBack(DialTurn back) => float.IsNaN(back.From) ? Sheet("lead").Word("on", "dial") : Sheet("lead").Word("on", "dial").Setting("back_to", GarageFacts.OnTheDial(back.From));

    private void LeaveDials()
    {
        (_dial, _goesBack) = (null, null);
        ForgetPlan();
    }

    private void FollowDial(RaceState race)
    {
        if (_goesBack is var (last, since) && (IsBack(last, race.Frame.Player.Controls) || LapsOf(race) - since > Patience)) _goesBack = null;
        if (_dial is not { } dial || Waits is not null || _next.Count > 0) return;
        var (laps, controls) = (LapsOf(race), race.Frame.Player.Controls);
        // From the garage he starts at the beginning of the lap again. And in there nothing runs out.
        if (laps < dial.Since || (double.IsNaN(dial.Since) && !double.IsNaN(laps))) _dial = dial = dial with { Since = laps };
        var gone = laps - dial.Since;
        if (dial is { IsBackDone: false, Back: { } back } && IsBack(back, controls)) _dial = dial = dial with { IsBackDone = true };
        switch (dial.State)
        {
            case DialState.Told when IsTurned(dial.Turn, controls): _dial = dial with { State = DialState.Turned, Since = laps }; break;
            case DialState.Told or DialState.Asked or DialState.Liked when gone > Patience: LeaveDials(); break;
            // He has turned it back himself, so there is nothing to ask about.
            case DialState.Turned when gone >= ToFeel && !IsTurned(dial.Turn, controls): LeaveDials(); break;
            case DialState.Turned when gone >= ToFeel:
                _dial = dial with { State = DialState.Asked, Since = laps, AskedAt = race.Now };
                SayNow("lead.how", Sheet().Add("run", ToFeel, FactKind.Laps), 2, InPeace);
                break;
            // He has not answered on the track. Now he has time.
            case DialState.Asked when IsIn(race) && dial.AskedAt < _inSince:
                _dial = dial with { AskedAt = race.Now };
                Say(("lead.how", Sheet().Add("run", ToFeel, FactKind.Laps)));
                break;
        }
        if (AsksForDial) _awaits = !race.Frame.Player.Driving || race.Now - Math.Max(_dial!.AskedAt, _saidLast) < InThisRun;
    }

    private static bool IsBack(DialTurn turn, IReadOnlyList<float> controls) => turn.Dial is { } dial && MathF.Abs(controls[(int)dial] - turn.From) < 0.01f;

    /// <summary>What the game does not show counts as turned.</summary>
    private static bool IsTurned(DialTurn turn, IReadOnlyList<float> controls) =>
        turn.Dial is not { } dial || float.IsNaN(turn.To) || (controls[(int)dial] - turn.From) * Math.Sign(turn.To - turn.From) >= 0.4f * MathF.Abs(turn.To - turn.From);

    /// <summary>Better, the same or worse, with words or with a button.</summary>
    private void JudgeDial(DialTrial dial, Feeling feels, RaceState race)
    {
        var tried = (_plan.Complaint!.Value, dial.Turn.Change.SettingId);
        if (feels != Feeling.Better)
        {
            // "Better. No, take it off."
            _dialsTried.Add(tried);
            TurnNext(race, dial.Turn);
            return;
        }
        // What has helped goes one step further before another dial is tried.
        _dialsTried.Remove(tried);
        if (DialsLeft(race).ToList() is [var next, ..] left)
        {
            _dial = dial with { State = DialState.Liked, Since = LapsOf(race), AskedAt = race.Now, HasFurther = next.Change.SettingId == dial.Turn.Change.SettingId };
            Say(("lead.better", HowOn(_dial.HasFurther, hasOther: left.Count > 1)));
        }
        else StaysLikeThat();
    }

    private void StaysLikeThat()
    {
        Say(("lead.copy", Sheet("lead")));
        LeaveDials();
    }

    /// <summary>He wants something else than this one, now or later.</summary>
    private void TurnOther(DialTrial dial, RaceState race)
    {
        _dialsTried.Add((_plan.Complaint!.Value, dial.Turn.Change.SettingId));
        if (DialsLeft(race).Any())
        {
            TurnNext(race);
            return;
        }
        Say(("lead.dials-done", Sheet("lead").Word("kept", "yes")));
        LeaveDials();
    }

    /// <summary>What he says while a dial is on trial.</summary>
    /// <returns>False = it has nothing to do with it.</returns>
    private bool AnswerDial(DialTrial dial, GarageWords words, RaceState race)
    {
        var bothers = _plan.Complaint!.Value;
        var isWaiting = AsksForDial;
        // A lonely yes or no, long after he was asked.
        if (isWaiting && !_awaits && words is { HasComplaint: false, WantsOther: false } && (words.Has & ~(Says.Yes | Says.No | Says.Not | Says.Nothing | Says.Done)) == 0) return false;
        if (words.Any(Says.NotNow | Says.Stop | Says.Enough) || (dial.State != DialState.Liked && words.Any(Says.Leave)))
        {
            LeaveDials();
            EndLead(isLater: true);
        }
        else if (dial.State == DialState.Liked && !words.HasComplaint && words.Any(Says.Back)) JudgeDial(dial, Feeling.Worse, race);
        else if (dial.State == DialState.Liked && words is not { HasComplaint: true } && WantsMore(words) is { } wants)
        {
            if (!wants) StaysLikeThat();
            else if (words.WantsOther) TurnOther(dial, race);
            else TurnNext(race);
        }
        else if (dial.State is DialState.Turned or DialState.Asked && Judged(bothers, isWaiting, words) is { } feels) JudgeDial(dial, feels, race);
        // Something else bothers him now, or the same thing somewhere else. What he has turned stays as it is.
        else if (words.HasComplaint) Take(words.Complaint, words.Where, race, words);
        else if (words.WantsOther && !words.Any(Says.Question))
        {
            // Turned already it goes back, like one that was no better.
            if (dial.State == DialState.Told) TurnOther(dial, race);
            else JudgeDial(dial, Feeling.Same, race);
        }
        else if (words.Any(Says.Next)) Say(("lead.try", Sheet().Dial(dial.Turn)));
        else return !isWaiting && words.Any(Says.Yes | Says.Done);
        return true;
    }

    /// <summary>The buttons for tests, "yes" and "no" while he waits for an answer.</summary>
    private bool PressDial(DialTrial dial, CommandKind command, RaceState race)
    {
        if (!AsksForDial || Pressed(command) is not { } way)
        {
            if (command != CommandKind.Dismiss) return false;
            LeaveDials();
            EndLead(isLater: true);
        }
        else if (way < 0) JudgeDial(dial, Feeling.Worse, race);
        else if (dial.State == DialState.Asked)
        {
            if (command == CommandKind.Confirm) return false;
            JudgeDial(dial, way > 0 ? Feeling.Better : Feeling.Same, race);
        }
        else if (way > 0 || command == CommandKind.Confirm) TurnNext(race);
        else StaysLikeThat();
        return true;
    }

    /// <summary>What goes where, and what his buttons mean now.</summary>
    private GarageCard CardOf(DialTrial dial)
    {
        List<CardStep> steps = [StepOf(dial.Turn, dial.Turn.From, dial.Turn.To, dial.State > DialState.Told ? true : null)];
        if (dial.Back is { } back) steps.Add(BackOf(back, dial.IsBackDone ? true : null));
        return new GarageCard(steps, "", "", dial.State switch
        {
            DialState.Asked => Keys((CommandKind.BetterThanBefore, "Better"), (CommandKind.SameAsBefore, "The same"), (CommandKind.WorseThanBefore, "Worse")),
            DialState.Liked => Keys((CommandKind.BetterThanBefore, dial.HasFurther ? "One step more" : "One more thing"), (CommandKind.SameAsBefore, "It is fine now"), (CommandKind.WorseThanBefore, "Take it off again")),
            _ => [],
        }) { InCar = true };
    }

    /// <summary>The one that has to go back, when nothing comes after it.</summary>
    private static GarageCard CardOf(Tuple<DialTurn, double> goesBack) => new([BackOf(goesBack.Item1, null)], "", "", []) { InCar = true };

    private static CardStep BackOf(DialTurn back, bool? isDone) => float.IsNaN(back.From) ? new CardStep(back.Change.Name, "", "as it was", isDone) : StepOf(back, back.To, back.From, isDone);

    private static CardStep StepOf(DialTurn turn, float from, float to, bool? isDone) =>
        float.IsNaN(turn.To) ? new CardStep(turn.Change.Name, "", turn.Change.Words, isDone) : new CardStep(turn.Change.Name, GarageFacts.OnTheDial(from), GarageFacts.OnTheDial(to), isDone);
}
