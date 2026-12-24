using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Tests.Shared;

/// <summary>A settings page without a window: draws it, reads what it shows and clicks on it. For tests and for pictures.</summary>
internal sealed class PageStage : IAppModel, IUiHost
{
    private const int MostPasses = 6;
    private static readonly CarLibrary Cars = new();
    private readonly Dictionary<Type, object> _services = new() { [typeof(CarLibrary)] = Cars };
    private readonly Stack<AppSettings> _before = new();
    private readonly FontSet _fonts = new([new BuiltInFonts()], BuiltInFonts.Family);
    private readonly DisplayList _list = new();
    private readonly Shell _shell;
    private readonly Ui _ui;
    private readonly int _width, _height;
    private AppSettings _saved;

    public PageStage(IReadOnlyList<Page> pages, AppSettings? settings = null, float scale = 1, int width = 1180, int height = 860)
    {
        (_shell, _ui, _width, _height) = (new Shell(pages), new Ui(_fonts, this, scale), (int)(width * scale), (int)(height * scale));
        Settings = settings ?? new AppSettings();
        _saved = Settings.Copy();
    }

    public AppSettings Settings { get; private set; }
    public Ui Ui => _ui;
    public AppStatus Status { get; set; } = AppStatus.Empty;
    public IReadOnlyList<Overlay> Overlays { get; } = AllOverlays.Create();
    public List<AppCommand> Commands { get; } = [];
    public int Saves { get; private set; }
    public double Clock { get; set; }
    /// <summary>Answer of the next file dialog.</summary>
    public string? File { get; set; }

    public T Service<T>() where T : class => (T)_services[typeof(T)];
    public void Offer<T>(T service) where T : class => _services[typeof(T)] = service;
    public void Do(AppCommand command) => Commands.Add(command);
    public string ReadClipboard() => "";
    public void WriteClipboard(string text) { }
    public void OpenLink(string address) { }
    public string? PickFile(string title, string filter) => File;
    public string? PickFolder(string title) => File;

    public void Save(bool sameStep = false)
    {
        Saves++;
        if (!sameStep || _before.Count == 0) _before.Push(_saved);
        _saved = Settings.Copy();
    }

    public void Undo()
    {
        if (_before.TryPop(out var before)) (Settings, _saved) = (before, before.Copy());
    }

    public void Draw(UiEvent happened = default)
    {
        for (var pass = 0; pass < MostPasses; pass++)
        {
            _shell.Draw(_ui, this, _list, _width, _height, happened);
            happened = default;
            if (!_ui.Again) return;
        }
        throw new InvalidOperationException("The page never comes to rest.");
    }

    /// <summary>Everything written on the page, in the order of drawing.</summary>
    public IReadOnlyList<string> Texts
    {
        get
        {
            var texts = new List<string>();
            foreach (ref readonly var command in _list.Commands)
                if (command.Kind == DrawKind.Text) texts.Add(_list.TextOf(command).ToString());
            return texts;
        }
    }

    /// <summary>Where the writing ends at the right, to see whether something leaves the window.</summary>
    public int RightEnd
    {
        get
        {
            var end = 0;
            foreach (ref readonly var command in _list.Commands)
                if (command.Kind == DrawKind.Text) end = Math.Max(end, command.Box.Right);
            return end;
        }
    }

    /// <summary>How many areas have this colour.</summary>
    public int Fills(Rgba color)
    {
        var count = 0;
        foreach (ref readonly var command in _list.Commands)
            if (command.Kind == DrawKind.Fill && command.Color == color) count++;
        return count;
    }

    public bool Shows(string text) => Texts.Any(each => each.Contains(text, StringComparison.Ordinal));

    /// <summary>Clicks on this text. <paramref name="number"/> chooses among equal ones, <paramref name="right"/> moves to the right by so many pixels.</summary>
    public void Click(string text, int number = 0, int right = 0)
    {
        Draw();
        foreach (ref readonly var command in _list.Commands)
        {
            if (command.Kind != DrawKind.Text || !_list.TextOf(command).SequenceEqual(text) || number-- > 0) continue;
            var seen = command.Box.Intersect(command.Clip);
            var (x, y) = (right > 0 ? command.Box.X + right : seen.X + Math.Min(seen.Width / 2, 20), command.Box.Y + (command.Box.Height / 2));
            Draw(new UiEvent(UiEventKind.Move, x, y));
            Draw(new UiEvent(UiEventKind.Down, x, y));
            Draw(new UiEvent(UiEventKind.Up, x, y));
            return;
        }
        throw new InvalidOperationException($"\"{text}\" is not on the page. There is: {string.Join(" | ", Texts)}");
    }

    /// <param name="enter">Off = the driver goes on with the mouse.</param>
    public void Type(string text, bool enter = true)
    {
        foreach (var letter in text) Draw(new UiEvent(UiEventKind.Letter, Letter: letter));
        if (enter) Draw(new UiEvent(UiEventKind.Key, Key: UiKey.Enter));
    }

    public void Scroll(int notches) => Draw(new UiEvent(UiEventKind.Wheel, _width / 2, _height / 2, notches * 120));

    public void SavePicture(string path)
    {
        using var surface = new Surface(_width, _height);
        Painter.PaintAll(surface, _list, _fonts);
        Png.Save(path, surface);
    }
}
