using Wsr.Core.Drawing;
using Wsr.Core.Manuals;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The settings window with the setup page in it, and an evening whose clock goes on while somebody reads and clicks.</summary>
internal sealed class SetupWindow
{
    private readonly Stage _stage;
    private readonly StandingClock? _time;

    public SetupWindow(SetupLab lab, int width = 1180, int height = 820, float scale = 1, StandingClock? time = null)
    {
        var app = new StandInApp();
        app.Extras.InsertRange(0, [lab, new ManualShelf(Path.Combine(Path.GetTempPath(), "wsr-no-such-folder"), NoCars.Instance, new DotNetWeb(), () => false, (_, _) => Task.FromResult(PdfOutcome.Good))]);
        (_time, _stage) = (time, new Stage(app, [new SetupPage()], width, height, scale));
    }

    public SetupWindow(SetupEvening evening, int width = 1180, int height = 820, float scale = 1) : this(evening.Lab, width, height, scale, evening.Time)
    {
    }

    public AppSettings Settings => _stage.App.Settings;

    /// <summary>Everything that can be read now, line by line.</summary>
    public string Text => _stage.Read();

    /// <summary>The same without line breaks, for sentences that may be broken anywhere.</summary>
    public string Sentences => Text.Replace('\n', ' ');

    /// <summary>Two seconds later.</summary>
    public SetupWindow Wait()
    {
        _stage.Clock += 2;
        if (_time is not null) _time.Now = _time.Now.AddSeconds(2);
        return With(_stage.Send(default));
    }

    /// <param name="right">So many pixels beside it.</param>
    public SetupWindow Click(string text, int right = 0) => _stage.Find(text) is { } box ? With(_stage.Click(box.X + Math.Min(box.Width / 2, 20) + right, box.Y + (box.Height / 2))).Wait() : throw new InvalidOperationException($"\"{text}\" is not on the page:\n{Text}");

    /// <summary>A sign without a text, by the name that a screen reader says for it.</summary>
    public SetupWindow Press(string name)
    {
        _stage.Ui.Nodes = [];
        _stage.Send(default);
        var box = _stage.Ui.Nodes.First(node => node.Name == name).Box;
        return With(_stage.Click(box.X + (box.Width / 2), box.Y + (box.Height / 2))).Wait();
    }

    /// <summary>Turns the mouse wheel until this can be read.</summary>
    public SetupWindow ScrollTo(string text) => With(_stage.ScrollTo(text, _stage.Width / 2, _stage.Height / 2));

    public SetupWindow ScrollDown() => Scroll(-480);

    public SetupWindow ScrollUp() => Scroll(100000);

    private SetupWindow Scroll(int wheel) => With(_stage.Send(new UiEvent(UiEventKind.Wheel, _stage.Width / 2, _stage.Height / 2, Wheel: wheel)));

    public SetupWindow Search(string text) => With(_stage.Click("Find a setting")).Type(text);

    public SetupWindow Type(string text) => With(_stage.Type(text).Key(UiKey.Enter)).Wait();

    /// <summary>The last change of a setting is taken back. Nothing happens to one that was never saved.</summary>
    public SetupWindow Undo()
    {
        _stage.App.Undo();
        return Wait();
    }

    public List<string> CutOff() => _stage.CutOff();

    /// <summary>Texts that are written over each other.</summary>
    public List<string> OnTopOfEachOther()
    {
        var (seen, found) = (new List<(Box Box, string Text)>(), new List<string>());
        foreach (ref readonly var command in _stage.List.Commands)
        {
            if (command.Kind != DrawKind.Text || !command.Box.Overlaps(command.Clip)) continue;
            var (font, text) = (_stage.Fonts.ById(command.Resource), _stage.List.TextOf(command).ToString());
            var (width, height) = (Math.Min((int)font.Measure(text), command.Box.Width), (int)(font.Size * 0.7f));
            var left = command.Box.X + (command.Align switch { TextAlign.Left => 0, TextAlign.Right => command.Box.Width - width, _ => (command.Box.Width - width) / 2 });
            var box = new Box(left, command.Box.Y + ((command.Box.Height - height) / 2), width, height);
            found.AddRange(seen.Where(other => other.Box.Overlaps(box)).Select(other => $"{other.Text} / {text}"));
            seen.Add((box, text));
        }
        return found;
    }

    private SetupWindow With(Stage _) => this;
}
