using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

/// <param name="Share">Part of the free width.</param>
public readonly record struct ListColumn(string Title, float Share, TextAlign Align = TextAlign.Left);

public sealed partial class Ui
{
    private (int List, int From, int To) _drag;

    /// <summary>
    /// Rows that the user can drag into another order, for example columns of an overlay. <paramref name="draw"/> draws
    /// one row into the box to the right of the handle. Returns true when a row was dropped at another place.
    /// For the keyboard they are one stop, Alt and the arrow keys move a row.
    /// </summary>
    public bool Reorder<T>(string name, List<T> items, int rowHeight, Action<Box, int> draw)
    {
        var id = Id(name);
        var height = Px(rowHeight);
        var top = _region.Box.Y + _region.Y;
        using var stop = OneStop(name);
        for (var i = 0; i < items.Count; i++)
        {
            var row = Take(height);
            var handle = new Box(row.X, row.Y, Px(28), row.Height);
            var touch = Interact(HashCode.Combine(id, i), handle);
            if (Nodes is not null) Describe(new UiNode(HashCode.Combine(id, i), 0, UiRole.Entry, $"{name}, place {i + 1}", handle) { Help = "Alt and arrow up or down moves it.", Focusable = true });
            if (touch.Hover) Cursor = UiCursor.Move;
            if (touch.Started) _drag = (id, i, i);
            var moving = _drag.List == id && _drag.From == i && touch.Held;
            if (moving)
            {
                _drag.To = Math.Clamp((_mouseY - top) / height, 0, items.Count - 1);
                List.Fill(row, UiTheme.Hover, Px(4));
            }
            if (touch.Focused)
            {
                FocusRing(handle, Px(4));
                if (_event is { Kind: UiEventKind.Key, Alt: true, Key: UiKey.Up or UiKey.Down })
                {
                    var to = Math.Clamp(i + (_event.Key == UiKey.Down ? 1 : -1), 0, items.Count - 1);
                    if (to != i) return Relocate(items, i, to, id);
                }
            }
            List.Shape(new Box(handle.X + Px(5), handle.Y + ((handle.Height - Px(18)) / 2), Px(18), Px(18)), Shapes.Drag, touch.Hover || moving ? UiTheme.Text : UiTheme.Off);
            draw(new Box(handle.Right, row.Y, row.Width - handle.Width, row.Height), i);
        }
        if (_drag.List != id) return false;
        if (_event.Kind == UiEventKind.Up)
        {
            var (_, from, to) = _drag;
            _drag = default;
            return from != to && Relocate(items, from, to, id);
        }
        if (_drag.To != _drag.From)
        {
            var line = top + ((_drag.To + (_drag.To > _drag.From ? 1 : 0)) * height);
            List.Fill(new Box(_region.Box.X, line - Px(1), Width, Px(2)), UiTheme.Accent);
        }
        return false;
    }

    private bool Relocate<T>(List<T> items, int from, int to, int id)
    {
        var item = items[from];
        items.RemoveAt(from);
        items.Insert(to, item);
        Focus(HashCode.Combine(id, to));
        return Changed();
    }

    /// <summary>
    /// A table. Only the visible rows are asked for. <paramref name="cell"/> gives text and colour of one cell. Returns the
    /// row that was clicked, or -1.
    /// </summary>
    /// <param name="note">More about the selected row. It stands right below it.</param>
    public int Table(string name, ReadOnlySpan<ListColumn> columns, int rows, int selected, Func<int, int, (string Text, Rgba Color)> cell, string empty = "Nothing here yet.", string note = "")
    {
        if (Filter.Length > 0) return -1;
        var id = Id(name);
        var pad = Px(8);
        var sum = 0f;
        foreach (var column in columns) sum += column.Share;
        Span<int> starts = stackalloc int[columns.Length + 1];
        for (var i = 0; i < columns.Length; i++) starts[i + 1] = starts[i] + (int)(Width * columns[i].Share / sum);
        var header = Take(Px(28));
        Describe(id, UiRole.Table, name, header with { Height = header.Height + (rows * Px(32)) }, focusable: false);
        for (var i = 0; i < columns.Length; i++)
            List.Text(new Box(header.X + starts[i] + pad, header.Y, starts[i + 1] - starts[i] - (2 * pad), header.Height), columns[i].Title, Small, UiTheme.Soft, columns[i].Align);
        List.Fill(new Box(header.X, header.Bottom - 1, header.Width, Math.Max(1, Px(1))), UiTheme.Border);
        if (rows == 0)
        {
            List.Text(Take(Px(44)), empty, Body, UiTheme.Off);
            return -1;
        }
        var height = Px(32);
        var below = note.Length == 0 || selected < 0 ? 0 : (CountLines(note, Small, Width - (2 * pad)) * Px(18)) + Px(10);
        var all = Take((rows * height) + below);
        var clicked = -1;
        using var stop = OneStop(name);
        for (var row = 0; row < rows; row++)
        {
            var line = new Box(all.X, all.Y + (row * height) + (row > selected ? below : 0), all.Width, height);
            var touch = Interact(HashCode.Combine(id, row), line, chosen: row == selected);
            if (row == selected && below > 0)
            {
                List.Fill(line with { Height = height + below }, UiTheme.Card.Mix(UiTheme.Selection, 0.45f), Px(4));
                Lines(new Box(line.X + pad, line.Bottom + Px(4), line.Width - (2 * pad), below), note, Small, UiTheme.Text, Px(18));
            }
            // The keyboard can go there, but nobody sees it now.
            if (!line.Overlaps(List.Clip)) continue;
            if (row == selected) List.Fill(line, UiTheme.Selection, Px(4));
            else if (touch.Hover) List.Fill(line, UiTheme.Hover, Px(4));
            if (touch.Focused) FocusRing(line.Inset(Px(2)), Px(3));
            var spoken = Nodes is null ? null : new List<string>(columns.Length);
            for (var i = 0; i < columns.Length; i++)
            {
                var (text, color) = cell(row, i);
                List.Text(new Box(line.X + starts[i] + pad, line.Y, starts[i + 1] - starts[i] - (2 * pad), line.Height), text, Body, color, columns[i].Align);
                if (text.Length > 0) spoken?.Add($"{columns[i].Title} {text}".TrimStart());
            }
            if (spoken is not null) Describe(new UiNode(HashCode.Combine(id, row), id, UiRole.Entry, string.Join(", ", spoken), line) { On = row == selected, Focusable = true, Help = row == selected ? note : "" });
            if (touch.Clicked) clicked = row;
        }
        return clicked;
    }

    /// <summary>The entries at the left side of the window, closer together when the window is low. Returns the one that was clicked, or -1.</summary>
    /// <param name="room">Height for all of them.</param>
    public int SideMenu(ReadOnlySpan<(string Title, int Icon, bool StartsGroup)> entries, int selected, int room = int.MaxValue)
    {
        var (clicked, groups) = (-1, 0);
        foreach (var (_, _, starts) in entries) groups += starts ? 1 : 0;
        var least = room / Math.Max(1, entries.Length) < Px(24) ? Px(20) : Px(24);
        // var apart = groups == 0 ? 0 : Math.Clamp((room - (entries.Length * Px(24))) / groups, 0, Px(12));  // 261226-110601 CLA
        var apart = groups == 0 ? 0 : Math.Clamp((room - (entries.Length * least)) / groups, 0, Px(12));  // 261226-110601 CLA
        // var height = Math.Clamp((room - (groups * apart)) / Math.Max(1, entries.Length), Px(24), Px(40));  // 261226-110601 CLA
        var height = Math.Clamp((room - (groups * apart)) / Math.Max(1, entries.Length), least, Px(40));  // 261226-110601 CLA
        var menu = Id("menu");
        Describe(menu, UiRole.Menu, "Pages", new Box(_region.Box.X, _region.Box.Y + _region.Y, Width, (entries.Length * height) + (groups * apart)), focusable: false);
        using var stop = OneStop("menu", follows: true);
        for (var i = 0; i < entries.Length; i++)
        {
            if (entries[i].StartsGroup) Take(apart);
            var line = Take(height);
            // var box = line.Inset(Px(8), Px(2));  // 261226-110601 CLA
            var box = line.Inset(Px(8), height < Px(24) ? 0 : Px(2));  // 261226-110601 CLA
            var on = i == selected;
            var touch = Interact(Id(entries[i].Title), box, chosen: on);
            Describe(Id(entries[i].Title), UiRole.Entry, entries[i].Title, box, on: on, parent: menu);
            if (on) List.Fill(box, UiTheme.Card, Px(6));
            else if (touch.Hover) List.Fill(box, UiTheme.Hover, Px(6));
            if (on) List.Fill(new Box(box.X, box.Y + (box.Height / 4), Px(3), box.Height / 2), UiTheme.Accent, Px(1.5f));
            if (touch.Hover) Cursor = UiCursor.Hand;
            if (touch.Focused) FocusRing(box, Px(6));
            // var icon = Px(20);  // 261226-110601 CLA
            var icon = Math.Min(Px(20), height - Px(4));  // 261226-110601 CLA
            List.Shape(new Box(box.X + Px(12), box.Y + ((box.Height - icon) / 2), icon, icon), entries[i].Icon, on ? UiTheme.Accent : UiTheme.Soft);
            List.Text(new Box(box.X + Px(42), box.Y, box.Width - Px(46), box.Height), entries[i].Title, on ? BodyBold : Body, on ? UiTheme.Strong : UiTheme.Text);
            if (touch.Clicked) clicked = i;
        }
        return clicked;
    }
}
