using System.Diagnostics;
using System.Text.Json;
using Wsr.App.Input;
using Wsr.App.Windows;
using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>
/// Buttons of wheel, keyboard and mouse. Owns the input thread, which exists only while a line needs it or the page is
/// open. Key combinations for this app alone are kept by Windows and need nothing running.
/// </summary>
internal sealed class ButtonService : IAppService, IButtonDesk, IInputHost
{
    /// <summary>Shorter than in the input thread: when that one says that it has stopped watching, it is not needed here any more either, and can end.</summary>
    private const double SoonEnough = 0.5, WatchSeconds = InputLoop.WatchSeconds - SoonEnough;
    private readonly IAppModel _app;
    private readonly Action<Action> _post;
    private readonly Dictionary<string, Sim> _games = new(StringComparer.OrdinalIgnoreCase);
    private readonly HotKeys _hotKeys;
    private volatile InputLoop? _loop;
    private ButtonSettings _settings = new() { Always = [] };
    private byte[] _applied = [];
    /// <summary>Programs of the quiet list. This app knows them only by name, but that is enough to notice when one runs as administrator.</summary>
    private string[] _otherGames = [];
    private ButtonPlan _always = ButtonPlan.Empty;
    private double _watchedUntil;
    private bool _chatOff;
    private string _said = "";
    private int _changed;
    // Race thread.
    private RaceInfo? _info;
    private SessionKind _session;
    private volatile Situation _situation = Situation.None;

    /// <param name="post">Runs something on the window thread soon.</param>
    /// <param name="games">Program names without ".exe", so that profiles can follow the game.</param>
    public ButtonService(IAppModel app, Action<Action> post, IEnumerable<(string Program, Sim Game)> games)
    {
        (_app, _post) = (app, post);
        foreach (var (program, game) in games) _games.TryAdd(program, game);
        _hotKeys = new HotKeys(HotKeyMoved);
        KeySender.ReadTitles();
    }

    public string Name => "Buttons";

    public ServiceState State { get; private set; } = ServiceState.Off;

    public ButtonsNow Now { get; private set; } = ButtonsNow.Empty;

    private static double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // ---- window thread ----

    public void Apply(AppSettings settings)
    {
        var (buttons, chatOff) = (settings.Buttons, settings.Chat is { Twitch: false, YouTube: false, Discord: false });
        // The active profile changes with a button press while driving. That alone must not let go of what is held.
        var content = JsonSerializer.SerializeToUtf8Bytes(new ButtonSettings { On = buttons.On, Profiles = buttons.Profiles, Devices = buttons.Devices, Always = buttons.Always, TapMilliseconds = buttons.TapMilliseconds, LongPressMilliseconds = buttons.LongPressMilliseconds }, SettingsJson.Default.ButtonSettings);
        var before = _settings.ActiveProfile;
        _settings = buttons;
        if (!_otherGames.SequenceEqual(settings.Shield.Games))
        {
            _otherGames = [.. settings.Shield.Games];
            _loop?.Know(Games());
        }
        if (content.AsSpan().SequenceEqual(_applied) && chatOff == _chatOff)
        {
            if (before != buttons.ActiveProfile) _loop?.Use(buttons, onlyProfile: true);
            return;
        }
        (_applied, _chatOff, _said, _always) = (content, chatOff, "", new ButtonPlan(buttons, null));
        _loop?.Use(buttons, onlyProfile: false);
        if (ButtonPlan.NeedsEngine(buttons)) Start();
        Update();
    }

    private void Start()
    {
        if (_loop is { Failed: false }) return;
        _loop?.Dispose();
        _loop = new InputLoop(this, Games(), _settings, _situation);
    }

    private Dictionary<string, Sim> Games()
    {
        var games = new Dictionary<string, Sim>(_games, _games.Comparer);
        foreach (var program in _otherGames) games.TryAdd(program, Sim.None);
        return games;
    }

    public bool Handle(AppCommand command)
    {
        if (command.Kind != CommandKind.ToggleButtons) return false;
        _post(() =>
        {
            _app.Settings.Buttons.On = !_app.Settings.Buttons.On;
            _app.Save(sameStep: true);
        });
        return true;
    }

    private void HotKeyMoved(InputId key, bool down)
    {
        var command = (_loop?.State?.Plan ?? _always).DirectCommand(key);
        if (command.Kind == CommandKind.None) _loop?.HotKey(key, down);
        else if (down || command.Holds) _app.Do(command with { Released = !down });
    }

    private void Update()
    {
        if (Clock > _watchedUntil && !ButtonPlan.NeedsEngine(_settings))
        {
            _loop?.Dispose();
            _loop = null;
        }
        var state = _loop?.State ?? new InputState(ButtonsNow.Empty, _always, [.. _always.HotKeys(mayType: true)], KeyBarrier.None, "", HooksRefused: false, []);
        // While the chat is off, its keys belong to other programs.
        _hotKeys.Use([.. state.HotKeys.Where(key => !_chatOff || !state.Plan.DirectCommand(key).IsForChat)]);
        var problems = Problems(state);
        Now = state.Now with { Problems = problems };
        State = Describe(state.Now, problems);
        if (Clock <= _watchedUntil) MainWindow.Current?.Refresh();
    }

    private List<string> Problems(InputState state)
    {
        const string otherMapper = @"Local\InputForge.SingleInstance";
        var problems = new List<string>();
        if (_loop is { Failed: true }) problems.Add("The buttons stopped after repeated errors. Switch them off and on again.");
        if (_said.Length > 0) problems.Add(_said);
        if (ButtonCheck.Waiting(_settings) is > 0 and var waiting) problems.Add($"{(waiting == 1 ? "One button that starts a program" : $"{waiting} buttons that start a program")} came with your backup and {(waiting == 1 ? "waits" : "wait")} for your yes. Open {(waiting == 1 ? "it" : "them")} in the list below.");
        if (state.Barrier != KeyBarrier.None && _settings.On) problems.Add(ButtonWords.KeysDoNotArrive(state.Now.Situation.Game.Name() is { Length: > 0 } game ? game : state.Program, state.Barrier == KeyBarrier.Protected));
        if (state.HooksRefused) problems.Add("Windows does not let this app listen to keyboard and mouse. Buttons of controllers still work. Restart the PC; if it stays like this, another program forbids it.");
        foreach (var name in state.Refused) problems.Add($"Windows does not let this app listen to {name}. Another program may keep it for itself: close that program, then plug {name} in again.");
        foreach (var key in _hotKeys.Taken) problems.Add($"Another program already uses {ButtonWords.NameOf(key)}. Choose other keys for it here, or close that program.");
        if (_settings.On && _loop is not null && Mutex.TryOpenExisting(otherMapper, out var other))
        {
            other.Dispose();
            problems.Add("InputForge is still running, so every button would act twice. Close it: this app does its work now.");
        }
        return problems;
    }

    private ServiceState Describe(ButtonsNow now, List<string> problems)
    {
        if (problems.Count > 0) return new ServiceState(_loop is { Failed: true } ? Health.Broken : Health.Attention, problems[0][..(problems[0].IndexOf(". ", StringComparison.Ordinal) is > 0 and var end ? end + 1 : problems[0].Length)]);
        if (!_settings.On) return new ServiceState(Health.Off, "Off");
        var profile = _settings.Profiles.Find(each => each.Name == now.Profile);
        // The key combinations for this app are there from the start: they are no sign that the driver has set up anything.
        var lines = (profile?.Mappings ?? []).Concat(_settings.Always.Where(line => !line.Input.StartsWith("Key:", StringComparison.OrdinalIgnoreCase))).Count(line => line.On);
        if (now.Missing.Count > 0) return new ServiceState(Health.Waiting, $"{_settings.Devices.Find(device => device.Id == now.Missing[0])?.Name ?? "A controller"} is not connected.");
        if (lines == 0) return new ServiceState(Health.Off, "Nothing set up yet");
        var ready = $"{Format.Count(lines, "button")} ready";
        return new ServiceState(Health.Good, _settings.Profiles.Count > 1 && profile is not null ? $"{profile.Name}: {ready}" : ready);
    }

    // ---- the page ----

    public void Watch()
    {
        // The page draws with every move of the mouse; telling the input thread now and then is enough.
        if (_loop is not null && _watchedUntil - Clock > WatchSeconds - SoonEnough) return;
        _watchedUntil = Clock + WatchSeconds;
        Start();
        _loop!.Watch();
    }

    public void Listen(ListenFor what, Action<string> heard)
    {
        Watch();
        _loop!.Listen(what, (answer, _) => _post(() =>
        {
            heard(answer);
            MainWindow.Current?.Refresh();
        }));
    }

    public void StopListening() => _loop?.StopListening();

    public void UseProfile(string name)
    {
        // Also when it is the last one chosen by hand already: another one may be in use because of its rule.
        _loop?.ChooseProfile(name);
        ((IInputHost)this).ProfileChosen(name);
    }

    public void Assign(InputDevice entry)
    {
        Watch();
        _loop!.Listen(ListenFor.Controller, (_, device) => _post(() =>
        {
            var devices = _app.Settings.Buttons.Devices;
            if (device is null || devices.Find(known => known.Id == entry.Id) is not { } known) return;
            DeviceMatcher.Assign(devices, known, device);
            _app.Save();
        }));
    }

    // ---- other threads ----

    void IInputHost.Do(AppCommand command) => _app.Do(command);

    void IInputHost.Changed()
    {
        // One visit to the window thread is enough for everything that happens until then.
        if (Interlocked.Exchange(ref _changed, 1) == 1) return;
        _post(() =>
        {
            Interlocked.Exchange(ref _changed, 0);
            Update();
        });
    }

    void IInputHost.ProfileChosen(string name) => _post(() =>
    {
        var buttons = _app.Settings.Buttons;
        if (buttons.Profiles.Find(profile => profile.Name == name) is not { } chosen || !ProfileChooser.IsManual(chosen)) return;
        buttons.ActiveProfile = name;
        _app.Save(sameStep: true);
    });

    void IInputHost.Learned(string id, FoundDevice device) => _post(() =>
    {
        if (_app.Settings.Buttons.Devices.Find(known => known.Id == id) is not { } entry || DeviceMatcher.Knows(entry, device)) return;
        DeviceMatcher.Learn(entry, device);
        _app.Save(sameStep: true);
    });

    void IInputHost.Say(string problem) => _post(() =>
    {
        if (_said == problem) return;
        _said = problem;
        Update();
    });

    /// <summary>On the race thread after every frame: notices another session or car.</summary>
    public void Follow(RaceState race)
    {
        if (ReferenceEquals(race.Info, _info) && race.Session.Kind == _session) return;
        (_info, _session) = (race.Info, race.Session.Kind);
        var situation = new Situation(race.Info.Sim, race.Session.Kind, race.Info.PlayerCar.Path, race.Info.Driver(race.Me)?.ClassName ?? "", race.Info.PlayerCar.Name);
        if (situation == _situation) return;
        _situation = situation;
        _loop?.Follow(situation);
    }

    public void Dispose()
    {
        _loop?.Dispose();
        _loop = null;
        _hotKeys.Dispose();
    }
}
