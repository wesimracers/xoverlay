using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;

namespace Wsr.Core.Ui.Pages;

/// <summary>
/// Which overlays there are and what they look like: the list on the left, the chosen one on the right with a picture made
/// by the real drawing code. Columns are moved and widened right in that picture.
/// </summary>
public sealed class OverlaysPage : Page
{
    private static readonly int ToTheLeft = Shapes.Add("M15 5.5 L8.5 12 L15 18.5", stroked: true), ToTheRight = Shapes.Add("M9 5.5 L15.5 12 L9 18.5", stroked: true);
    private string _chosen = "", _layout = "", _column = "";
    private bool _editsRule;
    private Drag? _drag;
    /// <summary>What he has chosen himself, None = the one that runs, and the one that ran when we last looked.</summary>
    private Sim _game, _running;

    private readonly LapCards _lap = new();

    public const string Name = "Overlays";
    // public override string Title => "Overlays";  // 261226-174142 CLA
    public override string Title => Name;  // 261226-174142 CLA
    public override string Family => Name;
    public override IReadOnlyList<(string What, string Words)> Topics => [("Your own names for corners, in Inputs", "corner turn curve bend call rename")];
    public override int Icon => Shapes.Eye;
    public override bool StartsGroup => true;
    public override bool ManyResults => true;

    public static string MoveText(AppStatus status) => status.Arranging ? "Done moving" : "Move overlays on screen";

    /// <summary>The button was pressed.</summary>
    /// <param name="what">See <see cref="CommandKind.EditLayout"/>.</param>
    public static void Move(Ui ui, IAppModel app, string what = "")
    {
        if (app.Status is { Moving: true, Arranging: false }) ui.Toast("Stop the car first. Overlays cannot be moved while you drive");
        else app.Do(new AppCommand(CommandKind.EditLayout, what));
    }

    /// <param name="any">At least one overlay is on.</param>
    public static string MoveHelp(AppStatus status, bool any) => !any ? "All overlays are off. Switch on first what you want to see."
        : $"Drag every overlay to where you want it{(status.ArrangedFor.Length > 0 ? $" in {status.ArrangedFor}" : "")}. Pull an edge or a corner to change its size, a double click brings the start size back. They snap to edges and to each other; hold Alt to stop that.";

    /// <summary>One overlay as it is in one layout, null = the normal one, and in one game.</summary>
    private sealed class Edited(IAppModel app, LayoutSettings? layout, Sim game, Overlay overlay)
    {
        private readonly OverlaySpec spec = overlay.Spec;
        public Overlay Overlay => overlay;
        public OverlaySpec Spec => spec;
        public Sim Game => game;
        public OverlaySettings Now { get; } = app.Settings.Overlay(overlay.Spec, layout, game);
        /// <summary>How the others are set here, for an overlay that shows some of them in itself.</summary>
        public OverlaySettings Others(OverlaySpec other) => app.Settings.Overlay(other, layout, game);

        /// <summary>
        /// Changes it, and what it shows in itself from now on goes from its own place on the screen: nobody needs it twice. All of that is one step.
        /// </summary>
        /// <returns>Their names, empty when there is nothing to tell.</returns>
        public string TakeIn(Action<OverlaySettings> change, bool sameStep = false, bool isShape = false)
        {
            var before = Now.On ? overlay.Holds(Now) : [];
            Change(change, sameStep, isShape);
            var after = app.Settings.Overlay(spec, layout, game);
            if (!after.On) return "";
            var twice = app.Overlays.Where(other => overlay.Holds(after).Except(before).Contains(other.Spec.Id) && Others(other.Spec).On).Select(static other => other.Spec).ToList();
            foreach (var other in twice) app.Settings.Change(other, game, static now => now.On = false, layout);
            if (twice.Count > 0) app.Save(sameStep: true);
            return string.Join(", ", twice.Select(static other => other.Title));
        }

        /// <summary>The layout has its own version of it.</summary>
        public bool Own => layout?.Overlays.ContainsKey(spec.Id) == true;

        /// <summary>Changes and saves it. In a layout an overlay gets its own copy with the first change.</summary>
        /// <param name="isShape">Another shape: it begins with its own size, wherever it is seen.</param>
        public void Change(Action<OverlaySettings> change, bool sameStep = false, bool isShape = false)
        {
            app.Settings.Change(spec, game, change, layout);
            if (isShape) app.Settings.ForgetShape(spec, layout);
            app.Save(sameStep);
        }

        public void ChangeColumn(string id, Action<ColumnSettings> change, bool sameStep = false)
        {
            var columns = Columns();
            change(columns.Find(column => column.Id == id)!);
            Change(now => now.Columns = columns, sameStep);
        }

        /// <param name="before">The column that comes after it, empty = the end.</param>
        public void MoveColumn(string id, string before)
        {
            if (id == before) return;
            var columns = Columns();
            var column = columns.Find(known => known.Id == id)!;
            columns.Remove(column);
            columns.Insert(before.Length == 0 ? columns.Count : columns.FindIndex(known => known.Id == before), column);
            Change(now => now.Columns = columns);
        }

        /// <summary>The columns that are seen in this game, from left to right.</summary>
        public List<string> Shown => [.. Now.ColumnsInOrder(spec).Where(column => column.On && column.Spec.IsIn(game == Sim.None ? Sim.IRacing : game)).Select(static column => column.Spec.Id)];

        /// <summary>One place to the left or to the right, among those that are seen.</summary>
        public void StepColumn(string id, int step)
        {
            var shown = Shown;
            var to = shown.IndexOf(id) + step;
            if (!shown.Contains(id) || to < 0 || to >= shown.Count) return;
            MoveColumn(id, step < 0 ? shown[to] : to + 1 < shown.Count ? shown[to + 1] : "");
        }

        /// <summary>Everything as designed, but where it is and whether it is on stay. In a layout: as in the normal one.</summary>
        public void Reset()
        {
            if (Own) layout!.Forget(spec.Id);
            else
            {
                app.Settings.Change(spec, game, now => now.StartAgain(spec));
                var first = OverlayPlace.Of(app.Settings.EditOverlay(spec));
                first.PutInto(app.Settings.Overlays[spec.Id] = new() { ShowInGarage = spec.InGarageByDefault });
            }
            app.Save();
        }

        public bool Changed => Now.Rate != 0 || Now.ColumnSpace != 1 || !Now.IsStart(spec) || Now.SeeThrough is not null || Now.ShowInGarage != spec.InGarageByDefault || Now.Options.Count > 0
            || !Now.ColumnsInOrder(spec).SequenceEqual(new OverlaySettings().ColumnsInOrder(spec));

        private List<ColumnSettings> Columns() =>
            [.. Now.ColumnsInOrder(spec).Select(column => new ColumnSettings { Id = column.Spec.Id, On = column.On, Header = column.Header == column.Spec.Header ? "" : column.Header, Digits = column.Digits == column.Spec.Digits ? 0 : column.Digits })];
    }

    public override void Draw(Ui ui, IAppModel app)
    {
        if (ui.Filter.Length > 0)
        {
            DrawForSearch(ui, app);
            return;
        }
        var layout = app.Settings.Layouts.Find(known => known.Name == _layout);
        if (layout is null) (_layout, _editsRule) = ("", false);
        var game = layout?.When.Game is Sim.None or null ? GameOf(app) : layout.When.Game;
        var head = ui.Rest with { Height = ui.Px(40) };
        ui.PageTitle("Overlays");
        var text = MoveText(app.Status);
        var width = ui.ButtonWidth(text, -1);
        if (ui.ButtonAt(new Box(head.Right - width, head.Y + ui.Px(3), width, ui.Px(34)), text, ButtonLook.Primary))
            Move(ui, app, AppCommand.PlacesOf(game, layout?.Name ?? ""));
        if (app.Status.Arranging) ui.Notice(MoveHelp(app.Status, app.Overlays.Any(overlay => app.Settings.Overlay(overlay.Spec, layout, game).On)), UiTheme.Accent, Shapes.Info);
        if (app.Overlays.Count == 0) return;

        var room = ui.Rest;
        room = room with { Height = room.Height - ui.Px(12) };
        var list = room with { Width = ui.Px(room.Width > ui.Px(760) ? 236 : 196) };
        using (ui.Scroll("list", list)) DrawList(ui, app, layout, game);
        // The bar of a scrolling part stands outside of its cards, in line with those of other pages.
        var right = Box.FromEdges(list.Right + ui.Px(12), room.Y, room.Right + ui.Px(12), room.Bottom);
        if (_editsRule && layout is not null)
        {
            using (ui.Scroll("rule", right)) DrawRule(ui, app, layout);
            return;
        }
        // Another page leads to a corner of the lap.
        if (!float.IsNaN(ui.Kept<LapCards.Wish>().Place)) (_chosen, _column) = (InputsOverlay.Id, "");
        var overlay = app.Overlays.FirstOrDefault(known => known.Spec.Id == _chosen) ?? app.Overlays[0];
        using (ui.Scope(overlay.Spec.Id)) DrawOverlay(ui, app, new Edited(app, layout, game, overlay), right);
    }

    // ---- the list ----

    /// <summary>The game whose places are shown and changed: the one he has chosen here, else the one that runs, else the first one he has played.</summary>
    private Sim GameOf(IAppModel app)
    {
        var running = app.Status.Sim;
        if (running != _running) (_running, _game) = (running, Sim.None);
        return _game != Sim.None ? _game : running != Sim.None ? running : app.Settings.FirstGame;
    }

    /// <summary>Pixels between two columns, as far as the bar goes.</summary>
    private const int MostBetween = 40;
    private const string SamePlaces = "Same places in all games", OwnPlaces = "Own places in every game";

    /// <summary>In every game the driver has other windows on his screen, so each one keeps its own places. The rest is the same in all.</summary>
    private void DrawGames(Ui ui, IAppModel app, Sim game)
    {
        var settings = app.Settings;
        // Before the first game there is nothing to tell apart.
        if (settings.FirstGame == Sim.None) return;
        List<(Sim, string)> names = settings.SamePlaces ? [(Sim.None, SamePlaces), (settings.FirstGame, OwnPlaces)]
            : [.. new[] { Sim.IRacing, Sim.LeMansUltimate, Sim.RFactor2 }.Select(known => (known, $"Places in {known.Name()}")), (Sim.None, SamePlaces)];
        var chosen = settings.SamePlaces ? Sim.None : settings.HasOwnPlaces(game) ? game : settings.FirstGame;
        if (!ui.ChoiceAt(ui.Take(ui.Px(44)) with { Height = ui.Px(32) }, "The game whose places you see", ref chosen, names)) return;
        // What stands on the screen now belongs to the choice before.
        if (app.Status.Arranging) app.Do(new AppCommand(CommandKind.EditLayout));
        _game = chosen;
        // The places of a game can be prepared before he has ever played it.
        if (settings.SamePlaces == (chosen == Sim.None) && !settings.Meet(chosen)) return;
        settings.SamePlaces = chosen == Sim.None;
        app.Save();
    }

    private void DrawList(Ui ui, IAppModel app, LayoutSettings? layout, Sim game)
    {
        var layouts = app.Settings.Layouts;
        if (layout?.When.Game is Sim.None or null) DrawGames(ui, app, game);
        if (layouts.Count > 0) DrawLayoutChoice(ui, app, layout);
        using (ui.OneStop("overlays"))
            // foreach (var overlay in app.Overlays) DrawEntry(ui, new Edited(app, layout, game, overlay), !_editsRule && overlay.Spec.Id == (_chosen.Length > 0 ? _chosen : app.Overlays[0].Spec.Id));  // 261226-160929 CLA
            foreach (var overlay in app.Overlays) DrawEntry(ui, app, new Edited(app, layout, game, overlay), !_editsRule && overlay.Spec.Id == (_chosen.Length > 0 ? _chosen : app.Overlays[0].Spec.Id));  // 261226-160929 CLA
        ui.Space(8);
        var foot = ui.Take(ui.Px(36));
        ui.LinkAt(foot.X + ui.Px(12), foot.Y, foot.Height, layouts.Count == 0 ? OwnLayout : "Add a layout", out var add);
        // Whoever looks for the overlays of his stream looks here first.
        var stream = ui.Take(ui.Px(30));
        ui.LinkAt(stream.X + ui.Px(12), stream.Y, stream.Height, "Overlays for viewers in OBS", out var forViewers);
        if (forViewers) ui.GoTo = StreamPage.Name;
        if (!add) return;
        AddLayout(app);
        // Its name, and the way back to the normal one, stand above the list.
        ui.ScrollTo = 0;
    }

    // private void DrawEntry(Ui ui, Edited it, bool chosen)  // 261226-160929 CLA
    private void DrawEntry(Ui ui, IAppModel app, Edited it, bool chosen)  // 261226-160929 CLA
    {
        var (title, line, on) = (it.Spec.Title, ui.Take(ui.Px(36)), it.Now.On);
        if (ui.SurfaceAt(line, title, chosen, spare: ui.Px(60))) (_chosen, _column, _editsRule) = (it.Spec.Id, "", false);
        ui.List.Text(new Box(line.X + ui.Px(12), line.Y, line.Width - ui.Px(76), line.Height), title, chosen ? ui.BodyBold : ui.Body, on ? UiTheme.Strong : UiTheme.Soft);
        if (it.Own) ui.List.Fill(new Box(line.X + ui.Px(3), line.Y + ui.Px(15), ui.Px(5), ui.Px(5)), UiTheme.Accent, ui.Px(3));
        // if (ui.ToggleAt(new Box(line.Right - ui.Px(52), line.Y, ui.Px(42), line.Height), $"{title} on", ref on)) it.Change(now => now.On = on);  // 261226-160929 CLA
        if (ui.ToggleAt(new Box(line.Right - ui.Px(52), line.Y, ui.Px(42), line.Height), $"{title} on", ref on)) TellTaken(ui, app, it, it.TakeIn(now => now.On = on));  // 261226-160929 CLA
    }

    private static void TellTaken(Ui ui, IAppModel app, Edited it, string names)
    {
        if (names.Length > 0) ui.Toast($"{names}: now in {it.Spec.Title}, so no more beside it", "Undo", app.Undo);
    }

    private const string OwnLayout = "Own layout for a car or session";

    private void AddLayout(IAppModel app)
    {
        var layouts = app.Settings.Layouts;
        var number = 1;
        while (layouts.Exists(known => known.Name == $"Layout {number}")) number++;
        layouts.Add(new LayoutSettings { Name = $"Layout {number}" });
        (_layout, _editsRule) = ($"Layout {number}", true);
        app.Save();
    }

    private void DrawLayoutChoice(Ui ui, IAppModel app, LayoutSettings? layout)
    {
        var settings = app.Settings;
        var line = ui.Take(ui.Px(44));
        var name = _layout;
        List<(string, string)> names = [("", "Normal layout"), .. settings.Layouts.Select(known => (known.Name, known.Name))];
        if (ui.ChoiceAt(new Box(line.X, line.Y, line.Width - (layout is null ? 0 : ui.Px(40)), ui.Px(32)), "layout", ref name, names)) (_layout, _editsRule) = (name, _editsRule && name.Length > 0);
        if (layout is not null && ui.IconAt(new Box(line.Right - ui.Px(32), line.Y, ui.Px(32), ui.Px(32)), "When this layout comes by itself", Shapes.Gear, _editsRule ? UiTheme.Accent : null)) _editsRule = !_editsRule;
        if (!settings.Layouts.Exists(known => known.Name == settings.FixedLayout)) return;
        ui.Paragraph($"{settings.FixedLayout} was switched on by hand and stays.", UiTheme.Soft, ui.Small);
        if (!ui.Link("Let the app choose again")) return;
        settings.FixedLayout = "";
        app.Save();
    }

    // ---- one overlay ----

    private void DrawOverlay(Ui ui, IAppModel app, Edited it, Box room)
    {
        using (ui.Column(room with { Width = room.Width - ui.Px(12) }))
        {
            var head = ui.Rest;
            ui.Heading2(it.Spec.Title);
            var own = it.Own;
            if (own || it.Changed)
            {
                var text = own ? "Same as in the normal layout" : "Reset";
                var width = ui.ButtonWidth(text, -1);
                if (ui.ButtonAt(new Box(head.Right - width, head.Y - ui.Px(4), width, ui.Px(32)), text, ButtonLook.Quiet)) Reset(ui, app, it);
            }
            ui.Paragraph(it.Spec.Purpose, UiTheme.Soft);
            ui.Space(10);
            DrawPicture(ui, app, it, room.Height * 45 / 100);
            using (ui.Scroll("settings " + it.Spec.Id, Box.FromEdges(room.X, ui.Rest.Y, room.Right, room.Bottom)))
            {
                if (it.Spec.Columns.Count > 0)
                    using (ui.Card("Columns")) DrawColumns(ui, it);
                using (ui.Card()) DrawSettings(ui, app, it);
                if (it.Spec.Id == InputsOverlay.Id) _lap.Draw(ui, app);
            }
        }
    }

    private static void Reset(Ui ui, IAppModel app, Edited it)
    {
        ui.Toast($"{it.Spec.Title} is as {(it.Own ? "in the normal layout" : "designed")} again", "Undo", app.Undo);
        it.Reset();
    }

    private void DrawPicture(Ui ui, IAppModel app, Edited it, int most)
    {
        var (overlay, margin) = (it.Overlay, ui.Px(20));
        // A column that only one game has is shown with a race in that game.
        var only = it.Spec.Columns.FirstOrDefault(column => column.Id == _column)?.Only ?? Sim.None;
        var race = ui.Kept<Preview>().Race(ui, only != Sim.None ? only : it.Game != Sim.None ? it.Game : Sim.IRacing);
        var look = app.Settings.Look;
        // var picture = race is null ? null : Preview.ComposeToFit(ui, race, overlay, it.Now, look, ScreenOf(app, it.Now).ValuePixels(look), ui.Width - (2 * margin), most - (2 * margin));  // 261226-160929 CLA
        var picture = race is null ? null : Preview.ComposeToFit(ui, race, overlay, it.Now, look, ScreenOf(app, it.Now).ValuePixels(look), ui.Width - (2 * margin), most - (2 * margin), it.Others);  // 261226-160929 CLA
        var stage = ui.Take(Math.Clamp((picture?.List.Height ?? 0) + (2 * margin), ui.Px(120), Math.Max(ui.Px(120), most)));
        Preview.Scenery(ui.List, stage);
        var line = ui.Take(ui.Px(it.Spec.Columns.Count > 0 ? 44 : 12));
        var missing = race is null ? Preview.Preparing : !overlay.HasData(race) ? "This game does not report what it needs, so it stays away." : picture!.Empty ? "Nothing to see right now. It comes when something happens." : "";
        if (picture is null || missing.Length > 0)
        {
            Preview.Say(ui, stage, missing);
            return;
        }
        var place = new Box(_drag is { Widens: true } drag ? drag.Left : stage.X + ((stage.Width - picture.List.Width) / 2), stage.Y + ((stage.Height - picture.List.Height) / 2), picture.List.Width, picture.List.Height);
        // While he pulls a column wider it can get as wide as it likes.
        var before = ui.List.Clip;
        ui.List.Clip = before.Intersect(stage);
        ui.List.Include(picture.List, place.X, place.Y);
        ui.List.Clip = before;
        if (picture.Scale < 0.97f)
        {
            var tag = Box.FromEdges(stage.Right - ui.Px(132), stage.Bottom - ui.Px(20), stage.Right, stage.Bottom);
            ui.List.Fill(tag, UiTheme.Window.WithAlpha(0.8f));
            ui.List.Text(tag, $"{picture.Scale * 100:F0} % of its real size", ui.Small, UiTheme.Text, TextAlign.Center);
        }
        if (it.Spec.Columns.Count == 0) return;
        // DrawChosenColumn(ui, it, line, DrawHandles(ui, it, picture.Style, place));  // 261226-134130 CLA
        DrawChosenColumn(ui, it, line, DrawHandles(ui, it, picture, place));  // 261226-134130 CLA
        if (ui.Happened.Kind == UiEventKind.Down && stage.Contains(ui.Pointer.X, ui.Pointer.Y) && !place.Contains(ui.Pointer.X, ui.Pointer.Y)) _column = "";
    }

    // ---- columns ----

    /// <param name="From">Where in the window the pointer took hold.</param>
    /// <param name="Digits">Width of the column at that moment.</param>
    /// <param name="Digit">Width of one digit in the picture at that moment. A wide table is shown smaller with every pull, and with the size of now the column would run away from the pointer.</param>
    /// <param name="Left">Where the picture stood: it must not slide away under the pointer while a column gets wider.</param>
    // private sealed record Drag(string Column, int From, float Digits, int Left, bool Widens)  // 261226-153942 CLA
    private sealed record Drag(string Column, int From, float Digits, float Digit, int Left, bool Widens)  // 261226-153942 CLA
    {
        /// <summary>More than a click.</summary>
        public bool Moves { get; set; }
    }

    /// <summary>Makes the columns in the picture movable. Returns the one under the pointer.</summary>
    // private string DrawHandles(Ui ui, Edited it, OverlayStyle style, Box place)  // 261226-134130 CLA
    private string DrawHandles(Ui ui, Edited it, OverlayPicture picture, Box place)  // 261226-134130 CLA
    {
        var (style, shrunk) = (picture.Style, picture.Shrunk);
        var columns = style.Columns;
        var touch = ui.Interact(ui.Id("picture"), place);
        ui.Describe(ui.Id("picture"), UiRole.Table, "Columns, arrow keys choose one, with Alt they move it", place, it.Spec.Columns.FirstOrDefault(column => column.Id == _column)?.Title ?? "");
        // In pixels of the overlay itself.
        // var x = ui.Pointer.X - place.X;  // 261226-134130 CLA
        var x = (int)((ui.Pointer.X - place.X) / shrunk);  // 261226-134130 CLA
        int edge = -1, under = -1;
        for (var i = 0; touch.Hover && i < columns.Length; i++)
        {
            // if (Math.Abs(x - columns[i].X - columns[i].Width) <= ui.Px(5)) edge = i;  // 261226-134130 CLA
            if (Math.Abs(x - columns[i].X - columns[i].Width) * shrunk <= ui.Px(5)) edge = i;  // 261226-134130 CLA
            if (x >= columns[i].X && x < columns[i].X + columns[i].Width) under = i;
        }
        if (touch.Started && Math.Max(edge, under) >= 0)
        {
            _column = columns[edge >= 0 ? edge : under].Spec.Id;
            // Its own width: in a wide table it may have got more.
            // _drag = new Drag(_column, x, it.Now.ColumnsInOrder(it.Spec).First(column => column.Spec.Id == _column).Digits, place.X, edge >= 0);  // 261226-153942 CLA
            _drag = new Drag(_column, ui.Pointer.X, it.Now.ColumnsInOrder(it.Spec).First(column => column.Spec.Id == _column).Digits, style.DigitWidth * shrunk, place.X, edge >= 0);  // 261226-153942 CLA
        }
        if (!touch.Held) _drag = null;
        if (touch.Hover || touch.Held) ui.Cursor = (_drag?.Widens ?? edge >= 0) ? UiCursor.SizeColumn : UiCursor.Move;
        if (touch.Focused) ui.FocusRing(place, ui.Px(3));
        // if (_drag is not null) DragColumn(ui, it, style, place, x, _drag);  // 261226-134130 CLA
        if (_drag is not null) DragColumn(ui, it, picture, place, x, _drag);  // 261226-134130 CLA
        if (touch.Focused && ui.Happened is { Kind: UiEventKind.Key, Key: UiKey.Left or UiKey.Right } key)
        {
            Walk(it, columns, key.Key == UiKey.Left ? -1 : 1, key.Alt);
            ui.KeyTaken = true;
            // The picture above shows them as they were.
            ui.Changed();
        }
        for (var i = 0; i < columns.Length; i++)
        {
            var chosen = columns[i].Spec.Id == _column;
            // if (chosen || i == under) ui.List.Stroke(new Box(place.X + columns[i].X - ui.Px(3), place.Y, columns[i].Width + ui.Px(6), place.Height), chosen ? UiTheme.Accent : UiTheme.Soft, ui.Px(chosen ? 2 : 1), ui.Px(3));  // 261226-134130 CLA
            if (chosen || i == under) ui.List.Stroke(new Box(place.X + (int)(columns[i].X * shrunk) - ui.Px(3), place.Y, (int)(columns[i].Width * shrunk) + ui.Px(6), place.Height), chosen ? UiTheme.Accent : UiTheme.Soft, ui.Px(chosen ? 2 : 1), ui.Px(3));  // 261226-134130 CLA
        }
        return under < 0 ? "" : columns[under].Spec.Id;
    }

    // private static void DragColumn(Ui ui, Edited it, OverlayStyle style, Box place, int x, Drag drag)  // 261226-134130 CLA
    private static void DragColumn(Ui ui, Edited it, OverlayPicture picture, Box place, int x, Drag drag)  // 261226-134130 CLA
    {
        var (style, shrunk) = (picture.Style, picture.Shrunk);
        var columns = style.Columns;
        if (drag.Widens)
        {
            if (ui.Happened.Kind != UiEventKind.Move) return;
            // var digits = Math.Clamp(MathF.Round((drag.Digits + ((x - drag.From) / style.DigitWidth)) * 5) / 5, 1, 60);  // 261226-153942 CLA
            var digits = Math.Clamp(MathF.Round((drag.Digits + ((ui.Pointer.X - drag.From) / drag.Digit)) * 5) / 5, 1, 60);  // 261226-153942 CLA
            it.ChangeColumn(drag.Column, column => column.Digits = digits, sameStep: drag.Moves);
            drag.Moves = true;
            return;
        }
        // drag.Moves |= Math.Abs(x - drag.From) > ui.Px(6);  // 261226-134130 CLA
        drag.Moves |= Math.Abs(ui.Pointer.X - drag.From) > ui.Px(6);  // 261226-153942 CLA
        if (!drag.Moves) return;
        var to = 0;
        while (to < columns.Length && x > columns[to].X + (columns[to].Width / 2)) to++;
        // var line = to < columns.Length ? columns[to].X - ui.Px(3) : columns[^1].X + columns[^1].Width + ui.Px(3);  // 261226-134130 CLA
        var line = to < columns.Length ? (int)(columns[to].X * shrunk) - ui.Px(3) : (int)((columns[^1].X + columns[^1].Width) * shrunk) + ui.Px(3);  // 261226-134130 CLA
        ui.List.Fill(new Box(place.X + line - ui.Px(1), place.Y - ui.Px(4), ui.Px(3), place.Height + ui.Px(8)), UiTheme.Accent, ui.Px(1));
        if (ui.Happened.Kind != UiEventKind.Up) return;
        it.MoveColumn(drag.Column, to < columns.Length ? columns[to].Spec.Id : "");
        ui.Changed();
    }

    /// <summary>Arrow keys choose the column beside the present one, with Alt they move it.</summary>
    private void Walk(Edited it, ReadOnlySpan<ColumnPlace> columns, int step, bool move)
    {
        var at = 0;
        while (at < columns.Length && columns[at].Spec.Id != _column) at++;
        var to = at == columns.Length ? 0 : at + step;
        if (to < 0 || to >= columns.Length) return;
        if (!move || at == columns.Length) _column = columns[to].Spec.Id;
        else it.MoveColumn(_column, step < 0 ? columns[to].Spec.Id : to + 1 < columns.Length ? columns[to + 1].Spec.Id : "");
    }

    /// <summary>One line below the picture: the chosen column with its heading and width, or what the pointer is on.</summary>
    private void DrawChosenColumn(Ui ui, Edited it, Box line, string under)
    {
        var chosen = it.Now.ColumnsInOrder(it.Spec).FirstOrDefault(column => column.Spec.Id == _column);
        if (chosen.Spec is null || !chosen.On)
        {
            var about = it.Spec.Columns.FirstOrDefault(column => column.Id == under);
            // ui.List.Text(line, about is null ? "Drag a column to another place. Click it to change its heading or width." : $"{about.Header}: {about.Title}", ui.Small, UiTheme.Soft);  // 261226-201731 CLA
            ui.List.Text(line, about is null ? "Click a column to move it, or drag it." : $"{about.Header}: {about.Title}", ui.Small, UiTheme.Soft);  // 261226-201731 CLA
            return;
        }
        // var labels = line.Width > ui.Px(470);  // 261226-201731 CLA
        var labels = line.Width > ui.Px(540);  // 261226-201731 CLA
        var size = ui.Px(28);
        var row = line.Inset(0, (line.Height - size) / 2);
        var x = line.Right;
        var (later, earlier) = (Next(size), Next(size));
        DrawSteps(ui, it, chosen.Spec, earlier, later);
        Next(ui.Px(12));
        var (wider, number, narrower) = (Next(size), Next(ui.Px(38)), Next(size));
        Label("Width");
        Next(ui.Px(12));
        var box = Next(ui.Px(80));
        Label("Heading");
        ui.List.Text(Box.FromEdges(line.X, line.Y, x - ui.Px(8), line.Bottom), chosen.Spec.Title, ui.Body, UiTheme.Strong);
        var header = it.Now.Columns.Find(column => column.Id == _column)?.Header ?? "";
        if (ui.TextBoxAt(box, "Heading of " + chosen.Spec.Title, ref header, chosen.Spec.Header, most: 12, live: true)) it.ChangeColumn(_column, column => column.Header = header, ui.SameStep);
        if (ui.IconAt(narrower, "Narrower", Shapes.Minus)) it.ChangeColumn(_column, column => column.Digits = Math.Max(1, chosen.Digits - 0.5f));
        ui.List.Text(number, chosen.Digits.ToString("0.#"), ui.Body, UiTheme.Text, TextAlign.Center);
        if (ui.IconAt(wider, "Wider", Shapes.Plus)) it.ChangeColumn(_column, column => column.Digits = Math.Min(60, chosen.Digits + 0.5f));

        // From right to left.
        Box Next(int width) => row with { X = x -= width, Width = width };

        void Label(string text)
        {
            if (labels) ui.List.Text(Next((int)ui.Small.Measure(text) + ui.Px(10)), text, ui.Small, UiTheme.Soft);
        }
    }

    /// <summary>The two arrows that move a column. The first one cannot go further to the left, and the last one not to the right.</summary>
    private void DrawSteps(Ui ui, Edited it, ColumnSpec column, Box left, Box right)
    {
        var (shown, step) = (it.Shown, 0);
        var at = shown.IndexOf(column.Id);
        if (ui.IconAt(left, $"Move {column.Title} to the left", ToTheLeft, enabled: at > 0)) step = -1;
        if (ui.IconAt(right, $"Move {column.Title} to the right", ToTheRight, enabled: at >= 0 && at < shown.Count - 1)) step = 1;
        if (step == 0) return;
        it.StepColumn(column.Id, step);
        _column = column.Id;
        // The picture above shows it where it was.
        ui.Changed();
    }

    private void DrawColumns(Ui ui, Edited it)
    {
        var across = Math.Max(1, ui.Width / ui.Px(290));
        var columns = it.Now.ColumnsInOrder(it.Spec);
        var height = ui.Px(30);
        var grid = ui.Take((columns.Count + across - 1) / across * height);
        using var stop = ui.OneStop("columns");
        for (var i = 0; i < it.Spec.Columns.Count; i++)
        {
            // In the order of the design: a tick must not jump away when the driver moves its column.
            var column = columns.First(known => known.Spec.Id == it.Spec.Columns[i].Id);
            var on = column.On;
            var cell = new Box(grid.X + (i % across * grid.Width / across), grid.Y + (i / across * height), (grid.Width / across) - ui.Px(12), height);
            var name = NameOf(column.Spec);
            // The whole name stands below the picture as soon as the column is chosen.
            // Whoever looks for the order finds it here: two arrows beside every column that is shown.
            var steps = on && it.Shown.Contains(column.Spec.Id) ? ui.Px(52) : 0;
            if (steps > 0) DrawSteps(ui, it, column.Spec, new Box(cell.Right - steps, cell.Y + ui.Px(2), ui.Px(26), ui.Px(26)), new Box(cell.Right - (steps / 2), cell.Y + ui.Px(2), ui.Px(26), ui.Px(26)));
            cell = cell with { Width = cell.Width - steps };
            if (ui.Body.Measure(name) > cell.Width - ui.Px(28) && name.IndexOf(" (", StringComparison.Ordinal) is > 0 and var extra) name = name[..extra];
            if (!ui.TickAt(cell, name, ref on)) continue;
            _column = on ? column.Spec.Id : "";
            it.ChangeColumn(column.Spec.Id, chosen => chosen.On = on);
        }
    }

    private static string NameOf(ColumnSpec column) => column.Title + column.Only switch { Sim.IRacing => " (iRacing)", Sim.LeMansUltimate => " (LMU)", Sim.RFactor2 => " (rFactor 2)", _ => "" };

    // ---- settings ----

    private void DrawSettings(Ui ui, IAppModel app, Edited it)
    {
        var (spec, now) = (it.Spec, it.Now);
        DrawSize(ui, app, it);
        foreach (var option in spec.Options)
        {
            if (option.MeansNothingWhile is { Option: { } other, Value: var value } && now.Options.GetValueOrDefault(other, StartOf(spec.Options.First(known => known.Id == other))) == value) continue;
            var start = StartOf(option);
            var text = now.Options.GetValueOrDefault(option.Id, start);
            // if (!DrawOption(ui, option, ref text)) continue;  // 261226-174142 CLA
            var isNew = DrawOption(ui, option, ref text);  // 261226-174142 CLA
            // it.Change(changed =>  // 261226-160929 CLA
            // removed  261226-160929 CLA
            if (option.Id == InputsOverlay.Compare && spec.Id == InputsOverlay.Id && text is "target" or InputsOverlay.File or InputsOverlay.Both) LapCards.DrawChoice(ui, app);
            if (!isNew) continue;
            TellTaken(ui, app, it, it.TakeIn(changed =>
            {
                if (text == start) changed.Options.Remove(option.Id);
                else changed.Options[option.Id] = text;
            // }, ui.SameStep, isShape: option.Id == spec.OtherSize.Option);  // 261226-160929 CLA
            }, ui.SameStep, isShape: option.Id == spec.OtherSize.Option));  // 261226-160929 CLA
        }
        var held = it.Overlay.Holds(now);
        foreach (var other in app.Overlays)
            if (held.Contains(other.Spec.Id) && ui.RowButton($"What {other.Spec.Title} shows", "Its own page says it, also for here.", "Open")) (_chosen, _column) = (other.Spec.Id, "");
        var clear = now.SeeThrough ?? spec.SeeThrough;
        if (ui.Toggle("See-through", ref clear, "The game stays visible behind it.")) it.Change(changed => changed.SeeThrough = clear == spec.SeeThrough ? null : clear);
        var garage = now.ShowInGarage;
        if (ui.Toggle("Show in the garage", ref garage, "Also in replays and whenever you are not driving.")) it.Change(changed => changed.ShowInGarage = garage);
        if (spec.Rate <= 1 || !ui.More()) return;
        var rate = now.Rate >= spec.Rate ? 0 : now.Rate;
        // List<(int, string)> rates = [(0, $"As designed ({Times(spec.Rate)})"), .. new[] { 15, 10, 5, 2, 1 }.Where(slower => slower < spec.Rate).Select(slower => (slower, Times(slower)))];  // 261226-134130 CLA
        List<(int, string)> rates = [(0, $"As designed ({Times(spec.Rate)})"), .. new[] { 30, 15, 10, 5, 2, 1 }.Where(slower => slower < spec.Rate).Select(slower => (slower, Times(slower)))];  // 261226-134130 CLA
        if (ui.Choice("Refresh", ref rate, rates, "Less often is calmer and costs the game less.")) it.Change(changed => changed.Rate = rate);
    }

    /// <summary>One size for all of it, and the room that it fills, in pixels as it stands there. The same as pulling its corner and its edges on the screen.</summary>
    private void DrawSize(Ui ui, IAppModel app, Edited it)
    {
        var (spec, now, screen) = (it.Spec, it.Now, ScreenOf(app, it.Now));
        // var sizing = new Sizing(it.Overlay, ui.Kept<Preview>().Start(it.Game != Sim.None ? it.Game : Sim.IRacing), now, app.Settings.Look, ui.Fonts, screen.ValuePixels(app.Settings.Look));  // 261226-160929 CLA
        var sizing = new Sizing(it.Overlay, ui.Kept<Preview>().Start(it.Game != Sim.None ? it.Game : Sim.IRacing), now, app.Settings.Look, ui.Fonts, screen.ValuePixels(app.Settings.Look), it.Others);  // 261226-160929 CLA
        var smallest = Math.Max(50, sizing.LeastPercent);
        var percent = Math.Max(smallest, now.PercentOf(spec));
        if (ui.Slider("Size", ref percent, smallest, 300, "%", "100 % is the size it starts with.")) Take(sizing.Drawn(percent / 100f * spec.HundredPercent));
        if (!sizing.KeepsShape)
        {
            var (start, least, (width, height)) = (sizing.Start, sizing.Least, sizing.Now);
            if (ui.Slider("Width", ref width, least.Width, Math.Max(width, Math.Min(screen.Area.Width, 3 * start.Width)), "px")) Take(sizing.To(width, sizing.Now.Height, Edges.Right, out _));
            if (ui.Slider("Height", ref height, least.Height, Math.Max(height, Math.Min(screen.Area.Height, 3 * start.Height)), "px", "Or pull its edges while you move the overlays.")) Take(sizing.To(sizing.Now.Width, height, Edges.Bottom, out _));
        }
        var between = sizing.Between;
        if (between > 0 && ui.Slider("Space between columns", ref between, 1, Math.Max(between, MostBetween), "px", "Less makes it narrower. Its letters stay as large as they are."))
        {
            var spaced = sizing.Spaced(between);
            it.Change(changed =>
            {
                changed.ColumnSpace = spaced.ColumnSpace;
                changed.SetSize(spaced);
            }, ui.SameStep);
        }
        if (!now.IsStart(spec) && ui.Link("Back to the start size")) it.Change(changed => changed.StartAgain(spec));

        void Take(OverlaySettings settings) => it.Change(changed => changed.SetSize(settings), ui.SameStep);
    }

    /// <summary>The monitor where the overlay stands.</summary>
    private static Screen ScreenOf(IAppModel app, OverlaySettings settings)
    {
        var screens = app.Service<IDesktop>().Screens;
        return Placement.Home(settings, screens, screens[0]);
    }

    private static string Times(int perSecond) => perSecond switch { 1 => "once a second", 2 => "twice a second", _ => $"{perSecond} times a second" };

    /// <summary>The start value as the settings file would write it.</summary>
    private static string StartOf(OptionSpec option) => option switch
    {
        SwitchOption o => o.Default ? "on" : "off",
        NumberOption o => o.Default.ToString("0.###"),
        ChoiceOption o => o.Default,
        TicksOption o => string.Join(',', o.Items.Select(item => item.Value)),
        OrderOption o => string.Join(',', o.Items.Select(item => item.Value)),
        _ => "",
    };

    /// <summary>The right control for every kind of option. What makes no sense in the file counts as the start value.</summary>
    private static bool DrawOption(Ui ui, OptionSpec option, ref string text)
    {
        var known = text;
        switch (option)
        {
            case SwitchOption o:
                var on = text == "on";
                if (!ui.Toggle(o.Title, ref on, o.Help)) return false;
                text = on ? "on" : "off";
                return true;
            case NumberOption o:
                var number = float.TryParse(text, out var written) ? Math.Clamp(written, o.Min, o.Max) : o.Default;
                if (!ui.Slider(o.Title, ref number, o.Min, o.Max, o.Step, o.Unit, o.Help)) return false;
                text = number.ToString("0.###");
                return true;
            case ChoiceOption o:
                if (!o.Choices.Any(choice => choice.Value == known)) text = o.Default;
                var few = o.Choices.Count <= 3 && o.Choices.All(choice => choice.Title.Length <= 12);
                return few ? ui.Segments(o.Title, ref text, o.Choices, o.Help) : ui.Choice(o.Title, ref text, o.Choices, o.Help);
            case TicksOption o: return DrawTicks(ui, o, ref text);
            case OrderOption o: return DrawOrder(ui, o, ref text);
            default: return false;
        }
    }

    /// <summary>All of them in one row, so that two such rows stand below each other like a table.</summary>
    private static bool DrawTicks(Ui ui, TicksOption option, ref string text)
    {
        const int tick = 28, gap = 18;
        var widths = option.Items.Select(item => (int)MathF.Ceiling(ui.Body.Measure(item.Title)) + ui.Px(tick)).ToArray();
        var wide = widths.Sum() + (ui.Px(gap) * (widths.Length - 1));
        // A row gives its control half of its width. In a small window that is not enough, and they get a line of their own.
        var fits = wide <= ui.Width / 2;
        if (!ui.Row(option.Title, option.Help, fits ? (int)MathF.Ceiling(wide / ui.Scale) : 0, out var place, string.Join(' ', option.Items.Select(item => item.Title)))) return false;
        if (!fits) place = ui.Take(ui.Px(36));
        var (on, changed, x) = (text.Split(',').ToHashSet(), false, place.X);
        using var own = ui.Scope(option.Id);
        for (var i = 0; i < widths.Length; i++)
        {
            var (value, title) = option.Items[i];
            var ticked = on.Contains(value);
            if (ui.TickAt(new Box(x, place.Y, widths[i], place.Height), title, ref ticked)) changed = ticked ? on.Add(value) : on.Remove(value);
            x += widths[i] + ui.Px(gap);
        }
        if (changed) text = string.Join(',', option.Items.Select(item => item.Value).Where(on.Contains));
        return changed;
    }

    /// <summary>A list whose order means something, for example which alert wins. In the file a "-" before an id means off.</summary>
    private static bool DrawOrder(Ui ui, OrderOption option, ref string text)
    {
        if (!ui.Row(option.Title, option.Help, 0, out _)) return false;
        var titles = option.Items.ToDictionary(item => item.Value, item => item.Title);
        var order = text.Split(',').Concat(titles.Keys).Where(id => titles.ContainsKey(id.TrimStart('-'))).DistinctBy(id => id.TrimStart('-')).ToList();
        var ticked = false;
        using (ui.Scope(option.Id))
        {
            var moved = ui.Reorder("order", order, 32, (box, i) =>
            {
                var id = order[i].TrimStart('-');
                var on = id == order[i];
                if (!ui.TickAt(box, titles[id], ref on)) return;
                order[i] = on ? id : "-" + id;
                ticked = true;
            });
            if (!moved && !ticked) return false;
        }
        text = string.Join(',', order);
        return true;
    }

    // ---- layouts ----

    private void DrawRule(Ui ui, IAppModel app, LayoutSettings layout)
    {
        var settings = app.Settings;
        var when = layout.When;
        var (changed, before) = (false, layout.Name);
        using (ui.Card("Layout", "A variation of the normal layout. Choose an overlay on the left and change it, or move it on the screen: only that one is different here."))
        {
            var name = layout.Name;
            if (ui.TextBox("Name", ref name, most: 24) && name.Trim() is { Length: > 0 } wish && !settings.Layouts.Exists(known => known.Name == wish))
            {
                Rename(settings, layout, wish);
                _layout = wish;
                changed = true;
            }
        }
        string NameOf(string car) => app.Service<CarLibrary>().Find(car)?.Name ?? car;
        var rule = when is { Game: Sim.None, Sessions.Count: 0, Cars.Count: 0 } ? "Now it never comes by itself. Choose when, or switch it with a wheel button (page Buttons)." : $"It comes by itself {WhenRows.InWords(when, NameOf)}.";
        using (ui.Card("When it comes by itself", rule)) changed |= WhenRows.Draw(ui, when, "Any game", [(app.Status.CarPath, app.Status.Car)], NameOf);
        if (ui.Button("Remove this layout"))
        {
            settings.Layouts.Remove(layout);
            if (settings.FixedLayout == layout.Name) settings.FixedLayout = "";
            ui.Toast($"{layout.Name} removed", "Undo", app.Undo);
            changed = true;
        }
        if (changed) app.Save();
        // The screen knows the layout by its old name. What is moved from now on would land in the normal one.
        if (app.Status.Arranging && !settings.Layouts.Exists(known => known.Name == before)) app.Do(new AppCommand(CommandKind.EditLayout));
    }

    /// <summary>Wheel buttons name the layout they switch to, so they follow.</summary>
    private static void Rename(AppSettings settings, LayoutSettings layout, string name)
    {
        foreach (var mapping in settings.Buttons.Profiles.SelectMany(profile => profile.Mappings).Concat(settings.Buttons.Always))
            if (AppCommand.Parse(mapping.Action.Command) is { Kind: CommandKind.SwitchLayout } command && command.Argument == layout.Name) mapping.Action.Command = (command with { Argument = name }).ToString();
        if (settings.FixedLayout == layout.Name) settings.FixedLayout = name;
        layout.Name = name;
    }

    // ---- search ----

    private void DrawForSearch(Ui ui, IAppModel app)
    {
        using (ui.Card())
        {
            if (ui.Button(MoveText(app.Status))) Move(ui, app);
            var same = app.Settings.SamePlaces;
            if (ui.Choice("Places on the screen", ref same, [(false, OwnPlaces), (true, SamePlaces)], "In iRacing, Le Mans Ultimate and rFactor 2. Which ones you see and move is chosen at the top of the page Overlays."))
            {
                app.Settings.SamePlaces = same;
                app.Save();
            }
            if (ui.Button(OwnLayout))
            {
                AddLayout(app);
                ui.GoTo = Title;
            }
        }
        // Here nobody has chosen a layout, so what is on the screen is meant.
        var onScreen = app.Settings.Layouts.Find(known => known.Name == app.Status.Layout);
        foreach (var overlay in app.Overlays)
        {
            var layout = onScreen?.Overlays.ContainsKey(overlay.Spec.Id) == true ? onScreen : null;
            var it = new Edited(app, layout, layout?.When.Game is Sim.None or null ? GameOf(app) : layout.When.Game, overlay);
            using (ui.Scope(it.Spec.Id))
            using (ui.Card(it.Spec.Title))
            {
                var on = it.Now.On;
                if (ui.Toggle(it.Spec.Title, ref on, it.Spec.Purpose)) it.Change(now => now.On = on);
                foreach (var column in it.Now.ColumnsInOrder(it.Spec))
                {
                    var shown = column.On;
                    if (ui.Toggle(NameOf(column.Spec), ref shown, "Column")) it.ChangeColumn(column.Spec.Id, chosen => chosen.On = shown);
                }
                DrawSettings(ui, app, it);
                if (it.Changed && ui.Button("Reset")) Reset(ui, app, it);
            }
            if (it.Spec.Id == InputsOverlay.Id) _lap.Draw(ui, app);
        }
    }
}
