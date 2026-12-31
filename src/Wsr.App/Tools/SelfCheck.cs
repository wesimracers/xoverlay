using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Win32;
using Wsr.App.Clips;
using Wsr.App.Native;
using Wsr.App.Net;
using Wsr.App.Sound;
using Wsr.App.Windows;
using Wsr.Core.Backup;
using Wsr.Core.Clips;
using Wsr.Core.Drawing;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Tools;

/// <summary>
/// Tries everything the app needs from Windows and writes one plain line about each into check.txt. Started with --check
/// and a folder, on our build machine and for "Check my PC". It opens a small window for a moment and goes to the internet
/// only when it is given an address to try.
/// </summary>
internal sealed class SelfCheck
{
    private const string Name = "João 選手 é", Key = "sk-check-0123456789";
    private static readonly TimeSpan LongestRun = TimeSpan.FromSeconds(60);
    private readonly List<string> _lines = [];
    private readonly string _folder;
    private readonly CheckPage _page = new();
    /// <summary>What went wrong inside a window. The app writes it into its log and goes on, but here somebody wants to know.</summary>
    private readonly ConcurrentQueue<string> _errors = new();
    private string _trying = "";
    private bool _failed;

    private SelfCheck(string folder) => _folder = folder;

    /// <returns>1 when something does not work that must work on every PC.</returns>
    public static int Run(string folder, string address)
    {
        Directory.CreateDirectory(folder);
        var check = new SelfCheck(folder);
        Log.Written += line =>
        {
            if (line.Contains(" error ", StringComparison.Ordinal)) check._errors.Enqueue(line[..line.IndexOf('\n')]);
        };
        // Whatever hangs must not keep a build machine or a user waiting.
        using var limit = new Timer(_ => check.GiveUp(), null, LongestRun, Timeout.InfiniteTimeSpan);
        check.TryAll(address);
        return check._failed ? 1 : 0;
    }

    private void TryAll(string address)
    {
        Note("Start", () => $"ready after {(DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds:F0} ms on Windows {Environment.OSVersion.Version}, {Environment.ProcessorCount} processor cores");
        if (File.Exists(HisSettings)) Must("Settings", Settings);
        Must("Logins", Logins);
        Must("Answers from the web", () => Wait(PiecesAsync()));
        Must("Live connection", () => Wait(LiveAsync()));
        Must("Hanging up", () => Wait(HangUpAsync()));
        if (address.Length > 0) Must("Internet", () => Wait(OutsideAsync(address)));
        Note("Voices of Windows", Voices);
        Must("Settings window", OpenWindow);
        Must("Typing", Typing);
        Must("Clipboard", Clipboard);
        Must("Keys stay secret", Secret);
        Must("Screen reader", Reader);
        Must("Screen reader in an open box", ReaderInOpenBox);
        Must("List of files", Files);
        Must("Overlays", Overlay);
        Note("Icon beside the clock", TrayIcon);
        Note("Film", Film);
        MainWindow.Current?.Dispose();
        Note("Memory", Memory);
        Note("Errors", () => _errors.IsEmpty ? "none happened unseen" : throw new InvalidOperationException(string.Join(" | ", _errors)));
    }

    /// <summary>Two seconds as the graphics card makes a real clip, but of invented pictures: nobody looks at the screen for it. And then of the right half alone.</summary>
    private string Film()
    {
        const int width = 640, height = 360;
        var whole = Film(default, "film.mp4", $"{width}x{height}");
        return $"{whole}; a part of it: {Film(new ClipArea(width / 2, 0, width / 2, height), "film-part.mp4", $"{width / 2}x{height}")}";
    }

    /// <param name="size">Of the film, as the recorder says it.</param>
    private string Film(ClipArea area, string file, string size)
    {
        const int width = 640, height = 360;
        var (said, path) = (new ConcurrentQueue<string>(), Path.Combine(_folder, file));
        File.Delete(path);
        using var recorder = new ClipRecorder(new ClipOrder(5, 30, ClipQuality.Normal, Sound: true, Microphone: false, "", area), (word, what) => said.Enqueue($"{word} {what}"), (width, height));
        var picture = new uint[width * height];
        for (var i = 0; i < 150 && !said.Any(line => line.StartsWith(ClipOrder.Saved, StringComparison.Ordinal) || line.StartsWith(ClipOrder.Failed, StringComparison.Ordinal)); i++)
        {
            // Four fields of plain colour, and a white bar that walks over them.
            for (var y = 0; y < height; y++)
                for (var x = 0; x < width; x++) picture[(y * width) + x] = Math.Abs(x - (i * 8 % width)) < 12 ? 0xFFFFFFFF : (x < width / 2, y < height / 2) switch { (true, true) => 0xFFFF0000, (false, true) => 0xFF00FF00, (true, false) => 0xFF0000FF, _ => 0xFF808080 };
            recorder.Camera.Paint(picture);
            Thread.Sleep((int)Math.Max(0, (recorder.Due - CoreAudio.SoundTap.Now) / 10_000));
            recorder.Step();
            if (i == 60) recorder.Save(path);
        }
        Expect(File.Exists(path), $"no film came: {string.Join(" | ", said)}");
        Expect(said.Any(line => line.StartsWith(ClipOrder.Ready, StringComparison.Ordinal) && line.Contains($" {size} ", StringComparison.Ordinal)), $"the film is not {size}: {string.Join(" | ", said)}");
        return $"{string.Join(", ", said)}, {new FileInfo(path).Length / 1000} KB, {recorder.Missed} pictures missing";
    }

    /// <summary>Whoever starts the check may lay a copy of them beside its answers.</summary>
    private string HisSettings => Path.Combine(_folder, "settings.json");

    private string Settings()
    {
        var lost = SettingsCheck.Lost(File.ReadAllBytes(HisSettings));
        Expect(lost.Count == 0, $"what he has set would be lost or changed. A setting keeps its name and its kind: {string.Join(", ", lost.Take(12))}");
        return "are read and written as they are";
    }

    // ---- the internet ----

    /// <summary>The second half of the answer is only sent when the first has been read.</summary>
    private static async Task<string> PiecesAsync()
    {
        var heard = new TaskCompletionSource();
        using var server = new LocalServer(IPAddress.Loopback, 0, _ => new LocalAnswer(200, "text/plain", default)
        {
            Live = async (stream, stop) =>
            {
                await stream.WriteAsync("one"u8.ToArray(), stop).ConfigureAwait(false);
                await heard.Task.WaitAsync(stop).ConfigureAwait(false);
                await stream.WriteAsync("two"u8.ToArray(), stop).ConfigureAwait(false);
            },
        });
        using var web = new WinHttpWeb();
        using var answer = await web.SendAsync(WebCall.Get($"http://127.0.0.1:{server.Port}/") with { Patience = TimeSpan.FromSeconds(5) }, default).ConfigureAwait(false);
        var buffer = new byte[100];
        var first = await answer.Body.ReadAsync(buffer).ConfigureAwait(false);
        heard.SetResult();
        var rest = await answer.ReadAllAsync(default).ConfigureAwait(false);
        Expect(Encoding.ASCII.GetString(buffer, 0, first) == "one" && Encoding.ASCII.GetString(rest.Span) == "two", "the answer did not arrive piece by piece");
        return "can be read while they arrive";
    }

    /// <summary>What a voice needs: waiting for a message while others are being sent.</summary>
    private static async Task<string> LiveAsync()
    {
        const int count = 20;
        using var server = new LocalServer(IPAddress.Loopback, 0, Echo.Answer);
        using var web = new WinHttpWeb();
        await using var live = await web.ConnectAsync($"ws://127.0.0.1:{server.Port}", [new("Authorization", "Bearer check")], default).ConfigureAwait(false);
        var receiving = Task.Run(async () =>
        {
            for (var i = 0; i < count; i++)
            {
                var message = await live.ReceiveAsync(default).ConfigureAwait(false);
                Expect(message.Data.Length == 5000 && message.Data.Span[0] == i, "a message was lost or came back changed");
            }
        });
        for (var i = 0; i < count; i++)
        {
            var sound = new byte[5000];
            sound[0] = (byte)i;
            await live.SendAsync(sound, binary: true, default).ConfigureAwait(false);
        }
        await receiving.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return "works in both directions at the same time";
    }

    private static async Task<string> HangUpAsync()
    {
        using var silent = new LocalServer(IPAddress.Loopback, 0, _ => new LocalAnswer(200, "text/plain", default) { Live = (_, stop) => Task.Delay(Timeout.Infinite, stop) });
        using var web = new WinHttpWeb();
        using var stop = new CancellationTokenSource(100);
        var watch = Stopwatch.StartNew();
        try
        {
            using var answer = await web.SendAsync(WebCall.Get($"http://127.0.0.1:{silent.Port}/"), stop.Token).ConfigureAwait(false);
            await answer.ReadAllAsync(stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Expect(watch.ElapsedMilliseconds < 2000, $"took {watch.ElapsedMilliseconds} ms");
            return "a silent connection can be left at once";
        }
        throw new InvalidOperationException("the silent connection ended by itself");
    }

    private static async Task<string> OutsideAsync(string address)
    {
        using var web = new WinHttpWeb();
        using var answer = await web.SendAsync(WebCall.Get(address), default).ConfigureAwait(false);
        Expect(answer.Status is > 0 and < 500, $"{address} answered with {answer.Status}");
        return $"{address} answered with {answer.Status}";
    }

    // ---- on this PC ----

    private string Logins()
    {
        new SecretStore(_folder).Write("check", Key);
        var again = new SecretStore(_folder);
        Expect(again.Read("check") == Key, "a saved login could not be opened again");
        again.Write("check", null);
        var file = Path.Combine(_folder, CredentialFile.FileName);
        // File.WriteAllBytes(Path.Combine(_folder, "secrets.dat"), [1, 2, 3]);  // 261226-224151 CLA
        File.WriteAllBytes(file, [1, 2, 3]);  // 261226-224151 CLA
        Expect(new SecretStore(_folder).Problem.Length > 0, "a damaged file was not noticed");
        // File.Delete(Path.Combine(_folder, "secrets.dat"));  // 261226-224151 CLA
        // removed  261226-224151 CLA
        File.Delete(file);
        return "are locked with this Windows user and can be opened again";
    }

    private static string Voices()
    {
        static int Count(string place)
        {
            using var voices = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\{place}\Voices\Tokens");
            return voices?.SubKeyCount ?? 0;
        }
        var count = Math.Max(Count("Speech_OneCore"), Count("Speech"));
        Expect(count > 0, "none found. Windows adds them under Time and language, Speech");
        return $"{count} found";
    }

    private static string TrayIcon()
    {
        using var tray = new Tray(MainWindow.Current!.Handle, User32.WM_APP + 1);
        tray.Show();
        Expect(tray.Visible, "Windows did not take it");
        return "can be shown";
    }

    private static string Memory()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        var usage = new Host.Usage(() => default);
        usage.Measure(new LimitSettings(), catchesUp: false, drives: false);
        return $"{usage.MemoryMb:F1} MB in use at the end, {Process.GetCurrentProcess().Threads.Count} threads";
    }

    // ---- the settings window ----

    private string OpenWindow()
    {
        var watch = Stopwatch.StartNew();
        MainWindow.Open(new Shell([_page]), new CheckModel(), 0);
        Pump(TimeSpan.FromMilliseconds(100));
        return $"opened after {watch.ElapsedMilliseconds} ms";
    }

    private string Typing()
    {
        var field = TabTo("Name");
        foreach (var letter in Name) User32.SendMessage(field, User32.WM_CHAR, letter, 0);
        Press(field, 0x0D);
        Expect(_page.Name == Name, $"\"{Name}\" became \"{_page.Name}\"");
        return $"\"{Name}\" arrived as it was typed";
    }

    private string Secret()
    {
        const int selectAll = 1;
        var window = MainWindow.Current!.Handle;
        var copies = User32.GetClipboardSequenceNumber();
        var field = TabTo("Key");
        foreach (var letter in Key) User32.SendMessage(field, User32.WM_CHAR, letter, 0);
        User32.SendMessage(field, User32.WM_CHAR, selectAll, 0);
        User32.SendMessage(field, User32.WM_COPY, 0, 0);
        User32.SendMessage(field, User32.WM_CUT, 0, 0);
        Press(field, 0x0D);
        Expect(_page.Key == Key, "the key did not arrive as it was typed");
        Expect(User32.GetClipboardSequenceNumber() == copies, "the key could be copied out of its box");
        User32.GetWindowDisplayAffinity(window, out var hidden);
        return $"they cannot be copied out of their box, and recordings show the window {hidden switch { 0x11 => "not at all", 1 => "in black", _ => "as it is, because this Windows cannot hide it" }}";
    }

    private string Reader()
    {
        const int button = 50000, tick = 50002, box = 50004;
        var window = MainWindow.Current!.Handle;
        var heard = Beside(() => SmallReader.Listen(window));
        foreach (var (type, name) in (ReadOnlySpan<(int, string)>)[(box, "Name"), (box, "Key"), (tick, "Radio"), (button, "Save")])
            Expect(heard.Exists(thing => thing.Name == name && thing.Type == type), $"\"{name}\" is not announced. Heard: {In(heard)}");
        Expect(heard.Exists(thing => thing is { Name: "Name", Value: Name }), "the text in a box is not read");
        Expect(heard.Exists(thing => thing is { Name: "Key", Password: true }), "the box for a key is not announced as a secret one");
        Expect(!heard.Exists(thing => $"{thing.Value}{thing.Name}{thing.Help}".Contains(Key, StringComparison.Ordinal)), "a key would be read aloud");
        Expect(Beside(() => SmallReader.Press(window, "Radio", SmallReader.Switch)) && Pump(TimeSpan.FromSeconds(2), () => _page.Radio), "could not switch a switch");
        Expect(Beside(() => SmallReader.Press(window, "Save", SmallReader.Button)) && Pump(TimeSpan.FromSeconds(2), () => _page.Saved), "could not press a button");
        return $"hears {heard.Count} things on the page and can press them";
    }

    /// <summary>While somebody types, the field on the box is Windows' own and tells about itself. Only its name comes from us.</summary>
    private string ReaderInOpenBox()
    {
        TabTo("Name");
        var window = MainWindow.Current!.Handle;
        var heard = Beside(() => SmallReader.Listen(window)).FindAll(thing => thing.Name == "Name" || thing.Value == Name);
        Expect(heard is [{ Type: 50004, Name: "Name", Value: Name }], $"heard {In(heard)}");
        return "hears its name and what is in it";
    }

    private static string In(List<HeardThing> heard) => string.Join(", ", heard.Select(thing => $"{thing.Type} {thing.Name}"));

    /// <summary>Opens the real dialog. Another thread closes it, because nobody is there to choose a file.</summary>
    private static string Files()
    {
        var window = MainWindow.Current!.Handle;
        using var dialog = new FileDialog();
        dialog.Prepare("Check", "Setups|*.sto;*.svm|All files|*.*");
        using var over = new CancellationTokenSource();
        var closing = Task.Run(async () =>
        {
            while (User32.GetLastActivePopup(window) == window) await Task.Delay(50, over.Token).ConfigureAwait(false);
            await Task.Delay(500).ConfigureAwait(false);
            User32.PostMessage(User32.GetLastActivePopup(window), User32.WM_CLOSE, 0, 0);
        });
        var chosen = dialog.Show(window);
        over.Cancel();
        Expect(chosen is null && Pump(TimeSpan.FromSeconds(1), () => closing.IsCompleted) && closing.IsCompletedSuccessfully, "it did not open");
        return "opens and closes";
    }

    private static string Overlay()
    {
        var before = User32.GetForegroundWindow();
        using var overlay = new OverlayWindow("check", new Box(20, 20, 60, 30), Glass.Solid, clickThrough: false, passive: false);
        overlay.Show(true);
        Pump(TimeSpan.FromMilliseconds(100));
        var now = User32.GetForegroundWindow();
        // Somebody works on this PC meanwhile and may have clicked into another program at this very moment. Only a window of ours would be a fault of ours.
        Expect(now == before || !IsOurs(now), "a window over the game took the keyboard");
        return "appear without taking the keyboard";
    }

    private static bool IsOurs(nint window) => window != 0 && User32.GetWindowThreadProcessId(window, out var process) != 0 && process == Environment.ProcessId;

    /// <summary>Whatever the user has copied stays as it is.</summary>
    private static string Clipboard()
    {
        var window = MainWindow.Current!.Handle;
        if (User32.CountClipboardFormats() > 0)
        {
            Expect(User32.OpenClipboard(window) && User32.CloseClipboard(), "another program does not let go of it");
            return "can be opened. What was copied before is untouched";
        }
        Expect(WindowsDesktop.WriteClipboard(window, Name) && WindowsDesktop.ReadClipboard(window) == Name, "text came back changed. Another program may be using the clipboard");
        Expect(WindowsDesktop.WriteClipboard(window, "") && WindowsDesktop.ReadClipboard(window).Length == 0, "could not be emptied");
        return "keeps text and can be emptied";
    }

    // ---- how it is done ----

    /// <summary>Goes from control to control with the Tab key until this box has the keyboard. Returns the text field of Windows.</summary>
    private nint TabTo(string box)
    {
        var window = MainWindow.Current!.Handle;
        for (var i = 0; i < 20; i++)
        {
            var field = User32.FindWindowEx(window, 0, "EDIT", null);
            if (field != 0 && _page.Typing == box) return field;
            Press(field != 0 ? field : window, 0x09);
        }
        throw new InvalidOperationException("Windows gave no text field");
    }

    private static void Press(nint window, int key) => User32.SendMessage(window, User32.WM_KEYDOWN, (nuint)key, 0);

    /// <summary>Runs something on another thread while this one keeps the window alive.</summary>
    private static T Beside<T>(Func<T> work)
    {
        var task = Task.Run(work);
        Pump(TimeSpan.FromSeconds(10), () => task.IsCompleted);
        return task.IsCompleted ? task.GetAwaiter().GetResult() : throw new TimeoutException("no answer within 10 seconds");
    }

    /// <summary>Handles the messages of our windows until something is true or the time is over.</summary>
    private static bool Pump(TimeSpan time, Func<bool>? until = null)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < time; Thread.Sleep(5))
        {
            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE))
            {
                User32.TranslateMessage(message);
                User32.DispatchMessage(message);
            }
            if (until?.Invoke() == true) return true;
        }
        return until is null;
    }

    private static string Wait(Task<string> work) => work.WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();

    private static void Expect(bool good, string otherwise)
    {
        if (!good) throw new InvalidOperationException(otherwise);
    }

    private void Must(string name, Func<string> check) => Try(name, "PROBLEM", check);

    /// <summary>Worth knowing, but the app works without it.</summary>
    private void Note(string name, Func<string> check) => Try(name, "NOTE", check);

    private void Try(string name, string otherwise, Func<string> check)
    {
        // When the app dies in a check, this line stays the last one and tells in which.
        _trying = name;
        Save($"{"TRYING",-8} {name}");
        try
        {
            Write("OK", check());
        }
        catch (Exception error)
        {
            // The user may show this file to others, and Windows likes to put his name into its messages.
            Write(otherwise, Log.Clean(error.Message));
            _failed |= otherwise == "PROBLEM";
        }
    }

    private void Write(string result, string text)
    {
        lock (_lines) _lines.Add($"{result,-8} {_trying}: {text}");
        Save();
    }

    private void Save(params string[] more)
    {
        lock (_lines) File.WriteAllLines(Path.Combine(_folder, "check.txt"), [.. _lines, .. more]);
    }

    private void GiveUp()
    {
        Write("PROBLEM", $"no end after {LongestRun.TotalSeconds:F0} seconds");
        Environment.Exit(1);
    }

    /// <summary>A page with one control of each kind that matters here.</summary>
    private sealed class CheckPage : Page
    {
        public string Name = "", Key = "";
        public bool Radio, Saved;
        public string Typing = "";

        public override string Title => "Check";
        public override int Icon => Shapes.Check;

        public override void Draw(Ui ui, IAppModel app)
        {
            ui.PageTitle("Check", "This window closes by itself.");
            using (ui.Card("Boxes"))
            {
                Typing = "";
                ui.TextBox("Name", ref Name);
                if (ui.Focused == ui.Id("Name")) Typing = "Name";
                ui.TextBox("Key", ref Key, secret: true);
                if (ui.Focused == ui.Id("Key")) Typing = "Key";
                ui.Toggle("Radio", ref Radio);
            }
            Saved |= ui.Button("Save");
        }
    }

    private sealed class CheckModel : IAppModel
    {
        public AppSettings Settings { get; } = new();
        public AppStatus Status => AppStatus.Empty;
        public IReadOnlyList<Overlay> Overlays => [];
        public void Save(bool sameStep = false) { }
        public void Undo() { }
        public void Do(AppCommand command) { }
        public T Service<T>() where T : class => throw new NotSupportedException();
    }
}
