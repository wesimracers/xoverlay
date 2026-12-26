using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>One line of the button table: which button, what it does, when. Changes of a line that exists work at once; a new one is added when it is complete.</summary>
public sealed partial class ButtonsPage
{
    private static readonly (ActionKind Kind, int Icon, string Title, string Help)[] Kinds =
    [
        (ActionKind.SendKeys, Shapes.Keys, "Press keys", "In the game or in Windows"),
        (ActionKind.App, Shapes.Microphone, "Use this app", "Engineer, overlays, chat"),
        (ActionKind.Launch, Shapes.Folder, "Open something", "Program, file or web page"),
        (ActionKind.TypeText, Shapes.Chat, "Type a text", "A chat line, for example"),
        (ActionKind.MouseButton, MouseIcon, "Mouse", "Click or scroll"),
        (ActionKind.ShiftHold, LayerIcon, "Second jobs", "Gives other buttons one more"),
        (ActionKind.SwitchProfile, Shapes.Copy, "Other profile", "Changes all buttons at once"),
        (ActionKind.None, Shapes.Cross, "Nothing", "Switches a key off"),
    ];

    private static readonly (byte Key, string Title)[] KeyChoices = [(0, "No key"), .. Keys.ForChoosing().Select(key => (key, Keys.TitleOf(key)))];
    private static readonly (KeyMods Mod, string Name)[] Modifiers = [(KeyMods.Ctrl, "Ctrl"), (KeyMods.Shift, "Shift"), (KeyMods.Alt, "Alt"), (KeyMods.Win, "Win")];
    private static readonly MouseButton[] MouseChoices = Enum.GetValues<MouseButton>();

    /// <summary>A line that is not in the settings yet.</summary>
    private Mapping? _draft;
    /// <summary>Where the line is that the page shows. Not the line itself: "Undo" replaces all of them.</summary>
    private (bool Always, int Index) _place = (false, -1);
    private (string Text, Rgba Color) _message;
    /// <summary>The words in the search box when the line was opened from there.</summary>
    private string _openedFrom = "";
    /// <summary>"Add" was clicked although something is missing.</summary>
    private bool _tooEarly;

    private Mapping? Line => _draft ?? (ListOf(_place.Always) is var lines && (uint)_place.Index < (uint)lines.Count ? lines[_place.Index] : null);

    private void OpenLine(bool always, int index)
    {
        _openedFrom = _ui.Filter;
        Show(null, always, index);
    }

    /// <param name="input">Empty = ask for it now.</param>
    private void StartNew(ButtonAction action, bool always, int layer, string input = "")
    {
        _openedAt = 0;
        Show(new Mapping { Action = action, Layer = layer, Input = input }, always, -1);
        if (input.Length == 0) AskForButton();
    }

    private void Show(Mapping? draft, bool always, int index)
    {
        if (Line is null) _listScroll = _ui.ScrollOffset;
        // Another profile may come into use meanwhile. The line belongs to this one.
        _shownProfile = Shown.Name;
        (_draft, _place, _message, _tooEarly, _ui.ScrollTo) = (draft, (always, index), default, false, 0);
        _ui.Changed();
    }

    private void Close()
    {
        _desk.StopListening();
        (_draft, _place, _openedFrom, _ui.ScrollTo) = (null, (false, -1), "", _listScroll);
        if (_openedAt != 0) _ui.Focus(_openedAt);
        _ui.Changed();
    }

    /// <summary>Something about the line has changed.</summary>
    private void Keep()
    {
        if (_draft is null) Store(_place.Always, null);
        _ui.Changed();
    }

    /// <summary>Saves, with a new line or without.</summary>
    private void Store(bool always, Mapping? added)
    {
        if (added is not null) ListOf(always).Add(added);
        if (Line is { } line) _now.Remember(Settings, line.Input);
        _app.Save();
    }

    private void AskForButton()
    {
        _message = default;
        _desk.Listen(ListenFor.Input, answer =>
        {
            if (Line is not { } line) return;
            if (answer.Length == 0) _message = ("Nothing came. Is the wheel switched on and connected?", UiTheme.Warn);
            else if (_draft is not null && ListOf(_place.Always).FindIndex(other => other.On && other.Input == answer && other.Layer == line.Layer && other.When == line.When) is >= 0 and var index)
                (_draft, _place, _message) = (null, (_place.Always, index), ("This button already has a job. Here it is.", UiTheme.Accent));
            else
            {
                line.Input = answer;
                Keep();
            }
        });
    }

    private void DrawEditor(Mapping line)
    {
        var known = InputId.TryParse(line.Input, out var input);
        DrawEnds(line, known);
        if (_message.Text is { } text) _ui.Notice(text, _message.Color, Shapes.Info);
        if (ReplacedBy(line, _place.Always) is { } hint) _ui.Notice(hint, UiTheme.Warn, Shapes.Info);
        DrawButtonCard(line, known, input);
        // First things first: the button, then its job.
        if (!known) return;
        using (_ui.Card("What it does"))
        {
            _ui.Space(4);
            DrawKinds(line);
            _ui.Space(10);
            DrawDetails(line, input);
        }
        DrawWhen(line, input);
    }

    /// <summary>The way out is always at the top: back, add, remove.</summary>
    private void DrawEnds(Mapping line, bool known)
    {
        var (row, title) = (_ui.Take(_ui.Px(52)), _draft is not null ? "New button" : NameOf(line));
        var escape = _ui.Happened is { Kind: UiEventKind.Key, Key: UiKey.Escape } && !_ui.Typing && _now.Listening == ListenFor.Nothing;
        if (_ui.IconAt(new Box(row.X - _ui.Px(6), row.Y + _ui.Px(5), _ui.Px(34), _ui.Px(34)), "Back", BackIcon) || escape) Close();
        _ui.List.Text(new Box(row.X + _ui.Px(36), row.Y, row.Width - _ui.Px(36), _ui.Px(44)), title, _ui.Title, UiTheme.Strong);
        var x = row.Right;
        bool Button(string text, ButtonLook look, int icon)
        {
            var width = _ui.ButtonWidth(text, icon);
            x -= width;
            var pressed = _ui.ButtonAt(new Box(x, row.Y + _ui.Px(4), width, _ui.Px(36)), text, look, icon);
            x -= _ui.Px(8);
            return pressed;
        }
        var problem = known ? ButtonCheck.Problem(line, Settings, _place.Always) : null;
        if (_draft is not null)
        {
            // Never switched off: a text box hands over what was typed only when something else is clicked, which may be this button.
            if (known && Button("Add", problem is null ? ButtonLook.Primary : ButtonLook.Normal, Shapes.Check))
            {
                if (problem is null)
                {
                    Store(_place.Always, line);
                    Close();
                    return;
                }
                _tooEarly = true;
            }
        }
        else
        {
            if (Button("Done", ButtonLook.Primary, Shapes.Check)) Close();
            if (Button("Remove", ButtonLook.Normal, Shapes.Trash))
            {
                ListOf(_place.Always).RemoveAt(_place.Index);
                _app.Save();
                Close();
                _ui.Toast("Removed", "Undo", _app.Undo);
                return;
            }
        }
        if (problem is not null) _ui.List.Text(Box.FromEdges(row.X + _ui.Px(52) + (int)_ui.Title.Measure(title), row.Y, x - _ui.Px(4), row.Y + _ui.Px(44)), problem, _ui.Body, _draft is null || _tooEarly ? UiTheme.Warn : UiTheme.Soft, TextAlign.Right);
    }

    private void DrawButtonCard(Mapping line, bool known, InputId input)
    {
        using var card = _ui.Card();
        var row = _ui.Take(_ui.Px(48));
        var listening = _now.Listening == ListenFor.Input;
        DrawLamp(new Box(row.X + _ui.Px(8), row.Y, _ui.Px(18), row.Height), listening || (known && _now.Lit.Contains(input.Plain)), 18);
        var text = row with { X = row.X + _ui.Px(44), Width = row.Width - _ui.Px(44) };
        var button = listening ? "Cancel" : known ? "Take another button" : "Try again";
        var width = _ui.ButtonWidth(button, -1);
        if (_ui.ButtonAt(new Box(row.Right - width, row.Y + _ui.Px(7), width, _ui.Px(34)), button, known || listening ? ButtonLook.Normal : ButtonLook.Primary))
        {
            if (!listening) AskForButton();
            else if (known) _desk.StopListening();
            else Close();
        }
        if (listening || !known)
        {
            var job = line.Action.Kind == ActionKind.App ? $" for \"{ButtonWords.Does(line.Action, _jobs)}\"" : "";
            _ui.List.Text(text with { Height = _ui.Px(27) }, listening ? $"Press the button or key{job} now" : "Which button?", _ui.Heading, UiTheme.Strong);
            _ui.List.Text(new Box(text.X, text.Y + _ui.Px(25), text.Width - width, _ui.Px(20)), "Any button of your wheel, a key, several keys together or a mouse button.", _ui.Small, UiTheme.Soft);
            return;
        }
        _ui.List.Text(text with { Height = _ui.Px(27) }, ButtonWords.NameOf(input), _ui.Heading, UiTheme.Strong);
        _ui.List.Text(new Box(text.X, text.Y + _ui.Px(25), text.Width - width, _ui.Px(20)),
            input.Kind == InputKind.Controller ? $"{PlaceOf(input)}. The game sees it too, so take a free one." : PlaceOf(input), _ui.Small, UiTheme.Soft);
    }

    private void DrawKinds(Mapping line)
    {
        var (perRow, gap) = (_ui.Width < _ui.Px(760) ? 2 : 4, _ui.Px(8));
        using var stop = _ui.OneStop("kinds");
        for (var start = 0; start < Kinds.Length; start += perRow)
        {
            var row = _ui.Take(_ui.Px(64));
            var width = (row.Width - (gap * (perRow - 1))) / perRow;
            for (var i = 0; i < perRow; i++)
            {
                var (kind, icon, title, help) = Kinds[start + i];
                var chosen = line.Action.Kind == kind || (kind == ActionKind.ShiftHold && line.Action.Kind == ActionKind.ShiftToggle);
                var tile = new Box(row.X + (i * (width + gap)), row.Y, width, row.Height - gap);
                var touch = _ui.Interact(_ui.Id(title), tile, chosen: chosen);
                _ui.Describe(_ui.Id(title), UiRole.Radio, title, tile, on: chosen);
                if (touch.Hover) _ui.Cursor = UiCursor.Hand;
                _ui.List.Fill(tile, chosen ? UiTheme.Selection : touch.Hover ? UiTheme.Hover : UiTheme.Input, _ui.Px(6));
                _ui.List.Stroke(tile, chosen ? UiTheme.Accent : UiTheme.Border, Math.Max(1, _ui.Px(chosen ? 1.5f : 1)), _ui.Px(6));
                if (touch.Focused) _ui.FocusRing(tile, _ui.Px(6));
                _ui.List.Shape(new Box(tile.X + _ui.Px(14), tile.Y + ((tile.Height - _ui.Px(22)) / 2), _ui.Px(22), _ui.Px(22)), icon, chosen ? UiTheme.Accent : UiTheme.Soft);
                var text = new Box(tile.X + _ui.Px(48), tile.Y + _ui.Px(8), tile.Width - _ui.Px(52), _ui.Px(21));
                _ui.List.Text(text, title, _ui.BodyBold, UiTheme.Strong);
                _ui.List.Text(text with { Y = text.Bottom - _ui.Px(1), Height = _ui.Px(19) }, help, _ui.Small, UiTheme.Soft);
                if (touch.Clicked && !chosen) Choose(line, kind);
            }
        }
    }

    private void Choose(Mapping line, ActionKind kind)
    {
        line.Action.Kind = kind;
        // Whatever controls this app should work everywhere, unless the driver wants it otherwise.
        if (_draft is not null) _place.Always = kind == ActionKind.App && line.Layer == 0;
        // Second jobs belong to the profile, and they are there from the moment the button goes down.
        if (kind == ActionKind.ShiftHold && _place.Always) MoveTo(always: false, line);
        if (kind == ActionKind.ShiftHold) (line.When, line.Action.Layer) = (Trigger.Press, Enumerable.Range(1, ButtonSettings.MaxLayer).FirstOrDefault(layer => !IsBrought(layer), 1));
        if (kind == ActionKind.SwitchProfile && line.Action.Profile.Length == 0) line.Action.Profile = ButtonAction.NextProfile;
        Keep();
    }

    // ---- what it does ----

    private void DrawDetails(Mapping line, InputId input)
    {
        var action = line.Action;
        if (action.Asks && ButtonCheck.CanStart(action))
        {
            _ui.Notice($"This came with your backup, and nobody knows whether somebody has changed it there. The button {ButtonWords.InFull(action)}. Is that what you want?", UiTheme.Warn, Shapes.Warning);
            if (_ui.Button("Yes, let it work", ButtonLook.Primary) && !_ui.Doubled) KeepHis(action);
        }
        switch (action.Kind)
        {
            case ActionKind.SendKeys: DrawKeyChoice(action); break;
            case ActionKind.App: DrawJobs(action); break;
            case ActionKind.Launch: DrawLaunch(action); break;
            case ActionKind.TypeText:
                // if (_ui.TextBox("Text", ref action.Text, "gg everyone", most: 500) | _ui.Toggle("Press Enter afterwards", ref action.Enter, "Sends the line. Open the chat of the game first.")) Keep();  // 261226-140050 CLA
                if (_ui.TextBox("Text", ref action.Text, "gg everyone", most: 500) | _ui.Toggle("Press Enter afterwards", ref action.Enter, "Sends the line. Open the chat of the game first.")) KeepHis(action);  // 261226-140050 CLA
                break;
            case ActionKind.MouseButton:
                if (_ui.Chips("mouse", [.. MouseChoices.Select(button => ButtonWords.Does(new ButtonAction { Kind = ActionKind.MouseButton, Button = button }, []))], i => action.Button == MouseChoices[i]) is >= 0 and var picked)
                {
                    action.Button = MouseChoices[picked];
                    Keep();
                }
                break;
            case ActionKind.ShiftHold or ActionKind.ShiftToggle: DrawLayerChoice(action, input); break;
            case ActionKind.SwitchProfile:
                if (_ui.Choice("Profile", ref action.Profile, [(ButtonAction.NextProfile, "The next one"), (ButtonAction.PreviousProfile, "The one before"), .. Settings.Profiles.Select(profile => (profile.Name, profile.Name))], Settings.Profiles.Count < 2 ? "There is only one profile so far. Add more at the end of the list of buttons." : "")) Keep();
                break;
            default:
                _ui.Paragraph(input.Kind == InputKind.Controller ? "This app does nothing with it. The game still sees it: buttons of a controller cannot be taken away from a game." : "The key or mouse button is switched off for the whole PC as long as the buttons are on.", UiTheme.Soft);
                break;
        }
    }

    private void DrawKeyChoice(ButtonAction action)
    {
        var chord = Chord.Parse(action.Keys);
        var listening = _now.Listening == ListenFor.Keys;
        var row = _ui.Take(_ui.Px(56));
        var button = listening ? "Cancel" : "Record";
        var width = _ui.ButtonWidth(button, listening ? -1 : Shapes.Dot);
        var keys = row with { Width = row.Width - width - _ui.Px(8) };
        if (_ui.ButtonAt(new Box(row.Right - width, row.Y + _ui.Px(11), width, _ui.Px(34)), button, chord is null && !listening ? ButtonLook.Primary : ButtonLook.Normal, listening ? -1 : Shapes.Dot))
        {
            if (listening) _desk.StopListening();
            else _desk.Listen(ListenFor.Keys, answer =>
            {
                if (answer.Length == 0 || Line is not { } line) return;
                line.Action.Keys = answer;
                // Keep();  // 261226-140050 CLA
                // removed  261226-140050 CLA
                KeepHis(line.Action);
            });
        }
        if (!listening)
        {
            width = _ui.ButtonWidth("Take a free one", -1);
            if (_ui.ButtonAt(new Box(keys.Right - width, row.Y + _ui.Px(11), width, _ui.Px(34)), "Take a free one")) SetKeys(action, KeyMods.None, FreeKey());
            keys = keys with { Width = keys.Width - width - _ui.Px(8) };
        }
        if (listening && Chord.Parse(_now.KeysSoFar) is { } soFar) DrawKeys(keys, soFar, UiTheme.Accent, 38, _ui.BodyBold);
        else if (listening) _ui.List.Text(keys, "Press the keys together, then let go", _ui.Heading, UiTheme.Strong);
        else if (chord is not null) DrawKeys(keys, chord, UiTheme.Strong, 38, _ui.BodyBold);
        else _ui.List.Text(keys, "No key yet. Record it, or choose it below.", _ui.Body, UiTheme.Soft);

        var main = chord is { IsModifier: false } ? chord.Down[^1] : (byte)0;
        var mods = chord is null ? KeyMods.None : chord.IsModifier ? chord.Down.Aggregate(KeyMods.None, (all, key) => all | Keys.ModOf(key)) : chord.Mods;
        var line = _ui.Take(_ui.Px(44));
        var x = line.X;
        foreach (var (mod, name) in Modifiers)
        {
            var chip = new Box(x, line.Y + _ui.Px(6), _ui.Px(64), _ui.Px(32));
            if (_ui.ChipAt(chip, _ui.Id(name), name, (mods & mod) != 0)) SetKeys(action, mods ^ mod, main);
            x += chip.Width + _ui.Px(8);
        }
        if (_ui.ChoiceAt(new Box(x + _ui.Px(4), line.Y + _ui.Px(6), _ui.Px(200), _ui.Px(32)), "key", ref main, KeyChoices)) SetKeys(action, mods, main);
        _ui.Paragraph("F13 to F24 are on no keyboard, so nothing else reacts to them. Take one, then set it in the game by pressing this button. If the game does not accept it, record another key.", UiTheme.Soft, _ui.Small);
    }

    private void SetKeys(ButtonAction action, KeyMods mods, byte main)
    {
        action.Keys = string.Join('+', Modifiers.Where(modifier => (mods & modifier.Mod) != 0).Select(modifier => modifier.Name).Concat(main > 0 ? [Keys.NameOf(main)] : []));
        KeepHis(action);
    }

    /// <summary>What he has chosen or typed himself he need not allow.</summary>
    private void KeepHis(ButtonAction action)
    {
        action.Asks = false;
        Keep();
    }

    private byte FreeKey()
    {
        const byte f13 = 0x7C, f24 = 0x87;
        var used = Settings.Profiles.SelectMany(profile => profile.Mappings).Concat(Settings.Always).Where(line => line != Line && line.Action.Kind == ActionKind.SendKeys).Select(line => line.Action.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var key = f13; key <= f24; key++)
            if (!used.Contains(Keys.NameOf(key))) return key;
        return f13;
    }

    private void DrawJobs(ButtonAction action)
    {
        var chosen = AppCommand.Parse(action.Command);
        foreach (var group in _jobs.GroupBy(job => job.Group))
        {
            _ui.List.Text(_ui.Take(_ui.Px(26)), group.Key, _ui.Small, UiTheme.Soft);
            var jobs = group.ToArray();
            var picked = _ui.Chips(group.Key, [.. jobs.Select(job => job.Title)], i => jobs[i].Command == chosen);
            if (picked < 0) continue;
            action.Command = jobs[picked].Command.ToString();
            Keep();
        }
    }

    private void DrawLaunch(ButtonAction action)
    {
        var changed = _ui.TextBox("Program, file, folder or web page", ref action.Path, "C:\\...  or  https://...", most: 1000);
        switch (_ui.Buttons(("Choose a file", ButtonLook.Normal), ("Choose a folder", ButtonLook.Normal)))
        {
            case 0 when _ui.Host.PickFile("What shall the button open?", "Programs and shortcuts|*.exe;*.lnk;*.bat;*.cmd|All files|*.*") is { } file: (action.Path, changed) = (file, true); break;
            case 1 when _ui.Host.PickFolder("Which folder shall the button open?") is { } folder: (action.Path, changed) = (folder, true); break;
        }
        changed |= _ui.TextBox("Start options", ref action.Arguments, "none", "Text a program gets when it starts. Most need none.", most: 2000);
        changed |= _ui.TextBox("Start in folder", ref action.Folder, "its own folder", most: 1000);
        // if (changed) Keep();  // 261226-121615 CLA
        if (changed) KeepHis(action);  // 261226-140050 CLA
    }

    private void DrawLayerChoice(ButtonAction action, InputId input)
    {
        if (_ui.Segments("Second jobs", ref action.Kind, [(ActionKind.ShiftHold, "While held"), (ActionKind.ShiftToggle, "On and off")])) Keep();
        if (Enumerable.Range(1, ButtonSettings.MaxLayer).Any(IsBrought) && _ui.Segments("Which ones", ref action.Layer, [(1, "1"), (2, "2"), (3, "3")], "Buttons with the same number bring the same second jobs.")) Keep();
        _ui.Paragraph(action.Kind == ActionKind.ShiftHold
            ? $"While you hold {ButtonWords.NameOf(input)}, other buttons do their second job. Those without one keep their normal job."
            : $"Press {ButtonWords.NameOf(input)} once and other buttons do their second job. Press it again and all is normal.", UiTheme.Soft);
        if (_draft is null && _ui.Button("Give a button a second job", ButtonLook.Normal, Shapes.Plus)) StartNew(new ButtonAction(), always: false, action.Layer);
    }

    // ---- when ----

    private void DrawWhen(Mapping line, InputId input)
    {
        using var card = _ui.Card("When");
        var changed = false;
        var isShift = IsShift(line);
        if (!input.IsNotch && !isShift) changed |= _ui.Segments("Moment", ref line.When, [(Trigger.Press, "Pressed"), (Trigger.LongPress, "Held long"), (Trigger.DoublePress, "Twice"), (Trigger.Release, "Let go")], line.When switch
        {
            Trigger.LongPress => $"After {Settings.LongPressMilliseconds / 1000f:0.##} seconds. A short press can have another job.",
            Trigger.DoublePress => "Two quick presses. A single press can have another job.",
            Trigger.Release => JobsOf(line).Exists(IsShift) ? "Only when no other button was pressed meanwhile." : "Good for the off side of a toggle switch.",
            _ => JobsOf(line).Exists(other => other.When == Trigger.DoublePress) ? "Comes a quarter of a second later, because pressing it twice does something else." : "",
        });
        var layers = _place.Always ? [] : Enumerable.Range(1, ButtonSettings.MaxLayer).Where(layer => line.Layer == layer || IsBrought(layer)).ToArray();
        if (layers.Length > 0) changed |= _ui.Choice("With another button", ref line.Layer, [(0, "Always, this is its normal job"), .. layers.Select(layer => (layer, LayerName(layer)))]);
        if (line.Action.Kind == ActionKind.SendKeys && line.When != Trigger.Release && !input.IsNotch) changed |= _ui.Toggle("Only a short press", ref line.Action.Tap, "For switches and knobs that keep their button down. Off: the key stays down as long as the button.");
        if (input.Kind != InputKind.Controller) changed |= _ui.Toggle($"Keep {(input.Kind == InputKind.Key ? "the key" : "the click")} from other programs", ref line.Block,
            input.Kind == InputKind.Mouse ? "While this is on, Windows asks this app about every move of the mouse." : "Off: the key also does what it always did.");
        var everywhere = _place.Always;
        if (line.Layer == 0 && !isShift && _ui.Toggle("Works everywhere", ref everywhere, "In every profile, and also while the buttons are switched off.")) MoveTo(everywhere, line);
        changed |= _ui.TextBox("Note", ref line.Note, "for yourself", most: 200);
        if (changed) Keep();
        if (_draft is null && !input.IsNotch && FreeMoment(line) is { } moment && _ui.Button("Give this button one more job", ButtonLook.Normal, Shapes.Plus))
        {
            StartNew(new ButtonAction(), _place.Always, line.Layer, line.Input);
            _draft!.When = moment;
        }
    }

    private static bool IsShift(Mapping line) => line.Action.Kind is ActionKind.ShiftHold or ActionKind.ShiftToggle;

    /// <summary>Another button brings this layer.</summary>
    private bool IsBrought(int layer) => Shown.Mappings.Exists(line => line != Line && IsShift(line) && line.Action.Layer == layer);

    /// <summary>Everything this button does in this layer.</summary>
    private List<Mapping> JobsOf(Mapping line) => ListOf(_place.Always).FindAll(other => other.Input == line.Input && other.Layer == line.Layer);

    /// <summary>The next moment at which this button has no job yet.</summary>
    private Trigger? FreeMoment(Mapping line)
    {
        var jobs = JobsOf(line);
        // A button that brings second jobs is held for longer than a long press takes.
        foreach (var moment in (ReadOnlySpan<Trigger>)(jobs.Exists(IsShift) ? [Trigger.Release] : [Trigger.Press, Trigger.LongPress, Trigger.DoublePress, Trigger.Release]))
            if (!jobs.Exists(other => other.When == moment)) return moment;
        return null;
    }

    private void MoveTo(bool always, Mapping line)
    {
        if (_draft is not null)
        {
            _place.Always = always;
            return;
        }
        ListOf(!always).Remove(line);
        ListOf(always).Add(line);
        _place = (always, ListOf(always).Count - 1);
        _app.Save();
    }
}
