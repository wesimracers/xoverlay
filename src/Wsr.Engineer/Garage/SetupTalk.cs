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
/// <para>This file: what he says and when. SetupTalk.Lead.cs: he begins it, and brings one thing after the other. SetupTalk.Dials.cs: the same with a fixed setup, in the cockpit. SetupTalk.Plan.cs: the plan of a real test. SetupTalk.Answers.cs: what the driver answers. SetupTalk.Words.cs: what the driver means by a word of his own.</para>
/// </summary>
/// <param name="isReading">A passage of the manual is on his screen.</param>
internal sealed partial class SetupTalk(SetupLab lab, Func<AppSettings> settings, Func<bool> isReading) : DeskNotice("setup")
{
    // Seconds.
    /// <summary>Until he has sat down in the garage; how long a question stays open there, and in which a late answer is still one; how long he may think about how it felt before he is asked again.</summary>
    private const double Settled = 3, StaysOpen = 150, IsLate = 600, AsksAgain = 25;
    /// <summary>What belongs to this moment on the track, what is right for the whole run, and what can wait until he listens.</summary>
    private const double OnTrack = 40, InThisRun = 120, InPeace = 600;
    /// <summary>Metres per second: from here on he is on his way.</summary>
    private const float Rolls = 3;
    /// <summary>LMU shows a new setup some seconds after he has left the garage: until then what looks like the old one may be the new one.</summary>
    private const double SetupIsKnownAfter = 12;
    /// <summary>Laps. Whatever needs more than these is too small to be worth a proof.</summary>
    private const int WorthDriving = 40;

    /// <summary>What he has asked the driver and waits for.</summary>
    private enum Asks : byte
    {
        Nothing,
        /// <summary>"How does the car feel?"</summary>
        Feels,
        Time, Complaint, Where, Origin, Offer,
        /// <summary>The driver does not want what he proposes. What then?</summary>
        Instead,
        TrialWhere,
        /// <summary>"What do you mean by sleepy?"</summary>
        Word,
    }

    /// <summary>What was said about the present run, each thing once.</summary>
    [Flags]
    private enum Told : ushort { Nothing = 0, ToDo = 1, Ready = 2, Also = 4, Wrong = 8, Enough = 0x10, Feeling = 0x20, Where = 0x40, Result = 0x80, End = 0x100, Decision = 0x200 }

    private readonly Queue<(string Call, FactSheet Facts, int Urgency, double Lasts)> _next = new();

    // The lab as it was looked at last, and what the race thread knows of him.
    private object? _news;
    private LabForAi _lab = new();
    private bool _isLooking;
    private double _outSince = double.NaN, _wentOutAt;
    /// <summary>He has driven in this session. Whoever comes back then may be about to leave, and is not asked how much time he has.</summary>
    private bool _wasOut;

    // The running test.
    private TestForAi? _test;
    private Told _told;
    /// <summary>The change that is on trial, also while the first setup is driven again, and what he has said last about the complaint and about the time.</summary>
    private string _onTrial = "";
    private (string Setup, bool IsCured) _toldCure = ("", false);
    private (string Setup, Verdict Verdict) _toldResult = ("", Verdict.TooEarly);
    private int _lost;
    private double _phaseSince;
    private bool _toldTrust;
    /// <summary>The present step is what he has just said yes to.</summary>
    private bool _hasAgreed;

    private Asks _asks;
    private double _askedAt;
    /// <summary>The question that he has taken back because nobody answered. Whoever answers late still answers.</summary>
    private Asks _unanswered;

    /// <summary>Somebody understands what the driver says, if only in our own words.</summary>
    public bool Hears { get; set; }

    /// <summary>What the card shows beside his words.</summary>
    public GarageCard Card { get; private set; } = GarageCard.Empty;

    /// <summary>The four buttons for tests answer his question now and are not for the lab. Any thread.</summary>
    public bool TakesButtons => _takesButtons;
    private volatile bool _takesButtons;

    /// <summary>One press of "yes" is an answer now.</summary>
    public bool WantsYes => _dial is { State: DialState.Liked } || _asks is Asks.Offer or Asks.Time || (_asks == Asks.Feels && _seen.What != Feeling.Good) || (_asks == Asks.Word ? _word is { Guess: not Feeling.Good } : _test is { Phase: TestPhase.Choose or TestPhase.Load });

    /// <summary>He has asked something, and what the driver says now is most likely the answer.</summary>
    public bool Expects => _asks != Asks.Nothing || (AsksForDial && _awaits) || (_test is { Phase: TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose or TestPhase.Load } test && (!test.IsByFeel || _awaits));

    /// <summary>A run of a test is driven, or he has not said yet how it felt: nobody tells him a time before. By feel only for the two laps, and for a moment after the question.</summary>
    public bool KeepsTimesBack => _dial is { State: DialState.Turned or DialState.Asked } || _test?.Phase.KeepsTimesBack() == true && (!_test.IsByFeel || _test.Phase == TestPhase.Drive || (_test.Phase == TestPhase.Ask && _awaits));

    /// <summary>A new setup is on trial and he has not said yet how it feels. Then he gets no times either when he asks for them.</summary>
    public bool FeelsFirst => KeepsTimesBack && _test is { Run: > 1, IsByFeel: false };

    /// <summary>They are in the middle of something: whatever else there is to say in the garage waits.</summary>
    public bool IsAtWork => _asks != Asks.Nothing || _dial is not null || _isPlanning || _next.Count > 0 || Waits is not null || _test is { Phase: not TestPhase.Done };

    /// <summary>His last clicks in the cockpit brought nothing.</summary>
    public bool ClicksDoNotHelp => _lab.ClicksDoNotHelp;

    /// <summary>He has begun it himself, or it answers what the driver does.</summary>
    public override bool MayBeSilenced(Remark remark) => remark.Call is "lead.ask" or "fixed.today";

    /// <summary>What becomes of a change that he has just judged.</summary>
    public override bool IsAnswer(Remark remark) => remark.Call is "lead.off" or "lead.better" or "lead.copy";

    public override void Reset()
    {
        _next.Clear();
        var isByFeel = _test is { IsByFeel: true };
        (_news, _lab, _isLooking, _test, _told, _outSince, _lost) = (null, new LabForAi(), false, null, Told.Nothing, double.NaN, 0);
        // What goes by feel belongs to this session. A real test goes on in the next one.
        if (isByFeel) lab.Stop();
        ForgetPlan();
        ForgetLead();
        (_dial, _goesBack) = (null, null);
        _dialsTried.Clear();
        (_wasOut, _toldTrust, _explained, _ignored) = (false, false, ("", null, double.NegativeInfinity), 0);
        _askedAbout.Clear();
        Close();
    }

    public override void Look(RaceState race)
    {
        var drives = race.Frame.Player.Driving;
        var rolls = drives && race.Frame.Player.Speed > Rolls;
        // He was asked in the car and has driven off. He may still say it.
        if (rolls && !_wasOut && _asks == Asks.Time)
        {
            Close();
            _unanswered = Asks.Time;
        }
        _wasOut |= rolls || (race.Me >= 0 && race.Frame.PlayerCar.LapsCompleted > 0);
        if (drives && !double.IsNaN(_outSince))
        {
            (_outSince, _wentOutAt) = (double.NaN, race.Now);
            // Every time he goes out with the wrong setup he has to hear it.
            _told &= ~Told.Wrong;
            // He goes out without an answer. The plan is not forgotten, but he is not asked again before he is back. How much time he has he can say in the car too, as long as it stands.
            if (_word is { } open) _askedAbout.Remove(open.Word);
            if (_asks != Asks.Time || _wasOut) Close();
        }
        else if (!drives && double.IsNaN(_outSince)) _outSince = race.Now;
        LookAtLab(race);
        if (_asks != Asks.Nothing && race.Now - _askedAt > StaysOpen)
        {
            // The question before the one about a word may still get its answer. And when he says the word again, he may be asked again.
            var open = _asks;
            if (_word is { } word)
            {
                _ignored++;
                _askedAbout.Remove(word.Word);
                open = word.Before;
            }
            Close();
            _unanswered = open;
        }
        if (_test is { } test) FollowTest(race, test);
        FollowTrial(race);
        FollowDial(race);
        LeadOn(race);
        if (Waits is null && _next.TryDequeue(out var next)) Say(race, next.Call, next.Facts, next.Lasts, next.Urgency);
        ShowCard();
    }

    /// <summary>What he has not said when the driver cuts him off is not worth saying any more: the driver has something else in mind.</summary>
    protected override void Over(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.CutOff) _next.Clear();
        if (remark.Fate != Fate.HeldBack) _saidLast = race.Now;
        if (remark.Call == "lead.ask" && race.Frame.Player.Driving) HasAsked(race, remark);
        // There was no quiet place for the question: he asks again.
        if (remark is { Call: "lead.how", Fate: Fate.HeldBack } && _dial is { State: DialState.Asked } dial) _dial = dial with { State = DialState.Turned, Since = dial.Since - ToFeel };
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
    private void SayNow(string call, FactSheet facts, int urgency, double lasts = OnTrack)
    {
        _next.Clear();
        _next.Enqueue((call, facts, urgency, lasts));
    }

    private void Ask(RaceState race, Asks what, string call, FactSheet? facts = null) => Ask(race, what, (call, facts ?? Sheet()));

    private void Ask(RaceState race, Asks what, params ReadOnlySpan<(string Call, FactSheet Facts)> lines)
    {
        (_asks, _askedAt) = (what, race.Now);
        Say(lines);
    }

    private void Close()
    {
        (_asks, _unanswered, _ideas, _word) = (Asks.Nothing, Asks.Nothing, [], null);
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
        // Practice is over, but not the test: in qualifying and in the race it waits, and nobody keeps times back or asks how a setup feels.
        if (race.Session.IsForPlaces) now = null;
        _test = now;
        if (now is null)
        {
            _told = Told.Nothing;
            return;
        }
        // Whoever tests already is not asked how the car feels.
        if (now.Phase != TestPhase.Done) (_hasSpoken, _advised) = (true, null);
        if (now is { Run: > 1, IsWayBack: false }) _onTrial = now.Setup;
        _hasAgreed = before?.Phase == TestPhase.Choose;
        var isOtherRun = before is null || before.Number != now.Number || (before.Phase == TestPhase.Done && now.Phase != TestPhase.Done);
        // A test that was over when this session began: he knows how it ended.
        if (isOtherRun) (_told, _lost) = (before is null && now.Phase == TestPhase.Done ? Told.End | Told.Decision : Told.Nothing, 0);
        if (now.Run == 1) (_toldCure, _toldResult) = (("", false), ("", Verdict.TooEarly));
        // Once more the same run: he had turned the wrong thing back.
        else if (now.Phase == TestPhase.Load && before?.Phase == TestPhase.Drive) _told &= ~(Told.ToDo | Told.Ready);
        // "One more" on the track was the last decision of this kind, "it's fine now" is the next one.
        else if (now.Phase == TestPhase.Choose && before?.Phase != TestPhase.Choose) _told &= ~Told.Decision;
        if (!isOtherRun && before!.Phase == now.Phase) return;
        _phaseSince = race.Now;
        // By feel, and it was no better.
        _comesOff |= now is { IsByFeel: true, IsLastKept: false } && before is { Run: > 1, Phase: TestPhase.Drive or TestPhase.Ask or TestPhase.Choose } && (now.Phase == TestPhase.Load ? isOtherRun : now is { Phase: TestPhase.Done, IsOnCar: false });
        // What he was told about the step before is over. A question about the plan is too: the test has begun. Unless they are at the next thing that bothers him already.
        if (_plan is not { IsLed: true, Complaint: not null })
        {
            _next.Clear();
            Drop();
            if (_asks != Asks.TrialWhere) Close();
        }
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
        // The next thing comes when he has said the last one, and no second question while he waits to hear what a word means: the same buttons answer both.
        if (Waits is not null || _next.Count > 0 || AsksForWord) return;
        if (test.IsByFeel)
        {
            FollowLead(race, test);
            return;
        }
        var drives = race.Frame.Player.Driving;
        switch (test.Phase)
        {
            case TestPhase.Load when !drives: TellToDo(test); break;
            case TestPhase.Load or TestPhase.Drive when drives: WatchLaps(race, test); break;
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
        if (!Once(Told.ToDo)) return;
        if (test.IsWayBack) Say(("test.back", _hasAgreed ? Sheet().Word("agreed", "yes") : Sheet()));
        else if (test.IsWhole) Say("test.load");
        else Say(("test.change", test.IsAgain ? Sheet().Word("again", "yes") : Sheet().ToDo(test.ToDo)));
    }

    private void TellReady(TestForAi test)
    {
        if (test.Also is { Count: > 0 } && Once(Told.Also)) Say("test.also");
        else if (test.Laps == 0 && Once(Told.Ready)) Say(Run(test));
    }

    /// <summary>How many laps, and what to pay attention to. That would tell what was changed on a restricted setup, so there it is missing.</summary>
    private (string Call, FactSheet Facts) Run(TestForAi test)
    {
        var facts = Sheet().Add("run", test.LapsWanted, FactKind.Laps);
        if (test.IsByFeel) return ("lead.on", facts);
        if (test.Run == 1) return ("test.first-run", facts);
        if (_lab.OnCar is null) return ("test.ready", facts.Word("seen", "never"));
        return ("test.ready", test.Area is { } area && GarageFacts.WhereToWatch(area) is { Length: > 0 } where ? facts.Word("watch", where) : facts);
    }

    /// <summary>On the track: he is out with another setup than the one that was asked for, and laps that were for nothing.</summary>
    private void WatchLaps(RaceState race, TestForAi test)
    {
        // He has driven off, and the list was not done.
        var isOut = test.Phase == TestPhase.Load && _phaseSince < _wentOutAt && race.Now - _wentOutAt > SetupIsKnownAfter && _lab.OnCar is not null;
        // LMU shows it only now, or he has made the plan on the track.
        if (test is { Phase: TestPhase.Drive, Laps: 0, IsOtherSetup: false } && _phaseSince > _wentOutAt && Once(Told.Ready))
        {
            var (call, facts) = Run(test);
            SayNow(call, facts, 2, InThisRun);
        }
        else if (test.IsByFeel)
        {
            if (isOut && test.IsUnchanged && Once(Told.Wrong)) HasGoneWithout();
        }
        else if (((isOut && test.IsUnchanged) || test.IsOtherSetup) && Once(Told.Wrong)) SayNow("test.wrong", Sheet().Word("other", !test.IsUnchanged ? "another" : test.IsWayBack ? "new" : "old"), 2);
        // Of a new change it is what he really drives that is tested. An old setup has to be the very same.
        else if (isOut && test is { IsUnchanged: false, IsWayBack: false, IsWhole: false, IsAgain: false } && Once(Told.Ready)) SayNow("test.part", Run(test).Facts, 2, InThisRun);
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
        var result = (_onTrial, found.Verdict);
        if (found.Verdict != Verdict.TooEarly || test.IsWayBack)
            lines.Add(("test.result", Sheet().Found(found, WorthDriving).Word("complete", test.IsWayBack ? "yes" : "no").Word("still", result == _toldResult ? "yes" : "no")));
        _toldResult = result;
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
        if (found.LapsMissing is > 0 and <= WorthDriving) facts.Missing(found);
        return facts;
    }

    /// <summary>What he keeps and how sure that is, and that it has to go on the car again when the last run was the way back.</summary>
    private void TellEnd(TestForAi test)
    {
        // Null: he has kept something on a restricted setup, and nobody here knows what.
        var hasKept = test.Kept is null or { Count: > 0 };
        var isDriving = test is { StopChanging: true, IsLastKept: false };
        var facts = Sheet();
        if (isDriving) facts.Word("cause", "driving").Word("put_back", test.IsOnCar ? "no" : "yes");
        if (test.Tried.Count > 0) facts.Word("tried", "yes").Word("kept", !hasKept ? "no" : test.IsLastKept ? "last" : "before");
        // How sure it is that this one is better, its own result says.
        var stays = test.IsLastKept ? test.Tried[^1] : test.Tried.LastOrDefault(tried => tried.Changes is [var main, ..] && test.Kept?.Any(change => change.SettingId == main.SettingId) == true);
        if (hasKept && stays is { Found.Gain: > 0 }) facts.Found(stays.Found, WorthDriving);
        List<(string, FactSheet)> lines = [("test.done", facts)];
        if (hasKept) lines.Add(("test.save", test.IsOnCar || isDriving ? Sheet() : Sheet().Word("put_back", "yes")));
        var (right, asked) = (_lab.Scores.Sum(score => score.Right), _lab.Scores.Sum(score => score.Asked));
        if (!_toldTrust && asked >= 10 && right * 3 >= asked * 2)
        {
            _toldTrust = true;
            lines.Add(("test.trust", Sheet("feel").Add("right", right, FactKind.Count).Add("asked", asked, FactKind.Count)));
        }
        ForgetPlan();
        Say([.. lines]);
    }

    private FactSheet SplitBy(EitherOr? either) => either?.SecondPhase switch
    {
        FeelingPhase.Entry => Sheet().Word("split", "braking"), FeelingPhase.Straight => Sheet().Word("split", "bumps"), _ => Sheet().Word("split", "throttle"),
    };

    // ---- the card ----

    /// <summary>The list of the lab and what the buttons mean now. Made anew only when something has changed.</summary>
    private void ShowCard()
    {
        if (ReferenceEquals(_shownFor.News, _news) && ReferenceEquals(_shownFor.Dial, _dial) && ReferenceEquals(_shownFor.Back, _goesBack) && _shownFor.Asks == _asks && _shownFor.Minutes == _plan.Minutes && ReferenceEquals(_shownFor.Ideas, _ideas)) return;
        _shownFor = (_news, _asks, _plan.Minutes, _ideas, _dial, _goesBack);
        _takesButtons = AsksForDial || _asks is Asks.Feels or Asks.Time or Asks.Complaint or Asks.Where or Asks.Origin or Asks.Offer or Asks.Word;
        const CommandKind better = CommandKind.BetterThanBefore, same = CommandKind.SameAsBefore, worse = CommandKind.WorseThanBefore, next = CommandKind.NextTestStep;
        Card = _asks switch
        {
            Asks.Feels => new GarageCard([], "", "", _seen.What == Feeling.Good ? Keys((better, "The front"), (worse, "The rear"), (same, "It is fine")) : Keys((better, "Yes"), (worse, "No"))),
            Asks.Time => new GarageCard([], "", Minutes(PlannedMinutes), Keys((better, "Longer"), (worse, "Shorter"))),
            Asks.Complaint => new GarageCard([], "", "", Keys((better, "The front"), (worse, "The rear"), (same, "Nothing special"))),
            Asks.Where when EitherOr.For(_plan.Complaint ?? Feeling.Good, FeelingPhase.Everywhere) is { } either => new GarageCard([], "", "", Keys((better, either.First), (worse, either.Second), (next, "I cannot tell"))),
            Asks.Origin => new GarageCard([], "", "", Keys((better, "My own"), (worse, "Bought"), (next, "Decide later"))),
            Asks.Offer => new GarageCard(_ideas, _manual.Length == 0 ? "WORTH TRYING" : $"WORTH TRYING, by the manual: {_manual}", $"Quick tests, {Minutes(_plan.Minutes)}", _plan.Sure is null ? [] : Keys((worse, "One of them, properly"))),
            Asks.Word => new GarageCard([], "", "", _word is { Guess: not Feeling.Good } ? Keys((better, "Yes"), (worse, "No")) : Keys((better, "The front slides"), (worse, "The rear slides"), (same, "Something else"))),
            _ when _dial is { } dial => CardOf(dial),
            _ when _goesBack is { } goesBack => CardOf(goesBack),
            _ => _test switch
            {
                { Phase: TestPhase.Load } test => new GarageCard(lab.Steps, "", "", _lab.OnCar is null ? Keys((next, test.Next)) : []),
                { Phase: TestPhase.Done, IsOnCar: false } => GarageCard.Empty with { Steps = lab.Steps },
                { Answers: [var one, .., var other] all } test => new GarageCard([], "", "", Keys((better, one), (same, all.Count > 2 ? all[1] : ""), (worse, other), (next, test.Next))),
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
            if (meaning.Length > 0 && assigned.Contains(button)) keys.Add((NameOf(button), meaning));
        return keys;

        static string NameOf(CommandKind button) => button switch { CommandKind.BetterThanBefore => "Feels better", CommandKind.SameAsBefore => "Feels the same", CommandKind.WorseThanBefore => "Feels worse", _ => "Next test step" };
    }

    private (object? News, Asks Asks, int Minutes, IReadOnlyList<CardStep> Ideas, DialTrial? Dial, object? Back) _shownFor = (new object(), Asks.Nothing, 0, [], null, null);
}

/// <summary>What stands on the engineer's card beside his words while he works on the setup. For the screen of this PC only: the list may hold values of a restricted setup.</summary>
/// <param name="Title">Of the list or the passage, empty when the list is something to do.</param>
/// <param name="Proposal">What "yes" does now.</param>
/// <param name="Keys">What the buttons for tests mean now, by their names on the page Buttons.</param>
/// <param name="Passage">From the manual.</param>
public sealed record GarageCard(IReadOnlyList<CardStep> Steps, string Title, string Proposal, IReadOnlyList<(string Button, string Meaning)> Keys, string Passage = "")
{
    public static readonly GarageCard Empty = new([], "", "", []);
    /// <summary>The list is something to turn in the cockpit, while he drives.</summary>
    public bool InCar { get; init; }
}
