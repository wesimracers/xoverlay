using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Tests;

/// <summary>The app for pages without Windows, game or internet. A test fills in what the page shall see.</summary>
internal sealed class StandInApp : IAppModel, IDesktop, IDataHome, IOldApps, IEngineerDesk, IRaceQuestions, IPlanSignIn, ISecretStore, IQuietList, IOldTelemetry
{
    private readonly SettingsStore _store = new(Path.Combine(Path.GetTempPath(), "wsr-no-such-folder"));

    public AppSettings Settings => _store.Master;
    public AppStatus Status { get; set; } = AppStatus.Empty;
    public IReadOnlyList<Overlay> Overlays { get; set; } = AllOverlays.Create();
    public List<AppCommand> Commands { get; } = [];
    public int Saves { get; private set; }

    public void Save(bool sameStep = false)
    {
        Saves++;
        _store.Commit(sameStep);
    }

    public void Undo() => _store.Undo();
    public void Do(AppCommand command) => Commands.Add(command);
    private static readonly CarLibrary Cars = new();
    /// <summary>Parts of the app that have a stand-in of their own.</summary>
    // public List<object> Extras { get; } = [new StandInDesk(), Cars, ShopStage.Nobody, new StandInTelemetry(), new Wsr.Core.Race.TargetWatch(), new StandInEars(), new StandInVoices(), new StandInFiles(), new StandInWorkshop(), new Wsr.Core.Knowledge.DriverBook()];  // 261226-110601 CLA
    public List<object> Extras { get; } = [new StandInDesk(), new StandInFolders(), Cars, ShopStage.Nobody, new StandInTelemetry(), new Wsr.Core.Race.TargetWatch(), new StandInEars(), new StandInVoices(), new StandInFiles(), new StandInWorkshop(), new Wsr.Core.Knowledge.DriverBook(), new Wsr.Core.Knowledge.AiBook(), new StandInBackup(), new StandInScripts(), new StandInClips()];  // 261227-120102 CLA
    /// <summary>For a test that is not about buttons.</summary>
    private readonly StandInWheel _wheel = new();
    /// <summary>For one that is not about the lap in Inputs.</summary>
    private readonly StandInLaps _laps = new();
    private readonly StandInCues _cues = new();
    private readonly StandInStream _stream = new();
    // public T Service<T>() where T : class => Extras.OfType<T>().FirstOrDefault() ?? _wheel as T ?? (T)(object)this;  // 261226-174142 CLA
    public T Service<T>() where T : class => Extras.OfType<T>().FirstOrDefault() ?? _wheel as T ?? _laps as T ?? _cues as T ?? _stream as T ?? (T)(object)this;  // 261226-174142 CLA

    public IReadOnlyList<Screen> Screens { get; set; } = [new(1, "main", new Box(0, 0, 1920, 1080), new Box(0, 0, 1920, 1040), true, 1, 0.311f)];
    public IReadOnlyList<string> Fonts { get; set; } = ["Arial", "Bahnschrift", "Consolas", "Segoe UI", "Verdana"];

    public IReadOnlyList<WindowsUser> OtherUsers { get; set; } = [];
    public IReadOnlyList<WindowsUser> SharedBy { get; set; } = [];
    public bool WaitsForStart { get; set; }
    public string Code { get; set; } = "";
    public bool WantsCode { get; set; }
    public bool Enter(string code) => code == "ABCDE-FGHJK";
    public Sharing Now { get; private set; } = Sharing.Nobody;

    public string Change(Sharing wish)
    {
        Now = wish;
        return "";
    }

    public IReadOnlyList<string> Folders { get; set; } = [];
    public string OldChat { get; set; } = "";
    string IOldApps.Chat => OldChat;
    public List<DriverMark> Marks { get; } = [];
    public void Keep(IReadOnlyList<DriverMark> marks) => Marks.AddRange(marks);
    public (ButtonSettings? Settings, IReadOnlyList<string> Notes) ReadInputForge(byte[] file) => (new ButtonSettings { ActiveProfile = "Racing", Profiles = [new() { Name = "Racing", Mappings = [new(), new()] }] }, ["The mouse wheel needs a new assignment."]);

    public (int Files, string Games) Found { get; set; } = (0, "");
    string IOldTelemetry.State => ReadSoFar;
    public string ReadSoFar { get; set; } = "";

    public Crew Crew { get; set; } = new("Windows voice", "", "", "", "");
    public TalkNow Talk { get; set; } = new();
    public IReadOnlyList<BrainModel> Models(string service, bool quick) => service switch
    {
        "anthropic" => [.. new BrainModel[] { new("claude-sonnet-5-6", "Sonnet 5.6", Effort.Max, null, 0, Hurries: true), new("claude-opus-5-5", "Opus 5.5", Effort.Max, null, 2, Hurries: true), new("claude-haiku-5-5", "Haiku 5.5", Effort.Max, Effort.High, 0) }.OrderBy(model => quick && model.StillUpTo is null)],
        "openai" => [new("gpt-6.2-sol", "GPT-6.2 Sol", Effort.High, null, 2)],
        _ => [],
    };
    public string Mute { get; set; } = "";
    public float Loudness { get; set; }
    public string? Microphone { get; set; } = "Headset";
    public IReadOnlyList<(string Id, string Title)> Voices { get; set; } = [];
    public IReadOnlyList<(string Id, string Title)> Microphones { get; set; } = [];
    public string MicrophoneNote => "";
    public IReadOnlyList<(string Id, string Title)> Speakers { get; set; } = [];
    public (decimal Session, decimal Month) Spent { get; set; }
    public List<string> Tried { get; } = [];
    public void TryKey(string service) => Tried.Add(service);
    public string KeyNote(string service) => "";
    public int Hellos { get; private set; }
    public void SayHello() => Hellos++;

    public string Missing { get; set; } = "With a key for an AI you can ask him about any lap, stop or rival.";
    public List<RaceAnswer> Answers { get; } = [];
    public IReadOnlyList<RaceAnswer> About(string session) => Answers;
    public void Ask(SessionRecord session, string question) => Answers.Add(new RaceAnswer(question, ""));

    public bool SignedIn { get; set; }
    public string Note { get; set; } = "";
    public void Begin() => Note = "Waiting for your browser.";
    public void SignOut() => SignedIn = false;

    public IReadOnlyList<Interruption> Interruptions { get; set; } = [];

    public Dictionary<string, string> Secrets { get; } = [];
    /// <summary>What happens when a key is stored now.</summary>
    public Exception? DiskFault { get; set; }
    public bool Has(string name) => Secrets.ContainsKey(name);
    public string? Read(string name) => Secrets.GetValueOrDefault(name);

    public void Write(string name, string? value)
    {
        if (value is null) Secrets.Remove(name);
        else Secrets[name] = value;
        if (DiskFault is { } fault) throw fault;
    }
}

/// <summary>The free ears of a PC, in whatever state a test wants to see.</summary>
internal sealed class StandInEars : IEarsDesk
{
    public EarsState State { get; set; } = new(EarsStep.Missing);
    public bool HasFormer { get; set; }
    public long Lacks { get; set; }
    public List<string> Asked { get; } = [];
    public void Get() => Asked.Add("get");
    public void Remove() => Asked.Add("remove");
    public void RemoveFormer() => Asked.Add("remove the former ones");
}

internal sealed class StandInVoices : IVoiceDesk
{
    public VoicesState State { get; set; } = new(VoicesStep.Complete);
    public List<string> Asked { get; } = [];
    public void Install() => Asked.Add("install");
    public void OpenSettings() => Asked.Add("settings");
}

/// <summary>A settings window that a test uses like a person: it reads what is written on it, clicks, drags and types.</summary>
internal sealed class Stage : IUiHost
{
    private static string _lastFault = "";
    private readonly Ui _ui;
    private readonly Shell _shell;
    private readonly bool _forgiving;
    private int _x, _y;

    static Stage() => Log.Written += line => _lastFault = line.Contains(" error page ", StringComparison.Ordinal) ? line : _lastFault;

    /// <param name="forgiving">The app shows a fault of a page as a sentence and goes on. Tests stop there, unless they want to see that.</param>
    public Stage(StandInApp app, IReadOnlyList<Page> pages, int width = 1180, int height = 820, float scale = 1, bool forgiving = false)
    {
        _forgiving = forgiving;
        Fonts = new FontSet([new BuiltInFonts()], BuiltInFonts.Family);
        (App, Width, Height, _shell) = (app, (int)(width * scale), (int)(height * scale), new Shell(pages));
        _ui = new Ui(Fonts, this, scale);
        Send(default);
    }

    public StandInApp App { get; }
    public Ui Ui => _ui;
    public FontSet Fonts { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>What the window shows now.</summary>
    public DisplayList List { get; } = new();
    /// <summary>How often the page had to be drawn for the last event. More than a few means that it never comes to rest.</summary>
    public int Passes { get; private set; }
    /// <summary>Seconds until the page wants to be drawn again without any event.</summary>
    public double RefreshEvery => _shell.RefreshEvery;

    public double Clock { get; set; } = 100;
    public string Clipboard { get; set; } = "";
    public List<string> Links { get; } = [];
    public string ReadClipboard() => Clipboard;
    public void WriteClipboard(string text) => Clipboard = text;
    /// <summary>Size of the picture that was copied last.</summary>
    public (int Width, int Height) Picture { get; private set; }
    public void WriteClipboard(Surface picture) => Picture = (picture.Width, picture.Height);
    public void OpenLink(string address) => Links.Add(address);
    public void OpenFile(string path) => Links.Add(path);
    /// <summary>The file a person would choose.</summary>
    public string? File { get; set; }
    public string? PickFile(string title, string filter) => File;
    /// <summary>The folder a person would choose.</summary>
    public string? Folder { get; set; }
    public string? PickFolder(string title) => Folder;

    public Stage Open(string page)
    {
        _shell.Open(page);
        Send(default);
        return this;
    }

    public Stage Send(UiEvent happened)
    {
        for (Passes = 1; ; Passes++)
        {
            _shell.Draw(_ui, App, List, Width, Height, happened);
            happened = default;
            if (!_forgiving && Shows("has a fault.")) throw new InvalidOperationException(_lastFault);
            if (!_ui.Again || Passes == 5) return this;
        }
    }

    /// <summary>Draws again until nothing on the page is still being prepared in the background.</summary>
    public Stage Wait()
    {
        for (var tries = 0; tries < 3000 && Shows("The cars are on their way"); tries++)
        {
            Thread.Sleep(20);
            Send(default);
        }
        return this;
    }

    public bool Shows(string text) => Find(text) is not null;

    /// <summary>All texts that can be seen, in the order in which they are drawn.</summary>
    public IReadOnlyList<string> Texts
    {
        get
        {
            var texts = new List<string>();
            foreach (ref readonly var command in List.Commands)
                if (command.Kind == DrawKind.Text && command.Box.Overlaps(command.Clip)) texts.Add(List.TextOf(command).ToString());
            return texts;
        }
    }

    public string Read() => string.Join('\n', Texts);

    /// <summary>Texts that do not fit into their place and end with dots.</summary>
    public List<string> CutOff()
    {
        var cut = new List<string>();
        foreach (ref readonly var command in List.Commands)
            if (command.Kind == DrawKind.Text && command.Box.Overlaps(command.Clip) && Fonts.ById(command.Resource).Measure(List.TextOf(command)) > command.Box.Width + 1) cut.Add(List.TextOf(command).ToString());
        return cut;
    }

    /// <summary>Where a text stands, preferring one that says exactly this.</summary>
    public Box? Find(string text)
    {
        Box? partly = null;
        foreach (ref readonly var command in List.Commands)
        {
            if (command.Kind != DrawKind.Text || !command.Box.Overlaps(command.Clip)) continue;
            var written = List.TextOf(command);
            if (written.SequenceEqual(text)) return command.Box.Intersect(command.Clip);
            if (partly is null && written.Contains(text, StringComparison.Ordinal)) partly = command.Box.Intersect(command.Clip);
        }
        return partly;
    }

    /// <summary>Looks at the page and clicks on a text.</summary>
    public Stage Click(string text) => ClickIn(Send(default).Find(text) ?? throw NotThere(text));

    /// <summary>Clicks on one of several equal texts, counted from the top.</summary>
    public Stage Click(string text, int number) => Send(default).FindAll(text) is var all && number < all.Count ? ClickIn(all[number]) : throw NotThere(text);

    /// <summary>Clicks on something that has no words, by the name that a screen reader says.</summary>
    public Stage ClickIcon(string name)
    {
        _ui.Nodes ??= [];
        Send(default);
        var box = (_ui.Nodes.Find(node => node.Name == name) ?? throw NotThere(name)).Box;
        return Click(box.X + (box.Width / 2), box.Y + (box.Height / 2));
    }

    /// <summary>Clicks to the right of where a text begins: into the box behind it, or on the arrow beside it.</summary>
    public Stage ClickBeside(string text, int right) => Send(default).Find(text) is { } box ? Click(box.X + right, box.Y + (box.Height / 2)) : throw NotThere(text);

    /// <summary>Clicks the switch in the row of a text.</summary>
    public Stage Switch(string text)
    {
        var row = Send(default).Find(text) ?? throw NotThere(text);
        foreach (ref readonly var command in List.Commands)
            if (command.Kind == DrawKind.Fill && (command.Box.Width, command.Box.Height) == (_ui.Px(42), _ui.Px(22)) && Math.Abs(command.Box.Y + (command.Box.Height / 2) - row.Y - (row.Height / 2)) <= 3) return ClickIn(command.Box);
        throw NotThere($"A switch beside {text}");
    }

    /// <summary>Where a text stands, every time it stands there alone.</summary>
    public List<Box> FindAll(string text)
    {
        var all = new List<Box>();
        foreach (ref readonly var command in List.Commands)
            if (command.Kind == DrawKind.Text && command.Box.Overlaps(command.Clip) && List.TextOf(command).SequenceEqual(text)) all.Add(command.Box.Intersect(command.Clip));
        return all;
    }

    private Stage ClickIn(Box box) => Click(box.X + Math.Min(box.Width / 2, 20), box.Y + (box.Height / 2));

    private InvalidOperationException NotThere(string text) => new($"\"{text}\" is not on the page:\n{Read()}");

    public Stage Click(int x, int y) => Move(x, y).Press().Release();

    public Stage Move(int x, int y)
    {
        (_x, _y) = (x, y);
        return Send(new UiEvent(UiEventKind.Move, x, y));
    }

    /// <summary>Turns the mouse wheel at this place until the text comes into view.</summary>
    public Stage ScrollTo(string text, int x, int y)
    {
        Move(x, y);
        for (var turns = 0; turns < 60 && !Shows(text); turns++) Send(new UiEvent(UiEventKind.Wheel, x, y, Wheel: -120));
        return this;
    }

    public Stage Press() => Send(new UiEvent(UiEventKind.Down, _x, _y));

    public Stage Release() => Send(new UiEvent(UiEventKind.Up, _x, _y));

    public Stage Key(UiKey key, bool shift = false, bool ctrl = false, bool alt = false) => Send(new UiEvent(UiEventKind.Key, Key: key, Shift: shift, Ctrl: ctrl, Alt: alt));

    public Stage Type(string text)
    {
        foreach (var letter in text) Send(new UiEvent(UiEventKind.Letter, Letter: letter));
        return this;
    }

    public void Save(string path)
    {
        using var surface = new Surface(Width, Height);
        Painter.PaintAll(surface, List, Fonts);
        Png.Save(path, surface);
    }
}
