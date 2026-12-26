using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Setup;

/// <summary>What the driver has to do now.</summary>
public enum TestPhase : byte
{
    /// <summary>In the garage: load a setup or change some settings.</summary>
    Load,
    Drive,
    /// <summary>Better, the same or worse? Times are kept back until it is answered.</summary>
    Ask,
    /// <summary>One more question that splits the two most likely causes.</summary>
    AskWhere,
    /// <summary>The numbers are shown. Keep it, once more, or go back?</summary>
    Choose,
    Done,
}

public static class TestPhases
{
    /// <summary>A run is driven, or he has not said yet how it felt: nobody tells him a time before.</summary>
    public static bool KeepsTimesBack(this TestPhase phase) => phase is not (TestPhase.Choose or TestPhase.Done);
}

/// <summary>A question that splits the two most likely causes of a complaint.</summary>
public sealed record EitherOr(string Question, string First, FeelingPhase FirstPhase, string Second, FeelingPhase SecondPhase)
{
    /// <summary>Null when the driver has already said where, or when there is nothing to split.</summary>
    public static EitherOr? For(Feeling complaint, FeelingPhase phase) => phase != FeelingPhase.Everywhere ? null : complaint switch
    {
        Feeling.Understeer => new("Before or after you touch the throttle?", "Before", FeelingPhase.Middle, "After", FeelingPhase.Exit),
        Feeling.Oversteer or Feeling.Snappy => new("Before or after you touch the throttle?", "Before", FeelingPhase.Entry, "After", FeelingPhase.Exit),
        Feeling.UnstableBraking or Feeling.LocksFront or Feeling.LocksRear => new("With the wheel straight, or while turning in?", "Straight", FeelingPhase.Braking, "Turning in", FeelingPhase.Entry),
        Feeling.Bouncy or Feeling.Bottoms => new("On the kerbs, or on the open road?", "Kerbs", FeelingPhase.Kerbs, "Open road", FeelingPhase.Straight),
        _ => null,
    };
}

/// <summary>What a running test shows. The answers belong to the buttons on the wheel.</summary>
/// <param name="Runs">Who was driven, is driven and will be.</param>
/// <param name="At">The run that is driven or comes next, from 0.</param>
/// <param name="Laps">That have counted in it so far.</param>
/// <param name="Wanted">Laps that must count in every run.</param>
/// <param name="Loaded">What was asked for is on the car.</param>
/// <param name="ToDo">What to change in the garage, and whether it has been done.</param>
/// <param name="Also">What else is different on the car. From then on it belongs to the test.</param>
/// <param name="Next">What the button for the next step does now, empty when it does nothing that has to be explained.</param>
/// <param name="Found">Only once the driver has said how it felt.</param>
/// <param name="LapNote">Why the last lap did not count, empty when it did.</param>
/// <param name="EndsAt">Steady seconds at which his time is over.</param>
/// <param name="Results">Of the contenders that are not asked about now.</param>
internal sealed record TestView(Contender First, IReadOnlyList<Contender> Runs, int At, TestPhase Phase, int Laps, int Wanted, bool Loaded, IReadOnlyList<(SettingChange Change, bool Done)> ToDo, IReadOnlyList<SettingChange> Also,
    string Question, IReadOnlyList<(CommandKind Command, string Text)> Answers, string Next, CommandKind Suggested, Evidence? Found, string LapNote, bool StopChanging, double EndsAt, IReadOnlyList<(Contender Who, Evidence Found)> Results)
{
    public Contender Now => Runs[At];
    /// <summary>In the first run there is nothing to compare yet, so nothing to keep back. And who only tries something goes on seeing his times.</summary>
    public bool FeelsFirst => At > 0 && !IsByFeel && Phase.KeepsTimesBack();
    /// <summary>The last lap did not count because another setup was on the car than the one that was asked for.</summary>
    public bool IsOtherSetup { get; init; }
    /// <summary>What is on the car is what he has driven in the run before.</summary>
    public bool IsUnchanged { get; init; }
    /// <summary>Laps of this run that did not count although nobody had expected that: neither on the way out or in, nor on cold tyres.</summary>
    public int Lost { get; init; }
    /// <summary>How it felt against the run before, null as long as he has not said it.</summary>
    public Feeling? Answer { get; init; }
    /// <summary>The question of <see cref="TestPhase.AskWhere"/>, null at any other time.</summary>
    public EitherOr? Either { get; init; }
    /// <summary>What the driver wants to get rid of, and where it is as far as he has said it by now.</summary>
    public Feeling Complaint { get; init; } = Feeling.Good;
    public FeelingPhase Where { get; init; } = FeelingPhase.Everywhere;
    /// <summary>What is on trial feels better than the first setup, or cures his complaint.</summary>
    public bool IsLiked { get; init; }
    /// <summary>By feel: when he likes what is on trial, one step more of the same comes next.</summary>
    public bool HasFurther => IsByFeel && At + 1 < Runs.Count && TestDrive.IsSame(Runs[At + 1], Now);
    /// <summary>What became of the complaint itself: comes and goes with Found, null when it cannot be measured or when there is none.</summary>
    public Evidence? Felt { get; init; }
    /// <summary>See <see cref="Route.ByFeel"/>.</summary>
    public bool IsByFeel { get; init; }
    /// <summary>One more for every run that is asked for, also in the place of one that was left out.</summary>
    public int Number { get; init; }
    /// <summary>What was tried last is what he goes on with.</summary>
    public bool IsLastKept { get; init; }
}

/// <summary>What a test needs from the lab.</summary>
internal interface ITestBench
{
    /// <summary>Steady seconds.</summary>
    double Clock { get; }
    /// <summary>Seconds of a normal lap, as far as it is known by now.</summary>
    double LapSeconds { get; }
    /// <summary>The game has shown what is on the car.</summary>
    bool ShowsSetups { get; }
    /// <summary>What is on the car. As long as the game does not show it: the one that was asked for, because the driver says so.</summary>
    ShelfSetup OnCar(Contender asked);
    Evidence Compare(ShelfSetup first, ShelfSetup second);
    /// <summary>The same for the complaint itself, null when it cannot be measured. It is known many laps before the lap time is.</summary>
    Evidence? Compare(ShelfSetup first, ShelfSetup second, Feeling complaint, FeelingPhase phase);
    /// <summary>How bad a complaint is in the runs with a setup, as far as it can be measured. NaN when it cannot.</summary>
    float SizeOf(Feeling complaint, FeelingPhase phase, ShelfSetup setup);
    /// <summary>The same change on another setup, null when it is at its end there.</summary>
    Contender? OnTopOf(Contender change, SetupSheet setup);
    /// <summary>What has just helped, one step more. Null when it is at its end, or when nobody knows whether it is.</summary>
    Contender? Further(Contender change, SetupSheet setup);
    /// <summary>The driver has said something with a button, before any number was shown.</summary>
    void Note(Feeling feeling, FeelingPhase phase);
    /// <summary>By feel it was no better, or he does not want it.</summary>
    void Refuse(Contender change, Feeling complaint);
    /// <summary>The numbers for his answer are there.</summary>
    /// <param name="found">The run he judged against the one before.</param>
    void Check(Feeling answer, FeelingPhase phase, Evidence found);
}

/// <summary>
/// Leads through a test evening, from the first run to the last answer. It follows what really happens: a setup that is not
/// quite the one that was asked for, lost laps, an answer that never comes. After something new the first setup is always
/// driven again, whatever he presses, unless he keeps the new one or refuses the way back. Belongs to the worker.
/// </summary>
internal sealed class TestDrive
{
    /// <summary>Why a lap does not count when that is no news to him.</summary>
    internal const string OutLap = "out lap", InLap = "in lap", ColdLap = "first lap on fresh tyres";
    private const int Useless = 3;
    /// <summary>Seconds. Nobody has read a new question sooner: such a press was meant for the one before, or the button was hit twice.</summary>
    private const double TooSoon = 1;
    /// <summary>Share of the evening, and seconds at most, that a comparison may end later than he has said: the plan is full to the brim, and he reads, thinks and talks as well.</summary>
    private const double Slack = 0.15, MostSlack = 480;
    private readonly ITestBench _bench;
    private readonly Feeling _complaint;
    private readonly double _endsAt, _slack;
    private readonly int _wanted;
    private readonly bool _isByFeel;
    /// <summary>What was really on the car when a contender was driven.</summary>
    private readonly Dictionary<Contender, ShelfSetup> _driven = [];
    private readonly List<(Contender Who, Evidence Found)> _results = [];
    private readonly HashSet<Contender> _noHelp = [];
    /// <summary>Above zero: he has felt it better than the first setup more often than worse.</summary>
    private readonly Dictionary<Contender, int> _liked = [];
    /// <summary>Who was driven, the present one last.</summary>
    private readonly List<Contender> _runs = [];
    /// <summary>Who still gets a turn. After each of them the first setup is driven again.</summary>
    private List<Contender> _turns;
    /// <summary>Something new was driven, and the first setup not since then.</summary>
    private bool _isAway;
    /// <summary>What was different from the wanted setup when this run began: done things stay on the list with a tick.</summary>
    private IReadOnlyList<SettingChange> _toDo = [];
    private Contender _first;
    private int _laps, _lost, _number;
    /// <summary>Of the laps in this run that may count.</summary>
    private readonly List<float> _times = [];
    /// <summary>He has left the pits since this run was asked for, or has said that the setup is on the car.</summary>
    private bool _wentOut, _saysLoaded;
    private TestPhase _phase;
    private double _phaseSince;
    private FeelingPhase _where;
    private Feeling? _answer;
    private Evidence? _found, _felt;
    private string _lapNote = "";
    private bool _isOtherSetup;

    /// <param name="complaint">What the driver wants to get rid of, <see cref="Feeling.Good"/> when nothing bothers him.</param>
    public TestDrive(ITestBench bench, Route route, int minutes, Feeling complaint = Feeling.Good, FeelingPhase where = FeelingPhase.Everywhere)
    {
        (_bench, _first, _turns, _wanted, _complaint, _where) = (bench, route.First, [.. route.Turns], route.Laps, complaint, where);
        (_endsAt, _slack, _isByFeel) = (bench.Clock + (minutes * 60), Math.Min(MostSlack, Slack * minutes * 60), route.ByFeel);
        Begin(_first);
        if (!_isByFeel) return;
        _driven[_first] = bench.OnCar(_first);
        GoOn();
    }

    /// <summary>Three changes against the same complaint, and none took a third of it away: the car is not the cause.</summary>
    public bool StopChanging => _noHelp.Count >= Useless;

    public TestPhase Phase => _phase;
    public bool IsDone => _phase == TestPhase.Done;

    /// <summary>What shall be driven now.</summary>
    public Contender Now => _runs[^1];
    /// <summary>What shall be on the car: what is driven now, and in the end what he keeps.</summary>
    private Contender Goal => IsDone ? _first : Now;

    private Contender? Before => _runs.Count > 1 ? _runs[^2] : null;
    /// <summary>The setup that is on trial: the one driven now, or the one before when this is the way back.</summary>
    private Contender? OnTrial => Now != _first ? Now : Before != _first ? Before : null;

    // ---- what happens ----

    /// <summary>Another setup is on the car, or the same one again.</summary>
    public void SetupChanged()
    {
        if (_phase == TestPhase.Load && IsLoaded())
        {
            (_lapNote, _isOtherSetup) = ("", false);
            To(TestPhase.Drive);
        }
        else if (_phase == TestPhase.Drive && _laps == 0 && !_saysLoaded && !IsLoaded()) To(TestPhase.Load);
        // He has turned something that is not on the list. Where the whole setup has to be right it comes on it.
        if (_phase == TestPhase.Load && MustBeWhole) _toDo = [.. _toDo, .. Wanted(_bench.OnCar(Now).Sheet).Where(change => _toDo.All(known => known.Path != change.Path))];
    }

    /// <summary>A lap was driven to the end.</summary>
    /// <param name="why">Why it does not count, empty when it does.</param>
    /// <param name="isOut">It began in the pits.</param>
    /// <param name="time">Seconds. Of two laps a messed-up first one is only known after the second.</param>
    public void Lap(string why, bool isOut, float time = float.NaN)
    {
        // He has loaded the next setup and driven on without an answer.
        while (_phase is TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose && _bench.ShowsSetups && _driven[Now].Print != _bench.OnCar(Now).Print) Answer(CommandKind.NextTestStep);
        if (_phase is not (TestPhase.Load or TestPhase.Drive)) return;
        _wentOut |= isOut;
        var onCar = _bench.OnCar(Now);
        var isOld = Before is { } before && before != Now && _driven.TryGetValue(before, out var last) && last.Print == onCar.Print;
        // Laps from earlier this evening can only be compared with laps on the very same setup, and an evening begins with the right one. Of a
        // new change it is what he really drives that gets tested.
        var isWayBack = _runs.IndexOf(Now) < _runs.Count - 1;
        var isOther = _bench.ShowsSetups && (isWayBack ? SetupShelf.Alike(onCar.Sheet, SheetOf(Now)) < 1 : _runs.Count == 1 && _phase == TestPhase.Load);
        // Who has gone back to another setup of this evening has decided by himself which one he trusts: from now on that is the one to beat.
        if (isWayBack && isOther && !isOld && _driven.FirstOrDefault(known => known.Value.Print == onCar.Print).Key is { } trusted)
        {
            BuildOn(trusted);
            (_runs[^1], isOther) = (_first, false);
        }
        if (isOld || isOther)
        {
            // Rolling out the last run is fine, going out again like that is not.
            if (_wentOut) (_lapNote, _isOtherSetup) = (isOld ? "still the setup from before" : "another setup is on the car", true);
            return;
        }
        if (_phase == TestPhase.Load) To(TestPhase.Drive);
        // He has turned something in the middle of the run: that is another setup, and it needs laps of its own.
        if (_laps > 0 && _driven[Now].Print != onCar.Print)
        {
            _laps = 0;
            _times.Clear();
        }
        _driven[Now] = onCar;
        // For what he feels every whole lap is good enough: on cold tyres, behind another car, with a mistake.
        if (_isByFeel && why is not (OutLap or InLap)) why = "";
        (_lapNote, _isOtherSetup) = (why, false);
        if (why.Length == 0)
        {
            _times.Add(time);
            var usual = Judge.UsualOf(_times);
            var counted = _isByFeel ? _times.Count : _times.Count(lap => !(lap >= usual * 1.03f));
            if (counted <= _laps) _lost++;
            _laps = counted;
            if (_laps >= _wanted) EndRun();
        }
        else if (why is not (OutLap or InLap or ColdLap)) _lost++;
    }

    /// <summary>A button on the wheel or on the page. True when the test has taken care of it.</summary>
    public bool Press(CommandKind command) => _bench.Clock - _phaseSince < TooSoon || Answer(command);

    /// <summary>He has said how it feels, in his own words. That answers an open question, but it never decides what happens next.</summary>
    public void Say(Feeling feeling, FeelingPhase phase)
    {
        if (_phase == TestPhase.AskWhere && phase != FeelingPhase.Everywhere)
        {
            _where = phase;
            Show();
        }
        else if (feeling is Feeling.Better or Feeling.Same or Feeling.Worse && OnTrial is not null && (_phase == TestPhase.Ask || (_phase == TestPhase.Drive && (_laps > 0 || _isByFeel))))
        {
            _answer = feeling;
            // Nobody has to drive another lap with something that he has judged already.
            if (_isByFeel) _driven.TryAdd(Now, _bench.OnCar(Now));
            if (_phase == TestPhase.Ask || _isByFeel) AskOrShow();
        }
    }

    /// <summary>By feel: he is content with the car as it is now, and wants to try nothing more.</summary>
    public void Finish()
    {
        if (!_isByFeel || IsDone) return;
        _turns = [];
        if (_phase is TestPhase.Load || !_driven.ContainsKey(Now))
        {
            Skip();
            return;
        }
        BuildOn(Now);
        GoOn();
    }

    /// <summary>He does not want what comes next: neither a change that he shall make, nor the way back.</summary>
    public void LeaveOut()
    {
        if (_phase is not (TestPhase.Load or TestPhase.Drive) || _runs.Count == 1) return;
        if (_isByFeel) _bench.Refuse(Now, _complaint);
        Skip();
    }

    private bool Answer(CommandKind command)
    {
        var isAnswer = command is CommandKind.BetterThanBefore or CommandKind.SameAsBefore or CommandKind.WorseThanBefore;
        if (!isAnswer && command != CommandKind.NextTestStep) return false;
        switch (_phase)
        {
            case TestPhase.Load when !isAnswer:
                _saysLoaded = true;
                To(TestPhase.Drive);
                break;
            case TestPhase.Drive when isAnswer && _laps > 0 && OnTrial is not null: Hear(command); break;
            case TestPhase.Drive when !isAnswer && _laps > 0: EndRun(); break;
            case TestPhase.Drive when !isAnswer && _runs.Count > 1: Skip(); break;
            case TestPhase.Ask:
                if (isAnswer) Hear(command);
                AskOrShow();
                break;
            case TestPhase.AskWhere:
                if (isAnswer && command != CommandKind.SameAsBefore) SayWhere(command == CommandKind.BetterThanBefore);
                Show();
                break;
            case TestPhase.Choose: Choose(isAnswer ? command : Suggested); break;
            default: return false;
        }
        return true;
    }

    private void To(TestPhase phase) => (_phase, _phaseSince) = (phase, _bench.Clock);

    private void Hear(CommandKind command)
    {
        _answer = command switch { CommandKind.BetterThanBefore => Feeling.Better, CommandKind.WorseThanBefore => Feeling.Worse, _ => Feeling.Same };
        _bench.Note(_answer.Value, _where);
    }

    private void SayWhere(bool first)
    {
        var question = EitherOr.For(_complaint, _where)!;
        _where = first ? question.FirstPhase : question.SecondPhase;
        _bench.Note(_complaint, _where);
    }

    /// <summary>The laps are driven. After the first run there is nothing to compare with yet.</summary>
    private void EndRun()
    {
        _isAway = !_isByFeel && Now != _first;
        if (OnTrial is null) GoOn();
        else if (_answer is null) To(TestPhase.Ask);
        else AskOrShow();
    }

    private void AskOrShow()
    {
        if (!_isByFeel && Now != _first && EitherOr.For(_complaint, _where) is not null) To(TestPhase.AskWhere);
        else Show();
    }

    private void Show()
    {
        var trial = OnTrial!;
        _found = _driven.TryGetValue(_first, out var first) ? _bench.Compare(first, _driven[trial]) : Evidence.Nothing;
        _felt = first is null ? null : _bench.Compare(first, _driven[trial], _complaint, _where);
        _results.RemoveAll(result => result.Who == trial);
        _results.Add((trial, _found));
        if (_answer is { } answer)
        {
            _bench.Check(answer, _where, Now == trial ? _found : _found with { Gain = -_found.Gain });
            // On the way back it is the first setup that feels better or worse.
            _liked[trial] = _liked.GetValueOrDefault(trial) + (answer == Feeling.Same ? 0 : answer == Feeling.Better == (Now == trial) ? 1 : -1);
        }
        if (Now == trial && first is not null) SeeWhetherItHelped(trial, first);
        // What has helped by feel goes one step further before anything else is tried.
        if (_isByFeel && _answer == Feeling.Better && trial.SettingId.Length > 0 && _bench.Further(trial, _driven[trial].Sheet) is { } further) _turns.Insert(0, further);
        To(TestPhase.Choose);
        // What he does not feel to be better goes, and the next one comes.
        if (_isByFeel && _answer != Feeling.Better) Choose(CommandKind.WorseThanBefore);
    }

    private void SeeWhetherItHelped(Contender trial, ShelfSetup first)
    {
        if (_complaint == Feeling.Good || trial.Changes.Count == 0) return;
        var (before, after) = (_bench.SizeOf(_complaint, _where, first), _bench.SizeOf(_complaint, _where, _driven[trial]));
        var helped = _isByFeel || float.IsNaN(before) || float.IsNaN(after) || before <= 0 ? _answer == Feeling.Better : after <= before * 2 / 3;
        if (helped) _noHelp.Clear();
        // One step more of what has helped was one too many: that is no sign that it is not the car.
        else if (!_results.Exists(result => result.Who != trial && IsSame(result.Who, trial))) _noHelp.Add(trial);
    }

    /// <summary>One is the other one step further, by feel.</summary>
    internal static bool IsSame(Contender one, Contender other) => one.SettingId.Length > 0 && (one.SettingId, one.Up) == (other.SettingId, other.Up);

    // ---- keep it, once more, or go back ----

    private CommandKind Suggested
    {
        get
        {
            const CommandKind keep = CommandKind.BetterThanBefore, repeat = CommandKind.SameAsBefore, back = CommandKind.WorseThanBefore;
            if (_isByFeel) return keep;
            if (Now != _first || StopChanging) return back;
            return _found?.Verdict switch
            {
                Verdict.ProvenBetter => keep,
                Verdict.ProvenWorse => back,
                // The clock does not tell them apart, so what he feels decides.
                Verdict.NoRealDifference => IsLiked ? keep : back,
                _ when HasNextTurn(OnTrial) => repeat,
                Verdict.LikelyBetter or Verdict.LeaningBetter => keep,
                Verdict.LikelyWorse or Verdict.LeaningWorse => back,
                _ => IsLiked ? keep : back,
            };
        }
    }

    /// <summary>It feels better, or what bothered him has become less.</summary>
    private bool IsLiked => (OnTrial is { } trial && _liked.GetValueOrDefault(trial) > 0) || _felt?.Verdict is Verdict.LikelyBetter or Verdict.ProvenBetter;

    private bool HasNextTurn(Contender? who) => _turns.Count > 0 && _turns[0] == who;

    private void Choose(CommandKind choice)
    {
        var trial = OnTrial!;
        if (choice == CommandKind.SameAsBefore && _isByFeel)
        {
            Finish();
            return;
        }
        if (choice == CommandKind.SameAsBefore)
        {
            // From the way back it may have been its turn anyway.
            if (Now == _first && HasNextTurn(trial)) _turns.RemoveAt(0);
            Begin(trial);
            return;
        }
        if (choice == CommandKind.BetterThanBefore) BuildOn(trial);
        else if (_isByFeel)
        {
            _bench.Refuse(trial, _complaint);
            _turns.RemoveAll(who => IsSame(who, trial));
        }
        // From something new the way back comes first; from the way back this one is finished with.
        else if (Now == _first) _turns.RemoveAll(who => who == trial);
        GoOn();
    }

    /// <summary>This one is what everything is compared with from now on, and the changes that are still to come are made on top of it.</summary>
    private void BuildOn(Contender better)
    {
        var setup = _driven[better];
        // He may not have saved the change under a name of its own.
        var name = better.Changes.Count == 0 ? better.Name : _driven.TryGetValue(_first, out var was) && was.Name == setup.Name ? $"{_first.Name}, {SettingNames.InSentence(better.Name).Replace(":", "", StringComparison.Ordinal)}" : setup.Name;
        _first = new Contender(name, setup.Sheet, [], better.Feel);
        _driven[_first] = setup;
        _isAway = false;
        var onTop = _turns.Distinct().ToDictionary(who => who, who => who.SettingId.Length > 0 ? _bench.OnTopOf(who, setup.Sheet) : who);
        _turns = [.. _turns.Where(who => who != better).Select(who => onTop[who]).OfType<Contender>()];
    }

    /// <summary>He does not want to drive this one, now or later.</summary>
    private void Skip()
    {
        if (Now == _first) _isAway = false;
        else _turns.RemoveAll(who => who == Now);
        _runs.RemoveAt(_runs.Count - 1);
        GoOn();
    }

    /// <summary>On to the next run: back to the first setup when something new was driven, else whoever has the next turn.</summary>
    private void GoOn()
    {
        // Nothing helps: the way back only has to go on the car, laps with it would tell nothing new.
        if (StopChanging) (_isAway, _turns) = (false, []);
        // What there is no time for goes, the last ones first. One comparison is always begun: without it the evening would have been for nothing.
        var (back, least) = (_isAway ? 1 : 0, _isAway || _results.Count > 0 ? 0 : 1);
        while (_turns.Count > least && (back + (2 * _turns.Count)) * TestPlanner.RunSeconds(_bench.LapSeconds, _wanted) > _endsAt + _slack - _bench.Clock) _turns.RemoveAt(_turns.Count - 1);
        if (_isAway) Begin(_first);
        else if (_turns.Count > 0)
        {
            var next = _turns[0];
            _turns.RemoveAt(0);
            Begin(next);
        }
        else
        {
            To(TestPhase.Done);
            // The last run was the way back. What he keeps has to go on the car again.
            _toDo = _bench.ShowsSetups ? Wanted(_bench.OnCar(Now).Sheet) : [];
        }
    }

    private void Begin(Contender who)
    {
        _runs.Add(who);
        _number++;
        _times.Clear();
        (_laps, _lost, _answer, _found, _lapNote, _isOtherSetup, _wentOut, _saysLoaded) = (0, 0, null, null, "", false, false, false);
        _toDo = _bench.ShowsSetups ? Wanted(_bench.OnCar(who).Sheet) : Route.ToDo(who, Before, _first);
        To(IsLoaded() ? TestPhase.Drive : TestPhase.Load);
    }

    // ---- what is on the car ----

    /// <summary>The way from what is on the car to what shall be there: the change itself, what belongs to it, everything else, and the fuel of the first setup.</summary>
    private List<SettingChange> Wanted(SetupSheet onCar)
    {
        var way = SetupDifference.Between(onCar, SheetOf(Goal), null).Where(SetupDifference.IsSetting).ToList();
        // What has no exact number ("until the ride height shows 40.2 mm") is in the recipe only, and its words are better than ours.
        foreach (var asked in Goal.Changes)
        {
            var at = way.FindIndex(change => change.Path == asked.Path);
            if (at >= 0) way[at] = asked with { From = way[at].From };
            else if (!IsExact(asked) && !_driven.ContainsKey(Goal)) way.Add(asked);
        }
        List<string> asks = [.. Goal.Changes.Select(change => change.Path)];
        way = [.. way.OrderBy(change => asks.IndexOf(change.Path) is >= 0 and var at ? at : asks.Count)];
        if (!IsDone && Route.SameFuel(Goal.Sheet, SheetOf(_first)) is { } fuel) way.Add(fuel);
        return way;
    }

    private SetupSheet SheetOf(Contender who) => _driven.TryGetValue(who, out var driven) ? driven.Sheet : who.Sheet;

    private static bool IsExact(SettingChange change) => change.Until.Height.Length == 0 && !char.IsAsciiLetterLower(change.To.FirstOrDefault());

    /// <summary>A complete setup, and one that was driven before, must be on the car as it is. A new change only has to be made.</summary>
    private bool MustBeWhole => Goal.Changes.Count == 0 || _driven.ContainsKey(Goal);

    private bool IsLoaded()
    {
        if (!_bench.ShowsSetups) return false;
        var onCar = _bench.OnCar(Goal).Sheet;
        return MustBeWhole ? SetupShelf.Alike(onCar, SheetOf(Goal)) == 1 && _toDo.Where(change => change.SettingId == SetupDifference.Fuel).All(change => IsMade(change, onCar)) : _toDo.All(change => IsMade(change, onCar));
    }

    /// <summary>The change was made: exactly, or in any way where no exact number could be asked for.</summary>
    private bool IsMade(SettingChange change, SetupSheet onCar)
    {
        var now = SetupReader.Read(onCar);
        if (change.SettingId == SetupDifference.Fuel) return Route.SameFuel(onCar, SheetOf(_first)) is null;
        if (change.Until is { Height.Length: > 0 } until) return now.All.FirstOrDefault(line => line.Meaning.Id == until.Height) is { } height && MathF.Abs(height.Number - until.Number) <= 0.3f * SetupReader.PerMillimetre(height.Unit);
        var wanted = SetupReader.Read(SheetOf(Goal));
        return IsExact(change) ? SetupReader.Same(wanted[change.Path], now[change.Path], SetupReader.SameFuel(wanted, now)) : now[change.Path] is { } line && line.Text != change.From;
    }

    public TestView View()
    {
        var onCar = _bench.ShowsSetups && _phase is TestPhase.Load or TestPhase.Drive or TestPhase.Done ? _bench.OnCar(Now) : null;
        IReadOnlyList<SettingChange> also = onCar is null || Now.Changes.Count == 0 || _driven.ContainsKey(Now) || onCar.Print == _driven.GetValueOrDefault(_first)?.Print ? []
            : [.. SetupDifference.Between(Now.Sheet, onCar.Sheet, null).Where(change => SetupDifference.IsSetting(change) && !Now.Changes.Any(asked => asked.SettingId == change.SettingId))];
        var where = EitherOr.For(_complaint, _where);
        var (question, answers) = _phase switch
        {
            TestPhase.Ask => ("Better, the same or worse than the run before?", new[] { (CommandKind.BetterThanBefore, "Better"), (CommandKind.SameAsBefore, "The same"), (CommandKind.WorseThanBefore, "Worse") }),
            TestPhase.AskWhere => (where!.Question, [(CommandKind.BetterThanBefore, where.First), (CommandKind.WorseThanBefore, where.Second)]),
            TestPhase.Choose when _isByFeel => ($"It stays. {(_turns is [var turn, ..] && IsSame(turn, Now) ? "One more step of it" : "One more thing")}, or is it good now?", [(CommandKind.BetterThanBefore, "One more"), (CommandKind.SameAsBefore, "Good now"), (CommandKind.WorseThanBefore, "Take it off")]),
            // On the way back the old one is on the car: "keep it" could mean either of them.
            TestPhase.Choose when Now == _first => ("The new version, once more, or as it is now?", [(CommandKind.BetterThanBefore, "The new version"), (CommandKind.SameAsBefore, "Once more"), (CommandKind.WorseThanBefore, "As it is now")]),
            TestPhase.Choose => ("Keep it, once more, or back to the setup from before?", [(CommandKind.BetterThanBefore, "Keep it"), (CommandKind.SameAsBefore, "Once more"), (CommandKind.WorseThanBefore, "Go back")]),
            _ => ("", []),
        };
        var next = _phase switch
        {
            TestPhase.Load => "It is on the car",
            TestPhase.Drive when _laps > 0 => "Enough laps",
            TestPhase.Drive when _runs.Count > 1 => "Leave this one out",
            TestPhase.Ask or TestPhase.AskWhere => "I cannot tell",
            _ => "",
        };
        IReadOnlyList<Contender> runs = IsDone ? [.. _runs] : _isByFeel ? [.. _runs, .. _turns] : [.. _runs, .. Now != _first ? new[] { _first } : [], .. Route.ThereAndBack(_turns, _first)];
        var isOnCar = IsDone && !_bench.ShowsSetups ? PrintOf(Now) == PrintOf(_first) : onCar is not null && IsLoaded();
        return new TestView(_first, runs, _runs.Count - 1, _phase, _laps, _wanted, isOnCar, _phase is TestPhase.Load or TestPhase.Done ? [.. _toDo.Select(change => (change, onCar is not null && IsMade(change, onCar.Sheet)))] : [], also, question, answers, next,
            _phase == TestPhase.Choose ? Suggested : CommandKind.NextTestStep, _phase == TestPhase.Choose ? _found : null, _lapNote, StopChanging, _endsAt, _phase is TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose ? [.. _results.Where(result => result.Who != OnTrial)] : [.. _results])
        {
            IsByFeel = _isByFeel, Number = _number, IsOtherSetup = _isOtherSetup, IsUnchanged = onCar is not null && Before is { } before && before != Now && _driven.GetValueOrDefault(before)?.Print == onCar.Print, Lost = _lost, Answer = _answer,
            Either = _phase == TestPhase.AskWhere ? where : null, Felt = _phase == TestPhase.Choose ? _felt : null, Complaint = _complaint, Where = _where, IsLiked = IsLiked,
            IsLastKept = _results is [.., var last] && PrintOf(last.Who) == PrintOf(_first),
        };
    }

    /// <summary>Of what was really on the car, null when it was never driven.</summary>
    private long? PrintOf(Contender who) => _driven.GetValueOrDefault(who)?.Print;
}
