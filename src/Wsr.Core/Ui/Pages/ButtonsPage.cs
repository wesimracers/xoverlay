using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Scripts;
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
    /// <summary>The line in the list that was opened: the keyboard goes back there.</summary>
    private int _openedAt;

    public override string Title => "Buttons";
    public override int Icon => Shapes.Keys;
    public override bool StartsGroup => true;
    /// <summary>Keeps the controllers awake while the page is open. A pressed button redraws the page at once.</summary>
    public override double RefreshEvery => 1;
    public override IReadOnlyList<(string What, string Words)> Topics => [("Give a button a job", "hotkey shortcut key bind macro joystick assign rotary encoder knob layer")];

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
        // (_now, _jobs) = (_desk.Now, ButtonWords.Jobs(app.Overlays.Select(overlay => (overlay.Spec.Id, overlay.Spec.Title)), app.Settings.Layouts.Select(layout => layout.Name)));  // 261226-110601 CLA
        (_now, _jobs) = (_desk.Now, ButtonWords.Jobs(app.Overlays.Select(overlay => (overlay.Spec.Id, overlay.Spec.Title)), app.Settings.Layouts.Select(layout => layout.Name), app.Service<IScriptDesk>().Rows.Select(static row => (row.Entry.Id, row.Entry.Name))));  // 261226-110601 CLA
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
            var waits = ButtonCheck.Waits(Settings);
            // foreach (var problem in _now.Problems) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);  // 261226-140050 CLA
            foreach (var problem in _now.Problems)  // 261226-140050 CLA
                if (problem != waits) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
            DrawWaiting();
            DrawStrip();
            DrawProfiles();
            DrawNotes();
        }
        DrawLines(ListTitle, Shown.Mappings, always: false);
        DrawLines("Works everywhere", Settings.Always, always: true);
        DrawFreeJobs();
        DrawControllers();
        DrawMore();
    }

    /// <summary>What came with a backup and could start something. He reads all of it here, and one click is his yes to what he has read.</summary>
    private void DrawWaiting()
    {
        Mapping[] waiting = [.. ButtonCheck.Waiting(Settings)];
        if (waiting.Length == 0) return;
        using var card = _ui.Card("From your backup", "These buttons can start something, and somebody could have changed them where your backup lies. Read them, then say yes.");
        foreach (var line in waiting) _ui.Paragraph($"{NameOf(line)} {ButtonWords.InFull(line.Action)}");
        _ui.Space(6);
        if (!_ui.Button(waiting.Length == 1 ? "Yes, let it work" : $"Yes, let all {waiting.Length} work", ButtonLook.Primary) || _ui.Doubled) return;
        foreach (var line in waiting) line.Action.Asks = false;
        _app.Save();
        _ui.Changed();
    }

    private void DrawHeader()
    {
        var on = Settings.On;
        var key = Settings.Always.Find(line => line.On && AppCommand.Parse(line.Action.Command).Kind == CommandKind.ToggleButtons && InputId.TryParse(line.Input, out _));
        var help = key is null || !InputId.TryParse(key.Input, out var input) ? "" : $"{ButtonWords.NameOf(input)} does this too.";
        if (_ui.PageSwitch("Buttons", "Buttons on", ref on, help)) SwitchOn(on);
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
        using var stop = _ui.OneStop(title);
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

    /// <summary>For the search. The engineer says "press confirm" also to those who have not given that job to a button yet.</summary>
    private void DrawFreeJobs()
    {
        if (_ui.Filter.Length == 0) return;
        var taken = Settings.Always.Concat(Shown.Mappings).Where(line => line.Action.Kind == ActionKind.App).Select(line => AppCommand.Parse(line.Action.Command)).ToHashSet();
        AppJob[] free = [.. _jobs.Where(job => !taken.Contains(job.Command) && _ui.Matches(job.Title))];
        // A word that fits so many of them is no answer.
        if (free.Length is 0 or > 8) return;
        using var card = _ui.Card("Jobs without a button");
        foreach (var job in free)
        {
            if (!_ui.RowButton(job.Title, MissingFor(job.Command), "Choose a button", also: _ui.Filter)) continue;
            _openedFrom = _ui.Filter;
            StartNew(new ButtonAction { Kind = ActionKind.App, Command = job.Command.ToString() }, always: true, layer: 0);
        }
    }

    /// <summary>What cannot be read is shown as it is.</summary>
    private static string NameOf(Mapping line) => InputId.TryParse(line.Input, out var input) ? ButtonWords.NameOf(input) : line.Input;

    private string PlaceOf(Mapping line) => InputId.TryParse(line.Input, out var input) ? PlaceOf(input) : "";

    private string PlaceOf(InputId input) => ButtonWords.PlaceOf(input, Settings.Devices.Concat(_now.Controllers.Select(controller => controller.Entry)));

    private void DrawFirstSteps()
    {
        if (_ui.Filter.Length > 0) return;
        // Two of them go to the list below: when he has made one, it must not say "nothing yet" and ask for the same again.
        static ButtonAction Ours(CommandKind job) => new() { Kind = ActionKind.App, Command = new AppCommand(job).ToString() };
        (string Text, ButtonAction Action, bool Always, bool IsThere)[] all =
        [
            ("Talk to the engineer", Ours(CommandKind.Talk), true, Settings.Has(CommandKind.Talk)), ("Press a key in the game", new ButtonAction(), false, false),
            ("Show or hide all overlays", Ours(CommandKind.ToggleAllOverlays), true, Settings.Has(CommandKind.ToggleAllOverlays)), ("Start a program", new ButtonAction { Kind = ActionKind.Launch }, false, false),
        ];
        var steps = Array.FindAll(all, step => !step.IsThere);
        _ui.Paragraph(steps.Length == all.Length ? "Nothing here yet. Choose what you want first, then press the button for it." : "Choose what you want next, then press the button for it.");
        _ui.Space(6);
        var pressed = _ui.Buttons([.. steps.Select((step, i) => (step.Text, i == 0 ? ButtonLook.Primary : ButtonLook.Normal))]);
        if (pressed >= 0) StartNew(steps[pressed].Action, steps[pressed].Always, layer: 0);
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
        return held.Length > 0 ? $"While {held} is held" : switched.Length > 0 ? $"After {switched}, until it is pressed again" : $"Second jobs that no button brings yet (number {layer})";
    }

    private void DrawLine(List<Mapping> lines, int index, bool always, bool inLayer)
    {
        var line = lines[index];
        var problem = ButtonCheck.Problem(line, Settings, always) ?? (ButtonCheck.IsDouble(lines, line) ? "This button is there twice. Only the first line works." : null) ?? ReplacedBy(line, always);
        var (row, id) = (_ui.Take(_ui.Px(40)), HashCode.Combine(_ui.Id("line"), always, index));
        // Not the jobs that the same button has in other layers.
        var lit = line.On && _lit.Exists(acting => acting.Always == always && lines[acting.Index].Layer == line.Layer && lines[acting.Index].Input == line.Input);
        var open = row with { Width = row.Width - _ui.Px(58) };
        var touch = _ui.Interact(id, open);
        _ui.Describe(id, UiRole.Button, $"{NameOf(line)} {PlaceOf(line)}: {ButtonWords.Does(line.Action, _jobs)}. {problem}", open);
        if (lit) _ui.List.Fill(row, UiTheme.Accent.WithAlpha(0.16f), _ui.Px(5));
        else if (touch.Hover) _ui.List.Fill(row, UiTheme.Hover, _ui.Px(5));
        else _ui.List.Fill(new Box(row.X, row.Bottom - 1, row.Width, 1), UiTheme.Border.WithAlpha(0.5f));
        if (touch.Focused) _ui.FocusRing(row.Inset(_ui.Px(3)), _ui.Px(3));
        if (inLayer) _ui.List.Fill(new Box(row.X + _ui.Px(16), row.Y, _ui.Px(2), row.Height), UiTheme.Accent.WithAlpha(0.45f));

        var (x, second, third, end) = (row.X + _ui.Px(inLayer ? 34 : 12), row.X + (row.Width * 34 / 100), row.X + (row.Width * 58 / 100), open.Right - _ui.Px(8));
        var missing = MissingFor(AppCommand.Parse(line.Action.Command));
        var remark = problem is not null && line.On ? problem : missing.Length > 0 ? missing : line.Note;
        DrawLamp(new Box(x, row.Y, _ui.Px(10), row.Height), lit, 10);
        var name = Box.FromEdges(x + _ui.Px(22), row.Y, second, row.Bottom);
        if (InputId.TryParse(line.Input, out var input)) DrawName(name, input, line.On ? UiTheme.Strong : UiTheme.Off);
        else _ui.List.Text(name, line.Input, _ui.BodyBold, UiTheme.Off);
        // A long job may take what the remark leaves free.
        var room = remark.Length == 0 ? end : Math.Max(third, end - _ui.Px(12) - (int)MathF.Ceiling(_ui.Small.Measure(remark)));
        var after = Math.Max(third, DrawJob(Box.FromEdges(second + _ui.Px(8), row.Y, room, row.Bottom), line, line.On ? UiTheme.Strong : UiTheme.Off)) + _ui.Px(12);
        _ui.List.Text(Box.FromEdges(after, row.Y, end, row.Bottom), remark, _ui.Small, remark == problem ? UiTheme.Warn : UiTheme.Soft);

        if (touch.Hover) _ui.Cursor = UiCursor.Hand;
        if (Switched(new Box(row.Right - _ui.Px(44), row.Y, _ui.Px(36), row.Height), HashCode.Combine(_ui.Id("switch"), always, index), $"{NameOf(line)} on", line.On))
        {
            line.On = !line.On;
            _app.Save();
            _ui.Changed();
        }
        if (!touch.Clicked) return;
        _openedAt = id;
        OpenLine(always, index);
    }

    /// <summary>The button works, but what it is for does not yet.</summary>
    private string MissingFor(AppCommand job) => job.IsForChat && _app.Settings.Chat is { Twitch: false, YouTube: false, Discord: false } ? "The chat is off."
        : job.Kind != CommandKind.Talk ? "" : !_app.Settings.Engineer.On ? "The engineer is off." : EarsCard.Hears(_app) ? "" : "He cannot hear you yet.";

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
        if (touch.Focused) _ui.FocusRing(place, radius);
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
        var wanted = (int)MathF.Ceiling(_ui.Small.Measure(place));
        // Half the name of a controller still helps. That a key is on the keyboard everybody knows.
        if (rest.Width < (input.Kind == InputKind.Controller ? _ui.Px(40) : wanted)) return box.X + width;
        _ui.List.Text(rest, place, _ui.Small, UiTheme.Soft);
        return Math.Min(box.Right, rest.X + wanted);
    }

    /// <summary>What the button does. Returns where the text ends.</summary>
    private int DrawJob(Box box, Mapping line, Rgba color)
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
        var rest = Box.FromEdges(x, box.Y, box.Right, box.Bottom);
        if (line.Action.Kind == ActionKind.SendKeys && Chord.Parse(line.Action.Keys) is { } chord) return DrawKeys(rest, chord, color, 24, _ui.Small);
        var does = ButtonWords.Does(line.Action, _jobs);
        _ui.List.Text(rest, does, _ui.Body, color);
        return Math.Min(box.Right, x + (int)MathF.Ceiling(_ui.Body.Measure(does)));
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

    /// <summary>Keys as they look on a keyboard, in words when there is no room for that. Returns where they end.</summary>
    private int DrawKeys(Box box, Chord chord, Rgba ink, int size, SizedFont font)
    {
        var (x, height, gap) = (box.X, _ui.Px(size), _ui.Px(5));
        int WidthOf(byte key) => Math.Max(height, (int)MathF.Ceiling(font.Measure(Keys.TitleOf(key))) + _ui.Px(size * 0.7f));
        if (chord.Down.Sum(key => WidthOf(key) + gap) - gap > box.Width)
        {
            var words = string.Join(" + ", chord.Down.Select(key => Keys.TitleOf(key)));
            _ui.List.Text(box, words, font, ink);
            return Math.Min(box.Right, box.X + (int)MathF.Ceiling(font.Measure(words)));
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
        return x - gap;
    }

    private void DrawLamp(Box box, bool on, int size)
    {
        var diameter = _ui.Px(size);
        var lamp = new Box(box.X, box.Y + ((box.Height - diameter) / 2), diameter, diameter);
        if (on) _ui.List.Fill(lamp.Inset(-_ui.Px(size * 0.3f)), UiTheme.Card.Mix(UiTheme.Accent, 0.35f), _ui.Px(size));
        _ui.List.Fill(lamp, on ? UiTheme.Accent : UiTheme.Input, diameter / 2f);
        if (!on) _ui.List.Stroke(lamp, UiTheme.InputBorder.Mix(UiTheme.Card, 0.3f), Math.Max(1, _ui.Px(1)), diameter / 2f);
    }
}
