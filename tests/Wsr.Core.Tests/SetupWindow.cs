using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The settings window with the setup page in it, used like a person would: it reads what is written there and clicks on it.</summary>
internal sealed class SetupWindow : IAppModel, IUiHost
{
    private readonly FontSet _fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
    private readonly DisplayList _list = new();
    private readonly Shell _shell = new([new SetupPage()]);
    private readonly Ui.Ui _ui;
    private readonly SetupLab _lab;
    private readonly StageTime? _time;
    private readonly int _width, _height;

    /// <param name="time">The clock of the evening: it goes on while somebody reads and clicks.</param>
    public SetupWindow(SetupLab lab, int width = 1180, int height = 820, float scale = 1, StageTime? time = null)
    {
        (_lab, _time, _width, _height, _ui) = (lab, time, (int)(width * scale), (int)(height * scale), new Ui.Ui(_fonts, this, scale));
        Send(default);
    }

    public SetupWindow(SetupEvening evening, int width = 1180, int height = 820, float scale = 1) : this(evening.Lab, width, height, scale, evening.Time)
    {
    }

    public AppSettings Settings { get; } = new();
    public AppStatus Status => AppStatus.Empty;
    public IReadOnlyList<Overlay> Overlays => [];
    public int Saves { get; private set; }

    public void Save(bool sameStep = false) => Saves++;
    public void Undo() { }
    public void Do(AppCommand command) { }
    public T Service<T>() where T : class => (T)(object)_lab;

    public double Clock { get; private set; } = 100;
    public string ReadClipboard() => "";
    public void WriteClipboard(string text) { }
    public void OpenLink(string address) { }
    public string? PickFile(string title, string filter) => null;
    public string? PickFolder(string title) => null;

    /// <summary>One thing the driver does, and the page as often as it wants to be drawn after it.</summary>
    public SetupWindow Send(UiEvent happened)
    {
        for (var passes = 0; passes == 0 || _ui.Again; passes++)
        {
            Assert.True(passes < 10, "The page never comes to rest.");
            _shell.Draw(_ui, this, _list, _width, _height, happened);
            happened = default;
        }
        return this;
    }

    /// <summary>Two seconds later.</summary>
    public SetupWindow Wait()
    {
        Clock += 2;
        if (_time is not null) _time.Now = _time.Now.AddSeconds(2);
        return Send(default);
    }

    public SetupWindow Click(string text, int right = 0)
    {
        var box = Find(text) ?? throw new InvalidOperationException($"\"{text}\" is not on the page:\n{Text}");
        return ClickAt(box.X + Math.Min(box.Width / 2, 20) + right, box.Y + (box.Height / 2));
    }

    public SetupWindow ClickAt(int x, int y) => Send(new UiEvent(UiEventKind.Move, x, y)).Send(new UiEvent(UiEventKind.Down, x, y)).Send(new UiEvent(UiEventKind.Up, x, y)).Wait();

    public SetupWindow ScrollDown() => Send(new UiEvent(UiEventKind.Wheel, _width / 2, _height / 2, Wheel: -480));

    public SetupWindow ScrollUp() => Send(new UiEvent(UiEventKind.Wheel, _width / 2, _height / 2, Wheel: 100000));

    /// <summary>In the search box of the window, whatever stands in it.</summary>
    public SetupWindow Search(string text) => Click(Find("Find a setting") is null ? "Search settings" : "Find a setting").Type(text);

    public SetupWindow Type(string text)
    {
        foreach (var letter in text) Send(new UiEvent(UiEventKind.Letter, Letter: letter));
        return Send(new UiEvent(UiEventKind.Key, Key: UiKey.Enter)).Wait();
    }

    /// <summary>Everything that can be read now, line by line.</summary>
    public string Text
    {
        get
        {
            var lines = new List<string>();
            foreach (ref readonly var command in _list.Commands)
                if (command.Kind == DrawKind.Text && command.Box.Overlaps(command.Clip)) lines.Add(_list.TextOf(command).ToString());
            return string.Join('\n', lines);
        }
    }

    /// <summary>The same without line breaks, for sentences that may be broken anywhere.</summary>
    public string Sentences => Text.Replace('\n', ' ');

    /// <summary>Where a text stands, preferring one that says exactly this.</summary>
    public Box? Find(string text)
    {
        Box? partly = null;
        foreach (ref readonly var command in _list.Commands)
        {
            if (command.Kind != DrawKind.Text || !command.Clip.Contains(command.Box.X, command.Box.Y + (command.Box.Height / 2))) continue;
            var written = _list.TextOf(command);
            if (written.SequenceEqual(text)) return command.Box;
            if (partly is null && written.Contains(text, StringComparison.Ordinal)) partly = command.Box;
        }
        return partly;
    }

    /// <summary>Texts that end in three dots because their place is too small.</summary>
    public List<string> CutOff()
    {
        var cut = new List<string>();
        foreach (ref readonly var command in _list.Commands)
            if (command.Kind == DrawKind.Text && command.Box.Overlaps(command.Clip) && _fonts.ById(command.Resource).Measure(_list.TextOf(command)) > command.Box.Width + 1) cut.Add(_list.TextOf(command).ToString());
        return cut;
    }

    /// <summary>Texts that are written over each other.</summary>
    public List<string> OnTopOfEachOther()
    {
        var (seen, found) = (new List<(Box Box, string Text)>(), new List<string>());
        foreach (ref readonly var command in _list.Commands)
        {
            if (command.Kind != DrawKind.Text || !command.Box.Overlaps(command.Clip)) continue;
            var (font, text) = (_fonts.ById(command.Resource), _list.TextOf(command).ToString());
            var (width, height) = (Math.Min((int)font.Measure(text), command.Box.Width), (int)(font.Size * 0.7f));
            var left = command.Box.X + (command.Align switch { TextAlign.Left => 0, TextAlign.Right => command.Box.Width - width, _ => (command.Box.Width - width) / 2 });
            var box = new Box(left, command.Box.Y + ((command.Box.Height - height) / 2), width, height);
            found.AddRange(seen.Where(other => other.Box.Overlaps(box)).Select(other => $"{other.Text} / {text}"));
            seen.Add((box, text));
        }
        return found;
    }

    public void SaveAs(string file)
    {
        using var surface = new Surface(_width, _height);
        Painter.PaintAll(surface, _list, _fonts);
        Png.Save(file, surface);
    }
}
