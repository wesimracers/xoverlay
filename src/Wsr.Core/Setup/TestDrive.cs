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

/// <summary>A question that splits the two most likely causes of a complaint.</summary>
internal sealed record EitherOr(string Question, string First, FeelingPhase FirstPhase, string Second, FeelingPhase SecondPhase)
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
/// <param name="At">The run that is driven or comes next, from 0.</param>
/// <param name="Loaded">What was asked for is on the car.</param>
/// <param name="ToDo">What to change in the garage, and whether it has been done.</param>
/// <param name="Also">What else is different on the car. From then on it belongs to the test.</param>
/// <param name="Next">What the button for the next step does now, empty when it does nothing that has to be explained.</param>
/// <param name="LapNote">Why the last lap did not count, empty when it did.</param>
/// <param name="Found">Only once the driver has said how it felt.</param>
/// <param name="Results">Of the contenders that are finished with.</param>
internal sealed record TestView(Contender First, IReadOnlyList<PlannedRun> Runs, int At, TestPhase Phase, int Laps, bool Loaded, IReadOnlyList<(SettingChange Change, bool Done)> ToDo, IReadOnlyList<SettingChange> Also, string Question,
    IReadOnlyList<(CommandKind Command, string Text)> Answers, string Next, CommandKind Suggested, Evidence? Found, string LapNote, bool StopChanging, double SecondsLeft, IReadOnlyList<(Contender Who, Evidence Found)> Results)
{
    public Contender Now => Runs[Math.Min(At, Runs.Count - 1)].Who;
}

/// <summary>What a test needs from the lab.</summary>
internal interface ITestBench
{
    /// <summary>Steady seconds.</summary>
    double Clock { get; }
    /// <summary>Seconds of a normal lap, as far as it is known by now.</summary>
    double LapSeconds { get; }
    /// <summary>What is on the car, null while nobody knows. For a game that does not show its setups: a stand-in with the name of the one that was asked for.</summary>
    ShelfSetup? OnCar(Contender asked);
    bool ShowsSetups { get; }
    Evidence Compare(ShelfSetup first, ShelfSetup second);
    /// <summary>How bad a complaint is in the runs with a setup, as far as it can be measured. NaN when it cannot.</summary>
    float SizeOf(Feeling complaint, FeelingPhase phase, ShelfSetup setup);
    /// <summary>The same change on another setup, null when it is at its end there.</summary>
    Contender? OnTopOf(Contender change, SetupSheet setup);
    /// <summary>The driver has said something, before any number was shown.</summary>
    void Note(Feeling feeling, FeelingPhase phase);
    /// <summary>The numbers for his answer are there.</summary>
    /// <param name="found">The run he judged against the one before.</param>
    void Check(Feeling answer, FeelingPhase phase, Evidence found);
}

/// <summary>
/// Leads through a test evening, from the first run to the last answer. It follows what really happens: a setup that is not
/// quite the one that was asked for, lost laps, an answer that never comes. Belongs to the worker.
/// </summary>
internal sealed class TestDrive
{
    private const int Useless = 3;
    private readonly ITestBench _bench;
    private readonly Feeling _complaint;
    private readonly double _endsAt;
    /// <summary>What was really on the car when a contender was driven.</summary>
    private readonly Dictionary<Contender, ShelfSetup> _driven = [];
    private readonly List<(Contender Who, Evidence Found)> _results = [];
    private readonly HashSet<Contender> _noHelp = [];
    /// <summary>What was different from the wanted setup when this run began: done things stay on the list with a tick.</summary>
    private IReadOnlyList<SettingChange> _toDo = [];
    private Contender _first;
    private List<PlannedRun> _runs;
    private int _at, _laps;
    /// <summary>He has left the pits since this run was asked for.</summary>
    private bool _wentOut;
    private TestPhase _phase;
    private FeelingPhase _where;
    private Feeling? _answer;
    private Evidence? _found;
    private string _lapNote = "";

    /// <param name="complaint">What the driver wants to get rid of, <see cref="Feeling.Good"/> when nothing bothers him.</param>
    public TestDrive(ITestBench bench, Route route, int minutes, Feeling complaint = Feeling.Good, FeelingPhase where = FeelingPhase.Everywhere)
    {
        (_bench, _first, _runs, _complaint, _where) = (bench, route.First, [.. route.Runs], complaint, where);
        _endsAt = bench.Clock + (minutes * 60);
        Begin();
    }

    /// <summary>Three changes against the same complaint, and none took a third of it away: the car is not the cause.</summary>
    public bool StopChanging => _noHelp.Count >= Useless;

    public bool IsDone => _phase == TestPhase.Done;

    /// <summary>What shall be driven now.</summary>
    public Contender Asked => Now;

    private Contender Now => _runs[_at].Who;
    /// <summary>The setup that is on trial: the one driven now, or the one before when this is the way back.</summary>
    private Contender? OnTrial => Now != _first ? Now : _at > 0 && _runs[_at - 1].Who != _first ? _runs[_at - 1].Who : null;
    private double SecondsLeft => _endsAt - _bench.Clock;

    // ---- what happens ----

    /// <summary>Another setup is on the car, or the same one again.</summary>
    public void SetupChanged()
    {
        if (_phase == TestPhase.Load && IsLoaded()) _phase = TestPhase.Drive;
        else if (_phase == TestPhase.Drive && _laps == 0 && !IsLoaded()) _phase = TestPhase.Load;
    }

    /// <summary>A lap was driven to the end.</summary>
    /// <param name="why">Why it does not count, empty when it does.</param>
    /// <param name="isOut">It began in the pits.</param>
    public void Lap(string why, bool isOut)
    {
        // He has loaded the next setup and driven on without an answer.
        if (_phase is TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose && _bench.ShowsSetups && _bench.OnCar(Now) is { } other && _driven.TryGetValue(Now, out var last) && other.Print != last.Print)
            while (_phase is TestPhase.Ask or TestPhase.AskWhere or TestPhase.Choose) Press(CommandKind.NextTestStep);
        if (_phase is not (TestPhase.Load or TestPhase.Drive)) return;
        _wentOut |= isOut;
        if (_bench.OnCar(Now) is not { } onCar)
        {
            _lapNote = "the game has not shown the setup yet";
            return;
        }
        if (_phase == TestPhase.Load)
        {
            var before = _at > 0 ? _driven.GetValueOrDefault(_runs[_at - 1].Who) : null;
            if (_bench.ShowsSetups && (before is null || onCar.Print == before.Print))
            {
                // Rolling out the last run is fine, going out again like that is not.
                if (_wentOut) _lapNote = _at == 0 ? "another setup is on the car" : "still the setup from before";
                return;
            }
            // Not exactly what was asked for, but it is what he drives: that is what gets tested.
            _phase = TestPhase.Drive;
        }
        _driven[Now] = onCar;
        _lapNote = why;
        if (why.Length == 0 && ++_laps >= _runs[_at].Laps) EndRun();
    }

    /// <summary>True when the test has taken care of it.</summary>
    public bool Press(CommandKind command)
    {
        var isAnswer = command is CommandKind.BetterThanBefore or CommandKind.SameAsBefore or CommandKind.WorseThanBefore;
        if (!isAnswer && command != CommandKind.NextTestStep) return false;
        switch (_phase)
        {
            case TestPhase.Load when !isAnswer: _phase = TestPhase.Drive; break;
            case TestPhase.Drive when isAnswer && OnTrial is not null: Hear(command); break;
            case TestPhase.Drive when !isAnswer && _laps > 0: EndRun(); break;
            case TestPhase.Drive when !isAnswer && _at > 0: Skip(); break;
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

    /// <summary>He does not want to drive this one, now or later. Nothing new was driven, so there is no way back either.</summary>
    private void Skip()
    {
        var runs = Now == _first ? _runs : Without(Now);
        if (Now != _first && _at + 1 < runs.Count && runs[_at + 1].Who == _first) runs.RemoveAt(_at + 1);
        runs.RemoveAt(_at--);
        GoOn(runs);
    }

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
        if (OnTrial is null) GoOn(_runs);
        else if (_answer is null) _phase = TestPhase.Ask;
        else AskOrShow();
    }

    private void AskOrShow()
    {
        if (Now != _first && EitherOr.For(_complaint, _where) is not null) _phase = TestPhase.AskWhere;
        else Show();
    }

    private void Show()
    {
        var trial = OnTrial!;
        _found = _driven.TryGetValue(_first, out var first) && _driven.TryGetValue(trial, out var second) ? _bench.Compare(first, second) : Evidence.Nothing(Measure.LapTime);
        _results.RemoveAll(result => result.Who == trial);
        _results.Add((trial, _found));
        if (_answer is { } answer) _bench.Check(answer, _where, Now == trial ? _found : _found with { Gain = -_found.Gain });
        if (Now == trial && first is not null) SeeWhetherItHelped(trial, first);
        _phase = TestPhase.Choose;
    }

    private void SeeWhetherItHelped(Contender trial, ShelfSetup first)
    {
        if (_complaint == Feeling.Good || trial.Changes.Count == 0) return;
        var (before, after) = (_bench.SizeOf(_complaint, _where, first), _bench.SizeOf(_complaint, _where, _driven[trial]));
        var helped = float.IsNaN(before) || float.IsNaN(after) || before <= 0 ? _answer == Feeling.Better : after <= before * 2 / 3;
        if (helped) _noHelp.Clear();
        else _noHelp.Add(trial);
    }

    // ---- keep it, once more, or go back ----

    private CommandKind Suggested
    {
        get
        {
            const CommandKind keep = CommandKind.BetterThanBefore, repeat = CommandKind.SameAsBefore, back = CommandKind.WorseThanBefore;
            if (Now != _first || StopChanging) return back;
            return _found?.Verdict switch
            {
                Verdict.ProvenBetter => keep,
                Verdict.ProvenWorse or Verdict.NoRealDifference => back,
                _ when _at + 1 < _runs.Count && _runs[_at + 1].Who == OnTrial => repeat,
                Verdict.LikelyBetter or Verdict.LeaningBetter => keep,
                _ => back,
            };
        }
    }

    private void Choose(CommandKind choice)
    {
        var trial = OnTrial!;
        if (choice == CommandKind.BetterThanBefore) GoOn(BuildOn(trial));
        else if (choice == CommandKind.SameAsBefore)
        {
            var isNext = _at + 1 < _runs.Count && _runs[_at + 1].Who == trial;
            var laps = _runs[_at].Laps;
            GoOn(isNext ? _runs : [.. _runs.Take(_at + 1), new PlannedRun(trial, laps), .. Now == _first ? new[] { new PlannedRun(_first, laps) } : [], .. _runs.Skip(_at + 1)]);
        }
        // From something new the way back is always driven; from the way back this one is finished with.
        else GoOn(Now == _first ? Without(trial) : _runs);
    }

    /// <summary>What comes later, without this contender and its ways back.</summary>
    private List<PlannedRun> Without(Contender? who)
    {
        var ahead = _runs.Skip(_at + 1).ToList();
        for (var i = ahead.Count - 1; i >= 0; i--)
        {
            if (ahead[i].Who != who) continue;
            ahead.RemoveAt(i);
            if (i < ahead.Count) ahead.RemoveAt(i);
        }
        return [.. _runs.Take(_at + 1), .. ahead];
    }

    /// <summary>The contender is what everything is compared with from now on, and the changes that are still to come are made on top of it.</summary>
    private List<PlannedRun> BuildOn(Contender better)
    {
        var (old, setup) = (_first, _driven[better]);
        var ahead = Without(better).Skip(_at + 1).SkipWhile(run => Now != old && run.Who == old).ToList();
        // He may not have saved the change under a name of its own.
        var name = better.Changes.Count == 0 ? better.Name : _driven.TryGetValue(old, out var was) && was.Name == setup.Name ? $"{old.Name}, {SettingNames.InSentence(better.Name).Replace(":", "", StringComparison.Ordinal)}" : setup.Name;
        _first = new Contender(name, setup.Sheet, [], better.Feel);
        _driven[_first] = setup;
        var changed = ahead.Select(run => run.Who).Where(who => who != old).Distinct().ToDictionary(who => who, who => who.SettingId.Length > 0 ? _bench.OnTopOf(who, setup.Sheet) : who);
        // It is on the car already unless this was the way back: then the next change is made on it at once.
        var next = ahead.Where(run => run.Who == old || changed[run.Who] is not null).Select(run => run with { Who = run.Who == old ? _first : changed[run.Who]! }).ToList();
        return [.. _runs.Take(_at + 1), .. next];
    }

    private void GoOn(List<PlannedRun> runs)
    {
        var ahead = StopChanging ? runs.Skip(_at + 1).Where(run => run.Who == _first).Take(Now == _first ? 0 : 1).ToList() : [.. TestPlanner.Shorten([.. runs.Skip(_at + 1)], _first, SecondsLeft, _bench.LapSeconds)];
        _runs = [.. runs.Take(_at + 1), .. ahead];
        (_laps, _answer, _found, _lapNote) = (0, null, null, "");
        if (ahead.Count == 0) _phase = TestPhase.Done;
        else
        {
            _at++;
            Begin();
        }
    }

    private void Begin()
    {
        _wentOut = false;
        _toDo = _bench.ShowsSetups && _bench.OnCar(Now) is { } onCar ? Wanted(onCar.Sheet) : Route.ToDo(Now, _at == 0 ? null : _runs[_at - 1].Who, _first);
        _phase = IsLoaded() ? TestPhase.Drive : TestPhase.Load;
    }

    // ---- what is on the car ----

    /// <summary>The way from what is on the car to what shall be driven, with the fuel of the first setup.</summary>
    private List<SettingChange> Wanted(SetupSheet onCar)
    {
        var way = SetupDifference.Between(onCar, SheetOf(Now), null).Where(SetupDifference.IsSetting).ToList();
        // What has no exact number ("until the ride height shows 40.2 mm") is in the recipe only, and its words are better than ours.
        foreach (var asked in Now.Changes)
        {
            var at = way.FindIndex(change => change.Path == asked.Path);
            if (at >= 0) way[at] = asked with { From = way[at].From };
            else if (!IsExact(asked) && !_driven.ContainsKey(Now)) way.Add(asked);
        }
        if (Route.SameFuel(Now.Sheet, SheetOf(_first)) is { } fuel) way.Add(fuel);
        return way;
    }

    private SetupSheet SheetOf(Contender who) => _driven.TryGetValue(who, out var driven) ? driven.Sheet : who.Sheet;

    private static bool IsExact(SettingChange change) => change.Until.Height.Length == 0 && !char.IsAsciiLetterLower(change.To.FirstOrDefault());

    private bool IsLoaded()
    {
        if (!_bench.ShowsSetups || _bench.OnCar(Now) is not { } onCar) return false;
        // A setup that was loaded from its file again has the fuel of the file again.
        return _driven.TryGetValue(Now, out var known) ? known.Print == onCar.Print && _toDo.Where(change => change.SettingId == SetupDifference.Fuel).All(change => IsMade(change, onCar)) : _toDo.All(change => IsMade(change, onCar));
    }

    /// <summary>The change was made: exactly, or in any way where no exact number could be asked for.</summary>
    private bool IsMade(SettingChange change, ShelfSetup onCar)
    {
        var now = LineOf(onCar.Sheet);
        if (change.SettingId == SetupDifference.Fuel) return !(MathF.Abs(SetupReader.FuelOf(SetupReader.Read(onCar.Sheet)) - SetupReader.FuelOf(SetupReader.Read(SheetOf(_first)))) > 2);
        if (change.Until is { Height.Length: > 0 } until) return SetupReader.Read(onCar.Sheet).FirstOrDefault(line => line.Meaning.Id == until.Height) is { } height && MathF.Abs(height.Number - until.Number) <= 0.3f * SetupReader.PerMillimetre(height.Unit);
        return IsExact(change) ? SetupReader.Same(LineOf(SheetOf(Now)), now, sameFuel: false) : now is not null && now.Text != change.From;

        SetupLine? LineOf(SetupSheet sheet) => SetupReader.Read(sheet).FirstOrDefault(line => line.Path == change.Path);
    }

    public TestView View()
    {
        var onCar = _bench.ShowsSetups && _phase is TestPhase.Load or TestPhase.Drive ? _bench.OnCar(Now) : null;
        IReadOnlyList<SettingChange> also = onCar is null || Now.Changes.Count == 0 || _driven.ContainsKey(Now) || onCar.Print == _driven.GetValueOrDefault(_first)?.Print ? []
            : [.. SetupDifference.Between(Now.Sheet, onCar.Sheet, null).Where(change => SetupDifference.IsSetting(change) && !Now.Changes.Any(asked => asked.SettingId == change.SettingId))];
        var where = EitherOr.For(_complaint, _where);
        var (question, answers) = _phase switch
        {
            TestPhase.Ask => ("Better, the same or worse than the run before?", new[] { (CommandKind.BetterThanBefore, "Better"), (CommandKind.SameAsBefore, "The same"), (CommandKind.WorseThanBefore, "Worse") }),
            TestPhase.AskWhere => (where!.Question, [(CommandKind.BetterThanBefore, where.First), (CommandKind.WorseThanBefore, where.Second)]),
            TestPhase.Choose => (Now == _first ? "Keep it, once more, or go back?" : "Keep it, once more, or back to the first setup?", [(CommandKind.BetterThanBefore, "Keep it"), (CommandKind.SameAsBefore, "Once more"), (CommandKind.WorseThanBefore, "Go back")]),
            _ => ("", []),
        };
        var next = _phase switch
        {
            TestPhase.Load => "It is on the car",
            TestPhase.Drive when _laps > 0 => "Enough laps",
            TestPhase.Drive when _at > 0 => "Leave this one out",
            TestPhase.Ask or TestPhase.AskWhere => "I cannot tell",
            _ => "",
        };
        return new TestView(_first, _runs, _at, _phase, _laps, onCar is not null && IsLoaded(), _phase == TestPhase.Load ? [.. _toDo.Select(change => (change, onCar is not null && IsMade(change, onCar)))] : [], also, question, answers, next, _phase == TestPhase.Choose ? Suggested : CommandKind.NextTestStep, _phase == TestPhase.Choose ? _found : null, _lapNote, StopChanging,
            SecondsLeft, _phase is TestPhase.Ask or TestPhase.AskWhere ? [.. _results.Where(result => result.Who != OnTrial)] : [.. _results]);
    }
}
