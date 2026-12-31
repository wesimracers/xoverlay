using Wsr.Core.Chat;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>What the first start needs from the rest of the app to bring old settings along.</summary>
public interface IOldApps
{
    /// <summary>Folders in which Overlay Manager and InputForge may keep their files, the likeliest first.</summary>
    IReadOnlyList<string> Folders { get; }

    /// <summary>What Overlay Manager kept about its race chat, without any sign-in. Empty = nothing.</summary>
    string Chat { get; }

    /// <summary>InputForge's config.json as our button settings, with plain sentences about what is different from now on. Null = it could not be read.</summary>
    (ButtonSettings? Settings, IReadOnlyList<string> Notes) ReadInputForge(byte[] file);

    /// <summary>Adds marked drivers to the list the app keeps.</summary>
    void Keep(IReadOnlyList<DriverMark> marks);
}

/// <summary>The telemetry files that the games have written before this app came. The app implements it.</summary>
public interface IOldTelemetry
{
    /// <summary>How many there are, and of which games, by a look into their folders. The answer stays the same until the app ends.</summary>
    (int Files, string Games) Found { get; }

    /// <summary>What is in them and how far they are read, in a sentence. Empty while nobody has read any.</summary>
    string State { get; }
}

/// <summary>
/// The first start: at most five short questions, each with an answer that is good for most. Questions that would change
/// nothing are not asked: nobody else on this PC, no old settings, no old telemetry. Whoever closes the window or skips has a
/// working app.
/// </summary>
public sealed class FirstRunPage : Page
{
    private enum Step : byte { People, Import, Telemetry, Overlays, Engineer }

    private const string TakenOver = "Taken over";
    private static readonly string[] Fewest = ["relative", "fuel", "alerts"], ForLongRaces = ["weather", "tyres", "sectors", "now", "strategy"];

    /// <summary>Three good starts: the least, what is on by design, and that with everything a long race needs.</summary>
    private static readonly (string Title, Func<OverlaySpec, bool> Has)[] Sets =
        [("Essentials", spec => Fewest.Contains(spec.Id)), ("Sprint race", spec => spec.OnByDefault), ("Endurance", spec => spec.OnByDefault || ForLongRaces.Contains(spec.Id))];

    private readonly KeyBox _keyBox = new();
    private List<Step> _steps = [];
    private OldFiles? _overlayManager;
    private (byte[] File, DateTime Changed)? _inputForge;
    private ImportReport? _report;
    private int _at;
    /// <summary>Those who share already and let him in, or else everybody on this PC.</summary>
    private IReadOnlyList<WindowsUser> _others = [];
    /// <summary>Ids of those among them with whom he shares when he does.</summary>
    private HashSet<string> _with = [];
    private bool _joins, _share, _keys, _talks, _reads;
    private string _pointed = "";

    public override string Title => "First start";
    public override int Icon => -1;

    public override bool Covers(IAppModel app) => !app.Settings.General.FirstRunDone;

    public override void Draw(Ui ui, IAppModel app)
    {
        if (_steps.Count == 0) Prepare(app);
        var width = Math.Min(ui.Px(900), ui.List.Width - ui.Px(72));
        var left = (ui.List.Width - width) / 2;
        var foot = new Box(left, ui.List.Height - ui.Px(76), width, ui.Px(76));
        DrawHead(ui, new Box(left, 0, width, ui.Px(76)));
        // Little text in a large window looks lost right under the edge.
        var top = ui.Px(80) + (_steps[_at] == Step.Overlays ? 0 : Math.Clamp((ui.List.Height - ui.Px(620)) / 3, 0, ui.Px(90)));
        using (ui.Scroll($"step {_at}", Box.FromEdges(left, top, left + width + ui.Px(12), foot.Y)))
        {
            // His settings were there and could not be read: else he would think that the app has forgotten him.
            if (_at == 0 && app.Status.Problem is { Length: > 0 } problem) ui.Notice(problem, UiTheme.Warn, Shapes.Warning);
            switch (_steps[_at])
            {
                case Step.People: DrawPeople(ui); break;
                case Step.Import: DrawImport(ui); break;
                case Step.Telemetry: DrawTelemetry(ui, app.Service<IOldTelemetry>().Found); break;
                case Step.Overlays: DrawOverlays(ui, app, foot.Y - ui.Px(80)); break;
                case Step.Engineer: DrawEngineer(ui, app); break;
            }
        }
        var before = _at;
        DrawFoot(ui, app, foot);
        // Another question: with the keyboard the answers come first, and not the button that goes past them.
        if (_at != before) ui.StartOver();
        // From here on "Undo" would take back something else.
        if (ui.Message == TakenOver && (_at != before || !Covers(app))) ui.Toast("");
    }

    private void Prepare(IAppModel app)
    {
        var home = app.Service<IDataHome>();
        _joins = home.SharedBy.Count > 0;
        _others = _joins ? home.SharedBy : home.OtherUsers;
        // Asked for again, the answers start with what is true now. Settings of somebody else are never the answer of whoever only goes on: a button in them can start a program.
        (_share, _keys, _talks, _reads) = (home.Now.With.Count > 0, home.Now.Logins, app.Settings.Engineer.On, app.Settings.Recording.OldTelemetry != false);
        _with = [.. _share ? home.Now.With : _others.Select(user => user.Id)];
        foreach (var folder in app.Service<IOldApps>().Folders) Look(folder);
        if (_others.Count > 0) _steps.Add(Step.People);
        if (_overlayManager is not null || _inputForge is not null) _steps.Add(Step.Import);
        if (app.Settings.Recording.On && app.Service<IOldTelemetry>().Found.Files > 0) _steps.Add(Step.Telemetry);
        _steps.Add(Step.Overlays);
        _steps.Add(Step.Engineer);
    }

    /// <summary>Returns false when nothing is there.</summary>
    /// <param name="instead">The driver has shown this folder: it counts more than what was found before.</param>
    private bool Look(string folder, bool instead = false)
    {
        var (manager, forge) = (OldFiles.Read(folder), ReadInputForge(folder));
        (_overlayManager, _inputForge) = instead ? (manager ?? _overlayManager, forge ?? _inputForge) : (_overlayManager ?? manager, _inputForge ?? forge);
        return manager is not null || forge is not null;
    }

    private static (byte[] File, DateTime Changed)? ReadInputForge(string folder)
    {
        try
        {
            var file = Path.Combine(folder, "config.json");
            return File.Exists(file) ? (File.ReadAllBytes(file), File.GetLastWriteTime(file)) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---- frame ----

    private void DrawHead(Ui ui, Box head)
    {
        Logo.Draw(ui.List, new Box(head.X, head.Y + ui.Px(24), ui.Px(30), ui.Px(30)), UiTheme.Soft, UiTheme.Accent);
        ui.List.Text(new Box(head.X + ui.Px(40), head.Y + ui.Px(5), ui.Px(200), head.Height), "wesimracers", ui.Heading, UiTheme.Strong);
        var x = head.Right;
        for (var i = _steps.Count - 1; i >= 0; i--)
        {
            var width = ui.Px(i == _at ? 24 : 8);
            x -= width;
            ui.List.Fill(new Box(x, head.Y + ui.Px(36), width, ui.Px(8)), i == _at ? UiTheme.Accent : i < _at ? UiTheme.Soft : UiTheme.Border, ui.Px(4));
            x -= ui.Px(8);
        }
    }

    private void DrawFoot(Ui ui, IAppModel app, Box foot)
    {
        var last = _at == _steps.Count - 1;
        var importing = _steps[_at] == Step.Import && _report is null;
        var next = importing ? "Bring them along" : !last ? "Next" : _talks && app.Settings.Engineer.WarningAccepted < EngineerPage.WarningVersion ? "I understand, start" : "Start";
        var y = foot.Y + ui.Px(16);
        var height = ui.Px(40);
        var width = ui.ButtonWidth(next, -1) + ui.Px(16);
        if (Pressed(new Box(foot.Right - width, y, width, height), next, ButtonLook.Primary))
        {
            if (importing) Import(ui, app);
            else if (!last)
            {
                Answer(ui, app);
                _at++;
            }
            else if (_talks && _keyBox.Waits) ui.Toast("One question is open: whose key is this?");
            else Finish(ui, app);
        }
        var other = importing ? "No, start fresh" : last ? "" : "Skip the rest";
        if (other.Length > 0)
        {
            var otherWidth = ui.ButtonWidth(other, -1);
            if (Pressed(new Box(foot.Right - width - otherWidth - ui.Px(8), y, otherWidth, height), other, ButtonLook.Quiet))
            {
                if (importing) _at++;
                else
                {
                    Answer(ui, app);
                    Close(app);
                }
            }
        }
        if (_at > 0)
        {
            if (Pressed(new Box(foot.X, y, ui.ButtonWidth("Back", -1), height), "Back", ButtonLook.Quiet)) _at--;
        }
        // else if (!_steps.Contains(Step.Import))  // 261226-110601 CLA
        // removed  261226-110601 CLA
        else
        {
            // Everything that this start asks about is in there.
            var wide = ui.LinkAt(foot.X, y, height, "I have a backup", out var hasBackup);
            if (hasBackup)
            {
                ui.GoTo = BackupPage.Name;
                Close(app);
            }
            else if (!_steps.Contains(Step.Import))
            {
            // ui.LinkAt(foot.X, y, height, "I used Overlay Manager or InputForge", out var clicked);  // 261226-110601 CLA
                ui.LinkAt(foot.X + wide + ui.Px(24), y, height, "I used Overlay Manager or InputForge", out var clicked);  // 261226-110601 CLA
            // if (clicked) Choose(ui);  // 261226-110601 CLA
                if (clicked) Choose(ui);  // 261226-110601 CLA
            }
        }

        // The second half of a double click would answer the next question, which nobody has read yet.
        bool Pressed(Box box, string text, ButtonLook look) => ui.ButtonAt(box, text, look) && !ui.Doubled;
    }

    /// <summary>The old apps can lie anywhere: then the driver shows the folder.</summary>
    private void Choose(Ui ui)
    {
        if (ui.Host.PickFolder("The folder with overlay.json or config.json") is not { } folder) return;
        if (!Look(folder, instead: true)) ui.Toast("There is no overlay.json and no config.json in this folder.");
        else if (!_steps.Contains(Step.Import)) _steps.Insert(_at, Step.Import);
    }

    /// <summary>
    /// Sharing and the old telemetry count when the driver goes on, not while he still thinks about it. Marked drivers and the
    /// widget with his pulse wait for that too, because Undo could not take them back. All other answers count at once.
    /// </summary>
    private void Answer(Ui ui, IAppModel app)
    {
        if (_steps[_at] == Step.Import && _report is { } report)
        {
            if (report.Marks.Count > 0) app.Service<IOldApps>().Keep(report.Marks);
            // One that he has given this app himself is newer.
            if (report.Widget.Length > 0 && app.Service<IChatDesk>() is var chat && !chat.View.Kept.Contains(Pulsoid.Widget)) chat.Keep(Pulsoid.Widget, report.Widget);
        }
        if (_steps[_at] == Step.Telemetry && app.Settings.Recording.OldTelemetry != _reads)
        {
            app.Settings.Recording.OldTelemetry = _reads;
            app.Save();
        }
        if (_steps[_at] == Step.People) Share(ui, app.Service<IDataHome>());
    }

    private void Share(Ui ui, IDataHome home)
    {
        var with = _share ? _with : [];
        var note = with.SetEquals(home.Now.With) ? "" : home.Change(with.Count > 0 ? new Sharing([.. with], home.Now.Logins) : Sharing.Nobody);
        // Whoever shares gets a code for the others. A line that goes away again is no place for it.
        if (home.Now.With.Count > 0 && _keys != home.Now.Logins && home.Change(home.Now with { Logins = _keys }).Length > 0 && home.Code.Length > 0) note = $"{note} The code for your keys stands on the page General.".TrimStart();
        else if (home.WantsCode) note = $"{note} They share their keys too: type in the code for them on the page General.".TrimStart();
        if (note.Length > 0) ui.Toast(note);
    }

    private void Finish(Ui ui, IAppModel app)
    {
        var engineer = app.Settings.Engineer;
        engineer.On = _talks;
        if (_talks)
        {
            engineer.WarningAccepted = EngineerPage.WarningVersion;
            // There the first line says how he can talk with him. Whoever only knows that he talks would look for it for hours.
            ui.GoTo = "Engineer";
        }
        Close(app);
    }

    private void Close(IAppModel app)
    {
        app.Settings.General.FirstRunDone = true;
        app.Save();
        // Asked for again from the page General, it starts from the beginning.
        (_at, _steps, _report, _overlayManager, _inputForge) = (0, [], null, null, null);
    }

    // ---- questions ----

    private void DrawPeople(Ui ui)
    {
        var names = Format.List([.. _others.Select(user => user.Name)]);
        ui.PageTitle("Do you share your settings?", _joins ? $"You can use those of {names}, with everything the app has learned. A button can start a program, so only with somebody you trust." : $"{names} {(_others.Count == 1 ? "has a Windows account" : "have Windows accounts")} on this PC too.");
        _share = !TakesFirst(ui, !_share, ("Only mine", "Everybody has their own overlays, buttons and laps.", Shapes.Car), ("Shared", "The same overlays, buttons and laps for all of you. Sign-ins stay your own.", Shapes.Trophy));
        // Whoever joins does not decide about the others.
        if (!_share || _joins) return;
        ui.Space();
        using var card = ui.Card();
        // A single one is named above already.
        foreach (var user in _others.Count > 1 ? _others : [])
        {
            var on = _with.Contains(user.Id);
            if (!ui.Toggle($"Share with {user.Name}", ref on)) continue;
            if (on) _with.Add(user.Id);
            else _with.Remove(user.Id);
        }
        ui.Toggle(GeneralPage.ShareKeys, ref _keys, GeneralPage.WhichKeys);
    }

    /// <summary>Two answers side by side. True = the first one is chosen.</summary>
    private static bool TakesFirst(Ui ui, bool first, (string Title, string Text, int Icon) one, (string Title, string Text, int Icon) other)
    {
        var row = ui.Take(ui.Px(168));
        var width = (row.Width - ui.Px(16)) / 2;
        if (ui.AnswerAt(row with { Width = width }, one.Title, one.Text, one.Icon, first)) return true;
        return !ui.AnswerAt(new Box(row.Right - width, row.Y, width, row.Height), other.Title, other.Text, other.Icon, !first) && first;
    }

    private void DrawTelemetry(Ui ui, (int Files, string Games) old)
    {
        ui.PageTitle("Read your old telemetry?", $"{Format.Count(old.Files, "file")} of {old.Games}. Everything stays on this PC.");
        _reads = TakesFirst(ui, _reads, ("Yes, read it", "Then the app knows your fuel use, the corners and the map before your first race. It reads bit by bit, only while no game runs.", Shapes.Check), ("No", "The app begins with nothing and learns while you drive.", Shapes.Flag));
    }

    private void DrawImport(Ui ui)
    {
        if (_report is not { } report)
        {
            ui.PageTitle("Bring your old settings along", "Found on this PC. The old files are only read, never changed. What is set here now will be replaced.");
            if (_overlayManager is { } manager) Found(ui, $"Overlay Manager, last changed on {manager.Changed:d MMMM yyyy}", "Your overlays, columns, fuel rules, marked drivers and allowed programs.", Shapes.Eye);
            if (_inputForge is { } forge) Found(ui, $"InputForge, last changed on {forge.Changed:d MMMM yyyy}", "Your button mappings, profiles and layers.", Shapes.Keys);
            if (ui.Link("Mine are in another folder")) Choose(ui);
            return;
        }
        ui.PageTitle(report.Taken.Count > 0 ? "Your old settings are here" : "Nothing could be brought along", "The old apps stay as they were. Close them before you race, or everything happens twice.");
        if (report.Taken.Count > 0)
            using (ui.Card())
                foreach (var line in report.Taken) Line(ui, line, Shapes.Check, UiTheme.Good);
        if (report.Left.Count == 0) return;
        using (ui.Card("Good to know"))
            foreach (var line in report.Left) Line(ui, line, Shapes.Info, UiTheme.Warn);
    }

    private static void Found(Ui ui, string title, string text, int icon)
    {
        var box = ui.Take(ui.Px(76));
        ui.List.Fill(box, UiTheme.Card, ui.Px(8));
        ui.List.Shape(new Box(box.X + ui.Px(20), box.Y + ui.Px(24), ui.Px(28), ui.Px(28)), icon, UiTheme.Accent);
        using (ui.Column(Box.FromEdges(box.X + ui.Px(68), box.Y + ui.Px(11), box.Right - ui.Px(12), box.Bottom)))
        {
            ui.Heading2(title);
            ui.Paragraph(text, UiTheme.Soft);
        }
        ui.Space();
    }

    private static void Line(Ui ui, string text, int icon, Rgba color)
    {
        var width = ui.Width - ui.Px(32);
        var box = ui.Take((ui.CountLines(text, ui.Body, width) * ui.Px(21)) + ui.Px(9));
        ui.List.Shape(new Box(box.X, box.Y + ui.Px(6), ui.Px(18), ui.Px(18)), icon, color);
        using (ui.Column(new Box(box.X + ui.Px(32), box.Y + ui.Px(5), width, box.Height))) ui.Paragraph(text);
    }

    private void Import(Ui ui, IAppModel app)
    {
        var report = _overlayManager is null ? new ImportReport([], [], []) : OldImport.Apply(_overlayManager with { Chat = app.Service<IOldApps>().Chat }, app.Settings, [.. app.Overlays.Select(overlay => overlay.Spec)], app.Service<IDesktop>().Screens, DateTimeOffset.Now);
        List<string> taken = [.. report.Taken], left = [.. report.Left];
        if (_inputForge is not null)
        {
            var (buttons, notes) = app.Service<IOldApps>().ReadInputForge(_inputForge.Value.File);
            if (buttons is null) left.Add("The settings of InputForge could not be read.");
            else
            {
                app.Settings.Buttons = buttons;
                taken.Add($"{Format.Count(buttons.Profiles.Sum(profile => profile.Mappings.Count), "button")} in {Format.Count(buttons.Profiles.Count, "profile")}");
            }
            left.AddRange(notes);
        }
        _report = report with { Taken = taken, Left = left };
        app.Save();
        ui.Toast(TakenOver, "Undo", () =>
        {
            app.Undo();
            _report = null;
        });
    }

    // ---- overlays ----

    private void DrawOverlays(Ui ui, IAppModel app, int room)
    {
        ui.PageTitle("Pick your overlays", "This is your screen. Point at anything to see what it is. Everything can be moved and changed later.");
        var settings = app.Settings;
        var set = Array.FindIndex(Sets, candidate => app.Overlays.All(overlay => settings.Overlay(overlay.Spec).On == candidate.Has(overlay.Spec)));
        if (ui.Segments("Start with", ref set, [.. Sets.Select((candidate, i) => (i, candidate.Title))]))
        {
            foreach (var overlay in app.Overlays) settings.Switch(overlay.Spec, Sets[set].Has(overlay.Spec));
            app.Save();
        }
        ui.Space(6);
        var across = Math.Max(2, ui.Width / ui.Px(170));
        var ticks = (app.Overlays.Count + across - 1) / across * ui.Px(30);
        // The picture gets what is left, but stays large enough to recognise something.
        var height = Math.Clamp(room - ui.Px(200) - ticks, ui.Px(220), ui.Px(420));
        DrawScreen(ui, app, ui.Take(height));
        ui.Space(10);
        var grid = ui.Take(ticks);
        var before = _pointed;
        _pointed = "";
        using (ui.OneStop("overlays"))
        {
            for (var i = 0; i < app.Overlays.Count; i++)
            {
                var spec = app.Overlays[i].Spec;
                var cell = new Box(grid.X + (i % across * grid.Width / across), grid.Y + (i / across * ui.Px(30)), (grid.Width / across) - ui.Px(8), ui.Px(30));
                if (cell.Contains(ui.Pointer.X, ui.Pointer.Y)) _pointed = spec.Id;
                var chosen = settings.Overlay(spec).On;
                if (!ui.TickAt(cell, spec.Title, ref chosen)) continue;
                settings.Switch(spec, chosen);
                app.Save();
            }
        }
        if (before != _pointed) ui.Changed();
        if (ui.Slider("Distance to the screen", ref settings.Look.EyeDistance, 40, 250, "cm", LookPage.DistanceHelp)) app.Save(ui.SameStep);
    }

    /// <summary>The driver's monitor, small, with the real overlays at their places. What the pointer is on says its name; a click takes it away.</summary>
    private void DrawScreen(Ui ui, IAppModel app, Box room)
    {
        var screens = app.Service<IDesktop>().Screens;
        var screen = screens[0];
        var scale = Math.Min((float)room.Width / screen.Area.Width, (float)room.Height / screen.Area.Height);
        var picture = new Box(0, 0, (int)(screen.Area.Width * scale), (int)(screen.Area.Height * scale));
        picture = picture.Offset(room.X + ((room.Width - picture.Width) / 2), room.Y + ((room.Height - picture.Height) / 2));
        Preview.Scenery(ui.List, picture);
        ui.List.Stroke(picture.Inset(-ui.Px(3)), UiTheme.Border, ui.Px(3), ui.Px(4));
        if (ui.Kept<Preview>().Race(ui, Sim.IRacing) is not { } race)
        {
            Preview.Say(ui, picture, Preview.Preparing);
            return;
        }
        var clip = ui.List.Clip;
        ui.List.Clip = clip.Intersect(picture);
        var (name, spot) = ("", default(Box));
        List<string> elsewhere = [];
        foreach (var overlay in app.Overlays)
        {
            var settings = app.Settings.Overlay(overlay.Spec);
            // One that is off appears while the pointer is on its tick box: that is what the driver would get.
            var pointed = _pointed == overlay.Spec.Id;
            if (!settings.On && !pointed) continue;
            if (Placement.Home(settings, screens, screen) != screen)
            {
                elsewhere.Add(overlay.Spec.Title);
                continue;
            }
            var drawn = Preview.Compose(ui, race, overlay, settings, app.Settings.Look, screen.ValuePixels(app.Settings.Look));
            var place = Placement.Resolve(settings, screen.Area, drawn.List.Width, drawn.List.Height).Offset(-screen.Area.X, -screen.Area.Y);
            var box = new Box(picture.X + (int)(place.X * scale), picture.Y + (int)(place.Y * scale), (int)(place.Width * scale), (int)(place.Height * scale));
            Preview.Shrink(ui, drawn.List, ui.List, box.X, box.Y, scale);
            var touch = ui.Interact(ui.Id("picture of " + overlay.Spec.Id), box.Inset(-ui.Px(3)), focusable: false);
            if (touch.Hover) ui.Cursor = UiCursor.Hand;
            pointed |= touch.Hover;
            if (pointed) (name, spot) = (overlay.Spec.Title, box);
            if (pointed || drawn.Empty) ui.List.Stroke(box.Inset(-ui.Px(2)), pointed ? UiTheme.Accent : UiTheme.Soft, ui.Px(1.5f), ui.Px(2));
            if (!touch.Clicked) continue;
            app.Settings.Switch(overlay.Spec, false);
            app.Save();
            ui.Changed();
        }
        if (elsewhere.Count > 0) Preview.Say(ui, picture with { Y = picture.Bottom - ui.Px(48), Height = ui.Px(48) }, elsewhere.Count > 4 ? $"{elsewhere.Count} more are on another monitor" : $"On another monitor: {Format.List(elsewhere)}");
        if (name.Length > 0) DrawName(ui, picture, spot, name);
        ui.List.Clip = clip;
    }

    /// <summary>Below the overlay, or above it when there is no room.</summary>
    private static void DrawName(Ui ui, Box picture, Box spot, string name)
    {
        var tag = new Box(0, 0, (int)ui.Small.Measure(name) + ui.Px(14), ui.Px(22));
        var y = spot.Bottom + ui.Px(6) + tag.Height <= picture.Bottom ? spot.Bottom + ui.Px(6) : spot.Y - ui.Px(6) - tag.Height;
        tag = tag.Offset(Math.Clamp(spot.X + ((spot.Width - tag.Width) / 2), picture.X + ui.Px(2), picture.Right - tag.Width - ui.Px(2)), y);
        ui.List.Fill(tag, UiTheme.Accent, ui.Px(4));
        ui.List.Text(tag, name, ui.Small, UiTheme.OnAccent, TextAlign.Center);
    }

    // ---- engineer ----

    private void DrawEngineer(Ui ui, IAppModel app)
    {
        ui.PageTitle("Do you want an engineer who talks to you?", "He knows your fuel, rivals, tyres and the weather, and tells you what matters.");
        var row = ui.Take(ui.Px(150));
        var width = (row.Width - ui.Px(16)) / 2;
        if (ui.AnswerAt(row with { Width = width }, "Yes", "He speaks after corners, never over braking, and only when it matters.", Shapes.Microphone, _talks)) _talks = true;
        if (ui.AnswerAt(new Box(row.Right - width, row.Y, width, row.Height), "Not now", "No microphone, no connection, no cost. You can switch him on later.", Shapes.Power, !_talks)) _talks = false;
        if (!_talks) return;
        ui.Space();
        ui.Paragraph(EngineerPage.WarningText);
        ui.Space(16);
        var secrets = app.Service<ISecretStore>();
        if (AiService.All.FirstOrDefault(service => secrets.Has(service.Id)) is not { } brain)
        {
            using (ui.Card(EngineerPage.FirstKey, $"This can wait. {EngineerPage.WithoutKey}")) _keyBox.Draw(ui, app);
            return;
        }
        using (ui.Card($"Key of {brain.Name}", EngineerPage.WhatItDoes(app, brain)))
            if (EngineerPage.DrawVoice(ui, app, app.Settings.Engineer) | EngineerPage.DrawNames(ui, app.Settings.Engineer)) app.Save();
    }
}
