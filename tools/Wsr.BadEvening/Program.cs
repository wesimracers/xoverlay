using System.Diagnostics;
using System.Globalization;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using Wsr.Core.Drawing;

namespace Wsr.BadEvening;

/// <summary>
/// The finished app beside a pretend game on an evening on which everything goes wrong: the game and the app fall over, the PC
/// sleeps, the screen changes, the disk is full, files are broken, windows jump in front. After every accident all must be as
/// before within seconds. Only for a machine that is thrown away afterwards.
/// <para>Usage: app=wesimracers.exe game=folder of Wsr.Pretender.exe stranger=Wsr.Strangers.exe data=folder out=folder [sim=iracing|lmu|rf2] [minutes=60] [seed=1] [only=event,event] [calm=8..40]</para>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        // Real pixels, whatever the scaling is.
        Win.SetProcessDpiAwarenessContext(-4);
        AppDomain.CurrentDomain.UnhandledException += (_, crash) => Console.WriteLine("THE EVENING ITSELF FELL OVER " + crash.ExceptionObject);
        string Option(string name, string usual) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..] ?? usual;
        using var evening = new Evening(Option("app", "wesimracers.exe"), Option("game", "."), Option("stranger", ""), Option("data", "data"), Option("out", "out"), Option("sim", "iracing"), int.Parse(Option("seed", "1")),
            Option("only", ""), Option("calm", "8..40"), Option("not", ""), Option("first", "no") == "yes", Option("nogame", "no") == "yes", Option("internet", "") == "bad") { IsReplay = Option("replay", "no") == "yes", HasLowerRights = Option("lower", "no") == "yes" };
        return evening.Run(double.Parse(Option("minutes", "60")));
    }
}

internal sealed class Evening : IDisposable
{
    private const uint OpenMessage = 0x8003, QuitMessage = 0x8004;
    private const string HostClass = "wesimracers.host", OverlayClass = "wesimracers.overlay", SettingsClass = "wesimracers.window";
    private static readonly string[] Overlays = ["relative", "standings", "rpm", "fuel", "tyres", "weather", "sectors", "info", "delta", "inputs", "now", "strategy", "map", "alerts", "engineer", "radar", "wind"];
    private readonly string _exe, _games, _stranger, _data, _out, _sim, _program;
    private readonly Random _random;
    private readonly StreamWriter _diary, _numbers;
    private readonly List<string> _problems = [];
    private readonly Dictionary<string, int> _logged = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly string[] _only, _not;
    private readonly (int From, int To) _calm;
    private readonly (int Width, int Height) _screen = Win.Screen;
    private readonly List<(int Width, int Height)> _modes = Win.Modes();
    private Process? _app, _game;
    private double _appSince, _gameSince, _raceBegan, _exempt;
    private int _race, _raceSeconds, _starts;
    private bool _stop, _gameStands, _appStands, _screenIsOdd, _settingsOpen;
    private Dictionary<string, Win.Place>? _places;
    private long _logAt;
    private double _slowestHost, _slowestOverlay;
    private readonly List<double> _back = [];
    private readonly Lock _writing = new();
    private readonly BadInternet? _internet;
    /// <summary>The game plays a replay that somebody has saved.</summary>
    public bool IsReplay { get; init; }
    /// <summary>The game has all rights and the app has not, as with somebody who starts his game as administrator.</summary>
    public bool HasLowerRights { get; init; }

    private Process NewApp() => HasLowerRights ? Lower.Start(_exe, "--data", _data, "--background", "--no-sound") : Process.Start(new ProcessStartInfo(_exe, ["--data", _data, "--background", "--no-sound"]) { UseShellExecute = false })!;

    public Evening(string exe, string games, string stranger, string data, string folder, string sim, int seed, string only, string calm, string not, bool isFirst, bool isAlone, bool hasBadInternet = false)
    {
        _isAlone = isAlone;
        (_exe, _games, _stranger, _data, _out, _sim, _random) = (Path.GetFullPath(exe), Path.GetFullPath(games), stranger.Length > 0 ? Path.GetFullPath(stranger) : "", Path.GetFullPath(data), Path.GetFullPath(folder), sim, new Random(seed));
        _program = Path.Combine(_games, sim switch { "lmu" => "Le Mans Ultimate.exe", "rf2" => "rFactor2.exe", _ => "iRacingSim64DX11.exe" });
        _only = only.Split(',', StringSplitOptions.RemoveEmptyEntries);
        _not = not.Split(',', StringSplitOptions.RemoveEmptyEntries);
        _calm = calm.Split("..") is [var from, var to] ? (int.Parse(from), int.Parse(to)) : (8, 40);
        Directory.CreateDirectory(_out);
        Directory.CreateDirectory(_data);
        File.Copy(Path.Combine(_games, "Wsr.Pretender.exe"), _program, overwrite: true);
        _diary = new StreamWriter(Path.Combine(_out, "evening.txt")) { AutoFlush = true };
        _numbers = new StreamWriter(Path.Combine(_out, "numbers.csv")) { AutoFlush = true };
        _numbers.WriteLine("minute,start,private_mb,working_mb,handles,gdi,user,threads,cpu_percent,overlays,slowest_overlay_ms,slowest_window_ms");
        if (!isFirst && !File.Exists(Path.Combine(_data, "settings.json"))) File.WriteAllText(Path.Combine(_data, "settings.json"), hasBadInternet ? BadInternet.Settings(Settings()) : Settings());
        if (hasBadInternet) _internet = new BadInternet(_data, seed, Say);
    }

    private static string Settings() => $$"""
        {
          "general": { "firstRunDone": true, "startHidden": true, "checkForUpdates": false },
          "look": { "calmWhenBusy": true },
          "overlays": { {{string.Join(", ", Overlays.Select(id => $$"""
            "{{id}}": { "on": true }
            """))}} },
          "engineer": { "on": true, "warningAccepted": 1, "talkLevel": "Talkative" },
          "stream": { "garageCover": true, "page": { "on": true, "overlays": { "standings": { "on": true }, "relative": { "on": true }, "fuel": { "on": true }, "map": { "on": true } } }, "hideStrategy": false, "port": 8765 },
          "buttons": { "on": true, "activeProfile": "Default", "profiles": [ { "name": "Default", "mappings": [
            { "input": "Key:F13", "action": { "kind": "SendKeys", "keys": "F14" } }, { "input": "Key:F15", "action": { "kind": "SendKeys", "keys": "Ctrl+Shift+F16" } } ] } ],
            "always": [ { "input": "Key:Ctrl+Alt+F1", "action": { "kind": "App", "command": "mark" } }, { "input": "Key:Ctrl+Alt+F2", "action": { "kind": "App", "command": "save-evidence" } },
              { "input": "Key:Ctrl+Alt+F3", "action": { "kind": "App", "command": "toggle-all-overlays" } }, { "input": "Key:Ctrl+Alt+F4", "action": { "kind": "App", "command": "quick-ask:fuel" } },
              { "input": "Key:Ctrl+Alt+F5", "action": { "kind": "App", "command": "talk" } }, {{string.Join(", ", Commands.Select((command, i) => $$"""
            { "input": "Key:{{NameOf(i)}}", "action": { "kind": "App", "command": "{{command}}" } }
            """))}} ] },
          "layouts": [ { "name": "Night", "when": { "sessions": ["Practice"] }, "overlays": { "fuel": { "on": true }, "map": { "on": true } } } ]
        }
        """;

    /// <summary>Everything a button can do, besides what ends the app or opens its window.</summary>
    private static readonly string[] Commands =
    [
        "repeat-last", "quiet-engineer", "prove-it", "confirm", "dismiss", "next-test-step", "better-than-before", "same-as-before", "worse-than-before", "record-reply", "send-reply", "read-chat", "silence-chat",
        "protection-off", "protection-on", "toggle-buttons", "toggle-braking-sound", "start-recording", "toggle-all-overlays", "switch-layout:<next>", "edit-layout", "toggle-overlay:relative", "toggle-overlay:map", "toggle-overlay:standings",
        "quick-ask:gap-ahead", "quick-ask:pit", "quick-ask:weather", "quick-ask:losing-time", "quick-ask:what-did-i-miss", "quick-ask:drink",
    ];

    /// <summary>These stay as they are until they are pressed once more.</summary>
    private static readonly string[] Switches = ["toggle-buttons", "toggle-braking-sound", "toggle-all-overlays", "switch-layout:<next>", "edit-layout", "toggle-overlay:relative", "toggle-overlay:map", "toggle-overlay:standings"];

    /// <summary>Ctrl+Alt+F6..F11, Ctrl+Shift+F1..F12, Alt+Shift+F1..F12.</summary>
    private static (int One, int Two, int Key) KeysOf(int i) => i < 6 ? (0x11, 0x12, 0x75 + i) : i < 18 ? (0x11, 0x10, 0x70 + i - 6) : (0x12, 0x10, 0x70 + i - 18);

    private static string NameOf(int i) => KeysOf(i) is var (one, two, key) ? $"{(one == 0x11 ? "Ctrl" : "Alt")}+{(two == 0x12 ? "Alt" : "Shift")}+F{key - 0x6F}" : "";

    private void Press(int i, int milliseconds)
    {
        var (one, two, key) = KeysOf(i);
        Win.Key(one, true);
        Win.Key(two, true);
        Win.Key(key, true);
        Thread.Sleep(milliseconds);
        Win.Key(key, false);
        Win.Key(two, false);
        Win.Key(one, false);
    }

    // ---- the diary ----

    private double Minutes => _clock.Elapsed.TotalMinutes;

    private void Say(string text)
    {
        lock (_writing)
        {
            var line = $"{Minutes,7:F2} {text}";
            _diary.WriteLine(line);
            Console.WriteLine(line);
        }
    }

    private void Problem(string text)
    {
        lock (_writing) _problems.Add($"{Minutes:F2} {text}");
        Say("PROBLEM " + text);
        Shot($"problem-{_problems.Count}");
    }

    private void Shot(string name)
    {
        try
        {
            if (_problems.Count > 40) return;
            Picture.Save(Path.Combine(_out, name + ".png"));
        }
        catch (Exception error)
        {
            Say("no picture: " + error.Message);
        }
    }

    // ---- game and app ----

    private double RaceTime => _clock.Elapsed.TotalSeconds - _raceBegan;

    private void NewRace()
    {
        _race++;
        _raceSeconds = new[] { 900, 1800, 3600, 7200 }[_random.Next(4)];
        _raceBegan = _clock.Elapsed.TotalSeconds - _random.Next(0, 300);
        _seesSince = _clock.Elapsed.TotalSeconds;
        Say($"race {_race} over {_raceSeconds / 60} minutes begins at {RaceTime:F0} s");
    }

    private void StartGame()
    {
        if (_isAlone) return;
        if (RaceTime > _raceSeconds + 200) NewRace();
        var at = RaceTime + 3;
        var scene = new[] { "busy", "dry", "drying", "rain" }[_race % 4];
        _game = Process.Start(new ProcessStartInfo(_program, [_sim, $"scene={scene}", $"seed={40 + _race}", $"race={_raceSeconds}", $"event={7000 + _race}", $"at={at:F0}", "minutes=600", $"log={Path.Combine(_out, "game.txt")}", .. IsReplay ? new[] { "replay=yes", $"speed={new[] { 1, 1, 4, 0.5 }[_random.Next(4)]}" } : []]) { UseShellExecute = false })!;
        _gameSince = _clock.Elapsed.TotalSeconds;
        // As if the driver had clicked on it.
        for (var i = 0; i < 100 && _game.MainWindowHandle == 0; i++)
        {
            Thread.Sleep(100);
            _game.Refresh();
        }
        Front();
    }

    /// <summary>Windows lets only somebody who has just got a key come to the front.</summary>
    private void Front()
    {
        if (_game is null || _game.HasExited) return;
        _game.Refresh();
        Win.Key(0x12, true);
        Win.Key(0x12, false);
        Win.SetForegroundWindow(_game.MainWindowHandle);
    }

    private void KillGame()
    {
        if (_game is { HasExited: false } game)
        {
            game.Kill();
            game.WaitForExit(5000);
        }
        _game?.Dispose();
        _game = null;
        _gameSince = _clock.Elapsed.TotalSeconds;
    }

    private void StartApp()
    {
        _starts++;
        _tookUp = false;
        _app = NewApp();
        _appSince = _clock.Elapsed.TotalSeconds;
        _settingsOpen = false;
    }

    private void KillApp()
    {
        ReadLog();
        if (_app is { HasExited: false } app)
        {
            app.Kill();
            app.WaitForExit(5000);
        }
        _app?.Dispose();
        _app = null;
    }

    private nint Host => _app is { HasExited: false } app ? Win.WindowsOf((uint)app.Id, HostClass).FirstOrDefault() : 0;

    private List<nint> OverlayWindows => _app is { HasExited: false } app ? [.. Win.WindowsOf((uint)app.Id, OverlayClass).Where(window => Win.IsWindowVisible(window) != 0)] : [];

    private bool CloseApp(double patience = 20)
    {
        if (_app is not { HasExited: false } app) return false;
        var began = _clock.Elapsed.TotalSeconds;
        Win.PostMessage(Host, QuitMessage, 0, 0);
        var ended = app.WaitForExit(TimeSpan.FromSeconds(1));
        if (!ended)
        {
            WriteStacks(app);
            ended = app.WaitForExit(TimeSpan.FromSeconds(patience));
        }
        var took = _clock.Elapsed.TotalSeconds - began;
        if (!ended) Problem($"the app did not end within {patience} s after Quit");
        else if (app.ExitCode != 0) Problem($"the app ended with {app.ExitCode} after Quit");
        else Say($"the app has closed in {took:F1} s");
        KillApp();
        return true;
    }

    /// <summary>What every thread of the app is doing now.</summary>
    private void WriteStacks(Process app)
    {
        if (_stacks++ > 8) return;
        try
        {
            File.WriteAllText(Path.Combine(_out, $"stacks-{_stacks}.txt"), Stacks.Of(app, Path.GetDirectoryName(_exe)!));
            Say($"  stacks-{_stacks}.txt tells what it was doing");
        }
        catch (Exception error)
        {
            Say("  no stacks: " + error.Message);
        }
    }

    private void Hangs(string what, Process app)
    {
        WriteStacks(app);
        Problem(what);
    }

    private int _stacks, _comebacks, _lost;
    private readonly bool _isAlone;
    /// <summary>Since when the app has seen this race without a break, on our clock.</summary>
    private double _seesSince;

    /// <summary>After a restart in the middle of a race the app must find it again.</summary>
    private void ComesBack(string after, bool isKnown)
    {
        if (!isKnown || _isAlone || RaceTime > _raceSeconds + 60) return;
        for (var began = _clock.Elapsed.TotalSeconds; _clock.Elapsed.TotalSeconds - began < 25; Thread.Sleep(200))
        {
            ReadLog();
            if (!_tookUp) continue;
            _comebacks++;
            Say($"  the race is known again, {_clock.Elapsed.TotalSeconds - _appSince:F1} s after the start of the app");
            return;
        }
        _lost++;
        Problem($"{after}: the race of before did not come back");
    }

    /// <summary>Both copies of the settings were broken: the app begins like on the first day, with its window. He goes through it and has his settings again.</summary>
    private void WalkThroughFirstStart()
    {
        if (_app is not { HasExited: false } app || Win.WindowsOf((uint)app.Id, SettingsClass).All(window => Win.IsWindowVisible(window) == 0)) return;
        Say("  both copies of the settings were broken, he sets it up again");
        CloseApp();
        var settings = Path.Combine(_data, "settings.json");
        File.Delete(settings + ".bak");
        File.WriteAllText(settings, Settings());
        StartApp();
        Settle("the settings are new");
    }

    /// <summary>Which windows of the desktop go away: "Quiet" must leave the parts of Windows alone.</summary>
    private void WatchDesktop()
    {
        foreach (var desktop in Process.GetProcessesByName("explorer"))
            using (desktop)
            {
                var there = Win.WindowsOf((uint)desktop.Id, "").Where(window => Win.IsWindowVisible(window) != 0).ToDictionary(window => window, window => $"{Win.ClassOf(window)} '{Win.TitleOf(window)}' {Win.PlaceOf(window)}");
                foreach (var (window, name) in _desktop)
                    if (!there.ContainsKey(window) && _gone.Add(name)) Say("  explorer: gone is " + name);
                _desktop = there;
            }
    }

    private Dictionary<nint, string> _desktop = [];
    private readonly HashSet<string> _gone = [];

    private bool KnowsRace => !IsReplay && _clock.Elapsed.TotalSeconds - _seesSince > 100 && GameTalks;
    private bool _tookUp;

    // ---- what has to be so ----

    private bool GameTalks
    {
        get
        {
            if (_isAlone) return false;
            if (_game is { HasExited: true } gone && !_gameStands)
            {
                Problem($"the pretend game has ended by itself with 0x{gone.ExitCode:x8}");
                StartGame();
            }
            return _game is not null && !_gameStands;
        }
    }

    /// <summary>After an accident: everything as it should be within so many seconds.</summary>
    private void Settle(string after, double patience = 30)
    {
        var began = _clock.Elapsed.TotalSeconds;
        var wanted = GameTalks && !_appStands ? 8 : 0;
        while (_clock.Elapsed.TotalSeconds - began < patience)
        {
            if (_app is null or { HasExited: true })
            {
                Problem($"the app is gone after {after}{(_app is { HasExited: true } gone ? $", exit code 0x{gone.ExitCode:x8}" : "")}");
                StartApp();
                return;
            }
            if (OverlayWindows.Count >= wanted)
            {
                _back.Add(_clock.Elapsed.TotalSeconds - began);
                Say($"  as before after {_clock.Elapsed.TotalSeconds - began:F1} s, {OverlayWindows.Count} overlays");
                CheckPlaces(after);
                return;
            }
            Thread.Sleep(100);
        }
        if (RaceTime < _raceSeconds + 150) Problem($"{patience} s after {after} there are {OverlayWindows.Count} overlays instead of {wanted}");
    }

    private void CheckPlaces(string after)
    {
        if (_screenIsOdd || Win.Screen != _screen) return;
        // Some overlays come and go with what they have to say.
        Thread.Sleep(2500);
        var now = OverlayWindows.ToDictionary(Win.TitleOf, Win.PlaceOf);
        _places ??= now;
        foreach (var (title, place) in now)
        {
            if (place.X < 0 || place.Y < 0 || place.X + place.Width > _screen.Width || place.Y + place.Height > _screen.Height) Problem($"after {after} {title} is outside of the screen: {place}");
            if (_places.TryGetValue(title, out var before) && before != place) Say($"  {title} has moved: {before} -> {place}");
            _places[title] = place;
        }
    }

    // ---- accidents ----

    private Dictionary<string, (int Weight, Action Do)> Accidents => new()
    {
        ["kill-app"] = (5, () =>
        {
            var knows = KnowsRace;
            KillApp();
            Thread.Sleep(_random.Next(0, 25_000));
            StartApp();
            Settle("the app was killed and started again");
            ComesBack("killed and started again", knows);
        }),
        ["close-app"] = (3, () =>
        {
            var knows = KnowsRace;
            CloseApp();
            Thread.Sleep(_random.Next(0, 15_000));
            StartApp();
            Settle("the app was closed and opened again");
            ComesBack("closed and opened again", knows);
        }),
        ["quick-restart"] = (3, () =>
        {
            if (_app is not { } old) return;
            Win.PostMessage(Host, QuitMessage, 0, 0);
            Thread.Sleep(_random.Next(50, 800));
            var second = Process.Start(new ProcessStartInfo(_exe, ["--data", _data, "--background", "--no-sound"]) { UseShellExecute = false })!;
            old.WaitForExit(15_000);
            Thread.Sleep(3000);
            if (second.HasExited)
            {
                Problem("closed and started again at once: no app is running");
                second.Dispose();
                StartApp();
            }
            else (_app, _appSince) = (second, _clock.Elapsed.TotalSeconds);
            Settle("a quick restart");
        }),
        ["kill-game"] = (5, () =>
        {
            KillGame();
            CheckSilence("the game fell over");
            Thread.Sleep(_random.Next(0, 30_000));
            StartGame();
            Settle("the game came back");
        }),
        ["next-race"] = (1, () =>
        {
            KillGame();
            NewRace();
            StartGame();
            Settle("the next race began");
        }),
        ["freeze-game"] = (3, () =>
        {
            Win.NtSuspendProcess(_game!.Handle);
            _gameStands = true;
            CheckSilence("the game froze");
            Thread.Sleep(_random.Next(0, 25_000));
            Win.NtResumeProcess(_game.Handle);
            _gameStands = false;
            Settle("the game went on");
        }),
        ["sleep"] = (3, () =>
        {
            Win.NtSuspendProcess(_game!.Handle);
            Win.NtSuspendProcess(_app!.Handle);
            (_gameStands, _appStands) = (true, true);
            Thread.Sleep(_random.Next(5000, 90_000));
            Win.NtResumeProcess(_app.Handle);
            Thread.Sleep(_random.Next(0, 3000));
            Win.NtResumeProcess(_game.Handle);
            (_gameStands, _appStands) = (false, false);
            Settle("the PC had slept");
        }),
        ["app-stands"] = (2, () =>
        {
            Win.NtSuspendProcess(_app!.Handle);
            _appStands = true;
            Thread.Sleep(_random.Next(2000, 40_000));
            Win.NtResumeProcess(_app.Handle);
            _appStands = false;
            Settle("the app had got no time");
        }),
        ["screen"] = (3, () =>
        {
            var modes = _modes.FindAll(mode => mode.Width >= 1024 && mode != _screen);
            if (modes.Count == 0) return;
            _screenIsOdd = true;
            for (var i = _random.Next(1, 4); i > 0; i--)
            {
                var (width, height) = modes[_random.Next(modes.Count)];
                Say($"  screen {width} x {height}: {Win.Show(width, height)}");
                Thread.Sleep(_random.Next(3) == 0 ? _random.Next(20, 300) : _random.Next(1500, 6000));
                if (_random.Next(2) == 0) CheckInside();
            }
            Say($"  screen back: {Win.Show(_screen.Width, _screen.Height)}");
            Thread.Sleep(1500);
            _screenIsOdd = false;
            Settle("the screen had changed");
        }),
        ["scale"] = (2, () =>
        {
            const uint logicalDpiOverride = 0x009F;
            var steps = _random.Next(1, 4);
            Win.SystemParametersInfo(logicalDpiOverride, unchecked((uint)steps), 0, 1);
            Thread.Sleep(_random.Next(1500, 8000));
            Say($"  scaling {steps} steps up");
            Shot($"scale-{_starts}-{steps}");
            Win.SystemParametersInfo(logicalDpiOverride, 0, 0, 1);
            Thread.Sleep(1500);
            Settle("the scaling had changed");
        }),
        ["popup"] = (3, () =>
        {
            if (_stranger.Length == 0) return;
            using var stranger = Process.Start(new ProcessStartInfo(_stranger, ["popup", "8"]) { UseShellExecute = false })!;
            Thread.Sleep(4000);
            Say($"  in front: {InFront()}, the popup is {(Win.WindowsOf((uint)stranger.Id, "Static").Exists(window => Win.IsWindowVisible(window) != 0) ? "visible" : "hidden")}");
            stranger.WaitForExit(15_000);
            Front();
            Settle("a window had jumped in front");
        }),
        ["explorer"] = (1, () =>
        {
            foreach (var explorer in Process.GetProcessesByName("explorer")) explorer.Kill();
            Thread.Sleep(6000);
            if (Process.GetProcessesByName("explorer").Length == 0) Process.Start("explorer.exe");
            Thread.Sleep(4000);
            Front();
            Settle("the taskbar had fallen over");
        }),
        ["dwm"] = (1, () =>
        {
            Shot($"dwm-{_starts}-before");
            foreach (var dwm in Process.GetProcessesByName("dwm")) dwm.Kill();
            Thread.Sleep(5000);
            Front();
            Settle("Windows' picture had fallen over");
            Shot($"dwm-{_starts}-after");
        }),
        ["disk-full"] = (2, () =>
        {
            var drive = new DriveInfo(Path.GetPathRoot(_data)!);
            var ballast = Path.Combine(drive.Name, "ballast");
            try
            {
                using (var file = new FileStream(ballast, FileMode.Create)) file.SetLength(Math.Max(1, drive.AvailableFreeSpace - _random.Next(0, 200_000)));
            }
            catch (IOException error)
            {
                Say("  " + error.Message);
            }
            Say($"  {new DriveInfo(drive.Name).AvailableFreeSpace} bytes are free");
            _seesSince = double.PositiveInfinity;
            var before = _random.Next(2) == 0;
            if (before) Thread.Sleep(_random.Next(10_000, 60_000));
            else
            {
                CloseApp();
                StartApp();
                Settle("a start on a full disk");
                Thread.Sleep(_random.Next(5000, 20_000));
            }
            File.Delete(ballast);
            Settle("the disk had been full");
        }),
        ["read-only"] = (2, () =>
        {
            // Nothing can be written, or nothing can be opened at all.
            _seesSince = double.PositiveInfinity;
            Icacls("/deny", _random.Next(3) == 0 ? "*S-1-1-0:(OI)(CI)(W,D)" : "*S-1-1-0:(OI)(CI)(WD,AD,WEA,WA,DE,DC)");
            if (_random.Next(2) == 0) Thread.Sleep(_random.Next(10_000, 40_000));
            else
            {
                CloseApp();
                StartApp();
                Settle("a start in a folder that is read-only");
                Thread.Sleep(5000);
            }
            Icacls("/remove:d", "*S-1-1-0");
            Settle("the folder had been read-only");
        }),
        ["busy-pc"] = (2, () =>
        {
            using var over = new CancellationTokenSource();
            var threads = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() => { while (!over.IsCancellationRequested) Thread.SpinWait(1000); })).ToList();
            threads.ForEach(thread => thread.Start());
            _exempt = double.PositiveInfinity;
            if (_random.Next(3) > 0)
            {
                var knows = KnowsRace;
                KillApp();
                Thread.Sleep(_random.Next(0, 5000));
                StartApp();
                Settle("a start on a busy PC", 60);
                ComesBack("a start on a busy PC", knows);
            }
            else Thread.Sleep(_random.Next(5000, 30_000));
            over.Cancel();
            threads.ForEach(thread => thread.Join());
            _exempt = _clock.Elapsed.TotalSeconds + 2;
            Settle("the PC had been busy");
        }),
        ["clock"] = (1, () =>
        {
            var (real, since) = (DateTime.UtcNow, Stopwatch.GetTimestamp());
            Win.SetClock(real.AddMinutes(_random.Next(-600, 600)));
            Thread.Sleep(_random.Next(4000, 20_000));
            Win.SetClock(real + Stopwatch.GetElapsedTime(since));
            Settle("the clock had jumped");
        }),
        ["other-desktop"] = (2, () =>
        {
            var (key, holds) = (0x7C, _random.Next(2) == 0);
            if (holds) Win.Key(key, true);
            Thread.Sleep(200);
            Say($"  another desktop: {Win.OtherDesktop(_random.Next(300, 5000))}");
            if (holds) Win.Key(key, false);
            Thread.Sleep(1500);
            if (Win.KeysDown() is { Count: > 0 } keys) Problem($"after a security question these keys are down: {string.Join(' ', keys)}");
            Front();
            Settle("Windows had asked something");
        }),
        ["broken-files"] = (3, () =>
        {
            if (_random.Next(2) == 0) KillApp();
            else CloseApp();
            Break();
            _seesSince = _clock.Elapsed.TotalSeconds;
            StartApp();
            Settle("files were broken");
            WalkThroughFirstStart();
        }),
        ["end-of-windows"] = (2, () =>
        {
            const uint asks = 0x11, ends = 0x16;
            var (host, began, knows) = (Host, Stopwatch.GetTimestamp(), KnowsRace);
            Win.SendMessageTimeout(host, asks, 0, 0, 0, 5000, out var may);
            var answered = Win.SendMessageTimeout(host, ends, 1, 0, 0, 20_000, out _) != 0;
            var took = Stopwatch.GetElapsedTime(began).TotalSeconds;
            Say($"  may Windows end: {may}, {(answered ? "ready" : "NOT ready")} after {took:F1} s");
            if (!answered || took > 5) Problem($"the end of Windows took {took:F1} s, Windows waits for 5");
            KillApp();
            Thread.Sleep(_random.Next(0, 5000));
            StartApp();
            Settle("Windows had ended");
            ComesBack("Windows had ended", knows);
        }),
        ["keys"] = (3, () =>
        {
            Win.Key(0x7C, true);
            Thread.Sleep(_random.Next(100, 1500));
            var held = Win.GetAsyncKeyState(0x7D) < 0;
            Say($"  F13 is held, the app holds F14: {held}");
            var kind = _random.Next(3);
            if (kind == 0) CloseApp();
            if (kind == 1) KillApp();
            Win.Key(0x7C, false);
            Thread.Sleep(500);
            if (kind == 1 && Win.GetAsyncKeyState(0x7D) < 0) Say("  the app was killed, and F14 stays down");
            if (_app is null) StartApp();
            Settle("keys were held");
            Thread.Sleep(1000);
            if (Win.KeysDown() is { Count: > 0 } keys)
            {
                Problem($"{new[] { "closed", "killed", "running" }[kind]}: these keys stay down: {string.Join(' ', keys)}");
                foreach (var key in keys) Win.Key(key, false);
            }
        }),
        ["commands"] = (4, () =>
        {
            for (var i = _random.Next(1, 6); i > 0; i--)
            {
                var which = _random.Next(5);
                if (which == 2) which = 0;
                Win.Key(0x11, true);
                Win.Key(0x12, true);
                Win.Key(0x70 + which, true);
                Thread.Sleep(which == 4 ? _random.Next(100, 3000) : 60);
                Win.Key(0x70 + which, false);
                Win.Key(0x12, false);
                Win.Key(0x11, false);
                Thread.Sleep(_random.Next(100, 1500));
            }
            Settle("some commands");
        }),
        ["buttons"] = (5, () =>
        {
            var pressed = new Dictionary<int, int>();
            var said = new List<string>();
            for (var n = _random.Next(5, 40); n > 0; n--)
            {
                var i = _random.Next(Commands.Length);
                // With the buttons off the other lines do nothing.
                if (Commands[i] == "toggle-buttons" && _random.Next(3) > 0) continue;
                said.Add(Commands[i]);
                pressed[i] = pressed.GetValueOrDefault(i) + 1;
                Press(i, Commands[i] == "record-reply" ? _random.Next(100, 3000) : _random.Next(40, 200));
                Thread.Sleep(_random.Next(20, 900));
            }
            Say($"  {string.Join(", ", said)}");
            foreach (var (i, times) in pressed)
                if (Switches.Contains(Commands[i]) && times % 2 == 1)
                {
                    Press(i, 80);
                    Thread.Sleep(400);
                }
            Thread.Sleep(1500);
            Settle("many buttons");
            if (Win.KeysDown() is { Count: > 0 } keys) Problem($"after many buttons these keys are down: {string.Join(' ', keys)}");
        }),
        ["other-game"] = (3, () =>
        {
            // The game hangs or has gone, and he drives in another one.
            var (other, name) = _sim == "lmu" ? ("iracing", "iRacingSim64DX11.exe") : ("lmu", "Le Mans Ultimate.exe");
            var hangs = _random.Next(2) == 0;
            Say(hangs ? $"  this game hangs for good, he starts {other}" : $"  he closes this game and starts {other}");
            if (hangs)
            {
                Win.NtSuspendProcess(_game!.Handle);
                _gameStands = true;
            }
            else KillGame();
            _seesSince = double.PositiveInfinity;
            CheckSilence("the game had gone");
            var program = Path.Combine(_games, name);
            File.Copy(Path.Combine(_games, "Wsr.Pretender.exe"), program, overwrite: true);
            using (var second = Process.Start(new ProcessStartInfo(program, [other, "scene=busy", $"seed={_random.Next(100)}", "race=3600", $"event={9000 + _starts}", "at=600", "minutes=600"]) { UseShellExecute = false })!)
            {
                var began = _clock.Elapsed.TotalSeconds;
                while (OverlayWindows.Count < 8 && _clock.Elapsed.TotalSeconds - began < 30) Thread.Sleep(100);
                if (OverlayWindows.Count < 8) Problem($"{(hangs ? "one game hangs, and the other" : "the other game")} is not seen: {OverlayWindows.Count} overlays after 30 s");
                else Say($"  the other game is there after {_clock.Elapsed.TotalSeconds - began:F1} s");
                Thread.Sleep(_random.Next(5000, 40_000));
                second.Kill();
                second.WaitForExit(5000);
            }
            if (hangs)
            {
                Win.NtResumeProcess(_game!.Handle);
                _gameStands = false;
            }
            else
            {
                Thread.Sleep(_random.Next(0, 5000));
                StartGame();
            }
            Front();
            Settle("he is back in the first game");
            _seesSince = _clock.Elapsed.TotalSeconds;
        }),
        ["menu"] = (3, () =>
        {
            _settingsOpen = true;
            Win.PostMessage(Host, OpenMessage, 0, 0);
            Thread.Sleep(1500);
            if (_app is { HasExited: false } app && Win.WindowsOf((uint)app.Id, SettingsClass).FirstOrDefault() is not 0 and var window)
            {
                for (var i = _random.Next(5, 40); i > 0; i--)
                {
                    var (x, y) = (_random.Next(20, 190), _random.Next(115, 740));
                    Click(window, x, y);
                    Thread.Sleep(_random.Next(30, 500));
                    for (var n = _random.Next(0, 12); n > 0; n--)
                    {
                        if (_random.Next(2) == 0) Win.PostMessage(window, 0x200, 0, At(_random.Next(230, 1150), _random.Next(20, 780)));
                        else Win.PostMessage(window, 0x20A, unchecked((nint)(uint)(_random.Next(-5, 6) * 120 << 16)), 0);
                        Thread.Sleep(_random.Next(5, 80));
                    }
                }
                Win.PostMessage(window, 0x10, 0, 0);
                Thread.Sleep(500);
            }
            else Problem("the settings did not open");
            Front();
            Settle("he looked through all pages");
            _settingsOpen = false;

            static nint At(int x, int y) => (y << 16) | (x & 0xFFFF);

            static void Click(nint window, int x, int y)
            {
                Win.PostMessage(window, 0x200, 0, At(x, y));
                Win.PostMessage(window, 0x201, 1, At(x, y));
                Thread.Sleep(30);
                Win.PostMessage(window, 0x202, 0, At(x, y));
            }
        }),
        ["letters"] = (2, () =>
        {
            // What Windows tells all windows when something about the PC changes.
            (uint Letter, nint W)[] letters = [(0x1E, 0), (0x1A, 0), (0x15, 0), (0x31A, 0), (0x218, 4), (0x218, 7), (0x218, 0x12), (0x219, 7), (0x7E, 32), (0x1D, 0), (0x31E, 0), (0x320, 0), (0x51, 0), (0x41, 0), (0x47, 0), (0x46, 0), (0x5, 0), (0x2B1, 7), (0x2B1, 8)];
            var windows = Win.WindowsOf((uint)_app!.Id, "");
            for (var i = _random.Next(5, 60); i > 0; i--)
            {
                var (letter, w) = letters[_random.Next(letters.Length)];
                Win.PostMessage(_random.Next(3) == 0 ? Host : windows[_random.Next(windows.Count)], letter, w, 0);
                Thread.Sleep(_random.Next(1, 60));
            }
            Settle("letters of Windows");
        }),
        ["asked-to-close"] = (2, () =>
        {
            // As "taskkill" or a program that starts and stops others with the game asks it: not killed, only asked.
            var knows = KnowsRace;
            var app = _app!;
            var windows = Win.WindowsOf((uint)app.Id, "");
            var one = _random.Next(2) == 0;
            app.Refresh();
            if (one) Say($"  its main window '{Win.TitleOf(app.MainWindowHandle)}' is asked to close: {app.CloseMainWindow()}");
            else foreach (var window in windows) Win.PostMessage(window, 0x10, 0, 0);
            var began = _clock.Elapsed.TotalSeconds;
            if (app.WaitForExit(10_000)) Say($"  asked to close, it ended after {_clock.Elapsed.TotalSeconds - began:F1} s with {app.ExitCode}");
            else Problem($"{(one ? "its main window was" : "all its windows were")} asked to close: it still runs after 10 s, with {OverlayWindows.Count} overlays and {(Host == 0 ? "without" : "with")} its host window");
            KillApp();
            StartApp();
            Settle("it was asked to close");
            ComesBack("asked to close", knows);
        }),
        ["three-starts"] = (2, () =>
        {
            CloseApp();
            var all = Enumerable.Range(0, 3).Select(_ =>
            {
                Thread.Sleep(_random.Next(0, 300));
                return Process.Start(new ProcessStartInfo(_exe, ["--data", _data, "--background", "--no-sound"]) { UseShellExecute = false })!;
            }).ToList();
            _settingsOpen = true;       // a second start shows the window of the first
            _appSince = _clock.Elapsed.TotalSeconds;
            Thread.Sleep(9000);
            var left = all.FindAll(one => !one.HasExited);
            if (left.Count != 1) Problem($"three starts at once: {left.Count} are running");
            _starts++;
            _tookUp = false;
            _app = left.FirstOrDefault();
            if (_app is null) StartApp();
            else foreach (var window in Win.WindowsOf((uint)_app.Id, SettingsClass)) Win.PostMessage(window, 0x10, 0, 0);
            Thread.Sleep(500);
            _settingsOpen = false;
            Front();
            Settle("three starts at once");
        }),
        ["settings"] = (3, () =>
        {
            _settingsOpen = true;
            Win.PostMessage(Host, OpenMessage, 0, 0);
            Thread.Sleep(2000);
            if (_app is { HasExited: false } app && Win.WindowsOf((uint)app.Id, SettingsClass).FirstOrDefault() is not 0 and var window)
            {
                for (var i = _random.Next(1, 12); i > 0; i--)
                {
                    switch (_random.Next(4))
                    {
                        case 0: Win.SetWindowPos(window, 0, _random.Next(-500, 1500), _random.Next(-300, 900), _random.Next(1, 2500), _random.Next(1, 1600), 0x14); break;
                        case 1: Win.ShowWindow(window, _random.Next(2) == 0 ? 6 : 9); break;
                        case 2: Win.ShowWindow(window, 3); break;
                        default: Win.PostMessage(window, 0x20A, unchecked((nint)(uint)(-120 << 16)), 0); break;
                    }
                    Thread.Sleep(_random.Next(5, 400));
                }
                Win.PostMessage(window, 0x10, 0, 0);
                Thread.Sleep(500);
            }
            else Problem("the settings did not open");
            Front();
            Settle("the settings were open");
            _settingsOpen = false;
        }),
        ["drive-gone"] = (2, () =>
        {
            // The data lie on a USB stick or in the network, and it is away for a while.
            _seesSince = double.PositiveInfinity;
            Say($"  the drive goes: {Disk("detach vdisk")}");
            var starts = _random.Next(3) == 0;
            Thread.Sleep(_random.Next(5000, 60_000));
            if (starts)
            {
                CloseApp();
                StartApp();
                Settle("a start without the drive", 60);
                Thread.Sleep(_random.Next(2000, 15_000));
            }
            Say($"  the drive is back: {Disk("attach vdisk")}");
            Thread.Sleep(3000);
            Settle("the drive had been away");
            if (!starts || _app is null) return;
            // Without its folder it began like on the first day.
            CloseApp();
            StartApp();
            Settle("the drive is there again");
        }),
        ["folders-gone"] = (1, () =>
        {
            foreach (var name in (string[])["knowledge", "history", "summaries", "costs", "voice", "notes"])
                if (_random.Next(2) == 0 && Directory.Exists(Path.Combine(_data, name)))
                    try
                    {
                        Directory.Delete(Path.Combine(_data, name), true);
                        Say("  deleted: " + name);
                    }
                    catch (IOException error)
                    {
                        Say("  " + error.Message);
                    }
            Thread.Sleep(_random.Next(5000, 40_000));
            Settle("folders had been deleted");
        }),
        ["memory"] = (1, () =>
        {
            var blocks = new List<nint>();
            for (var i = 0; i < 64 && new PerformanceNow().FreeMb > 600; i++)
            {
                const int size = 256 << 20;
                var block = Marshal.AllocHGlobal(size);
                unsafe { for (var at = 0; at < size; at += 4096) ((byte*)block)[at] = 1; }
                blocks.Add(block);
            }
            Say($"  {blocks.Count * 256} MB taken, {new PerformanceNow().FreeMb} MB are free");
            Thread.Sleep(_random.Next(5000, 20_000));
            blocks.ForEach(Marshal.FreeHGlobal);
            Settle("the memory had been full");
        }),
    };

    private string Disk(string what)
    {
        var script = Path.Combine(_out, "disk.txt");
        File.WriteAllText(script, $"select vdisk file=\"D:\\small.vhdx\"\n{what}\n");
        using var tool = Process.Start(new ProcessStartInfo("diskpart", ["/s", script]) { UseShellExecute = false, RedirectStandardOutput = true })!;
        var said = tool.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        tool.WaitForExit(30_000);
        return said.LastOrDefault() ?? "";
    }

    /// <summary>Without a game nothing old may stand on the screen.</summary>
    private void CheckSilence(string after)
    {
        var began = _clock.Elapsed.TotalSeconds;
        while (_clock.Elapsed.TotalSeconds - began < 6)
        {
            if (OverlayWindows.Count == 0)
            {
                Say($"  the overlays went after {_clock.Elapsed.TotalSeconds - began:F1} s");
                return;
            }
            Thread.Sleep(50);
        }
        Problem($"6 s after {after} there are still {OverlayWindows.Count} overlays: {string.Join(", ", OverlayWindows.Select(Win.TitleOf))}");
    }

    private void CheckInside()
    {
        var (width, height) = Win.Screen;
        foreach (var window in OverlayWindows)
            if (Win.PlaceOf(window) is var place && (place.X < 0 || place.Y < 0 || place.X + place.Width > width || place.Y + place.Height > height)) Say($"  on a screen of {width} x {height} {Win.TitleOf(window)} is at {place}");
    }

    private void Icacls(string what, string who)
    {
        using var tool = Process.Start(new ProcessStartInfo("icacls", [_data, what, .. who.Split(' '), "/C", "/Q"]) { UseShellExecute = false, RedirectStandardOutput = true })!;
        tool.StandardOutput.ReadToEnd();
        tool.WaitForExit();
        Say($"  icacls {what}: {tool.ExitCode}");
    }

    /// <summary>As after a power cut or on a dying disk.</summary>
    private void Break()
    {
        var files = Directory.EnumerateFiles(_data, "*", SearchOption.AllDirectories).Where(file => !file.Contains("logs")).ToList();
        for (var i = _random.Next(1, 7); i > 0 && files.Count > 0; i--)
        {
            var file = _random.Next(4) == 0 && files.Find(one => one.EndsWith("settings.json", StringComparison.Ordinal)) is { } settings ? settings : files[_random.Next(files.Count)];
            try
            {
                var bytes = File.ReadAllBytes(file);
                var how = _random.Next(6);
                switch (how)
                {
                    case 0: File.WriteAllBytes(file, bytes[..(bytes.Length / 2)]); break;
                    case 1: File.WriteAllBytes(file, new byte[bytes.Length]); break;
                    case 2: File.WriteAllBytes(file, []); break;
                    case 3:
                        for (var n = 0; n < 8 && bytes.Length > 0; n++) bytes[_random.Next(bytes.Length)] = (byte)_random.Next(256);
                        File.WriteAllBytes(file, bytes);
                        break;
                    case 4: File.Delete(file); break;
                    default: File.WriteAllBytes(file, [.. bytes, .. bytes]); break;
                }
                Say($"  {Path.GetRelativePath(_data, file)}: {new[] { "cut in half", "all zeros", "empty", "eight odd bytes", "deleted", "twice" }[how]}");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Say("  " + error.Message);
            }
        }
    }

    // ---- watching ----

    private void Watch()
    {
        var (next, busy, since) = (0.0, TimeSpan.Zero, 0.0);
        var (lastFront, frontSince) = ("", 0.0);
        while (!_stop)
        {
            Thread.Sleep(200);
            try
            {
                var now = _clock.Elapsed.TotalSeconds;
                if (_app is not { HasExited: false } app || _appStands) continue;
                var (host, overlays) = (Host, OverlayWindows);
                var isCalm = now > _exempt && now - _appSince > 3;
                if (host != 0 && Win.Answers(host, 4000) is var first && (first < 0 || first > _slowestHost))
                {
                    if (first < 0 && isCalm && !_appStands && !app.HasExited) Hangs("the window thread has not answered for 4 s", app);
                    _slowestHost = Math.Max(_slowestHost, first);
                }
                if (overlays.Count > 0 && Win.Answers(overlays[0], 4000) is var second && (second < 0 || second > _slowestOverlay))
                {
                    if (second < 0 && isCalm && !_appStands && !app.HasExited) Hangs("the race thread has not answered for 4 s", app);
                    _slowestOverlay = Math.Max(_slowestOverlay, second);
                }
                WatchDesktop();
                var front = InFront();
                if (front != lastFront)
                {
                    (lastFront, frontSince) = (front, now);
                    if (front == "wesimracers" && !_settingsOpen) Problem("the app has taken the keyboard");
                }
                if (now < next) continue;
                next = now + 10;
                ReadLog();
                app.Refresh();
                var spent = app.TotalProcessorTime;
                var share = since > _appSince ? (spent - busy).TotalSeconds / (now - since) / Environment.ProcessorCount * 100 : 0;
                (busy, since) = (spent, now);
                _numbers.WriteLine($"{Minutes:F2},{_starts},{app.PrivateMemorySize64 / 1048576.0:F1},{app.WorkingSet64 / 1048576.0:F1},{app.HandleCount},{Win.GetGuiResources(app.Handle, 0)},{Win.GetGuiResources(app.Handle, 1)},{app.Threads.Count},{share:F2},{overlays.Count},{_slowestOverlay:F1},{_slowestHost:F1}");
                (_slowestHost, _slowestOverlay) = (0, 0);
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or ArgumentException or UnauthorizedAccessException)
            {
                // It ended just now.
            }
        }
    }

    private static string InFront()
    {
        Win.GetWindowThreadProcessId(Win.GetForegroundWindow(), out var id);
        try
        {
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return "nobody";
        }
    }

    /// <summary>Everything new in the log of the app. Errors are written down once each, and counted.</summary>
    private void ReadLog()
    {
        var path = Path.Combine(_data, "logs", "wesimracers.log");
        try
        {
            lock (_writing)
            {
                if (!File.Exists(path)) return;
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length < _logAt) _logAt = 0;
                file.Position = _logAt;
                using var reader = new StreamReader(file, Encoding.UTF8, false, 4096, leaveOpen: true);
                var text = reader.ReadToEnd();
                _logAt = file.Length;
                foreach (var line in text.Split('\n'))
                {
                    var level = line.Contains(" error ", StringComparison.Ordinal) ? "error" : line.Contains(" warn ", StringComparison.Ordinal) ? "warn" : line.Contains(" info ", StringComparison.Ordinal) && _logged.Count < 400 ? "info" : "";
                    if (level.Length == 0 || line.Length < 30) continue;
                    _tookUp |= line.Contains("an earlier part of this session is taken up", StringComparison.Ordinal);
                    var what = line[24..].TrimEnd();
                    _logged[what] = _logged.GetValueOrDefault(what) + 1;
                    if (level != "info" && _logged[what] == 1) Say("LOG " + what);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A browser as OBS has one: sometimes it reads, sometimes it hangs.</summary>
    private async Task LookAtPagesAsync(int number)
    {
        var random = new Random(number);
        var buffer = new byte[1 << 16];
        while (!_stop)
        {
            try
            {
                using var page = new ClientWebSocket();
                page.Options.SetRequestHeader("Origin", "http://127.0.0.1:8765");
                await page.ConnectAsync(new Uri(number == 0 ? "ws://127.0.0.1:8765/garage-cover/live" : $"ws://127.0.0.1:8765/overlay/{new[] { "standings", "relative", "fuel", "map" }[number % 4]}/live"), default);
                for (var letters = random.Next(50, 5000); letters > 0 && !_stop; letters--)
                {
                    using var patience = new CancellationTokenSource(5000);
                    await page.ReceiveAsync(buffer, patience.Token);
                    if (random.Next(2000) == 0) await Task.Delay(random.Next(1000, 25_000));
                }
            }
            catch (Exception error) when (error is WebSocketException or OperationCanceledException or IOException)
            {
            }
            await Task.Delay(500);
        }
    }

    // ---- the evening ----

    public int Run(double minutes)
    {
        Say($"screen {_screen}, modes {string.Join(' ', _modes)}");
        NewRace();
        StartGame();
        StartApp();
        var watcher = new Thread(Watch) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        watcher.Start();
        for (var i = 0; i < 5; i++) _ = LookAtPagesAsync(i);
        Settle("the first start");
        Shot("start");
        var accidents = Accidents.Where(one => (_only.Length == 0 || _only.Contains(one.Key)) && !_not.Contains(one.Key)).ToList();
        var all = accidents.Sum(one => one.Value.Weight);
        var counts = new Dictionary<string, int>();
        while (Minutes < minutes)
        {
            Thread.Sleep(_random.Next(_calm.From * 1000, _calm.To * 1000));
            if (_problems.Count > 200) break;
            if (RaceTime > _raceSeconds + 200)
            {
                Say("the race is over");
                KillGame();
                NewRace();
                StartGame();
                Settle("the next race began");
                continue;
            }
            var pick = _random.Next(all);
            var accident = accidents.First(one => (pick -= one.Value.Weight) < 0);
            Say($"{accident.Key} at {RaceTime:F0} s of the race");
            counts[accident.Key] = counts.GetValueOrDefault(accident.Key) + 1;
            try
            {
                accident.Value.Do();
            }
            catch (Exception error)
            {
                Problem($"the evening itself fell over in {accident.Key}: {error}");
                if (_game is null or { HasExited: true }) StartGame();
                if (_app is null or { HasExited: true }) StartApp();
            }
        }
        Shot("end");
        CloseApp();
        _stop = true;
        KillGame();
        watcher.Join(3000);
        if (Win.KeysDown() is { Count: > 0 } keys) Problem($"at the end these keys are down: {string.Join(' ', keys)}");
        ReadLog();
        Say($"{_comebacks} times the race came back after a restart, {_lost} times it did not");
        Say($"{counts.Values.Sum()} accidents: {string.Join(", ", counts.OrderByDescending(one => one.Value).Select(one => $"{one.Value} {one.Key}"))}");
        _back.Sort();
        if (_back.Count > 0) Say($"back again after {_back[_back.Count / 2]:F1} s in the middle, {_back[(int)(_back.Count * 0.9)]:F1} s in nine of ten, {_back[^1]:F1} s at most");
        if (_internet is not null) Say(_internet.Report);
        Say("the log of the app:");
        foreach (var (line, times) in _logged.OrderBy(one => one.Key, StringComparer.Ordinal)) Say($"  {times} x {line}");
        Say($"{_problems.Count} problems");
        foreach (var problem in _problems) Say("  " + problem);
        return _problems.Count == 0 ? 0 : 1;
    }

    public void Dispose()
    {
        _stop = true;
        KillApp();
        KillGame();
        _diary.Dispose();
        _numbers.Dispose();
    }
}

/// <summary>What stands on the screen.</summary>
internal static unsafe partial class Picture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Head { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int A, B; public uint C, D; }

    [LibraryImport("user32")] private static partial nint GetDC(nint window);
    [LibraryImport("user32")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32")] private static partial nint CreateDIBSection(nint dc, in Head head, uint usage, out nint bits, nint section, uint offset);
    [LibraryImport("gdi32")] private static partial nint SelectObject(nint dc, nint what);
    [LibraryImport("gdi32")] private static partial int BitBlt(nint dc, int x, int y, int width, int height, nint from, int fromX, int fromY, uint how);
    [LibraryImport("gdi32")] private static partial int DeleteObject(nint what);
    [LibraryImport("gdi32")] private static partial int DeleteDC(nint dc);

    public static void Save(string path)
    {
        const uint copy = 0x00CC0020;
        var (width, height) = Win.Screen;
        var screen = GetDC(0);
        var dc = CreateCompatibleDC(screen);
        var bitmap = CreateDIBSection(dc, new Head { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 }, 0, out var bits, 0, 0);
        var before = SelectObject(dc, bitmap);
        BitBlt(dc, 0, 0, width, height, screen, 0, 0, copy);
        for (var i = 0; i < width * height; i++) ((uint*)bits)[i] |= 0xFF000000;
        using (var surface = new Surface((uint*)bits, width, height, width)) Png.Save(path, surface);
        SelectObject(dc, before);
        DeleteObject(bitmap);
        DeleteDC(dc);
        ReleaseDC(0, screen);
    }
}

internal readonly unsafe partial struct PerformanceNow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Status { public uint Length, Load; public ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, Extended; }

    [LibraryImport("kernel32")] private static partial int GlobalMemoryStatusEx(ref Status status);

    public PerformanceNow()
    {
        var status = new Status { Length = (uint)sizeof(Status) };
        GlobalMemoryStatusEx(ref status);
        FreeMb = (long)(status.Free >> 20);
    }

    public long FreeMb { get; }
}
