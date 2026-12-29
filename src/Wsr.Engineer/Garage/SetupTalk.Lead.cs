using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Verdict = Wsr.Core.Setup.Verdict;

namespace Wsr.Engineer.Garage;

/// <summary>
/// He leads. When a test session begins he asks how much time there is. After some clean laps in practice he asks how the car feels, and to what the driver says he brings one thing when the car is in the pits: what
/// to turn and how far, what it is good for, and then two laps. What is better stays, everything else comes off again, and the next thing follows until the
/// driver is content. Where the series has a fixed setup he says once what there is to turn in the cockpit, and goes on with that, see SetupTalk.Dials.cs.
/// </summary>
internal sealed partial class SetupTalk
{
    /// <summary>Clean laps after which a driver can say how the car feels.</summary>
    private const int LapsToKnow = 3;
    /// <summary>He asks on the track, and once more when the car stands and nothing came back.</summary>
    private const int MostAsked = 2;
    /// <summary>Things he would try against one complaint. When none of them helps the car is not the cause.</summary>
    private const int MostThings = 3;
    /// <summary>So often the rear has to step out in one kind of corner, within so many laps, until he asks about that.</summary>
    private const int OftenSeen = 3, SeenWithin = 3;
    /// <summary>On the list: everybody drives with the fuel of the first run.</summary>
    private const string FuelStep = "Fuel";
    /// <summary>More than that is "again and again".</summary>
    private const int MostCounted = 12;
    /// <summary>Seconds in which he looks for a quiet place to ask, and until he looks for one again.</summary>
    private const double AskWithin = 90, NotForNow = 60;
    /// <summary>Seconds after a question to a brain in which he asks nothing of his own: a question from a list right behind an answer sounds as if he had not listened.</summary>
    private const double InTalk = 180;
    /// <summary>Seconds for one change in the garage.</summary>
    private const float Turning = 90;

    private static readonly (Feeling What, FeelingPhase Where) NoComplaint = (Feeling.Good, FeelingPhase.Everywhere);
    private static readonly (Feeling What, FeelingPhase Where, CornerSpeed? Speed) Nothing = (Feeling.Good, FeelingPhase.Everywhere, null);
    private int _asked, _lapsSeen, _cleanLaps, _leftAlone;
    private double _askAfter;
    /// <summary>He has asked how much time there is.</summary>
    private bool _opened;
    /// <summary>When his time is over, by his own word. NaN = he has not said.</summary>
    private double _until = double.NaN;
    /// <summary>How the car feels has been spoken about, or he does not want to today: from then on only he begins with it.</summary>
    private bool _hasSpoken;
    /// <summary>Since when the car stands in the garage or in its box, NaN while it rolls.</summary>
    private double _inSince = double.NaN;
    /// <summary>What was measured and asked about: "the rear stepped out three times, do you feel it too?" Good = he has asked an open question.</summary>
    private (Feeling What, FeelingPhase Where) _seen = NoComplaint;
    /// <summary>What was tried last goes again, and he has not heard that yet.</summary>
    private bool _comesOff;
    /// <summary>What he says now is most likely the answer. On the track only for a while after the question: later on "no" is said to something else.</summary>
    private bool _awaits;
    /// <summary>When the engineer has said something of this last.</summary>
    private double _saidLast = double.NegativeInfinity;
    /// <summary>What they work on, or have worked on last.</summary>
    private (Feeling What, FeelingPhase Where, CornerSpeed? Speed) _against = Nothing;
    /// <summary>What was on the car when a brain has answered him about it, and his clean laps when he has changed it, -1 = he has not yet. Null when that is over.</summary>
    private (long Setup, int Laps)? _advised;
    /// <summary>The event and the car for which he has said that the setup is fixed: not again in qualifying and in the race.</summary>
    private (string Event, string Car, string Track) _fixedFor = ("", "", "");

    private void ForgetLead()
    {
        (_asked, _lapsSeen, _cleanLaps, _leftAlone, _askAfter, _hasSpoken, _inSince, _seen, _against, _comesOff) = (0, 0, 0, 0, 0, false, double.NaN, NoComplaint, Nothing, false);
        (_opened, _until, _advised) = (false, double.NaN, null);
    }

    /// <summary>The car stands, and he has had a moment to look up.</summary>
    private bool IsIn(RaceState race) => race.Now - _inSince > Settled;

    private void LeadOn(RaceState race)
    {
        var player = race.Frame.Player;
        if (player.Driving && !player.InPitStall) _inSince = double.NaN;
        else if (double.IsNaN(_inSince)) _inSince = race.Now;
        if (race.Info.Rules.FixedSetup) TellFixed(race);
        if (IsAtWork || _news is null || !_lab.IsReady || race.Session.Kind is not (SessionKind.Practice or SessionKind.Testing) || player.InReplay) return;
        if (_plan is { IsLed: true, Complaint: not null })
        {
            if (_lab.IsFixed) TurnNext(race);
            else if (IsIn(race)) Bring(race);
            return;
        }
        // Where nothing can be turned either, or nobody knows what is on the car, the question would lead to nothing.
        if (_lab.IsFixed && (_lab.OnCar is null || !HasDials(player))) return;
        // He has listened to advice, changed something and driven with it.
        if (_advised is { Laps: < 0 } advice)
        {
            if (lab.OnTheCar is not 0 and var now && now != advice.Setup) _advised = (now, CleanLaps(race));
        }
        else if (_advised is { } changed && IsIn(race) && !isReading() && CleanLaps(race) - changed.Laps is >= SetupLab.LapsToFeel and var laps)
        {
            _advised = null;
            Say(("lead.how", Sheet().Add("run", laps, FactKind.Laps)));
            return;
        }
        // Whoever reads the manual is left alone.
        if (_hasSpoken || isReading() || !(Hears || HasButtons(settings()))) return;
        // How much time there is he asks before the first lap, in the garage or in the car, and never when the driver comes back: he may be about to leave.
        if (!_opened && !_wasOut && race.Session.Kind == SessionKind.Testing)
        {
            if (race.Now - (player.Driving ? _wentOutAt : _outSince) <= Settled || race.Now < _askAfter) return;
            (_opened, _plan) = (true, new Plan { IsLed = true });
            Ask(race, Asks.Time, "setup.open");
            return;
        }
        if (_asked == MostAsked || race.Now < _askAfter || CleanLaps(race) < LapsToKnow) return;
        if (IsIn(race)) AskHow(race, isOnTrack: false);
        else if (_asked == 0 && player.Driving && !race.Pits[race.Me].InLane) AskHow(race, isOnTrack: true);
    }

    /// <summary>The driver talks with a brain now, about whatever it is.</summary>
    public void IsInTalk(RaceState race) => _askAfter = Math.Max(_askAfter, race.Now + InTalk);

    /// <summary>In this session. Counted only when there is a new one.</summary>
    private int CleanLaps(RaceState race)
    {
        if (race.Me < 0) return 0;
        var laps = race.Laps[race.Me].All;
        if (laps.Length == _lapsSeen) return _cleanLaps;
        (_lapsSeen, _cleanLaps) = (laps.Length, 0);
        foreach (ref readonly var lap in laps) if (lap.IsClean) _cleanLaps++;
        return _cleanLaps;
    }

    // ---- the question ----

    /// <summary>"Forty-five minutes." How the car feels today nobody knows before the first laps, so he sends him out.</summary>
    private void TakeTime(RaceState race)
    {
        var minutes = _plan.Minutes * 60;
        Close();
        ForgetPlan();
        // Only the time was spoken about, not the car.
        _hasSpoken = false;
        _until = race.Now + minutes;
        Say(("lead.time", Sheet("lead").Add("have", minutes, FactKind.Minutes).Add("run", LapsToKnow, FactKind.Laps)));
    }

    /// <summary>What fits into the rest of his time, one thing at least. For each there is the way in and out, some laps to feel it, and a moment to turn it.</summary>
    private int ThingsThatFit(RaceState race) =>
        double.IsNaN(_until) ? MostThings : Math.Clamp((int)((_until - race.Now) / (((SetupLab.LapsToFeel + 2) * LapTime(race)) + Turning)), 1, MostThings);

    private void AskHow(RaceState race, bool isOnTrack)
    {
        var facts = Sheet("lead");
        _seen = NoComplaint;
        if (RearSeen(race) is var (times, speed, where))
        {
            _seen = (Feeling.Oversteer, where);
            if (times <= MostCounted) facts.Add("slides", times, FactKind.Count);
            facts.Word("corners", speed switch { CornerSpeed.Slow => "slow_corners", CornerSpeed.Fast => "fast_corners", _ => "medium_corners" });
        }
        // On the track it counts from the moment he has heard it, see Over.
        if (isOnTrack) SayNow("lead.ask", facts, 3, AskWithin);
        else
        {
            _asked++;
            _plan = new Plan { IsLed = true };
            Ask(race, Asks.Feels, "lead.ask", facts);
        }
    }

    /// <summary>What has become of the question on the track.</summary>
    private void HasAsked(RaceState race, Remark remark)
    {
        if (remark.Fate == Fate.HeldBack)
        {
            _askAfter = race.Now + NotForNow;
            return;
        }
        _asked++;
        if (_asks == Asks.Nothing) (_asks, _askedAt, _plan) = (Asks.Feels, race.Now, new Plan { IsLed = true });
    }

    /// <summary>The kind of corner in which the rear has stepped out again and again just now, and whether on the brakes or on the throttle.</summary>
    private static (int Times, CornerSpeed Speed, FeelingPhase Where)? RearSeen(RaceState race)
    {
        Span<int> times = stackalloc int[3], onPower = stackalloc int[3];
        var since = LapOf(race) - SeenWithin;
        foreach (var slide in race.Driving.Slides)
        {
            if (slide.Lap < since || slide.Corner == 0 || race.Track.Corners.FirstOrDefault(corner => corner.Number == slide.Corner) is not { } corner) continue;
            times[(int)corner.Speed]++;
            if (slide.Cause == SlideCause.Power) onPower[(int)corner.Speed]++;
        }
        var most = 0;
        for (var i = 1; i < times.Length; i++) if (times[i] > times[most]) most = i;
        return times[most] < OftenSeen ? null : (times[most], (CornerSpeed)most, onPower[most] * 2 > times[most] ? FeelingPhase.Exit : FeelingPhase.Entry);
    }

    /// <summary>"It pushes on the way out", "fine", "not now", or yes and no to what was measured.</summary>
    private bool AnswerFeel(GarageWords words, bool isMore, bool no, RaceState race)
    {
        if (_plan.Complaint is not null && isMore) GoOn(race);
        else if (_seen.What != Feeling.Good && words.Any(Says.Yes | Says.Worse) && !no) Take(_seen.What, _seen.Where, race);
        else if (words.Any(Says.Nothing | Says.Unsure | Says.Same | Says.Better | Says.Leave | Says.NotNow) || no) EndLead(isLater: words.Any(Says.Leave | Says.NotNow));
        // "Does it push, or does the rear step out?" "Yes." Or "it's terrible".
        else if (words.Any(Says.Yes | Says.Worse)) Ask(race, Asks.Complaint, "setup.complaint");
        else return false;
        return true;
    }

    /// <param name="said">In his words, null when he has only pressed or said yes.</param>
    private void Take(Feeling complaint, FeelingPhase where, RaceState race, GarageWords? said = null, CornerSpeed? speed = null)
    {
        _plan = new Plan { IsLed = true, Complaint = complaint, Where = where, Speed = said is null ? speed : SpeedIn(said, race), Chosen = said?.Chosen };
        lab.Feel(NoteOf(complaint, said ?? new GarageWords { Where = where }, race));
        GoOn(race);
    }

    /// <summary>The driver wants quiet: then nobody asks him how the car feels, and what he was led to try stays as it is without another word. Only a test that he has planned himself goes on.</summary>
    public void LeaveAlone()
    {
        (_hasSpoken, _advised) = (true, null);
        var isTrying = _test is { IsByFeel: true, Phase: not TestPhase.Done };
        if (!_plan.IsLed && _dial is null && !isTrying) return;
        if (isTrying) lab.Stop();
        _next.Clear();
        Drop("he was asked to be quiet");
        Close();
        LeaveDials();
    }

    /// <summary>
    /// "Not now", "enough": it was his idea, so it ends wherever they are in it, and what is on the car stays. Only "how is it now?" is another matter: on the
    /// track the driver has his hands full, and he is asked once more when he stands.
    /// </summary>
    private bool EndsLead(GarageWords words, RaceState race)
    {
        if (_dial is not null || words.HasComplaint) return false;
        var isWaiting = _plan is { IsLed: true, Complaint: not null } && words.Any(Says.NotNow | Says.Enough | (_asks == Asks.Nothing ? Says.Leave : Says.None));
        var isTrying = _test is { IsByFeel: true, Phase: TestPhase.Drive or TestPhase.Ask } test && words.Any(Says.Enough | (test.Phase == TestPhase.Drive || !race.Frame.Player.Driving ? Says.NotNow : Says.None));
        if (!isWaiting && !isTrying) return false;
        if (isTrying) lab.Stop();
        EndLead(isLater: true);
        return true;
    }

    private void EndLead(bool isLater)
    {
        Close();
        ForgetPlan();
        (_hasSpoken, _advised) = (true, null);
        Say(("lead.fine", isLater ? Sheet("lead").Word("why", "later") : Sheet("lead")));
    }

    // ---- one thing ----

    /// <summary>He has said what bothers him. Nobody can change a setup on the track, so there he only hears that something will be done about it. A dial can be turned there.</summary>
    private void WorkOnIt(RaceState race)
    {
        Close();
        if (_lab.IsFixed) TurnNext(race);
        else if (IsIn(race)) Bring(race);
        else Say(("lead.come-in", Sheet().Feel(_plan.Complaint!.Value, _plan.Where)));
    }

    /// <summary>The lab thinks about it on the worker. When nothing is worth trying he says so.</summary>
    private void Bring(RaceState race)
    {
        _isPlanning = true;
        var plan = _plan;
        var (complaint, where, speed) = _against = (plan.Complaint!.Value, plan.Where, plan.Speed);
        var most = ThingsThatFit(race);
        race.InBackground(() => lab.Propose(setups: false, MostMinutes, thorough: false, complaint, where, most, byFeel: true, speed, plan.Chosen), ideas =>
        {
            _isPlanning = false;
            if (plan != _plan) return;
            ForgetPlan();
            if (ideas is null) Say("setup.none");
            else Start(ideas);
        }, () => _isPlanning = false);
    }

    /// <summary>What is going on with it, in place of what is said in a real test.</summary>
    private void FollowLead(RaceState race, TestForAi test)
    {
        var (drives, isIn) = (race.Frame.Player.Driving, IsIn(race));
        _awaits = !drives || race.Now - Math.Max(_phaseSince, _saidLast) < InThisRun;
        // He was asked in the garage and has driven off without a word: then the car stays as it is, and nobody asks any more.
        if (drives && _phaseSince < _wentOutAt)
        {
            if (test.Phase == TestPhase.Choose) lab.KeepAsIs();
            else if (test.Phase == TestPhase.Ask && (_told & Told.Feeling) != 0) lab.Stop();
        }
        switch (test.Phase)
        {
            case TestPhase.Load when isIn && Once(Told.ToDo): TellOne(test); break;
            // What he has just called worse, or the same, on the way.
            case TestPhase.Load or TestPhase.Done when _comesOff && drives && !isIn:
                _comesOff = false;
                SayNow("lead.off", Sheet("lead").Word("on", "track").Word("next", test.Phase == TestPhase.Load ? "yes" : "no"), 1);
                break;
            // He wants another one, or it is good now. What there is to do for it he hears when he is in.
            case TestPhase.Load when drives && !isIn && _hasAgreed && test.IsLastKept && Once(Told.Decision): SayNow("lead.copy", Sheet("lead").Word("next", "yes"), 1); break;
            case TestPhase.Done when drives && !isIn && _plan.Complaint is null && Once(Told.Decision):
                if (test.IsLastKept) SayNow("lead.copy", Sheet("lead"), 1);
                else if (test.IsOnCar && Once(Told.End)) TellWhatStays(test);
                break;
            case TestPhase.Load or TestPhase.Drive when drives: WatchLaps(race, test); break;
            // He has come in by himself.
            case TestPhase.Drive when test.Laps > 0 && Once(Told.Enough): Press(CommandKind.NextTestStep); break;
            case TestPhase.Drive: TellReady(test); break;
            // On a lap with much to do there may be no quiet place for it. It waits for one, or until he is in.
            case TestPhase.Ask when drives && Once(Told.Enough): SayNow("lead.how", Run(test).Facts, 2, InPeace); break;
            case TestPhase.Ask when !drives && ((_told & Told.Enough) == 0 || race.Now - Math.Max(_outSince, _phaseSince) > AsksAgain) && Once(Told.Feeling): Say(("lead.how", Run(test).Facts)); break;
            case TestPhase.Choose when Once(Told.Result): TellBetter(test); break;
            // He has not answered on the track. Now he has time.
            case TestPhase.Choose when isIn && _phaseSince < _inSince && Once(Told.Decision): TellBetter(test); break;
            case TestPhase.Done when isIn && Once(Told.End): TellWhatStays(test); break;
        }
    }

    private void TellOne(TestForAi test)
    {
        var isClosed = test.ToDo is null;
        // Beside a setup that may not leave this PC only Windows' own voice says it, and no brain gets to know it.
        var (what, why) = (isClosed ? Sheet().KeepHere() : Sheet(), isClosed ? Sheet().KeepHere() : Sheet());
        if ((isClosed ? lab.Asked : test.ToDo) is [var main, ..]) what.HowFar(main);
        // On his list stands what belongs to it, or only the last one that goes back.
        if (lab.Asked.Count > 1 || lab.Steps.Any(step => step.Text == FuelStep)) why.Word("rest", "yes");
        else if (lab.Steps.Count > 1 && !_comesOff) why.Word("rest", "back");
        why.Add("run", test.LapsWanted, FactKind.Laps).Block("feel").Word("helps", "against_" + GarageFacts.NameOf(test.Complaint));
        if (_comesOff) Say(("lead.off", Sheet("lead")), ("lead.try", what), ("lead.why", why));
        // "Take off some rear wing" a second time: without a word before it he thinks that he has not done it.
        else if (test.IsFurther) Say(("lead.further", Sheet("lead")), ("lead.try", what), ("lead.why", why));
        else Say(("lead.try", what), ("lead.why", why));
        _comesOff = false;
    }

    /// <summary>He likes it, so it stays. The next one only when he wants it.</summary>
    private void TellBetter(TestForAi test)
    {
        if (test.Run >= test.Runs) lab.KeepAsIs();
        else Say(("lead.better", HowOn(test.HasFurther, hasOther: test.Runs > test.Run + 1, isCured: test.Felt?.Verdict is Verdict.LikelyBetter or Verdict.ProvenBetter)));
    }

    /// <param name="isFurther">When he wants more, it is one step more of the same.</param>
    /// <param name="hasOther">There is something else to try as well.</param>
    private FactSheet HowOn(bool isFurther, bool hasOther, bool isCured = false)
    {
        var facts = Sheet();
        if (isCured) facts.Word("cured", "yes");
        return isFurther ? facts.Word("next", "further").Word("else", hasOther ? "yes" : "no") : facts;
    }

    private void TellWhatStays(TestForAi test)
    {
        // Something else bothers him now, so it goes on.
        if (_plan.Complaint is not null) return;
        ForgetPlan();
        _comesOff = false;
        // Null: he has kept something on a restricted setup.
        var facts = Sheet().Word("kept", test.Kept is null or { Count: > 0 } ? "yes" : "no").Word("put_back", test.IsOnCar ? "no" : "yes");
        // "None of it helped" is not true of an evening on which something stays.
        Say(("lead.done", test is { StopChanging: true, Kept.Count: 0 } ? facts.Word("cause", "driving") : facts));
    }

    /// <summary>He has gone out without it. The first time he may have forgotten it; whoever does it again does not want it.</summary>
    private void HasGoneWithout()
    {
        if (_leftAlone++ == 0)
        {
            // In the garage he hears it once more.
            _told &= ~Told.ToDo;
            SayNow("lead.still", Sheet(), 2);
            return;
        }
        lab.Stop();
        ForgetPlan();
    }

    /// <summary>What he says while something is on trial that goes by feel.</summary>
    /// <returns>Null = it means the same as in every test.</returns>
    private bool? AnswerLead(TestForAi test, GarageWords words, RaceState race)
    {
        var drives = race.Frame.Player.Driving;
        var isOther = words.HasComplaint && words.Complaint != test.Complaint;
        // A lonely yes or no, long after he was asked.
        if (!_awaits && !words.HasComplaint && (words.Has & ~(Says.Yes | Says.No | Says.Not | Says.Nothing | Says.Done)) == 0) return false;
        switch (test.Phase)
        {
            // "What should I change?"
            case TestPhase.Load when words.Any(Says.Test) && words.Any(Says.Question): return Repeat(test);
            case TestPhase.Load when isOther || words.Any(Says.NotNow | Says.Stay | Says.Enough): break;
            // "OK", "I'm coming in": he has heard it, and the game shows when it is done.
            case TestPhase.Load when words.Any(Says.Yes | Says.Coming) && !words.Any(Says.Done | Says.No | Says.Skip | Says.Next) && _lab.OnCar is not null:
                if (drives) Say("radio.copy");
                return true;
            // It is on the car, and he has not driven a metre with it yet.
            case TestPhase.Drive when !drives && test.Laps == 0 && words.Any(Says.Yes | Says.Nothing | Says.Better | Says.Keep | Says.Stay): return true;
            case TestPhase.Drive or TestPhase.Ask when Judged(test.Complaint, test.Phase == TestPhase.Ask, words) is { } feels:
                lab.Feel(NoteOf(feels, words, race));
                // "It's fine now" also says that he wants nothing more, and that something else bothers him leads on to that. "Good" says only that it is better.
                if (feels == Feeling.Better && (isOther || (words.Any(Says.Nothing) && !words.Any(Says.Yes)))) break;
                return true;
            // "I'll tell you later", "one more lap": he is asked again when he is in.
            case TestPhase.Ask when words.Any(Says.Leave | Says.NotNow) || words.Laps > 0:
                Say("radio.copy");
                return true;
            case TestPhase.Choose when words.Any(Says.Back): return Press(CommandKind.WorseThanBefore);
            case TestPhase.Choose when !isOther && WantsMore(words) is var wants:
                if (wants == true && test.HasFurther && words.WantsOther)
                {
                    lab.KeepForAnother();
                    return true;
                }
                if (wants == true) return Press(CommandKind.BetterThanBefore);
                // "Much better": he has said that before.
                if (wants is null) return words.Any(Says.Better) ? true : null;
                break;
            case TestPhase.Choose: break;
            default: return null;
        }
        // What he likes stays, and they go on with what bothers him now, if there is anything.
        lab.KeepAsIs();
        if (isOther) Take(words.Complaint, words.Where, race, words);
        return true;
    }

    /// <summary>Better, the same or worse, as far as that is in what he says about a change. Null when it is not.</summary>
    /// <param name="bothers">What they work on.</param>
    /// <param name="isAsked">He was asked how it is now.</param>
    private static Feeling? Judged(Feeling bothers, bool isAsked, GarageWords words)
    {
        if (words.IsTorn) return null;
        if (words.Compares(isOldOnCar: false) is { } feels) return feels;
        // "Ajudou." Without his question before it this would be one of his own.
        if (isAsked && words.Any(Says.Helped) && !words.Any(Says.Question)) return Feeling.Better;
        // "The push is gone", "it's good now", "leave it on".
        if ((words.Denies && words.Complaint == bothers) || (!words.HasComplaint && words.Any(Says.Nothing | Says.Keep | Says.Stay))) return Feeling.Better;
        if (words.Any(Says.Back)) return Feeling.Worse;
        // He names what still bothers him, or what has come with it.
        return isAsked && words.HasComplaint ? words.Complaint == bothers ? Feeling.Same : Feeling.Worse : null;
    }

    /// <summary>"One more?" "Good, one more", "no, that's enough", "it still pushes a bit". Null when it is no answer to that.</summary>
    private static bool? WantsMore(GarageWords words)
    {
        // "No, something else."
        if (words.WantsOther && !words.Any(Says.NotNow | Says.Leave | Says.Enough)) return true;
        if (words.Any(Says.No | Says.NotNow | Says.Leave | Says.Enough)) return false;
        if (words.HasComplaint || words.Any(Says.Next | Says.Repeat | Says.Skip | Says.Try | Says.Test)) return true;
        return words.Any(Says.Stay | Says.Keep) ? false : words.Any(Says.Yes) ? true : words.Any(Says.Nothing | Says.Done) ? false : null;
    }

    /// <summary>"One more." They were through with it, but he wants to go on.</summary>
    private bool GoesOn(GarageWords words, RaceState race)
    {
        if (_against.What == Feeling.Good || _test is not { IsByFeel: true, Phase: TestPhase.Done } || !(words.Any(Says.Next) || words.WantsOther) || words.HasComplaint || words.Any(Says.Question | Says.No)) return false;
        Take(_against.What, _against.Where, race, speed: _against.Speed);
        return true;
    }

    // ---- a fixed setup ----

    /// <summary>The dials worth naming, as the game shows them, and their names in the car library.</summary>
    private static readonly (InCarControl Dial, string Setting)[] Cockpit =
    [
        (InCarControl.BrakeBias, "brake-bias"), (InCarControl.TractionControl, "traction-control"), (InCarControl.Abs, "abs"), (InCarControl.AntiRollFront, "front-bar"), (InCarControl.AntiRollRear, "rear-bar"),
        (InCarControl.DiffPreload, "diff-preload"), (InCarControl.EngineMap, "engine-map"),
    ];

    /// <summary>One that a series with a fixed setup lets him turn.</summary>
    private static bool HasDials(PlayerSample player)
    {
        // foreach (var (dial, _) in Cockpit) if (!float.IsNaN(player.Control(dial))) return true;  // 261227-120102 CLA
        foreach (var (dial, setting) in Cockpit) if (setting == SetupLab.OpenWhenFixed && !float.IsNaN(player.Control(dial))) return true;  // 261227-120102 CLA
        return false;
    }

    /// <summary>Once for an event, as soon as he sits in the car and the game shows what it has.</summary>
    private void TellFixed(RaceState race)
    {
        const int most = 4;
        var info = race.Info;
        if (IsAtWork || race.Session.IsRace || !race.Frame.Player.Driving || race.Frame.Player.InReplay || info.PlayerCar.Path.Length == 0) return;
        if (_fixedFor == (info.EventKey, info.PlayerCar.Path, info.Track.Key)) return;
        _fixedFor = (info.EventKey, info.PlayerCar.Path, info.Track.Key);
        var (facts, count) = (Sheet("cockpit"), 0);
        foreach (var (dial, setting) in Cockpit)
            // if (count < most && !float.IsNaN(race.Frame.Player.Control(dial))) facts.Change($"dial_{++count}", setting, "");  // 261227-120102 CLA
            if (count < most && setting == SetupLab.OpenWhenFixed && !float.IsNaN(race.Frame.Player.Control(dial))) facts.Change($"dial_{++count}", setting, "");  // 261227-120102 CLA
        SayNow("fixed.today", facts, 2, InPeace);
    }
}
