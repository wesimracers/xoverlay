using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>
/// What every button of wheel, keyboard and mouse does. The list shows each button with its job in plain words and lights
/// up when it is pressed; a new one is added by pressing it. Layers and profiles appear only once somebody uses them.
/// </summary>
public sealed partial class ButtonsPage : Page
{
    private static readonly int
        MouseIcon = Shapes.Add("M12 3 C8.5 3 6.5 5.5 6.5 9 L6.5 15 C6.5 18.5 8.5 21 12 21 C15.5 21 17.5 18.5 17.5 15 L17.5 9 C17.5 5.5 15.5 3 12 3 M12 7 L12 10", stroked: true),
        LayerIcon = Shapes.Add("M12 3.5 L21 8.5 L12 13.5 L3 8.5 Z M3.5 13 L12 17.7 L20.5 13", stroked: true),
        BackIcon = Shapes.Add("M15 5 L8 12 L15 19", stroked: true);

    // Set at the beginning of every drawing.
    private Ui _ui = null!;
    private IAppModel _app = null!;
    private IButtonDesk _desk = null!;
    private ButtonsNow _now = ButtonsNow.Empty;
    private IReadOnlyList<AppJob> _jobs = [];

    /// <summary>The lines whose button is down at this moment.</summary>
    private readonly List<(bool Always, int Index)> _lit = [];
    private string _shownProfile = "", _usedProfile = "";
    private float _listScroll;

    public override string Title => "Buttons";
    public override int Icon => Shapes.Keys;
    /// <summary>Keeps the controllers awake while the page is open. A pressed button redraws the page at once.</summary>
    public override double RefreshEvery => 1;

    private ButtonSettings Settings => _app.Settings.Buttons;

    /// <summary>The profile on the page: the one the driver looks at, else the one in use.</summary>
    private ButtonProfile Shown => Profile(_shownProfile) ?? Profile(_now.Profile) ?? Profile(Settings.ActiveProfile) ?? Settings.Profiles[0];

    private ButtonProfile? Profile(string name) => Settings.Profiles.Find(profile => profile.Name == name);

    /// <summary>A driver with one set of buttons for everything never meets the word profile.</summary>
    private bool HasProfiles => Settings.Profiles.Count > 1 || !ProfileChooser.IsManual(Settings.Profiles[0]);

    private string ListTitle => HasProfiles ? Shown.Name : "Your buttons";

    public override void Draw(Ui ui, IAppModel app)
    {
        (_ui, _app, _desk) = (ui, app, app.Service<IButtonDesk>());
        (_now, _jobs) = (_desk.Now, ButtonWords.Jobs(app.Overlays.Select(overlay => (overlay.Spec.Id, overlay.Spec.Title)), app.Settings.Layouts.Select(layout => layout.Name)));
        if (Settings.Profiles.Count == 0) Settings.Profiles.Add(new ButtonProfile());
        // The page follows the profile in use, but never away from a line or profile that is being worked on.
        if (_now.Profile != _usedProfile && Line is null && !_profileOpen) (_usedProfile, _shownProfile) = (_now.Profile, "");
        _lit.Clear();
        foreach (var down in _now.Lit)
            if (LineOf(_now.Last is { } last && last.Plain == down ? last : down) is { } acting) _lit.Add(acting);
        if (Line is { } line && (ui.Filter.Length == 0 || ui.Filter == _openedFrom))
        {
            var filter = ui.Filter;
            ui.Filter = "";
            _desk.Watch();
            DrawEditor(line);
            ui.Filter = filter;
            return;
        }
        if (ui.Filter.Length == 0) _desk.Watch();
        DrawHeader();
        if (ui.Filter.Length == 0)
        {
            foreach (var problem in _now.Problems) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
            DrawStrip();
            DrawProfiles();
            DrawNotes();
        }
        DrawLines(ListTitle, Shown.Mappings, always: false);
        DrawLines("Works everywhere", Settings.Always, always: true);
        DrawControllers();
        DrawMore();
    }

    private void DrawHeader()
    {
        var on = Settings.On;
        var key = Settings.Always.Find(line => line.On && AppCommand.Parse(line.Action.Command).Kind == CommandKind.ToggleButtons && InputId.TryParse(line.Input, out _));
        var help = key is null || !InputId.TryParse(key.Input, out var input) ? "" : $"{ButtonWords.NameOf(input)} does this too.";
        if (_ui.Filter.Length > 0)
        {
            using (_ui.Card("Buttons"))
                if (_ui.Toggle("Buttons on", ref on, help)) SwitchOn(on);
            return;
        }
        var line = _ui.Take(_ui.Px(40));
        _ui.List.Text(line, Title, _ui.Title, UiTheme.Strong);
        if (_ui.ToggleAt(new Box(line.Right - _ui.Px(42), line.Y, _ui.Px(42), line.Height), "Buttons on", ref on)) SwitchOn(on);
        _ui.List.Text(new Box(line.X, line.Y, line.Width - _ui.Px(54), line.Height), on ? "On" : "Off", _ui.BodyBold, on ? UiTheme.Strong : UiTheme.Soft, TextAlign.Right);
        _ui.Paragraph("Give the buttons of your wheel, keyboard and mouse a job: press a key in the game, talk to the engineer, show an overlay, start a program.", UiTheme.Soft);
        if (!on) _ui.Paragraph($"Off now: only the lines under \"Works everywhere\" do something. {help}", UiTheme.Warn);
        _ui.Space();
    }

    private void SwitchOn(bool on)
    {
        Settings.On = on;
        _app.Save();
    }

    // ---- the live strip: press something and see it ----

    private void DrawStrip()
    {
        using var card = _ui.Card();
        var line = _ui.Take(_ui.Px(40));
        var text = new Box(line.X + _ui.Px(36), line.Y, line.Width - _ui.Px(36), line.Height);
        var job = _now.Last is { } pressed ? LineOf(pressed) : null;
        // The keys of a keyboard have their names printed on them: only those with a job are worth showing.
        if (_now.Last is not { } last || (last.Kind != InputKind.Controller && job is null))
        {
            DrawLamp(new Box(line.X + _ui.Px(6), line.Y, _ui.Px(16), line.Height), false, 16);
            _ui.List.Text(text with { Height = _ui.Px(21) }, "Press any button of your wheel", _ui.BodyBold, UiTheme.Strong);
            _ui.List.Text(new Box(text.X, text.Y + _ui.Px(20), text.Width, _ui.Px(20)), "It lights up here, and you see what it does. Keys are not typed into this window.", _ui.Small, UiTheme.Soft);
            return;
        }
        DrawLamp(new Box(line.X + _ui.Px(6), line.Y, _ui.Px(16), line.Height), _now.Lit.Contains(last.Plain), 16);
        var button = job is null ? "Give it a job" : "Change";
        var width = _ui.ButtonWidth(button, -1);
        if (_ui.ButtonAt(new Box(line.Right - width, line.Y + _ui.Px(3), width, _ui.Px(34)), button, job is null ? ButtonLook.Primary : ButtonLook.Normal))
        {
            if (job is { } known) OpenLine(known.Always, known.Index);
            else StartNew(new ButtonAction(), always: false, layer: 0, last.ToString());
        }
        var x = DrawName(text with { Width = text.Width - width - _ui.Px(16) }, last, UiTheme.Strong) + _ui.Px(14);
        _ui.List.Shape(new Box(x, line.Y + _ui.Px(12), _ui.Px(16), _ui.Px(16)), Shapes.ChevronRight, UiTheme.Off);
        var place = new Box(x + _ui.Px(26), line.Y, Math.Max(0, line.Right - width - _ui.Px(16) - x - _ui.Px(26)), line.Height);
        if (job is { } does) DrawJob(place, ListOf(does.Always)[does.Index], UiTheme.Strong);
        else _ui.List.Text(place, "has no job yet", _ui.Body, UiTheme.Soft);
    }

    /// <summary>The line on this page that a button stands for: in the layer that is on, else in the normal one, else among those that work everywhere.</summary>
    private (bool Always, int Index)? LineOf(InputId input)
    {
        foreach (var layer in (ReadOnlySpan<int>)[Shown.Name == _now.Profile ? _now.Layer : 0, 0])
            if (Find(Shown.Mappings, input, layer) is >= 0 and var index) return (false, index);
        return Find(Settings.Always, input, 0) is >= 0 and var always ? (true, always) : null;
    }

    private static int Find(List<Mapping> lines, InputId input, int layer)
    {
        var plain = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!lines[i].On || lines[i].Layer != layer || !InputId.TryParse(lines[i].Input, out var own)) continue;
            if (own == input || own == input with { Device = InputId.AnyDevice }) return i;
            if (plain < 0 && own == input.Plain) plain = i;
        }
        return plain;
    }

    // ---- the list ----

    private List<Mapping> ListOf(bool always) => always ? Settings.Always : Shown.Mappings;

    private void DrawLines(string title, List<Mapping> lines, bool always)
    {
        var searching = _ui.Filter.Length > 0;
        using var card = _ui.Card(searching ? title : "");
        if (!searching)
        {
            var head = _ui.Take(_ui.Px(24));
            _ui.List.Text(head, title, _ui.Heading, UiTheme.Strong);
            if (always) _ui.Paragraph("In every profile, and also while the buttons are off.", UiTheme.Soft, _ui.Small);
            else if (lines.Count > 0)
            {
                var width = _ui.ButtonWidth("Add a button", Shapes.Plus);
                if (_ui.ButtonAt(new Box(head.Right - width, head.Y - _ui.Px(5), width, _ui.Px(34)), "Add a button", ButtonLook.Primary, Shapes.Plus)) StartNew(new ButtonAction(), always: false, layer: 0);
            }
            _ui.Space(always || lines.Count == 0 ? 6 : 10);
        }
        if (!always && lines.Count == 0) DrawFirstSteps();
        var order = Enumerable.Range(0, lines.Count).Where(index => IsFound(lines[index])).OrderBy(index => InputId.TryParse(lines[index].Input, out var input) ? (input.Kind == InputKind.Controller ? 0 : 1, PlaceOf(input), input.Code) : (2, "", 0)).ToArray();
        for (var layer = 0; layer <= ButtonSettings.MaxLayer; layer++)
        {
            var first = true;
            foreach (var index in order)
            {
                if ((always ? 0 : Math.Clamp(lines[index].Layer, 0, ButtonSettings.MaxLayer)) != layer) continue;
                if (first && layer > 0) DrawLayerTitle(layer);
                first = false;
                DrawLine(lines, index, always, inLayer: layer > 0);
            }
        }
    }

    /// <summary>The search looks for the button, its job, where it is and the driver's own note.</summary>
    private bool IsFound(Mapping line) => _ui.Matches($"{NameOf(line)} {ButtonWords.Does(line.Action, _jobs)}", $"{PlaceOf(line)} {line.Note}");

    /// <summary>What cannot be read is shown as it is.</summary>
    private static string NameOf(Mapping line) => InputId.TryParse(line.Input, out var input) ? ButtonWords.NameOf(input) : line.Input;

    private string PlaceOf(Mapping line) => InputId.TryParse(line.Input, out var input) ? PlaceOf(input) : "";

    private string PlaceOf(InputId input) => ButtonWords.PlaceOf(input, Settings.Devices.Concat(_now.Controllers.Select(controller => controller.Entry)));

    private void DrawFirstSteps()
    {
        if (_ui.Filter.Length > 0) return;
        _ui.Paragraph("Nothing here yet. Choose what you want first, then press the button for it.");
        _ui.Space(6);
        switch (_ui.Buttons(("Talk to the engineer", ButtonLook.Primary), ("Press a key in the game", ButtonLook.Normal), ("Show or hide all overlays", ButtonLook.Normal), ("Start a program", ButtonLook.Normal)))
        {
            case 0: StartNew(new ButtonAction { Kind = ActionKind.App, Command = new AppCommand(CommandKind.Talk).ToString() }, always: true, layer: 0); break;
            case 1: StartNew(new ButtonAction(), always: false, layer: 0); break;
            case 2: StartNew(new ButtonAction { Kind = ActionKind.App, Command = new AppCommand(CommandKind.ToggleAllOverlays).ToString() }, always: true, layer: 0); break;
            case 3: StartNew(new ButtonAction { Kind = ActionKind.Launch }, always: false, layer: 0); break;
        }
    }

    private void DrawLayerTitle(int layer)
    {
        var line = _ui.Take(_ui.Px(40));
        _ui.List.Shape(new Box(line.X + _ui.Px(8), line.Y + _ui.Px(14), _ui.Px(18), _ui.Px(18)), LayerIcon, UiTheme.Accent);
        _ui.List.Text(new Box(line.X + _ui.Px(34), line.Y + _ui.Px(6), line.Width - _ui.Px(34), line.Height - _ui.Px(6)), LayerName(layer), _ui.BodyBold, UiTheme.Strong);
    }

    /// <summary>A layer has no name of its own for the driver, only the button that brings it.</summary>
    private string LayerName(int layer)
    {
        var lines = Shown.Mappings.Where(line => line.On && line.Action.Layer == layer);
        string Names(ActionKind kind) => string.Join(" or ", lines.Where(line => line.Action.Kind == kind).Select(NameOf).Distinct());
        var (held, switched) = (Names(ActionKind.ShiftHold), Names(ActionKind.ShiftToggle));
        return held.Length > 0 ? $"While {held} is held" : switched.Length > 0 ? $"After {switched}, until it is pressed again" : $"Second jobs that no button brings yet (layer {layer})";
    }

    private void DrawLine(List<Mapping> lines, int index, bool always, bool inLayer)
    {
        var line = lines[index];
        var problem = ButtonCheck.Problem(line, Settings, always) ?? (ButtonCheck.IsDouble(lines, line) ? "This button is there twice. Only the first line works." : null) ?? ReplacedBy(line, always);
        var row = _ui.Take(_ui.Px(40));
        // Not the jobs that the same button has in other layers.
        var lit = line.On && _lit.Exists(acting => acting.Always == always && lines[acting.Index].Layer == line.Layer && lines[acting.Index].Input == line.Input);
        var open = row with { Width = row.Width - _ui.Px(58) };
        var touch = _ui.Interact(HashCode.Combine(_ui.Id("line"), always, index), open);
        _ui.Describe(HashCode.Combine(_ui.Id("line"), always, index), UiRole.Button, $"{NameOf(line)} {PlaceOf(line)}: {ButtonWords.Does(line.Action, _jobs)}. {problem}", open);
        if (lit) _ui.List.Fill(row, UiTheme.Accent.WithAlpha(0.16f), _ui.Px(5));
        else if (touch.Hover) _ui.List.Fill(row, UiTheme.Hover, _ui.Px(5));
        else _ui.List.Fill(new Box(row.X, row.Bottom - 1, row.Width, 1), UiTheme.Border.WithAlpha(0.5f));
        if (touch.Focused) _ui.List.Stroke(row.Inset(_ui.Px(1)), UiTheme.Strong, _ui.Px(1.5f), _ui.Px(5));
        if (inLayer) _ui.List.Fill(new Box(row.X + _ui.Px(16), row.Y, _ui.Px(2), row.Height), UiTheme.Accent.WithAlpha(0.45f));

        var (x, second, third, end) = (row.X + _ui.Px(inLayer ? 34 : 12), row.X + (row.Width * 31 / 100), row.X + (row.Width * 58 / 100), open.Right - _ui.Px(8));
        var remark = problem is not null && line.On ? problem : IsChatOff && AppCommand.Parse(line.Action.Command).IsForChat ? "The chat is off." : line.Note;
        DrawLamp(new Box(x, row.Y, _ui.Px(10), row.Height), lit, 10);
        var name = Box.FromEdges(x + _ui.Px(22), row.Y, second, row.Bottom);
        if (InputId.TryParse(line.Input, out var input)) DrawName(name, input, line.On ? UiTheme.Strong : UiTheme.Off);
        else _ui.List.Text(name, line.Input, _ui.BodyBold, UiTheme.Off);
        DrawJob(Box.FromEdges(second + _ui.Px(8), row.Y, remark.Length > 0 ? third : end, row.Bottom), line, line.On ? UiTheme.Strong : UiTheme.Off);
        _ui.List.Text(Box.FromEdges(third + _ui.Px(12), row.Y, end, row.Bottom), remark, _ui.Small, remark == problem ? UiTheme.Warn : UiTheme.Soft);

        if (touch.Hover) _ui.Cursor = UiCursor.Hand;
        if (Switched(new Box(row.Right - _ui.Px(44), row.Y, _ui.Px(36), row.Height), HashCode.Combine(_ui.Id("switch"), always, index), $"{NameOf(line)} on", line.On))
        {
            line.On = !line.On;
            _app.Save();
            _ui.Changed();
        }
        if (touch.Clicked) OpenLine(always, index);
    }

    private bool IsChatOff => _app.Settings.Chat is { Twitch: false, YouTube: false, Discord: false };

    /// <summary>Without this hint a button would seem dead: the profile goes first.</summary>
    private string? ReplacedBy(Mapping line, bool always) => always && ButtonCheck.IsReplaced(line, Shown, Settings) ? $"Another job under \"{ListTitle}\" goes first." : null;

    /// <summary>A switch without colour: in a long list every line is on, and that is nothing special.</summary>
    private bool Switched(Box box, int id, string name, bool on)
    {
        var place = new Box(box.X, box.Y + ((box.Height - _ui.Px(18)) / 2), box.Width, _ui.Px(18));
        var touch = _ui.Interact(id, place.Inset(-_ui.Px(5)));
        _ui.Describe(id, UiRole.Switch, name, place, on: on);
        if (touch.Hover) _ui.Cursor = UiCursor.Hand;
        var (radius, knob) = (place.Height / 2f, place.Height - _ui.Px(6));
        if (on) _ui.List.Fill(place, touch.Hover ? UiTheme.InputBorder : UiTheme.InputBorder.Mix(UiTheme.Card, 0.5f), radius);
        else _ui.List.Stroke(place, touch.Hover ? UiTheme.Soft : UiTheme.InputBorder.Mix(UiTheme.Card, 0.3f), Math.Max(1, _ui.Px(1)), radius);
        _ui.List.Fill(new Box(on ? place.Right - knob - _ui.Px(3) : place.X + _ui.Px(3), place.Y + _ui.Px(3), knob, knob), on ? UiTheme.Strong : UiTheme.Off, knob / 2f);
        if (touch.Focused) _ui.List.Stroke(place.Inset(-_ui.Px(3)), UiTheme.Strong, _ui.Px(1.5f), radius + _ui.Px(3));
        return touch.Clicked;
    }

    /// <summary>"Button 8" and, smaller, whose button it is. Returns where the text ends.</summary>
    private int DrawName(Box box, InputId input, Rgba color)
    {
        var name = ButtonWords.NameOf(input);
        var width = Math.Min(box.Width, (int)MathF.Ceiling(_ui.BodyBold.Measure(name)) + 1);
        _ui.List.Text(box with { Width = width }, name, _ui.BodyBold, color);
        var place = PlaceOf(input);
        var rest = Box.FromEdges(box.X + width + _ui.Px(10), box.Y + _ui.Px(1), box.Right, box.Bottom);
        if (rest.Width < _ui.Px(40)) return box.X + width;
        _ui.List.Text(rest, place, _ui.Small, UiTheme.Soft);
        return Math.Min(box.Right, rest.X + (int)MathF.Ceiling(_ui.Small.Measure(place)));
    }

    private void DrawJob(Box box, Mapping line, Rgba color)
    {
        var x = box.X;
        var moment = line.When switch { Trigger.LongPress => "held long", Trigger.DoublePress => "pressed twice", Trigger.Release => "let go", _ => "" };
        var icon = _ui.Px(18);
        _ui.List.Shape(new Box(x, box.Y + ((box.Height - icon) / 2), icon, icon), IconOf(line.Action), color == UiTheme.Off ? UiTheme.Off : UiTheme.Soft);
        x += icon + _ui.Px(10);
        if (moment.Length > 0)
        {
            var width = (int)MathF.Ceiling(_ui.Small.Measure(moment));
            _ui.List.Text(new Box(x, box.Y, width + 1, box.Height), moment, _ui.Small, UiTheme.Soft);
            x += width + _ui.Px(10);
        }
        if (line.Action.Kind == ActionKind.SendKeys && Chord.Parse(line.Action.Keys) is { } chord) DrawKeys(Box.FromEdges(x, box.Y, box.Right, box.Bottom), chord, color, 24, _ui.Small);
        else _ui.List.Text(Box.FromEdges(x, box.Y, box.Right, box.Bottom), ButtonWords.Does(line.Action, _jobs), _ui.Body, color);
    }

    private int IconOf(ButtonAction action) => action.Kind switch
    {
        ActionKind.SendKeys => Shapes.Keys,
        ActionKind.TypeText => Shapes.Chat,
        ActionKind.Launch => Shapes.Folder,
        ActionKind.MouseButton => MouseIcon,
        ActionKind.ShiftHold or ActionKind.ShiftToggle => LayerIcon,
        ActionKind.SwitchProfile => Shapes.Copy,
        ActionKind.None => Shapes.Cross,
        _ => _jobs.FirstOrDefault(job => job.Command == AppCommand.Parse(action.Command)).Group switch { "Engineer" => Shapes.Microphone, "Overlays" => Shapes.Eye, "Chat" => Shapes.Chat, "Setup tests" => Shapes.Wrench, _ => Shapes.Gear },
    };

    /// <summary>Keys as they look on a keyboard, in words when there is no room for that.</summary>
    private void DrawKeys(Box box, Chord chord, Rgba ink, int size, SizedFont font)
    {
        var (x, height, gap) = (box.X, _ui.Px(size), _ui.Px(5));
        int WidthOf(byte key) => Math.Max(height, (int)MathF.Ceiling(font.Measure(Keys.TitleOf(key))) + _ui.Px(size * 0.7f));
        if (chord.Down.Sum(key => WidthOf(key) + gap) - gap > box.Width)
        {
            _ui.List.Text(box, string.Join(" + ", chord.Down.Select(key => Keys.TitleOf(key))), font, ink);
            return;
        }
        foreach (var key in chord.Down)
        {
            var width = WidthOf(key);
            var cap = new Box(x, box.Y + ((box.Height - height) / 2), width, height);
            var edge = Math.Max(1, _ui.Px(size / 12f));
            _ui.List.Fill(cap, UiTheme.InputBorder.WithAlpha(0.55f), _ui.Px(5));
            _ui.List.Fill(new Box(cap.X + 1, cap.Y + 1, cap.Width - 2, cap.Height - 1 - edge), UiTheme.Pressed, _ui.Px(4));
            _ui.List.Text(cap with { Height = cap.Height - edge }, Keys.TitleOf(key), font, ink, TextAlign.Center);
            x += width + gap;
        }
    }

    private void DrawLamp(Box box, bool on, int size)
    {
        var diameter = _ui.Px(size);
        var lamp = new Box(box.X, box.Y + ((box.Height - diameter) / 2), diameter, diameter);
        if (on) _ui.List.Fill(lamp.Inset(-_ui.Px(size * 0.3f)), UiTheme.Card.Mix(UiTheme.Accent, 0.35f), _ui.Px(size));
        _ui.List.Fill(lamp, on ? UiTheme.Accent : UiTheme.Input, diameter / 2f);
        if (!on) _ui.List.Stroke(lamp, UiTheme.InputBorder.Mix(UiTheme.Card, 0.3f), Math.Max(1, _ui.Px(1)), diameter / 2f);
    }

    /// <summary>Words to choose from, all visible at once. Returns the one that was clicked, or -1.</summary>
    private int Chips(string name, IReadOnlyList<string> titles, Func<int, bool> isChosen)
    {
        var (clicked, x) = (-1, 0);
        var line = _ui.Take(_ui.Px(38));
        for (var i = 0; i < titles.Count; i++)
        {
            var width = (int)MathF.Ceiling(_ui.BodyBold.Measure(titles[i])) + _ui.Px(26);
            if (x > 0 && x + width > line.Width) (line, x) = (_ui.Take(_ui.Px(38)), 0);
            if (Chip(new Box(line.X + x, line.Y + _ui.Px(3), width, _ui.Px(32)), HashCode.Combine(_ui.Id(name), i), titles[i], isChosen(i))) clicked = i;
            x += width + _ui.Px(8);
        }
        return clicked;
    }

    private bool Chip(Box box, int id, string title, bool chosen)
    {
        var touch = _ui.Interact(id, box);
        _ui.Describe(id, UiRole.Switch, title, box, on: chosen);
        if (touch.Hover) _ui.Cursor = UiCursor.Hand;
        _ui.List.Fill(box, chosen ? UiTheme.Accent : touch.Hover ? UiTheme.Pressed : UiTheme.Hover, _ui.Px(16));
        if (touch.Focused) _ui.List.Stroke(box.Inset(-_ui.Px(2)), UiTheme.Strong, _ui.Px(1.5f), _ui.Px(18));
        _ui.List.Text(box, title, chosen ? _ui.BodyBold : _ui.Body, chosen ? UiTheme.OnAccent : UiTheme.Text, TextAlign.Center);
        return touch.Clicked;
    }
}
