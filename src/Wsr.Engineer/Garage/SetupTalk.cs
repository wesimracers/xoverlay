using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Verdict = Wsr.Core.Setup.Verdict;

namespace Wsr.Engineer.Garage;

/// <summary>
/// The engineer beside the car: he makes a plan with the driver, leads him through the test and says honestly what came out of it. The
/// <see cref="SetupLab"/> knows the setups, plans the runs and does the counting; this class only talks about it. Every question can be
/// answered with words or with the buttons for tests, so all of it works without any AI. Belongs to the race thread.
/// <para>This file: what he says and when. SetupTalk.Plan.cs: the plan. SetupTalk.Answers.cs: what the driver answers.</para>
/// </summary>
internal sealed partial class SetupTalk(SetupLab lab, Func<AppSettings> settings) : GarageNotice("setup")
{
    // Seconds.
    /// <summary>Until he has sat down in the garage; how long a question stays open there; how long he may think about how it felt before he is asked again.</summary>
    private const double Settled = 3, StaysOpen = 150, AsksAgain = 25;
    /// <summary>What belongs to this moment on the track, and what can wait until he listens.</summary>
    private const double OnTrack = 40, InPeace = 600;
    /// <summary>LMU shows a new setup some seconds after he has left the garage: until then what looks like the old one may be the new one.</summary>
    private const double SetupIsKnownAfter = 12;
    /// <summary>Laps. Whatever needs more than these is too small to be worth a proof.</summary>
    private const int WorthDriving = 40;

    /// <summary>What he has asked the driver and waits for.</summary>
    private enum Asks : byte
    {
        Nothing, Time, Complaint, Where, Origin, Offer,
        /// <summary>"Shall we try something against it?"</summary>
        Something,
        /// <summary>The driver does not want what he proposes. What then?</summary>
        Instead,
        TrialWhere,
    }

    /// <summary>What was said about the present run, each thing once.</summary>
    [Flags]
    private enum Told : ushort { Nothing = 0, ToDo = 1, Ready = 2, Also = 4, Wrong = 8, Enough = 0x10, Feeling = 0x20, Where = 0x40, Result = 0x80, End = 0x100, Again = 0x200 }

    private readonly Queue<(string Call, FactSheet Facts, int Urgency, double Lasts)> _next = new();

    // The lab as it was looked at last, and what the race thread knows of him.
    private object? _news;
    private LabForAi _lab = new();
    private bool _isLooking;
    private double _outSince = double.NaN, _wentOutAt;

    // The running test.
    private TestForAi? _test;
    private Told _told;
    /// <summary>The change that is on trial, also while the first setup is driven again, and what he has said last about the complaint.</summary>
    private string _onTrial = "";
    private (string Setup, bool IsCured) _toldCure = ("", false);
    private int _lost;
    private double _phaseSince;
    private bool _toldTrust;
    /// <summary>The present step is what he has just said yes to.</summary>
    private bool _hasAgreed;

    private Asks _asks;
    private double _askedAt;

    /// <summary>Somebody understands what the driver says, if only in our own words.</summary>
    public bool Hears { get; set; }

    /// <summary>What the card shows beside his words.</summary>
    public GarageCard Card { get; private set; } = GarageCard.Empty;

    /// <summary>The four buttons for tests answer his question now and are not for the lab. Any thread.</summary>
    public bool TakesButtons => _takesButtons;
    private volatile bool _takesButtons;

    /// <summary>One press of "yes" is an answer now.</summary>
    public bool WantsYes => _asks is Asks.Offer or Asks.Something or Asks.Time || _test is { Phase: TestPhase.Choose or TestPhase.Load };

    /// <summary>He has asked something, and what the driver says now is most likely the answer.</summary>
    public bool Expects => _asks != Asks.Nothing || _test is { Phase: TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose or TestPhase.Load };

    /// <summary>A run of a test is driven, or he has not said yet how it felt: nobody tells him a time before.</summary>
    public bool KeepsTimesBack => _test is { Phase: TestPhase.Load or TestPhase.Drive or TestPhase.Ask or TestPhase.AskWhere };

    /// <summary>A new setup is on trial and he has not said yet how it feels. Then he gets no times either when he asks for them.</summary>
    public bool FeelsFirst => KeepsTimesBack && _test is { Run: > 1 };

    /// <summary>They are in the middle of something: whatever else there is to say in the garage waits.</summary>
    public bool IsAtWork => _asks != Asks.Nothing || _isPlanning || _next.Count > 0 || Waits is not null || _test is { Phase: not TestPhase.Done };

    /// <summary>His last clicks in the cockpit brought nothing.</summary>
    public bool ClicksDoNotHelp => _lab.ClicksDoNotHelp;

    /// <summary>He has begun it himself, or it answers what the driver does.</summary>
    public override bool MayBeSilenced(Remark remark) => remark.Call is "setup.open" or "feel.data";

    public override void Reset()
    {
        _next.Clear();
        (_news, _lab, _isLooking, _test, _told, _outSince, _lost) = (null, new LabForAi(), false, null, Told.Nothing, double.NaN, 0);
        ForgetPlan();
        (_opened, _feeling, _toldTrust) = (false, null, false);
        Close();
    }

    public override void Look(RaceState race)
    {
        var drives = race.Frame.Player.Driving;
        if (drives && !double.IsNaN(_outSince))
        {
            (_outSince, _wentOutAt) = (double.NaN, race.Now);
            // Every time he goes out with the wrong setup he has to hear it.
            _told &= ~Told.Wrong;
            // He has driven off without an answer. The plan is not forgotten, but he is not asked again before he is back.
            Close();
        }
        else if (!drives && double.IsNaN(_outSince)) _outSince = race.Now;
        LookAtLab(race);
        if (_asks != Asks.Nothing && race.Now - _askedAt > StaysOpen) Close();
        if (_test is { } test) FollowTest(race, test);
        FollowTrial(race);
        if (!drives && race.Now - _outSince > Settled) Begin(race);
        if (Waits is null && _next.TryDequeue(out var next)) Say(race, next.Call, next.Facts, next.Lasts, next.Urgency);
        ShowCard();
    }

    /// <summary>What he has not said when the driver cuts him off is not worth saying any more: the driver has something else in mind.</summary>
    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.CutOff) _next.Clear();
    }

    // ---- saying something ----

    /// <summary>A sheet for his sentences. Everything in it comes from the lab's side for an AI.</summary>
    private FactSheet Sheet(string block = "test")
    {
        var look = settings().Look;
        return new FactSheet(new Units(look.MetricUnits, look.Celsius), sendNames: false).Block(block);
    }

    /// <summary>In place of whatever he still wanted to say.</summary>
    private void Say(params ReadOnlySpan<(string Call, FactSheet Facts)> lines)
    {
        _next.Clear();
        Drop("something newer took its place");
        foreach (var (call, facts) in lines) _next.Enqueue((call, facts, 1, InPeace));
    }

    private void Say(string call) => Say((call, Sheet()));

    /// <summary>What was put together just now, for whoever has asked: he does not have to wait for a quiet place on the track.</summary>
    public IReadOnlyList<(string Call, FactSheet Facts)> TakeReplies()
    {
        List<(string, FactSheet)> replies = [.. _next.Select(line => (line.Call, line.Facts))];
        _next.Clear();
        return replies;
    }

    /// <summary>For a moment on the track.</summary>
    private void SayNow(string call, FactSheet facts, int urgency)
    {
        _next.Clear();
        _next.Enqueue((call, facts, urgency, OnTrack));
    }

    private void Ask(RaceState race, Asks what, string call, FactSheet? facts = null) => Ask(race, what, (call, facts ?? Sheet()));

    private void Ask(RaceState race, Asks what, params ReadOnlySpan<(string Call, FactSheet Facts)> lines)
    {
        (_asks, _askedAt) = (what, race.Now);
        Say(lines);
    }

    private void Close()
    {
        (_asks, _ideas) = (Asks.Nothing, []);
        _takesButtons = false;
    }

    // ---- what the lab knows ----

    /// <summary>Its picture is replaced whenever something changes. Reading it takes a moment after a season of tests: on the worker.</summary>
    private void LookAtLab(RaceState race)
    {
        if (!_isLooking && !ReferenceEquals(lab.News, _news)) ReadLab(race);
    }

    private void ReadLab(RaceState race)
    {
        var news = lab.News;
        _isLooking = true;
        race.InBackground(lab.ForAi, seen =>
        {
            (_news, _lab, _isLooking) = (news, seen, false);
            HasChanged(race, seen.Test);
        }, () => _isLooking = false);
    }

    private void HasChanged(RaceState race, TestForAi? now)
    {
        var before = _test;
        _test = now;
        if (now is null)
        {
            _told = Told.Nothing;
            return;
        }
        if (now is { Run: > 1, IsWayBack: false }) _onTrial = now.Setup;
        _hasAgreed = before?.Phase == TestPhase.Choose;
        var isOtherRun = before is null || before.Run != now.Run || (before.Phase == TestPhase.Done && now.Phase != TestPhase.Done);
        if (isOtherRun) (_told, _lost) = (Told.Nothing, 0);
        if (now.Run == 1) _toldCure = ("", false);
        // Once more the same run: he had turned the wrong thing back.
        else if (now.Phase == TestPhase.Load && before!.Phase == TestPhase.Drive) _told &= ~(Told.ToDo | Told.Ready);
        if (!isOtherRun && before!.Phase == now.Phase) return;
        _phaseSince = race.Now;
        // What he was told about the step before is over. A question about the plan is too: the test has begun.
        _next.Clear();
        Drop();
        if (_asks != Asks.TrialWhere) Close();
        // After the first run there is nothing to compare with yet, so nothing is asked either.
        if (before is { Run: 1 } && now.Run == 2 && race.Frame.Player.Driving) SayNow("test.enough", Sheet().Word("first", "yes"), 2);
    }

    private bool Once(Told what)
    {
        if ((_told & what) != 0) return false;
        _told |= what;
        return true;
    }

    // ---- the running test ----

    private void FollowTest(RaceState race, TestForAi test)
    {
        // The next thing comes when he has said the last one.
        if (Waits is not null || _next.Count > 0) return;
        var drives = race.Frame.Player.Driving;
        switch (test.Phase)
        {
            case TestPhase.Load when !drives: TellToDo(test); break;
            case TestPhase.Load or TestPhase.Drive when drives: WatchLaps(race, test); break;
            // "Stop changing the car": with the first setup on it again the test is over.
            case TestPhase.Drive when test is { StopChanging: true, IsWayBack: true }: Finish(test); break;
            case TestPhase.Drive: TellReady(test); break;
            case TestPhase.Ask when drives:
                if (Once(Told.Enough)) SayNow("test.enough", Sheet(), 2);
                break;
            // He was asked on the way in. Whoever thinks about it for a while is asked once more.
            case TestPhase.Ask when (_told & Told.Enough) == 0 || race.Now - Math.Max(_outSince, _phaseSince) > AsksAgain:
                if (Once(Told.Feeling)) Say("test.feeling");
                break;
            case TestPhase.AskWhere when Once(Told.Where): Say(("test.when", SplitBy(test.Either))); break;
            case TestPhase.Choose when !drives && Once(Told.Result): TellResult(test); break;
            case TestPhase.Done when !drives && Once(Told.End): TellEnd(test); break;
        }
    }

    private void TellToDo(TestForAi test)
    {
        // Where the way back is the end of it, he was told with the reason.
        if (!Once(Told.ToDo) || test.StopChanging) return;
        if (test.IsWayBack) Say(("test.back", _hasAgreed ? Sheet().Word("agreed", "yes") : Sheet()));
        else if (test.IsWhole) Say("test.load");
        else Say(("test.change", test.IsAgain ? Sheet().Word("again", "yes") : Sheet().ToDo(test.ToDo)));
    }

    private void TellReady(TestForAi test)
    {
        if (test.Also is { Count: > 0 } && Once(Told.Also)) Say("test.also");
        else if (test.Laps == 0 && Once(Told.Ready)) Say((test.Run == 1 ? "test.first-run" : "test.ready", Run(test)));
    }

    /// <summary>How many laps, and what to pay attention to. That would tell what was changed on a restricted setup, so there it is missing.</summary>
    private FactSheet Run(TestForAi test)
    {
        var facts = Sheet().Add("run", test.LapsWanted, FactKind.Laps);
        return test.Area is { } area && GarageFacts.WhereToWatch(area) is { Length: > 0 } where ? facts.Word("watch", where) : facts;
    }

    /// <summary>On the track: he is out with another setup than the one that was asked for, and laps that were for nothing.</summary>
    private void WatchLaps(RaceState race, TestForAi test)
    {
        var isOut = test is { Phase: TestPhase.Load, IsUnchanged: true } && race.Now - Math.Max(_wentOutAt, _phaseSince) > SetupIsKnownAfter && _phaseSince < _wentOutAt;
        // LMU shows it only now.
        if (test is { Phase: TestPhase.Drive, Run: > 1, Laps: 0, IsOtherSetup: false } && _phaseSince > _wentOutAt && Once(Told.Ready)) SayNow("test.ready", Run(test), 3);
        else if ((isOut || test.IsOtherSetup) && Once(Told.Wrong)) SayNow("test.wrong", Sheet().Word("other", test.IsUnchanged ? "old" : "another"), 2);
        else if (test.Lost > _lost)
        {
            _lost = test.Lost;
            if (test.LapsWanted > test.Laps) SayNow("test.lost", Sheet().Add("to_go", test.LapsWanted - test.Laps, FactKind.Laps), 3);
        }
    }

    /// <summary>The numbers, now that he has said how it felt: whether the clock agrees, what it says, what became of his complaint, and what he would do next.</summary>
    private void TellResult(TestForAi test)
    {
        if (test.Found is not { } found) return;
        List<(string, FactSheet)> lines = [];
        var next = NextStep(test, found);
        // After one run against one there is never much to say: then only what comes next.
        if (found.Verdict == Verdict.TooEarly && !test.IsWayBack && !test.StopChanging)
        {
            if (test.IsAgain) next.Word("again", "yes");
            Say(("test.choose", next.Word("verdict", "early")));
            return;
        }
        if (Agrees(test, found) is { } agrees) lines.Add(("test.clock", Sheet().Word("agrees", agrees ? "yes" : "no")));
        if (found.Verdict != Verdict.TooEarly || test.IsWayBack) lines.Add(("test.result", Sheet().Found(found, WorthDriving).Word("complete", test.IsWayBack ? "yes" : "no")));
        var isCured = test.Felt?.Verdict is Verdict.LikelyBetter or Verdict.ProvenBetter;
        // Said once for each change, unless it turns out the other way.
        var cure = (_onTrial, isCured);
        if (cure != _toldCure && (isCured || test.Felt?.Verdict is Verdict.LikelyWorse or Verdict.ProvenWorse))
            lines.Add(("test.cure", Sheet().Word("cure", isCured ? "less" : "more").Feel(test.Complaint, FeelingPhase.Everywhere)));
        if (isCured) next.Block("test").Word("cured", "yes");
        _toldCure = cure;
        lines.Add(test.StopChanging ? ("test.stop-changing", Sheet()) : ("test.choose", next));
        Say([.. lines]);
    }

    /// <summary>What he has felt against what the clock says, null when that proves nothing. On the way back he has compared the first setup with the new one.</summary>
    private static bool? Agrees(TestForAi test, Evidence found)
    {
        if (test.Answer is not (Feeling.Better or Feeling.Same or Feeling.Worse) || found.Verdict is Verdict.TooEarly or Verdict.NotComparable || float.IsNaN(found.Gain)) return null;
        if (found.Verdict == Verdict.NoRealDifference) return test.Answer == Feeling.Same;
        // Who feels nothing where the clock only leans to one side is not wrong.
        if (found.Verdict is Verdict.LeaningBetter or Verdict.LeaningWorse && test.Answer == Feeling.Same) return null;
        return test.Answer == (found.Gain > 0 != test.IsWayBack ? Feeling.Better : Feeling.Worse);
    }

    private FactSheet NextStep(TestForAi test, Evidence found)
    {
        var facts = Sheet().Word("next", (test.Suggested, test.IsWayBack) switch
        {
            (CommandKind.BetterThanBefore, _) => "keep", (CommandKind.SameAsBefore, _) => "repeat", (_, false) => "compare", _ => "drop",
        });
        if (test.Run >= test.Runs) facts.Word("last", "yes");
        if (test.IsLiked && found.Verdict is Verdict.TooEarly or Verdict.NotComparable or Verdict.NoRealDifference) facts.Word("liked", "yes");
        if (found.LapsMissing is > 0 and <= WorthDriving) facts.Add("missing", found.LapsMissing, FactKind.Laps);
        return facts;
    }

    private void Finish(TestForAi test)
    {
        lab.Stop();
        if (Once(Told.End)) TellEnd(test);
    }

    /// <summary>What stays on the car, and how sure that is.</summary>
    private void TellEnd(TestForAi test)
    {
        var kept = test.Kept is null or { Count: > 0 };
        var facts = Sheet();
        if (test.StopChanging) facts.Word("cause", "driving");
        if (test.Tried.Count > 0) facts.Word("tried", "yes").Word("kept", kept ? "yes" : "no");
        // How sure it is that this one is better, its own result says.
        if (kept && test.Tried.LastOrDefault(IsKept) is { Found.Gain: > 0 } stays) facts.Found(stays.Found, WorthDriving);
        List<(string, FactSheet)> lines = [("test.done", facts)];
        var (right, asked) = (_lab.Scores.Sum(score => score.Right), _lab.Scores.Sum(score => score.Asked));
        if (!_toldTrust && asked >= 10 && right * 3 >= asked * 2)
        {
            _toldTrust = true;
            lines.Add(("test.trust", Sheet("feel").Add("right", right, FactKind.Count).Add("asked", asked, FactKind.Count)));
        }
        ForgetPlan();
        Say([.. lines]);

        // On a restricted setup nobody here knows what was changed.
        bool IsKept(TriedForAi tried) => tried.Changes is [var main, ..] && test.Kept is not null ? test.Kept.Any(change => change.SettingId == main.SettingId) : tried.Found.Gain > 0;
    }

    private FactSheet SplitBy(EitherOr? either) => either?.SecondPhase switch
    {
        FeelingPhase.Entry => Sheet().Word("split", "braking"), FeelingPhase.Straight => Sheet().Word("split", "bumps"), _ => Sheet().Word("split", "throttle"),
    };

    // ---- the card ----

    /// <summary>The list of the lab and what the buttons mean now. Made anew only when something has changed.</summary>
    private void ShowCard()
    {
        if (ReferenceEquals(_shownFor.News, _news) && _shownFor.Asks == _asks && _shownFor.Minutes == _plan.Minutes && ReferenceEquals(_shownFor.Ideas, _ideas)) return;
        _shownFor = (_news, _asks, _plan.Minutes, _ideas);
        _takesButtons = _asks is Asks.Time or Asks.Complaint or Asks.Where or Asks.Origin or Asks.Offer or Asks.Something;
        const CommandKind better = CommandKind.BetterThanBefore, same = CommandKind.SameAsBefore, worse = CommandKind.WorseThanBefore, next = CommandKind.NextTestStep;
        Card = _asks switch
        {
            Asks.Time => new GarageCard([], "", Minutes(PlannedMinutes), Keys((better, "Longer"), (worse, "Shorter"))),
            Asks.Complaint => new GarageCard([], "", "", Keys((better, "The front"), (worse, "The rear"), (same, "Nothing special"))),
            Asks.Where when EitherOr.For(_plan.Complaint ?? Feeling.Good, FeelingPhase.Everywhere) is { } either => new GarageCard([], "", "", Keys((better, either.First), (worse, either.Second), (next, "I cannot tell"))),
            Asks.Origin => new GarageCard([], "", "", Keys((better, "My own"), (worse, "Bought"), (next, "Decide later"))),
            Asks.Offer => new GarageCard(_ideas, _manual.Length == 0 ? "WORTH TRYING" : $"WORTH TRYING, by the manual: {_manual}", $"Quick tests, {Minutes(_plan.Minutes)}", _plan.Sure is null ? [] : Keys((worse, "One of them, properly"))),
            Asks.Something => GarageCard.Empty with { Proposal = "Plan a test" },
            _ => _test switch
            {
                { Phase: TestPhase.Load } => new GarageCard(lab.Steps, "", "", _lab.OnCar is null ? Keys((next, "It is on the car")) : []),
                { Phase: TestPhase.Ask } => new GarageCard([], "", "", Keys((better, "Better"), (same, "The same"), (worse, "Worse"), (next, "I cannot tell"))),
                { Phase: TestPhase.AskWhere, Either: { } either } => new GarageCard([], "", "", Keys((better, either.First), (worse, either.Second), (next, "I cannot tell"))),
                { Phase: TestPhase.Choose } => new GarageCard([], "", "", Keys((better, "Keep it"), (same, "Once more"), (worse, "Go back"))),
                _ => GarageCard.Empty,
            },
        };

        static string Minutes(int minutes) => $"{minutes} minutes";
    }

    /// <summary>What his buttons mean now, by their names on the page Buttons. One that he has not put on his wheel would only take room.</summary>
    private List<(string, string)> Keys(params ReadOnlySpan<(CommandKind Button, string Meaning)> all)
    {
        var (assigned, keys) = (Assigned(settings()), new List<(string, string)>(all.Length));
        foreach (var (button, meaning) in all)
            if (assigned.Contains(button)) keys.Add((NameOf(button), meaning));
        return keys;

        static string NameOf(CommandKind button) => button switch { CommandKind.BetterThanBefore => "Feels better", CommandKind.SameAsBefore => "Feels the same", CommandKind.WorseThanBefore => "Feels worse", _ => "Next test step" };
    }

    private (object? News, Asks Asks, int Minutes, IReadOnlyList<CardStep> Ideas) _shownFor = (new object(), Asks.Nothing, 0, []);
}

/// <summary>What stands on the engineer's card beside his words while he works on the setup. For the screen of this PC only: the list may hold values of a restricted setup.</summary>
/// <param name="Title">Of the list or the passage, empty when the list is something to do.</param>
/// <param name="Proposal">What "yes" does now.</param>
/// <param name="Keys">What the buttons for tests mean now, by their names on the page Buttons.</param>
/// <param name="Passage">From the manual.</param>
public sealed record GarageCard(IReadOnlyList<CardStep> Steps, string Title, string Proposal, IReadOnlyList<(string Button, string Meaning)> Keys, string Passage = "")
{
    public static readonly GarageCard Empty = new([], "", "", []);
}
