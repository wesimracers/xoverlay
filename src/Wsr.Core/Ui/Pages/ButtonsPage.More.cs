using Wsr.Core.Buttons;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Settings;

namespace Wsr.Core.Ui.Pages;

/// <summary>Everything a driver needs once or never: profiles, controllers, timing, the import from InputForge.</summary>
public sealed partial class ButtonsPage
{
    private static readonly (SessionKind Kind, string Title)[] SessionNames = [(SessionKind.Testing, "Testing"), (SessionKind.Practice, "Practice"), (SessionKind.Qualifying, "Qualifying"), (SessionKind.WarmUp, "Warm-up"), (SessionKind.Race, "Race")];

    private IReadOnlyList<string> _notes = [];
    private bool _profileOpen;
    /// <summary>Id of the controller that is being looked for.</summary>
    private string _asked = "";

    // ---- profiles ----

    private void DrawProfiles()
    {
        if (!HasProfiles) return;
        var shown = Shown;
        using var card = _ui.Card("Profiles");
        var names = Settings.Profiles.Select(profile => profile.Name == _now.Profile ? $"{profile.Name}  (in use)" : profile.Name).ToArray();
        if (_ui.Chips("profiles", names, i => Settings.Profiles[i] == shown) is >= 0 and var picked) _shownProfile = Settings.Profiles[picked].Name;
        _ui.Paragraph(RuleOf(shown), UiTheme.Soft);
        _ui.Space(4);
        var canUse = ProfileChooser.IsManual(shown) && shown.Name != _now.Profile;
        var pressed = canUse ? _ui.Buttons((_profileOpen ? "Close settings" : "Settings of this profile", ButtonLook.Normal), ("Add a profile", ButtonLook.Normal), ("Use it now", ButtonLook.Primary))
            : _ui.Buttons((_profileOpen ? "Close settings" : "Settings of this profile", ButtonLook.Normal), ("Add a profile", ButtonLook.Normal));
        switch (pressed)
        {
            case 0:
                _profileOpen = !_profileOpen;
                _ui.Changed();
                break;
            case 1: AddProfile(new ButtonProfile()); break;
            case 2: _desk.UseProfile(shown.Name); break;
        }
        if (_profileOpen) DrawProfileSettings(shown);
    }

    private static string RuleOf(ButtonProfile profile)
    {
        if (ProfileChooser.IsManual(profile)) return "Used when no other profile fits. A button can switch to it too.";
        var parts = new List<string>();
        parts.Add($"in {ButtonWords.GameName(profile.When.Game, "every game")}");
        if (profile.When.Sessions.Count > 0) parts.Add($"only for {string.Join(" and ", SessionNames.Where(session => profile.When.Sessions.Contains(session.Kind)).Select(session => session.Title.ToLowerInvariant()))}");
        if (profile.When.Cars.Count > 0) parts.Add($"only with {string.Join(" or ", profile.When.Cars)}");
        return $"Switches on by itself {string.Join(", ", parts)}. Presses keys only while the game is in front.";
    }

    private void AddProfile(ButtonProfile profile)
    {
        profile.Name = FreeName(profile.Name == "Default" ? "New profile" : profile.Name);
        Settings.Profiles.Add(profile);
        (_shownProfile, _profileOpen) = (profile.Name, true);
        _app.Save();
        _ui.Changed();
    }

    /// <param name="own">The profile that gets the name.</param>
    private string FreeName(string wish, ButtonProfile? own = null)
    {
        var name = wish;
        for (var number = 2; Settings.Profiles.Exists(other => other != own && other.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); number++) name = $"{wish} {number}";
        return name;
    }

    private void DrawProfileSettings(ButtonProfile profile)
    {
        _ui.Divider();
        using var scope = _ui.Scope(profile.Name);
        var (name, when, changed) = (profile.Name, profile.When, false);
        if (_ui.TextBox("Name", ref name, most: 40) && name.Trim().Length > 0) Rename(profile, FreeName(name.Trim(), profile));
        changed |= _ui.Choice("Game", ref when.Game, [(Sim.None, ProfileChooser.IsManual(profile) ? "None, by hand only" : "Every game"), .. new[] { Sim.IRacing, Sim.LeMansUltimate, Sim.RFactor2 }.Select(game => (game, ButtonWords.GameName(game, "")))], "The profile switches on by itself in this game.");
        _ui.List.Text(_ui.Take(_ui.Px(28)), "Only in these sessions (none chosen = all)", _ui.Body, UiTheme.Strong);
        if (_ui.Chips("sessions", [.. SessionNames.Select(session => session.Title)], i => when.Sessions.Contains(SessionNames[i].Kind)) is >= 0 and var session)
        {
            if (!when.Sessions.Remove(SessionNames[session].Kind)) when.Sessions.Add(SessionNames[session].Kind);
            changed = true;
        }
        // A car or class is taken from the running game: nobody knows how the game writes it.
        var cars = when.Cars.Concat(((string[])[_now.Situation.Car, _now.Situation.Class]).Where(car => car.Length > 0)).Distinct().ToArray();
        if (cars.Length > 0)
        {
            _ui.List.Text(_ui.Take(_ui.Px(28)), "Only with these cars or classes (none chosen = all)", _ui.Body, UiTheme.Strong);
            if (_ui.Chips("cars", [.. cars.Select(car => car == _now.Situation.Car && _now.Situation.CarName.Length > 0 ? _now.Situation.CarName : car)], i => when.Cars.Contains(cars[i])) is >= 0 and var car)
            {
                if (!when.Cars.Remove(cars[car])) when.Cars.Add(cars[car]);
                changed = true;
            }
        }
        else _ui.Paragraph("To bind it to a car, open this page while you sit in the car.", UiTheme.Soft, _ui.Small);
        if (changed) _app.Save();
        _ui.Space(4);
        var pressed = Settings.Profiles.Count > 1 ? _ui.Buttons(("Copy this profile", ButtonLook.Normal), ("Remove this profile", ButtonLook.Danger)) : _ui.Buttons(("Copy this profile", ButtonLook.Normal));
        switch (pressed)
        {
            case 0: AddProfile(new ButtonProfile { Name = $"{profile.Name} copy", Mappings = [.. profile.Mappings.Select(Copy)] }); break;
            case 1:
                Settings.Profiles.Remove(profile);
                (_shownProfile, _profileOpen) = ("", false);
                _app.Save();
                _ui.Toast($"{profile.Name} removed", "Undo", _app.Undo);
                break;
        }
    }

    private static Mapping Copy(Mapping line) => new()
    {
        Input = line.Input, Layer = line.Layer, When = line.When, Block = line.Block, On = line.On, Note = line.Note,
        Action = new ButtonAction
        {
            Kind = line.Action.Kind, Keys = line.Action.Keys, Tap = line.Action.Tap, Text = line.Action.Text, Enter = line.Action.Enter, Path = line.Action.Path, Arguments = line.Action.Arguments, Folder = line.Action.Folder,
            Button = line.Action.Button, Layer = line.Action.Layer, Profile = line.Action.Profile, Command = line.Action.Command,
        },
    };

    /// <summary>Buttons that switch to this profile know it by its name.</summary>
    private void Rename(ButtonProfile profile, string name)
    {
        foreach (var line in Settings.Profiles.SelectMany(each => each.Mappings).Concat(Settings.Always))
            if (line.Action.Profile == profile.Name) line.Action.Profile = name;
        if (Settings.ActiveProfile == profile.Name) Settings.ActiveProfile = name;
        (profile.Name, _shownProfile) = (name, name);
        _app.Save();
    }

    // ---- controllers ----

    private void DrawControllers()
    {
        var fresh = _now.Controllers.Where(controller => !controller.Known).ToArray();
        if (Settings.Devices.Count + fresh.Length == 0 || _ui.Filter.Length > 0) return;
        using var card = _ui.Card("Controllers");
        foreach (var device in Settings.Devices.ToArray()) DrawController(device, IsConnected(device));
        if (!Settings.Devices.TrueForAll(IsConnected)) _ui.Paragraph("In another USB port now, or a new one in its place? Choose Find it, then press a button on it.", UiTheme.Soft, _ui.Small);
        foreach (var controller in fresh)
        {
            var row = _ui.Take(_ui.Px(40));
            DrawLamp(new Box(row.X + _ui.Px(12), row.Y, _ui.Px(10), row.Height), IsLit(controller.Entry.Id), 10);
            _ui.List.Text(Box.FromEdges(row.X + _ui.Px(34), row.Y, row.Right - _ui.Px(90), row.Bottom), controller.Entry.Name, _ui.Body, UiTheme.Text);
            _ui.List.Text(row, "not used yet", _ui.Small, UiTheme.Soft, TextAlign.Right);
        }
    }

    private bool IsConnected(InputDevice device) => _now.Controllers.Any(controller => controller.Known && controller.Entry.Id == device.Id);

    private bool IsLit(string device) => _now.Lit.Any(input => input.Kind == InputKind.Controller && input.Device == device);

    private void DrawController(InputDevice device, bool connected)
    {
        var row = _ui.Take(_ui.Px(44));
        var asked = _now.Listening == ListenFor.Controller && _asked == device.Id;
        var used = Settings.Profiles.SelectMany(profile => profile.Mappings).Concat(Settings.Always).Count(line => InputId.TryParse(line.Input, out var input) && input.Device == device.Id);
        DrawLamp(new Box(row.X + _ui.Px(12), row.Y, _ui.Px(10), row.Height), asked || IsLit(device.Id), 10);
        var name = device.Name;
        if (_ui.TextBoxAt(new Box(row.X + _ui.Px(34), row.Y + _ui.Px(6), _ui.Px(230), _ui.Px(32)), $"name {device.Id}", ref name, most: 40) && name.Trim().Length > 0)
        {
            device.Name = name.Trim();
            _app.Save();
        }
        var info = new Box(row.X + _ui.Px(278), row.Y, row.Width - _ui.Px(278), row.Height);
        if (connected)
        {
            _ui.Pill(info, "connected", UiTheme.Good);
            _ui.List.Text(info, used == 1 ? "has one job" : $"has {used} jobs", _ui.Small, UiTheme.Soft);
            return;
        }
        var button = asked ? "Cancel" : "Find it";
        var width = _ui.ButtonWidth(button, -1);
        using (_ui.Scope(device.Id))
        {
            if (_ui.ButtonAt(new Box(row.Right - width, row.Y + _ui.Px(5), width, _ui.Px(34)), button))
            {
                _asked = device.Id;
                if (asked) _desk.StopListening();
                else _desk.Assign(device);
            }
            if (used == 0 && _ui.IconAt(new Box(row.Right - width - _ui.Px(42), row.Y + _ui.Px(5), _ui.Px(34), _ui.Px(34)), "Forget", Shapes.Trash))
            {
                Settings.Devices.Remove(device);
                _app.Save();
            }
        }
        _ui.List.Text(info with { Width = info.Width - width - _ui.Px(12) }, asked ? "Press any button on it now." : "Not connected", _ui.Small, asked ? UiTheme.Accent : used > 0 ? UiTheme.Warn : UiTheme.Soft);
    }

    // ---- the rest ----

    private void DrawMore()
    {
        using var card = _ui.Card("More");
        float hold = Settings.TapMilliseconds;
        if (_ui.Slider("Shortest key press", ref hold, 20, 150, 5, "ms", "A click of a knob is shorter than a game can see. The key is held this long. Longer is safer, shorter lets you turn faster."))
        {
            Settings.TapMilliseconds = (int)hold;
            _app.Save(_ui.SameStep);
        }
        float held = Settings.LongPressMilliseconds;
        if (Settings.Profiles.SelectMany(profile => profile.Mappings).Concat(Settings.Always).Any(line => line.When == Trigger.LongPress)
            && _ui.Slider("Long press", ref held, 200, 2000, 50, "ms", "Hold a button for this long and it does its long job."))
        {
            Settings.LongPressMilliseconds = (int)held;
            _app.Save(_ui.SameStep);
        }
        if (_ui.Filter.Length > 0) return;
        _ui.Space(4);
        var pressed = HasProfiles ? _ui.Buttons(("Take over from InputForge", ButtonLook.Normal)) : _ui.Buttons(("Take over from InputForge", ButtonLook.Normal), ("Other buttons for a game or car", ButtonLook.Normal));
        if (pressed == 0) Import();
        if (pressed == 1)
        {
            AddProfile(new ButtonProfile());
            _ui.ScrollTo = 0;
        }
    }

    private void Import()
    {
        if (_ui.Host.PickFile("Settings of InputForge", "InputForge|config.json|All files|*.*") is not { } path) return;
        try
        {
            var (settings, notes) = InputForgeImport.Read(File.ReadAllBytes(path), Settings);
            _notes = notes;
            if (settings is not null)
            {
                _app.Settings.Buttons = settings;
                _shownProfile = settings.ActiveProfile;
                _app.Save();
                _ui.Toast("Taken over from InputForge", "Undo", _app.Undo);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _notes = ["The file could not be opened."];
        }
        _ui.ScrollTo = 0;
        _ui.Changed();
    }

    /// <summary>What the import could not take over as it was.</summary>
    private void DrawNotes()
    {
        if (_notes.Count == 0) return;
        using var card = _ui.Card("From InputForge");
        foreach (var note in _notes) _ui.Document($"- {note}");
        if (!_ui.Button("Understood")) return;
        _notes = [];
        _ui.Changed();
    }
}
