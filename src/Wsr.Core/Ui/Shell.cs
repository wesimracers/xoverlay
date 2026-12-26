using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Ui;

/// <summary>The frame around the pages: side menu, search, messages, undo. Search runs every page with a filter and shows the working controls.</summary>
public sealed class Shell(IReadOnlyList<Page> pages)
{
    private static readonly int Arrow = Shapes.Add("M20 12 L4.5 12 M11 5.5 L4.5 12 L11 18.5", stroked: true);
    private readonly Page[] _menu = [.. pages.Where(page => page.Icon >= 0)];
    /// <summary>What stands in the menu, each with the first of its pages.</summary>
    private readonly Page[] _entries = [.. pages.Where(page => page.Icon >= 0).DistinctBy(EntryOf)];
    /// <summary>The page of a family that was open the last time.</summary>
    private readonly Dictionary<string, int> _last = [];
    /// <summary>The pages he came from, the last one at the end.</summary>
    private readonly List<int> _before = [];
    private int _page;
    private string _search = "";
    /// <summary>A covering page with a fault: without it the driver at least gets into the app.</summary>
    private Page? _skipped;

    public IReadOnlyList<Page> Pages => pages;

    public Page Current => _menu[_page];

    public double RefreshEvery => _search.Length > 0 ? double.PositiveInfinity : Current.RefreshEvery;

    public void Open(string title)
    {
        for (var i = 0; i < _menu.Length; i++)
            if (_menu[i].Title == title) Turn(i);
    }

    private static string EntryOf(Page page) => page.Family.Length > 0 ? page.Family : page.Title;

    private void Turn(int page)
    {
        const int most = 50;
        if (page != _page) _before.Add(_page);
        if (_before.Count > most) _before.RemoveAt(0);
        (_page, _search) = (page, "");
        _last[EntryOf(Current)] = page;
    }

    private bool HasWayBack => _search.Length > 0 || _before.Count > 0;

    /// <summary>Out of the search, or to the page he came from.</summary>
    private void GoBack(Ui ui)
    {
        if (!HasWayBack) return;
        if (_search.Length == 0)
        {
            _page = _before[^1];
            _before.RemoveAt(_before.Count - 1);
        }
        _search = "";
        ui.StartOver();
        ui.Changed();
    }

    public void Draw(Ui ui, IAppModel app, DisplayList list, int width, int height, in UiEvent happened)
    {
        ui.Filter = "";
        // As in a browser.
        var goesBack = !ui.Typing && happened is { Kind: UiEventKind.Key, Key: UiKey.Back } or { Kind: UiEventKind.Key, Key: UiKey.Left, Alt: true };
        ui.Begin(list, width, height, happened);
        if (pages.FirstOrDefault(page => page != _skipped && page.Covers(app)) is { } cover)
        {
            if (!DrawPage(ui, app, cover))
            {
                _skipped = cover;
                ui.Changed();
            }
            ui.End();
            return;
        }
        if (happened is { Kind: UiEventKind.Key, Ctrl: true, Key: UiKey.Z } && !ui.Typing)
        {
            var before = app.Settings;
            app.Undo();
            ui.Toast(ReferenceEquals(before, app.Settings) ? "There is nothing to undo" : "Last change undone");
        }
        var side = ui.Px(212);
        list.Fill(new Box(0, 0, side, height), UiTheme.Side);
        using (ui.Column(new Box(0, 0, side, height))) DrawSide(ui, app);

        var left = side + ui.Px(24);
        using (ui.Scroll(_search.Length > 0 ? "search results" : Current.Title, new Box(left, ui.Px(16), width - left - ui.Px(6), height - ui.Px(16)), widest: ui.Px(1120)))
        {
            if (_search.Trim().Length > 1) DrawResults(ui, app);
            // else DrawPage(ui, app, Current);  // 261226-174142 CLA
            else DrawCurrent(ui, app);  // 261226-174142 CLA
        }
        ui.End();
        if (goesBack && !ui.KeyTaken) GoBack(ui);
        if (ui.GoTo.Length == 0) return;
        Open(ui.GoTo);
        ui.GoTo = "";
        ui.StartOver();
        ui.Changed();
    }

    /// <summary>The page that is open, with those that belong to it as tabs in place of its title.</summary>
    private void DrawCurrent(Ui ui, IAppModel app)
    {
        var all = Current.Family.Length == 0 ? [] : _menu.Where(page => page.Family == Current.Family).ToList();
        (ui.Family, ui.FamilyClicked) = (all.Count > 1 ? ($"Pages of {Current.Family}", [.. all.Select(static page => page.TabName)], all.IndexOf(Current)) : null, -1);
        DrawPage(ui, app, Current);
        ui.Family = null;
        if (ui.FamilyClicked < 0) return;
        Turn(Array.IndexOf(_menu, all[ui.FamilyClicked]));
        ui.Changed();
    }

    /// <summary>A fault in one page must not take the others, or the whole search, with it.</summary>
    private static bool DrawPage(Ui ui, IAppModel app, Page page)
    {
        try
        {
            using (ui.Scope(page.Title)) page.Draw(ui, app);
            return true;
        }
        catch (Exception error)
        {
            Log.Error($"page {page.Title}", error);
            ui.Filter = "";
            ui.Notice($"The page {page.Title} has a fault. Everything else still works.", UiTheme.Bad, Shapes.Warning);
            return false;
        }
    }

    private void DrawSide(Ui ui, IAppModel app)
    {
        var brand = ui.Take(ui.Px(68));
        Logo.Draw(ui.List, new Box(brand.X + ui.Px(18), brand.Y + ui.Px(20), ui.Px(30), ui.Px(30)), UiTheme.Soft, UiTheme.Accent);
        ui.List.Text(new Box(brand.X + ui.Px(56), brand.Y + ui.Px(2), ui.Px(106), brand.Height), "wesimracers", ui.Heading, UiTheme.Strong);
        if (ui.IconAt(new Box(brand.Right - ui.Px(48), brand.Y + ui.Px(19), ui.Px(32), ui.Px(32)), "To the page before", Arrow, enabled: HasWayBack)) GoBack(ui);
        if (ui.Happened is { Kind: UiEventKind.Key, Ctrl: true, Key: UiKey.F or UiKey.K }) ui.Focus(ui.Id("Find a setting"));
        ui.TextBoxAt(ui.Take(ui.Px(32)).Inset(ui.Px(16), 0), "Find a setting", ref _search, "Find a setting", live: true);
        ui.Space(10);
        // var clicked = ui.SideMenu([.. _menu.Select(page => (page.Title, page.Icon, page.StartsGroup))], _search.Length > 0 ? -1 : _page, ui.Rest.Height - ui.Px(44));  // 261226-174142 CLA
        var clicked = ui.SideMenu([.. _entries.Select(page => (EntryOf(page), page.Icon, page.StartsGroup))], _search.Length > 0 ? -1 : Array.FindIndex(_entries, page => EntryOf(page) == EntryOf(Current)), ui.Rest.Height - ui.Px(44));  // 261226-174142 CLA
        if (clicked >= 0)
        {
            // Turn(clicked);  // 261226-174142 CLA
            // removed  261226-174142 CLA
            var entry = EntryOf(_entries[clicked]);
            Turn(_last.TryGetValue(entry, out var last) ? last : Array.IndexOf(_menu, _entries[clicked]));
            ui.Changed();
        }
        var status = app.Status;
        var foot = new Box(0, ui.List.Height - ui.Px(44), ui.Px(212), ui.Px(44));
        var color = status.Problem.Length > 0 ? UiTheme.Warn : status.Connected ? UiTheme.Good : UiTheme.Off;
        if (status.Debug.Length > 0)
        {
            foot = foot with { Height = ui.Px(22) };
            var mark = foot with { Y = foot.Bottom, Height = ui.Px(20) };
            if (ui.SurfaceAt(mark.Inset(ui.Px(8), 0), status.Debug, chosen: false)) ui.GoTo = "General";
            Say(ui, mark, status.Debug, UiTheme.Bad, UiTheme.Text);
        }
        Say(ui, foot, status.Connected ? status.Game : status.Game.Length > 0 ? $"{status.Game}, no session" : "No game running", color, UiTheme.Soft);
    }

    /// <summary>A line at the bottom of the menu.</summary>
    private static void Say(Ui ui, Box line, string text, Rgba dot, Rgba color)
    {
        ui.List.Fill(new Box(line.X + ui.Px(20), line.Y + ((line.Height - ui.Px(8)) / 2), ui.Px(8), ui.Px(8)), dot, ui.Px(4));
        ui.List.Text(new Box(line.X + ui.Px(38), line.Y, line.Width - ui.Px(44), line.Height), text, ui.Small, color);
    }

    private void DrawResults(Ui ui, IAppModel app)
    {
        ui.PageTitle("Results");
        var top = ui.Rest.Y;
        ui.Filter = _search.Trim();
        ui.Path = "Pages";
        using (ui.Card())
            foreach (var page in _menu)
                foreach (var (what, words) in page.Topics.Prepend((page.Title, "")))
                    if (ui.RowButton(what, what == page.Title ? "" : $"On the page {page.Title}.", "Open", also: words)) ui.GoTo = page.Title;
        foreach (var page in _menu.OrderBy(page => page.ManyResults))
        {
            ui.Path = page.Title;
            ui.Filter = _search.Trim();
            DrawPage(ui, app, page);
        }
        ui.Filter = "";
        if (ui.Rest.Y == top) ui.Paragraph("Nothing found. Try another word, for example \"size\", \"fuel\" or \"voice\".", UiTheme.Soft);
    }
}

/// <summary>Three slanted bars, the middle one coloured: the car ahead, you, the car behind.</summary>
public static class Logo
{
    private static readonly int Top = Shapes.Add("M8 2.5 L23.5 2.5 L21 8 L5.5 8 Z"), Middle = Shapes.Add("M3 9.5 L21.5 9.5 L19 15 L0.5 15 Z"), Bottom = Shapes.Add("M5.5 16.5 L18 16.5 L15.5 22 L3 22 Z");

    public static void Draw(DisplayList list, Box box, Rgba others, Rgba mine)
    {
        list.Shape(box, Top, others);
        list.Shape(box, Middle, mine);
        list.Shape(box, Bottom, others);
    }
}
