using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Setup;

/// <summary>
/// Keeps the setups apart, writes down every run in practice, leads through tests and says what is proven. The race thread
/// only hands over what has just happened; all thinking is done on the worker, which owns everything in here. Pages and
/// the engineer read a picture that is replaced as a whole.
/// </summary>
public sealed class SetupLab : ITestBench
{
    private const int MostPlaces = 40;
    /// <summary>Seconds. A lap is known a moment after the line, and he may have left the car by then. The beginning of a session is known this well.</summary>
    private const double UsualLap = 100, LapIsKnownAfter = 10, SameSession = 60;
    /// <summary>Laps after which a driver can say whether a change is better.</summary>
    public const int LapsToFeel = 2;
    private static readonly KnowledgeKey PlacesKey = new("setup-places", Sim.None);
    private readonly IKnowledge _knowledge;
    private readonly ICarLibrary _cars;
    private readonly IWorker _worker;
    private readonly TimeProvider _time;

    // ---- race thread ----
    private bool _isWatching;
    private int _epoch = -1;
    private long _seenEvent;
    private bool _drives;
    private double _droveAt = double.NegativeInfinity;
    private string _car = "", _track = "";
    private bool _fixedByRules;
    private SetupSheet? _setup;
    /// <summary>One of the game's own setups on the car, and since when nothing in it or its name has moved: iRacing tells the two one after the other.</summary>
    private (SetupSheet? Sheet, double Since, bool IsKept) _gameSetup;
    /// <summary>Seconds until both belong together.</summary>
    private const double Settled = 3;

    // ---- worker ----
    private readonly SetupShelf _shelf;
    private readonly FeelingBook _feelings;
    private readonly OwnWords _words;
    private readonly SuitsBook _suits;
    private readonly ClickBook _clicks = new();
    /// <summary>Where the game is, and what is open here. The page can open another car while the game is away.</summary>
    private LabPlace? _game, _place;
    private IReadOnlyList<LabPlace>? _places;
    private RunBook? _book;
    private CarFacts? _facts;
    private IReadOnlyDictionary<string, float> _steps = new Dictionary<string, float>();
    private ShelfSetup? _onCar;
    private TestRun? _run;
    private TestDrive? _test;
    /// <summary>What he did not like today, and against which complaint it was meant: nobody brings it again before the next session.</summary>
    private readonly HashSet<(Feeling Complaint, string Setting, int Up)> _refused = [];
    private CornerTrial? _trial;
    private long _session, _chosen;
    private string _build = "";
    private float _lapFromGame = float.NaN;
    private bool _isFixed, _trialCounted, _trialOver;
    /// <summary>He is driving. Comparing all setups takes a moment, and nobody looks at them now.</summary>
    private bool _isOut;
    private (IReadOnlyList<string>, IReadOnlyList<string>) _news = ([], []);
    /// <summary>All setups against one of them, and what they were worked out from.</summary>
    private (long Reference, IReadOnlyList<SetupResult> All) _results = (0, []);
    private (IReadOnlyList<TestRun>? Runs, IReadOnlyList<ShelfSetup>? Setups, long Chosen) _workedFrom;
    private (IReadOnlyList<ShelfSetup> Setups, IReadOnlyDictionary<long, string> Names, IReadOnlyDictionary<long, string> Shops) _titles = ([], new Dictionary<long, string>(), new Dictionary<long, string>());
    private volatile LabView _view = LabView.Empty;

    public SetupLab(IKnowledge knowledge, ICarLibrary cars, IWorker worker, TimeProvider? time = null)
    {
        (_knowledge, _cars, _worker, _time) = (knowledge, cars, worker, time ?? TimeProvider.System);
        FromTheGame = new GameSetups(knowledge, cars);
        (_shelf, _feelings, _words, _suits) = (new SetupShelf(knowledge, cars), new FeelingBook(knowledge), new OwnWords(knowledge), new SuitsBook(knowledge));
        Do(() =>
        {
            if (Places.Count > 0) Open(Places[0]);
        });
    }

    public ISetupShelf Shelf => _shelf;

    /// <summary>What he has seen of the setups that come with the game, of all cars.</summary>
    public GameSetups FromTheGame { get; }

    /// <summary>The shop that a setup is from, by the game, its car and its name. Empty = nobody knows. Asked on the worker.</summary>
    public Func<Sim, string, string, string> ShopOf { get; init; } = (_, _, _) => "";

    /// <summary>The names of the tracks where the driver has been, the newest first. Any thread.</summary>
    public IEnumerable<string> Tracks => _view.Places.Select(place => place.TrackName).Distinct();

    internal LabView View => _view;

    /// <summary>Test runs with setups are under way. Any thread.</summary>
    public bool IsTesting => _view.Test is not null;

    /// <summary>Another one whenever something has changed in here: cheap to compare after every frame.</summary>
    public object News => _view;

    /// <summary>Which setup is on the car, as a number that says nothing about it but is another one after every change. 0 = nobody knows. Fuel does not count. Any thread.</summary>
    public long OnTheCar => _view.OnCar;

    /// <summary>One sentence for the start page.</summary>
    public (Health Health, string Text) State
    {
        get
        {
            var view = _view;
            if (view.Place is null) return (Health.Waiting, "Get into a car once, then its setup appears.");
            if (view.Test is { Phase: not TestPhase.Done } test) return (Health.Good, $"A test is running, run {test.At + 1} of {test.Runs.Count}.");
            if (view.Trial is not null) return (Health.Good, "A test of one corner is running.");
            // Old telemetry can bring many that nobody has said anything about. Only the one on the car is worth a question here, and that spoils no race: on the grid nobody wants to be warned of it.
            return view.Entry(view.OnCar) is { Origin: SetupOrigin.Unknown } ? (Health.Waiting, "Say where the setup on your car is from.") : (Health.Good, "Every clean lap in practice counts.");
        }
    }

    private IReadOnlyList<LabPlace> Places => _places ??= _knowledge.Load(PlacesKey, PlacesJson.Default.PlacesDocument)?.Places ?? [];

    public void Apply(SetupLabSettings settings)
    {
        _shelf.BoughtAllowed = settings.BoughtSetupsAllowed;
        Do(() => { });
    }

    /// <summary>One job on the worker, and then a new picture. Comparing all setups takes a moment after a season of tests, so it comes behind: a button shows at once what it did.</summary>
    private void Do(Action job) => _worker.Run(() =>
    {
        job();
        Publish();
        if (IsOutdated) _worker.Run(CompareAll);
    });

    // ---- race thread ----

    /// <summary>After every frame. It looks for news and hands it over; an ordinary frame costs a few comparisons.</summary>
    public void Follow(RaceState race)
    {
        if (!_isWatching)
        {
            _isWatching = true;
            race.Ending += _ => Do(CloseRun);
            race.Kept += _ => Do(SaveRun);
        }
        var info = race.Info;
        if (info.PlayerCar.Path.Length > 0 && info.Track.Key.Length > 0 && (race.Epoch != _epoch || info.PlayerCar.Path != _car || info.Track.Key != _track)) Enter(race);
        if (!ReferenceEquals(info.Setup, _setup)) TakeSetup(info);
        if (!ReferenceEquals(info.Setup, _gameSetup.Sheet)) _gameSetup = (info.Setup, race.Frame.Clock, false);
        else if (!_gameSetup.IsKept && race.Frame.Clock - _gameSetup.Since > Settled) KeepGameSetup(info);
        if (info.Rules.FixedSetup != _fixedByRules) TakeRules(info.Rules);
        // A test may still be open when practice is over: then it waits, and he sees his times.
        race.FeelsFirst = _view.Test is { FeelsFirst: true } && !race.Session.IsForPlaces;
        var drives = race.Frame.Player.Driving;
        if (_drives && !drives) Do(SaveRun);
        _drives = drives;
        if (drives) _droveAt = race.Frame.Clock;
        while (race.Events.TryNext(ref _seenEvent, out var happened))
        {
            if (happened.Car != race.Me || race.Me < 0) continue;
            // In a team the car also goes round with somebody else in it.
            if (happened.Kind == RaceEventKind.LapCompleted && race.Frame.Clock - _droveAt < LapIsKnownAfter) TakeLap(race);
            else if (happened.Kind == RaceEventKind.LapAnalysed) TakePasses(race);
            else if (happened.Kind == RaceEventKind.ControlChanged) TakeClick(happened);
        }
    }

    // Methods of their own: a lambda inside Follow would cost memory on every frame.

    private void Enter(RaceState race)
    {
        var info = race.Info;
        // After a restart of the app the session is known again with all its laps. They were driven on settings that nobody here knows.
        (_epoch, _car, _track, _setup, _seenEvent) = (race.Epoch, info.PlayerCar.Path, info.Track.Key, null, race.Events.LastNumber);
        var track = info.Track.Layout.Length > 0 ? $"{info.Track.Name}, {info.Track.Layout}" : info.Track.Name;
        var place = new LabPlace(info.Sim, info.PlayerCar.Path, info.PlayerCar.Name.Length > 0 ? info.PlayerCar.Name : info.PlayerCar.Path, info.Track.Key, track.Length > 0 ? track : info.Track.Key);
        var (build, lap, corners, length) = (info.GameBuild, info.Driver(race.Me)?.ReferenceLap ?? float.NaN, race.Track.Corners, info.Track.LengthMetres);
        var began = _time.GetUtcNow().ToUnixTimeSeconds() - (race.Frame.SessionTime is > 0 and var clock ? (long)clock : 0);
        Do(() =>
        {
            CloseRun();
            _clicks.Clear();
            _refused.Clear();
            (_game, _build, _lapFromGame, _onCar, _isOut) = (place, build, lap, null, false);
            // Everything is read again: it may have been erased meanwhile, and the store takes nothing new before that.
            _shelf.Load(place.Sim, place.Car);
            _feelings.Load();
            _suits.Load(place.Sim, place.Car);
            _places = null;
            Remember(place);
            Open(place);
            Know(corners, length);
            // The app was started again in the same session: what he drives now can still be compared with what he drove before.
            _session = _book?.Runs is [.., var last] && Math.Abs(last.Session - began) < SameSession ? last.Session : began;
            // It ended in the middle of a run: that one goes on now, or it is over.
            _run = _book?.Interrupted;
            if (_run is not null && _run.Session != _session) CloseRun();
        });
    }

    private void Know(IReadOnlyList<Corner> corners, float length)
    {
        if (_place != _game || _book is not { } book || book.Know(corners, length) is not { } numbers) return;
        // The corners have other numbers now: also in the run that goes on and in the test of one of them, unless it is no corner any more.
        _run = book.Runs.FirstOrDefault(run => run.At == _run?.At);
        if (_trial is { } trial && !trial.CallIt(numbers.GetValueOrDefault(trial.Plan.Corner))) _trial = null;
    }

    private void TakeSetup(RaceInfo info)
    {
        _setup = info.Setup;
        if (info.Setup is not { } sheet || info.PlayerCar.Path.Length == 0) return;
        sheet = sheet with { CarPath = info.PlayerCar.Path };
        Do(() => SetupIs(sheet));
    }

    private void KeepGameSetup(RaceInfo info)
    {
        _gameSetup.IsKept = true;
        if (GameSetups.IsOwn(info)) Do(() => FromTheGame.Keep(info, _time.GetUtcNow()));
    }

    private void TakeRules(EventRules rules)
    {
        _fixedByRules = rules.FixedSetup;
        var isFixed = _fixedByRules;
        Do(() => _isFixed = isFixed);
    }

    private void TakeLap(RaceState race)
    {
        if (race.Laps[race.Me].All is not [.., var lap]) return;
        var (controls, isRace, pace, drives) = ((float[])race.Frame.Player.Controls.Clone(), race.Session.IsRace, PaceOfOthers(race), race.Frame.Player.Driving);
        Do(() =>
        {
            LapDone(lap, controls, isRace, pace);
            _isOut = drives;
        });
    }

    /// <summary>What the others in his class need for a lap at the moment, the middle one of them. NaN when fewer than three of them are driving.</summary>
    private static float PaceOfOthers(RaceState race)
    {
        Span<float> all = stackalloc float[Frame.MaxCars];
        var count = 0;
        for (var car = 0; car < race.Frame.CarCount; car++)
            if (car != race.Me && race.SameClass(car, race.Me) && race.Pace[car].Now is > 0 and var pace) all[count++] = pace;
        return count < 3 ? float.NaN : PaceBook.MedianOf(all[..count]);
    }

    private void TakePasses(RaceState race)
    {
        var passes = race.Driving.LastPasses;
        var controls = (float[])race.Frame.Player.Controls.Clone();
        var (corners, length, drives) = (race.Track.Corners, race.Info.Track.LengthMetres, race.Frame.Player.Driving);
        Do(() =>
        {
            Know(corners, length);
            PassesDone(passes, controls);
            if (!drives) SaveRun();
        });
    }

    private void TakeClick(in RaceEvent happened)
    {
        var click = happened;
        Do(() => _clicks.Click((InCarControl)click.Other, click.Before, click.Value, click.Lap));
    }

    // ---- any thread ----

    /// <summary>The four buttons of a test. True when it is one of them.</summary>
    public bool Handle(AppCommand command)
    {
        if (command.Kind is not (CommandKind.NextTestStep or CommandKind.BetterThanBefore or CommandKind.SameAsBefore or CommandKind.WorseThanBefore)) return false;
        Do(() => Press(command.Kind));
        return true;
    }

    /// <summary>The driver has said how it feels. During a test "better", "the same" and "worse" answer the question how it felt; only the buttons decide what happens next.</summary>
    public void Feel(FeelingNote note) => Do(() =>
    {
        Keep(note);
        _test?.Say(note.Feeling, note.Phase);
    });

    /// <summary>What his own words for the car mean. Any thread.</summary>
    public IReadOnlyList<OwnWord> Words => _words.All;

    /// <summary>He has said or written what he means by this word.</summary>
    public void LearnWord(string word, Feeling means, FeelingPhase where) => Do(() => _words.Learn(word, means, where));

    public void ForgetWord(string word) => Do(() => _words.Forget(word));

    /// <summary>He has said it again, and it was understood.</summary>
    public void UseWord(string word) => Do(() => _words.Use(word));

    /// <summary>What the driver has just said belongs to the corner he has just driven. On the race thread, at the moment he begins to speak.</summary>
    public static FeelingNote PlaceOf(FeelingNote note, RaceState race) => race.Me < 0 ? note : note with
    {
        Corner = note.Corner > 0 || note.Phase == FeelingPhase.Everywhere ? note.Corner : race.Track.CornerBefore(race.Frame.PlayerCar.LapFraction)?.Number ?? 0, Lap = race.Frame.PlayerCar.Lap,
    };

    /// <summary>A plan for the time there is: his setups against each other, or changes to the one on the car. Null when the series has a fixed setup, when there is nothing to compare, or no time for the way there and back. Any thread.</summary>
    /// <param name="setups">True = the setups he has, false = changes.</param>
    /// <param name="most">So many of them at most, the most promising first: one alone gets all the time, and that proves the most.</param>
    /// <param name="byFeel">One after the other for some laps each, with no way back in between: see <see cref="TestForAi.IsByFeel"/>.</param>
    /// <param name="speed">How fast the corners are in which it bothers him, null when he has not said it.</param>
    /// <param name="chosen">What his engineer has told him to change first, more of it or less: then the voice that leads through it says nothing else.</param>
    public PlanForAi? Propose(bool setups, int minutes, bool thorough, Feeling complaint = Feeling.Good, FeelingPhase where = FeelingPhase.Everywhere, int most = int.MaxValue, bool byFeel = false, CornerSpeed? speed = null, (string Setting, int More)? chosen = null)
    {
        var view = _view;
        if (view.IsFixed || Proposals.First(view) is not { } first) return null;
        var others = setups ? Proposals.Setups(view, first) : Proposals.Changes(view, first, complaint, where, speed);
        // By feel one thing from every part of the car comes first: three kinds of wing are one and the same try, and after them nobody can say that it is not the car.
        if (byFeel) others = [.. others.GroupBy(other => other.Changes[0].Area).SelectMany(part => part.Index()).Where(one => !view.Refused.Contains((complaint, one.Item.SettingId, one.Item.Up))).OrderBy(one => one.Index).Select(one => one.Item)];
        if (!setups && chosen is var (setting, more) && Proposals.Change(view, first.Setup.Sheet, setting, more, isAmount: true) is { } told) others = [told, .. others.Where(other => other.SettingId != setting)];
        IReadOnlyList<Contender> tried = [.. others.Take(most)];
        var route = byFeel ? new Route(Proposals.Whole(first), tried, LapsToFeel, float.NaN, float.NaN, minutes) { ByFeel = true } : Proposals.Plan(view, Proposals.Whole(first), tried, minutes, thorough);
        if (route.Turns.Count == 0) return null;
        var plan = route.Plan;
        return new PlanForAi(plan with { Steps = [.. plan.Steps.Zip(route.Runs, ForAi)] }, route, minutes, complaint, where);

        // What to pay attention to would tell what was changed.
        TestStep ForAi(TestStep step, Contender who)
        {
            step = step with { Setup = LabelOf(who, route.First, route.Runs) };
            return step.Changes.Count == 0 || MayTell(who, route.First) ? step : step with { Changes = [], Feel = "" };
        }
    }

    /// <summary>All that a series with a fixed setup lets the driver change. TC and ABS stay as they are, although the game shows them.</summary>
    public const string OpenWhenFixed = "brake-bias";

    /// <summary>What helps against a complaint and can be turned from the seat, for a race: only what and which way, never a value of the setup. Any thread.</summary>
    /// <param name="shown">What the game shows of the dials now, by <see cref="InCarControl"/>. Our list may be wrong about a car, the game is not.</param>
    public IReadOnlyList<SettingChange> InTheCar(Feeling complaint, FeelingPhase where, IReadOnlyList<float> shown)
    {
        // rFactor 2 shows the brake bias and nothing else, and some games nothing before the first metre.
        var isShown = shown.Where((value, dial) => dial != (int)InCarControl.BrakeBias && !float.IsNaN(value)).Any();
        var isFixed = _view.IsFixed;
        // return WithoutValues(complaint, where, null, (car, setting) => isShown && car.DialOf(setting) is { } dial ? !float.IsNaN(shown[(int)dial]) : car.InCockpit.Contains(setting));  // 261227-120102 CLA
        return WithoutValues(complaint, where, null, (car, setting) => (!isFixed || setting == OpenWhenFixed) && (isShown && car.DialOf(setting) is { } dial ? !float.IsNaN(shown[(int)dial]) : car.InCockpit.Contains(setting)));  // 261227-120102 CLA
    }

    /// <summary>The same for what his crew can change at the next stop: iRacing allows it for some cars. Any thread.</summary>
    public IReadOnlyList<SettingChange> AtTheStop(Feeling complaint, FeelingPhase where, CornerSpeed? speed = null) => WithoutValues(complaint, where, speed, static (car, setting) => car.InPits.Contains(setting));

    /// <summary>Which way a setting helps against a complaint: 1 = more of it, -1 = less, 0 = nobody can say. Whether more is a higher number on this car is another question.</summary>
    public static int Helps(string setting, Feeling complaint, FeelingPhase where, CarFacts? car = null) => Recipes.Helps(setting, complaint, where, car) * (setting.EndsWith("-camber", StringComparison.Ordinal) ? -1 : 1);

    /// <summary>What is asked for now, the main thing first, also on top of a restricted setup: only what, which way and how many clicks, never a value. On a restricted one no more than the voice of this PC may say it.</summary>
    public IReadOnlyList<SettingChange> Asked => _view.Test is { Phase: TestPhase.Load } test ? [.. test.Now.Changes.Select(WithoutValues)] : [];

    /// <summary>
    /// With a fixed setup the dial of the brake bias is all there is, see <see cref="OpenWhenFixed"/>: from where to where he turns it. Such a setup is no secret. Empty where the setup is
    /// open. No dial goes past its end, and none to zero, where a driving aid is mostly switched off.
    /// </summary>
    public IReadOnlyList<DialTurn> AtTheDials(Feeling complaint, FeelingPhase where, IReadOnlyList<float> shown)
    {
        var view = _view;
        if (!view.IsFixed || view.Entry(view.OnCar) is not { } onCar || view.Facts is not { } car) return [];
        var ideas = Proposals.Changes(view, onCar, complaint, where);
        return [.. InTheCar(complaint, where, shown).Select(turn =>
        {
            var (idea, dial) = (ideas.First(idea => idea.SettingId == turn.SettingId).Changes[0], car.DialOf(turn.SettingId));
            var from = dial is { } known ? shown[(int)known] : float.NaN;
            return new DialTurn(dial, turn, from, from + SetupReader.Number(idea.To).Number - SetupReader.Number(idea.From).Number);
        }).Where(turn => car.Settings.FirstOrDefault(setting => setting.Id == turn.Change.SettingId) is var facts && !(turn.To <= 0 || turn.To < facts?.Min || turn.To > facts?.Max || turn.To == facts?.Off))];
    }

    private IReadOnlyList<SettingChange> WithoutValues(Feeling complaint, FeelingPhase where, CornerSpeed? speed, Func<CarFacts, string, bool> isAllowed)
    {
        var view = _view;
        if (view.Entry(view.OnCar) is not { } onCar || view.Facts is not { } car) return [];
        return [.. Proposals.Changes(view, onCar, complaint, where, speed).Where(idea => isAllowed(car, idea.SettingId)).Select(idea => WithoutValues(idea.Changes[0]) with { Steps = float.NaN })];
    }

    /// <summary>Which height a screw is turned for is no value, and without it nobody could say which way.</summary>
    private static SettingChange WithoutValues(SettingChange change) => change with { Path = "", From = "", To = "", Until = change.Until with { Number = float.NaN } };

    /// <summary>The driver has agreed to it.</summary>
    public void Start(PlanForAi plan) => Start(plan.Route, plan.Minutes, plan.Complaint, plan.Where);

    /// <summary>"Second or third gear in turn five?"</summary>
    public void Start(TrialPlan plan) => DoHere(_ => (_test, _trial, _trialCounted, _trialOver) = (null, new CornerTrial(plan), true, false));

    /// <summary>He does not want what the running test asks for next.</summary>
    public void LeaveOut() => Do(() => _test?.LeaveOut());

    /// <summary>He is content with the car as it is now. Only for what goes by feel.</summary>
    public void KeepAsIs() => Do(() => _test?.Finish());

    /// <summary>What he has judged stays, and he wants to try something else than one step more of it. Only for what goes by feel.</summary>
    public void KeepForAnother() => Do(() =>
    {
        Press(CommandKind.BetterThanBefore);
        _test?.LeaveOut();
    });

    /// <summary>Ends the running test. What was driven counts all the same.</summary>
    public void Stop() => Do(() => (_test, _trial) = (null, null));

    /// <summary>A run from an older recording. It counts like one that was driven while we watched.</summary>
    /// <param name="setup">The setup of the recording. Null when only its number is known: then the run counts as soon as this setup has been on the car.</param>
    public void Learn(Sim sim, string car, string track, TestRun run, SetupSheet? setup) => Do(() =>
    {
        if (run.Laps.Count == 0) return;
        var print = setup is null ? null : _shelf.Take(sim, FromShop(sim, setup with { CarPath = car }), null, run.GameBuild, run.At);
        var book = _book is not null && _place is { } open && (open.Sim, open.Car, open.Track) == (sim, car, track) ? _book : new RunBook(_knowledge, sim, track, car);
        if (print is not null && book.Runs.All(known => known.At != run.At)) _shelf.AddLaps(sim, car, print.Print, run.Laps.Count);
        book.Take(run with { Print = print?.Print ?? run.Print });
        book.Save();
    });

    /// <summary>The driver has said where the setup on his car is from. Only his own word or button counts, never what a brain makes of it.</summary>
    public void SetupIsFrom(SetupOrigin origin) => DoHere(place =>
    {
        if (_onCar is { } setup) _shelf.Tell(place.Sim, place.Car, setup.Print, origin);
    });

    // ---- for the screen of this PC, and for nothing else: values of a restricted setup may stand in it ----

    /// <summary>What there is to do in the garage now, with a tick at what is done: also at the end, when he keeps something that is not on the car. Empty when there is nothing.</summary>
    public IReadOnlyList<CardStep> Steps => _view.Test is { Phase: TestPhase.Load or TestPhase.Done } test ? StepsFor(test) : [];

    /// <summary>The changes of a plan in their order.</summary>
    public static IReadOnlyList<CardStep> StepsOf(PlanForAi plan) =>
        [.. plan.Route.Turns.Distinct().Select(who => who.Changes.Count > 0 ? StepFor(who.Changes[0], done: null) : new CardStep(who.Name, "", "", null))];

    private static List<CardStep> StepsFor(TestView test)
    {
        // A complete setup is loaded by its name, only its fuel may have to be changed. When two or three things are all there is, they are as
        // quick by hand; and what he keeps of some changes he has perhaps never saved.
        var (goal, byHand) = test.Phase == TestPhase.Done ? (test.First, 9) : (test.Now, 3);
        var toDo = test.ToDo.Where(item => !SetupDifference.IsPressure(item.Change)).ToList();
        var isLoaded = goal.Changes.Count == 0 && toDo.Count(item => item.Change.SettingId != SetupDifference.Fuel) > byHand;
        List<CardStep> steps = isLoaded ? [new CardStep($"Load {goal.Name}", "", "", test.Loaded ? true : null)] : [];
        steps.AddRange(toDo.Where(item => !isLoaded || item.Change.SettingId == SetupDifference.Fuel).Select(item => StepFor(item.Change, item.Done ? true : null)));
        return steps;
    }

    private static CardStep StepFor(SettingChange change, bool? done)
    {
        const string shows = "shows ";
        return change.Until.Height.Length == 0 || !change.To.StartsWith("until", StringComparison.Ordinal) ? new CardStep(change.Name, change.From, change.To, done)
            : new CardStep($"{change.Name}, until the ride height shows", "", change.To[(change.To.IndexOf(shows, StringComparison.Ordinal) + shows.Length)..], done);
    }

    // ---- the page, on the window thread ----

    internal void Tell(IReadOnlyList<long> prints, SetupOrigin origin) => DoHere(place =>
    {
        foreach (var print in prints) _shelf.Tell(place.Sim, place.Car, print, origin);
    });

    internal void Remove(long print) => DoHere(place => _shelf.Remove(place.Sim, place.Car, print));

    internal void PutBack(ShelfSetup setup) => DoHere(place => _shelf.PutBack(place.Sim, place.Car, setup));

    /// <summary>For games that do not show their setups: the driver gives them names, and the test is about these.</summary>
    internal void AddByName(string name) => DoHere(place =>
    {
        var sheet = StandIn(place, name);
        if (_shelf.Take(place.Sim, sheet, null, _build, _time.GetUtcNow()) is { } setup) _shelf.Tell(place.Sim, place.Car, setup.Print, SetupOrigin.Own);
    });

    internal void CompareWith(long print) => DoHere(_ => _chosen = print);

    internal void Show(LabPlace place) => Do(() =>
    {
        if (_test is { IsDone: false }) return;
        CloseRun();
        Open(place);
    });

    internal void Start(Route route, int minutes, Feeling complaint, FeelingPhase where) => DoHere(_ =>
    {
        _trial = null;
        _test = new TestDrive(this, route, minutes, complaint, where);
        _chosen = _shelf.Entry(route.First.Sheet)?.Setup.Print ?? _chosen;
    });

    private void DoHere(Action<LabPlace> job) => Do(() =>
    {
        if (_place is { } place) job(place);
    });

    // ---- worker ----

    private double LapNow => _book?.UsualLap is { } lap && !double.IsNaN(lap) ? lap : float.IsFinite(_lapFromGame) && _place == _game ? _lapFromGame : UsualLap;

    private void Open(LabPlace place)
    {
        // A test goes on when the driver comes back to the same car and track in another session.
        if (_place is null || (_place.Sim, _place.Car, _place.Track) != (place.Sim, place.Car, place.Track)) (_test, _trial, _chosen, _news, _results, _workedFrom) = (null, null, 0, ([], []), (0, []), default);
        if ((_place?.Sim, _place?.Car) != (place.Sim, place.Car)) _suits.Load(place.Sim, place.Car);
        (_place, _facts, _book) = (place, _cars.Find(place.Car), new RunBook(_knowledge, place.Sim, place.Track, place.Car));
        _steps = SetupShelf.LearnedSteps(_shelf.Of(place.Sim, place.Car));
        if (place != _game) _onCar = null;
    }

    private void Remember(LabPlace place)
    {
        if (Places.Count > 0 && Places[0] == place) return;
        _places = [place, .. Places.Where(known => (known.Sim, known.Car, known.Track) != (place.Sim, place.Car, place.Track)).Take(MostPlaces - 1)];
        _knowledge.Save(PlacesKey, new PlacesDocument { Places = _places }, PlacesJson.Default.PlacesDocument);
    }

    /// <summary>The page had something else open, but now the driver drives.</summary>
    private void BackToGame()
    {
        if (_game is { } game && _place != game) Open(game);
    }

    private void SetupIs(SetupSheet sheet)
    {
        BackToGame();
        var before = _run is { } open && open.Print == _onCar?.Print ? _onCar with { Laps = _onCar.Laps + open.Laps.Count } : _onCar;
        if (_place is not { } place || _shelf.Take(place.Sim, FromShop(place.Sim, sheet), before, _build, _time.GetUtcNow()) is not { } setup) return;
        if (_run is not null && _run.Print != setup.Print) CloseRun();
        _onCar = setup;
        var setups = _shelf.Of(place.Sim, place.Car);
        (_steps, _news) = (SetupShelf.LearnedSteps(setups), SetupShelf.GarageNews(setups, setup));
        _test?.SetupChanged();
    }

    /// <summary>A setup whose shop is known is a bought one, without a question. When the driver calls one of this name his own, that also counts for what he makes of it.</summary>
    private SetupSheet FromShop(Sim sim, SetupSheet sheet) =>
        sheet.Origin == SetupOrigin.Unknown && ShopOf(sim, sheet.CarPath, sheet.Name).Length > 0 && !_shelf.Of(sim, sheet.CarPath).Any(known => known.Name == sheet.Name && known.Told == SetupOrigin.Own) ? sheet with { Origin = SetupOrigin.Bought } : sheet;

    private void LapDone(LapRecord lap, float[] controls, bool isRace, float classPace)
    {
        BackToGame();
        _clicks.Take(lap, classPace);
        if (isRace || _book is null) return;
        var setup = _test is { IsDone: false } test ? OnCar(test.Now) : _onCar;
        if (_run is not { } run || (lap.Marks & LapMarks.Out) != 0 || run.Print != (setup?.Print ?? 0) || !run.Controls.SequenceEqual(controls) || (lap.TyreLaps > 0 && lap.TyreLaps <= run.Laps[^1].TyreLaps))
        {
            CloseRun();
            run = new TestRun(setup is null ? "" : $"{setup.Name}#{setup.Sheet.UpdateCount}", _time.GetUtcNow(), _build, controls, [], [], []) { Print = setup?.Print ?? 0, Session = _session };
        }
        _run = run with { Laps = [.. run.Laps, lap] };
        Update(_run);
        _test?.Lap(WhyNot(lap, _run), isOut: (lap.Marks & LapMarks.Out) != 0, lap.Time);
    }

    /// <summary>The corners of a lap come some seconds after it. By then its run may be over.</summary>
    private void PassesDone(IReadOnlyList<CornerPass> passes, float[] controls)
    {
        if (_trial is { } trial && !_trialOver)
            foreach (var pass in passes)
                if (pass.Corner == trial.Plan.Corner) _trialCounted = trial.Take(pass, trial.Plan.Control < InCarControl.Count ? controls[(int)trial.Plan.Control] : float.NaN);
        if (passes.Count > 0 && _book?.Runs.LastOrDefault(run => run.Session == _session && run.Laps.Any(lap => lap.Number == passes[0].Lap)) is { } owner) Update(owner with { Passes = [.. owner.Passes, .. passes] });
    }

    /// <summary>More about a run. It may have ended already.</summary>
    private void Update(TestRun run)
    {
        _book!.Take(run);
        if (_run?.At != run.At) return;
        _run = run;
        _book.SaveOpen(run);
    }

    /// <summary>He stands in the garage: nothing of what he has driven may get lost now, whatever he does next.</summary>
    private void SaveRun()
    {
        _isOut = false;
        if (_run is not null) _book?.Save();
    }

    private void CloseRun()
    {
        if (_run is not { } run || _place is not { } place || _book is not { } book) return;
        _run = null;
        if (run.Print != 0) _shelf.AddLaps(place.Sim, place.Car, run.Print, run.Laps.Count);
        foreach (var note in run.Feelings) _feelings.Check(note, run, book.Runs, count: true);
        book.Save();
        book.SaveOpen(null);
    }

    private void Press(CommandKind command)
    {
        var isNext = command == CommandKind.NextTestStep;
        if (_trial is { } trial)
        {
            // What came out of it stays on the screen until he presses again.
            if (isNext && (_trialOver || trial.Done == 0)) _trial = null;
            else _trialOver |= isNext;
        }
        else if (_test is { IsDone: false } test) test.Press(command);
        else if (isNext) _test = null;
        // Without a test: how the car is now, compared with the setup before.
        else Note(command switch { CommandKind.BetterThanBefore => Feeling.Better, CommandKind.WorseThanBefore => Feeling.Worse, _ => Feeling.Same }, FeelingPhase.Everywhere);
    }

    /// <summary>He often says it in the garage: it belongs to the run he has just driven.</summary>
    private void Keep(FeelingNote note)
    {
        if ((_run ?? _book?.Runs.LastOrDefault(run => run.Session == _session)) is not { } run) return;
        // The same sentence with another meaning: he has corrected what a word in it means.
        Update(run with { Feelings = [.. run.Feelings.Where(old => old.Words.Length == 0 || old.Words != note.Words || old.Feeling == note.Feeling), note.Lap > 0 ? note : note with { Lap = run.Laps[^1].Number }] });
        _book!.Save();
    }

    /// <summary>Why a lap does not count for a comparison, in a few words. Empty when it does.</summary>
    private static string WhyNot(LapRecord lap, TestRun run) => lap.Marks switch
    {
        var marks when (marks & (LapMarks.Neutralised | LapMarks.First)) != 0 => "yellow or red flag",
        var marks when (marks & LapMarks.Out) != 0 => TestDrive.OutLap,
        var marks when (marks & LapMarks.In) != 0 => TestDrive.InLap,
        var marks when (marks & LapMarks.FreshTyres) != 0 || lap.TyreLaps == 1 => TestDrive.ColdLap,
        var marks when (marks & LapMarks.OffTrack) != 0 => "off the track",
        var marks when (marks & LapMarks.Incident) != 0 => "incident points",
        var marks when (marks & LapMarks.Traffic) != 0 => "another car was just ahead",
        var marks when (marks & LapMarks.Invalid) != 0 => "the game did not count it",
        var marks when (marks & LapMarks.Slow) != 0 => "much slower than usual",
        var marks when (marks & LapMarks.TrackChanged) != 0 => "the track got wetter or drier",
        _ => !lap.CountsForPace ? "not a whole lap" : Judge.Counted(run).Contains(lap) ? "" : "slower than the others",
    };

    private static SetupSheet StandIn(LabPlace place, string name) => new(place.Car, name, 0, new Dictionary<string, string> { ["Setup/Name"] = name });

    // ---- what a test needs ----

    /// <summary>Steady seconds.</summary>
    internal double Clock => _time.GetTimestamp() / (double)_time.TimestampFrequency;
    double ITestBench.Clock => Clock;
    double ITestBench.LapSeconds => LapNow;
    bool ITestBench.ShowsSetups => _onCar is not null;
    ShelfSetup ITestBench.OnCar(Contender asked) => OnCar(asked);

    /// <summary>A game that shows no setup, or not yet: then the driver's word counts, and what he was asked for is on the car.</summary>
    private ShelfSetup OnCar(Contender asked) => _onCar ?? _shelf.Entry(asked.Sheet)?.Setup ?? _shelf.Take(_place!.Sim, asked.Sheet, null, _build, _time.GetUtcNow())!;

    Evidence ITestBench.Compare(ShelfSetup first, ShelfSetup second) => _book!.Compare(first, second, _shelf.Of(_place!.Sim, _place.Car));

    Evidence? ITestBench.Compare(ShelfSetup first, ShelfSetup second, Feeling complaint, FeelingPhase phase) =>
        FeelingBook.MeasureOf(complaint) is { } about ? _book!.Compare(first, second, about, phase, _shelf.Of(_place!.Sim, _place.Car)) : null;

    float ITestBench.SizeOf(Feeling complaint, FeelingPhase phase, ShelfSetup setup) =>
        FeelingBook.MeasureOf(complaint) is { } about ? (float)Judge.MeanOf(_book!.Runs.Where(run => run.Print == setup.Print), about, phase) : float.NaN;

    Contender? ITestBench.OnTopOf(Contender change, SetupSheet setup) => Recipes.OnTopOf(change, setup, _facts, id => _steps.GetValueOrDefault(id, float.NaN));

    Contender? ITestBench.Further(Contender change, SetupSheet setup) => Recipes.OnTopOf(change, setup, _facts, id => _steps.GetValueOrDefault(id, float.NaN), isFurther: true);

    void ITestBench.Note(Feeling feeling, FeelingPhase phase) => Note(feeling, phase);

    void ITestBench.Refuse(Contender change, Feeling complaint) => _refused.Add((complaint, change.SettingId, change.Up));

    private void Note(Feeling feeling, FeelingPhase phase) => Keep(new FeelingNote(_time.GetUtcNow(), 0, phase, feeling, 2, 0, ""));

    void ITestBench.Check(Feeling answer, FeelingPhase phase, Evidence found) => _feelings.Check(answer, phase, found);

    // ---- the picture ----

    private void Publish()
    {
        if (_place is not { } place || _book is not { } book) return;
        var setups = _shelf.Of(place.Sim, place.Car);
        if (_titles.Setups != setups) _titles = (setups, SetupShelf.Titles(setups), setups.ToDictionary(setup => setup.Print, setup => ShopOf(place.Sim, place.Car, setup.Name)));
        var driven = LapsBySetup(book);
        var said = book.Runs.SelectMany(run => run.Feelings.Where(note => note.Words.Length > 0).Select(note => (run.Print, Note: note))).ToLookup(words => words.Print, words => words.Note);
        var clicks = _clicks.Effects;
        _view = new LabView
        {
            Place = place, Places = Places, Facts = _facts, Steps = _steps, OnCar = _onCar?.Print ?? 0, IsFixed = _isFixed && place == _game, Noise = book.Noise, Lap = LapNow, Test = _test?.View(), Refused = [.. _refused],
            Setups = [.. setups.Select(setup => SetupShelf.OriginOf(setups, setup) is var origin ? new ShelfEntry(setup, _titles.Names[setup.Print], origin, _shelf.IsRestricted(origin), driven.GetValueOrDefault(setup.Print), [.. said[setup.Print].TakeLast(3)], _titles.Shops[setup.Print]) : null!)],
            Trial = _trial is { } trial ? new TrialView(trial.Plan, trial.WantsSecond, trial.Done, trial.Result, _trialCounted, _trialOver) : null,
            Reference = _results.Reference, Results = _results.All, Corners = book.Corners.ToDictionary(corner => corner.Key, corner => corner.Value.Name), Scores = _feelings.Scores, Suits = _suits.Known, GarageNews = _news,
            Habits = HabitsIn(book.Runs), Controls = book.Runs.Count > 0 ? book.Runs[^1].Controls : [], Clicks = clicks, ClicksDoNotHelp = ClickBook.NothingHelps(clicks),
            Feelings = IsAsking ? [] : [.. book.Runs.TakeLast(8).SelectMany(run => run.Feelings.Where(note => FeelingBook.MeasureOf(note.Feeling) is not null).Select(note => _feelings.Check(note, run, book.Runs, count: false)))],
        };
    }

    private static Dictionary<long, int> LapsBySetup(RunBook book) => book.Runs.GroupBy(run => run.Print).ToDictionary(runs => runs.Key, runs => runs.Sum(run => Judge.Counted(run).Count));

    private static Dictionary<int, (int, float)> HabitsIn(IReadOnlyList<TestRun> runs) => runs.Where(run => run.Passes.Count > 0).TakeLast(3).SelectMany(run => run.Passes).Where(pass => !pass.Traffic).GroupBy(pass => pass.Corner)
        .ToDictionary(corner => corner.Key, corner => ((int)Judge.MiddleOf(corner.Select(pass => (double)pass.Gear)), (float)Judge.MiddleOf(corner.Select(pass => (double)pass.BrakePoint).Where(double.IsFinite))));

    /// <summary>As long as the driver has not said how it felt, no new number appears anywhere.</summary>
    private bool IsAsking => _test?.Phase is TestPhase.Drive or TestPhase.Ask or TestPhase.AskWhere;

    /// <summary>There is something new, and the driver may see it. Not while he drives, unless he asks for it.</summary>
    private bool IsOutdated => _place is { } place && _book is { } book && _workedFrom != (book.Runs, _shelf.Of(place.Sim, place.Car), _chosen) && !(IsAsking && _workedFrom.Runs != book.Runs) && (!_isOut || _workedFrom.Chosen != _chosen);

    /// <summary>All setups with laps against one of them. The best for a race first.</summary>
    private void CompareAll()
    {
        if (!IsOutdated) return;
        var (book, setups) = (_book!, _shelf.Of(_place!.Sim, _place.Car));
        var laps = LapsBySetup(book);
        var driven = setups.Where(setup => laps.GetValueOrDefault(setup.Print) > 0).ToList();
        _workedFrom = (book.Runs, setups, _chosen);
        _results = (0, []);
        if (driven.Count > 0)
        {
            // The one the driver chose or began his test with, else the fixed one of the series, else the oldest one that he drives a lot: the one with most laps would be another one after every run.
            var most = driven.Max(setup => laps[setup.Print]);
            var first = driven.Find(setup => setup.Print == _chosen) ?? driven.Find(setup => setup.Told == SetupOrigin.Series) ?? driven.Where(setup => laps[setup.Print] * 2 >= most).MinBy(setup => setup.First)!;
            _results = (first.Print, [.. driven.Where(setup => setup != first).Select(setup => book.ResultOf(first, setup, setups)).OrderByDescending(result => float.IsNaN(result.Time.Gain) ? float.MinValue : result.RaceGain)]);
        }
        _suits.Take(_place.Track, _results.All);
        Publish();
    }

    // ---- towards an AI ----

    /// <summary>Everything an AI may know, from the newest picture. Any thread.</summary>
    public LabForAi ForAi()
    {
        var view = _view;
        var onCar = view.Entry(view.OnCar) is { } entry ? _shelf.ForAi(entry.Setup.Sheet) : null;
        // The knobs in the cockpit start at the values of the setup.
        var closed = onCar?.IsRestricted != false;
        var reference = view.Entry(view.Reference)?.Setup.Sheet;
        return new LabForAi
        {
            Place = view.Place is { } place ? (place.Car, place.Track) : ("", ""), IsReady = view.Place is not null && view.Setups.Count > 0, IsFixed = view.IsFixed,
            OnCar = onCar, LeastMinutes = TestPlanner.LeastMinutes(double.IsNaN(view.Lap) ? UsualLap : view.Lap),
            ManualOrder = [.. (view.Facts?.ManualOrder ?? []).Select(id => SettingNames.InSentence(SettingNames.NameOf(id)))],
            Corners = view.Corners, Habits = view.Habits, Reference = reference is null ? "" : _shelf.ForAi(reference).Label,
            Results = [.. view.Results.Select(result => ResultForAi(result, reference))], Said = [.. view.Setups.SelectMany(setup => setup.Said.Select(note => new WordsForAi(_shelf.ForAi(setup.Setup.Sheet).Label, note)))],
            Test = view.Test is { } test ? TestForAi(test) : null, Trial = closed && view.Trial?.Plan.Kind == TrialKind.Control ? null : view.Trial?.Plan, TrialResult = view.Trial?.Result,
            WantsSecond = view.Trial?.WantsSecond == true, LastPassCounted = view.Trial?.LastCounted != false, Scores = view.Scores, Feelings = view.Feelings, Suits = view.Suits,
            Clicks = closed ? [.. view.Clicks.Select(click => click with { From = float.NaN, To = float.NaN })] : view.Clicks, ClicksDoNotHelp = view.ClicksDoNotHelp,
        };
    }

    private ResultForAi ResultForAi(SetupResult result, SetupSheet? reference) =>
        new(_shelf.ForAi(result.Setup.Sheet).Label, result.Time, reference is null ? null : _shelf.ChangesForAi(reference, result.Setup.Sheet));

    private TestForAi TestForAi(TestView test)
    {
        var mayTell = MayTell(test.Now, test.First);
        return new TestForAi(test.Phase, test.At + 1, test.Runs.Count, LabelOf(test.Now, test.First, test.Runs), test.Laps, test.Wanted, mayTell ? [.. test.ToDo.Where(item => !item.Done && !SetupDifference.IsPressure(item.Change)).Select(item => item.Change)] : null,
            test.Question, [.. test.Answers.Select(answer => answer.Text)], test.Next, test.Found, test.StopChanging)
        {
            IsByFeel = test.IsByFeel, IsFurther = test.IsByFeel && test.Results is [.., var last] && last.Who != test.Now && TestDrive.IsSame(last.Who, test.Now),
            HasFurther = test.HasFurther, Number = test.Number, IsWhole = test.Now.Changes.Count == 0, IsAgain = test.Now != test.First && test.Runs.Take(test.At).Contains(test.Now), IsWayBack = test.Now == test.First && test.At > 0,
            Area = mayTell && test.Now.Changes is [var main, ..] ? main.Area : null, Complaint = test.Complaint, Also = mayTell ? test.Also : null,
            IsOnCar = test.Loaded, IsLastKept = test.IsLastKept, IsOtherSetup = test.IsOtherSetup, IsUnchanged = test.IsUnchanged, Lost = test.Lost, Answer = test.Answer, IsLiked = test.IsLiked, Either = test.Either, Felt = test.Felt, Suggested = test.Suggested,
            Tried = [.. test.Results.Select(tried => new TriedForAi(LabelOf(tried.Who, test.First, test.Runs), MayTell(tried.Who, test.First) ? tried.Who.Changes : null, tried.Found))],
            Kept = test.Runs[0] == test.First ? [] : _shelf.ChangesForAi(test.Runs[0].Sheet, test.First.Sheet)?.Where(SetupDifference.IsSetting).ToList(),
        };
    }

    /// <summary>A change on top of a restricted setup is a difference to it, so even its name stays here.</summary>
    private bool MayTell(Contender who, Contender first) => !_shelf.ForAi(first.Sheet).IsRestricted && (who.Changes.Count > 0 || !_shelf.ForAi(who.Sheet).IsRestricted);

    private string LabelOf(Contender who, Contender first, IReadOnlyList<Contender> runs) =>
        who.Changes.Count == 0 ? _shelf.ForAi(who.Sheet).Label : MayTell(who, first) ? who.Name : $"change {1 + runs.Where(other => other != first).Distinct().ToList().IndexOf(who)}";
}
