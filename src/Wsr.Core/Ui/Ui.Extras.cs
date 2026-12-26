using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

/// <summary>What whole pages need beyond single controls: their surroundings, folded parts, tick boxes, large answers and colours.</summary>
public sealed partial class Ui
{
    private readonly HashSet<int> _unfolded = [];
    private readonly Dictionary<Type, object> _kept = [];

    /// <summary>The fonts of this window, for pages that draw overlays.</summary>
    public FontSet Fonts => _fonts;

    /// <summary>What happened just now, for controls that a page draws itself.</summary>
    public UiEvent Happened => _event;

    /// <summary>Outside of everything when the pointer has left the window or a list is open.</summary>
    public (int X, int Y) Pointer => _popup != 0 && !_inPopup ? (-1, -1) : (_mouseX, _mouseY);

    /// <summary>The visible room below what was drawn so far, for pages that fill the window and scroll inside.</summary>
    public Box Rest => Box.FromEdges(_region.Box.X, _region.Box.Y + _region.Y, _region.Box.Right, List.Clip.Bottom);

    /// <summary>Title of the page to open next. The frame around the pages takes care of it.</summary>
    public string GoTo { get; set; } = "";

    /// <summary>The page has used this key itself, so it must not lead to the page before as well. An open list keeps all of them.</summary>
    public bool KeyTaken { get; set; }

    /// <summary>Something large that a page needs only while the window is open: it goes away with the window.</summary>
    public T Kept<T>() where T : class, new()
    {
        if (!_kept.TryGetValue(typeof(T), out var known)) _kept[typeof(T)] = known = new T();
        return (T)known;
    }

    /// <summary>Cards in pairs where the window has room for two, else one below the other.</summary>
    public void Cards(IReadOnlyList<Action> cards)
    {
        foreach (var row in cards.Chunk(Width >= Px(760) ? 2 : 1))
        {
            var columns = row.Length == 1 ? Split(1) : Split(1, 1);
            foreach (var draw in row)
                using (columns.Next()) draw();
            columns.Done();
        }
    }

    /// <summary>A line that shows and hides what hardly anybody needs. The search always looks inside.</summary>
    public bool More(string title = "More")
    {
        if (Filter.Length > 0) return true;
        var id = Id(title);
        var row = Take(Px(40));
        var touch = Interact(id, row);
        if (touch.Hover) Cursor = UiCursor.Hand;
        if (touch.Clicked)
        {
            if (!_unfolded.Remove(id)) _unfolded.Add(id);
            Again = true;
        }
        var open = _unfolded.Contains(id);
        Describe(id, UiRole.Button, title, row, on: open);
        var ink = touch.Hover ? UiTheme.Strong : UiTheme.Soft;
        List.Shape(new Box(row.X - Px(2), row.Y + ((row.Height - Px(16)) / 2), Px(16), Px(16)), open ? Shapes.ChevronDown : Shapes.ChevronRight, ink);
        List.Text(new Box(row.X + Px(22), row.Y, row.Width - Px(22), row.Height), title, Body, ink);
        if (touch.Focused) FocusRing(row.Inset(0, Px(6)), Px(4));
        return open;
    }

    /// <summary>A tick box with its text, for long lists of things to choose. The caller places it.</summary>
    public bool TickAt(Box box, string text, ref bool value)
    {
        var touch = Interact(Id(text), box);
        Describe(Id(text), UiRole.Switch, text, box, on: value);
        if (touch.Hover) Cursor = UiCursor.Hand;
        var size = Px(18);
        var tick = new Box(box.X, box.Y + ((box.Height - size) / 2), size, size);
        if (value) List.Fill(tick, touch.Hover ? UiTheme.Accent.Mix(Rgba.White, 0.18f) : UiTheme.Accent, Px(4));
        else
        {
            List.Fill(tick, touch.Hover ? UiTheme.Hover : UiTheme.Input, Px(4));
            List.Stroke(tick, UiTheme.InputBorder, Math.Max(1, Px(1)), Px(4));
        }
        if (value) List.Shape(tick.Inset(Px(2)), Shapes.Check, UiTheme.OnAccent);
        if (touch.Focused) FocusRing(tick, Px(4));
        List.Text(new Box(tick.Right + Px(10), box.Y, box.Right - tick.Right - Px(10), box.Height), text, Body, value || touch.Hover ? UiTheme.Strong : UiTheme.Text);
        if (!touch.Clicked) return false;
        value = !value;
        return Changed();
    }

    /// <summary>A row with a button at its right end. The row gives the button its name for the keyboard, so many may say "Open".</summary>
    /// <param name="also">See <see cref="Matches"/>.</param>
    public bool RowButton(string title, string help, string button, ButtonLook look = ButtonLook.Normal, bool enabled = true, string also = "")
    {
        using var own = Scope(title);
        var width = ButtonWidth(button, -1);
        return Row(title, help, (int)MathF.Ceiling(width / Scale), out var place, also) && ButtonAt(new Box(place.Right - width, place.Y + ((place.Height - Px(34)) / 2), width, Px(34)), button, look, enabled: enabled);
    }

    /// <summary>A row that goes away with a click on its bin.</summary>
    public bool RowRemove(string title, string help) =>
        Row(title, help, 32, out var place) && IconAt(place.Inset(0, (place.Height - Px(32)) / 2), $"Remove {title}", Shapes.Trash);

    /// <summary>Words to choose from, side by side in as many lines as they need. Returns the one that was clicked, or -1.</summary>
    public int Chips(string name, IReadOnlyList<string> titles, Func<int, bool> isChosen)
    {
        var (clicked, x) = (-1, 0);
        var line = Take(Px(38));
        using var stop = OneStop(name);
        for (var i = 0; i < titles.Count; i++)
        {
            var width = (int)MathF.Ceiling(BodyBold.Measure(titles[i])) + Px(26);
            if (x > 0 && x + width > line.Width) (line, x) = (Take(Px(38)), 0);
            if (ChipAt(new Box(line.X + x, line.Y + Px(3), width, Px(32)), HashCode.Combine(Id(name), i), titles[i], isChosen(i))) clicked = i;
            x += width + Px(8);
        }
        return clicked;
    }

    /// <summary>One of them, placed by the caller.</summary>
    public bool ChipAt(Box box, int id, string title, bool chosen)
    {
        var touch = Interact(id, box, chosen: chosen);
        Describe(id, UiRole.Switch, title, box, on: chosen);
        if (touch.Hover) Cursor = UiCursor.Hand;
        List.Fill(box, chosen ? UiTheme.Selection : touch.Hover ? UiTheme.Hover : UiTheme.Input, box.Height / 2f);
        List.Stroke(box, chosen ? UiTheme.Accent : UiTheme.InputBorder.Mix(UiTheme.Card, 0.45f), Math.Max(1, Px(1)), box.Height / 2f);
        if (touch.Focused) FocusRing(box, box.Height / 2f);
        List.Text(box, title, chosen ? BodyBold : Body, chosen || touch.Hover ? UiTheme.Strong : UiTheme.Text, TextAlign.Center);
        Again |= touch.Clicked;
        return touch.Clicked;
    }

    /// <summary>The surface of a line or tile that can be chosen or opened. The caller writes on it.</summary>
    /// <param name="spare">Pixels at the right end that belong to another control.</param>
    public bool SurfaceAt(Box box, string name, bool chosen, Rgba idle = default, int spare = 0)
    {
        var touch = Interact(Id(name), box with { Width = box.Width - spare }, chosen: chosen);
        Describe(Id(name), UiRole.Radio, name, box, on: chosen);
        if (touch.Hover) Cursor = UiCursor.Hand;
        List.Fill(box, chosen ? UiTheme.Selection : touch.Hover ? UiTheme.Hover : idle, Px(6));
        if (touch.Focused) FocusRing(box, Px(6));
        Again |= touch.Clicked;
        return touch.Clicked;
    }

    /// <summary>One of two or three large answers side by side: a picture, a title and a sentence.</summary>
    public bool AnswerAt(Box box, string title, string text, int icon, bool chosen)
    {
        var touch = Interact(Id(title), box);
        if (Nodes is not null) Describe(new UiNode(Id(title), 0, UiRole.Radio, title, box) { Help = text, On = chosen, Focusable = true });
        if (touch.Hover) Cursor = UiCursor.Hand;
        List.Fill(box, touch.Hover ? UiTheme.Hover : UiTheme.Card, Px(8));
        List.Stroke(box, chosen ? UiTheme.Accent : UiTheme.Border, Px(chosen ? 2 : 1), Px(8));
        List.Shape(new Box(box.X + Px(20), box.Y + Px(20), Px(28), Px(28)), icon, chosen ? UiTheme.Accent : UiTheme.Soft);
        var inner = new Box(box.X + Px(20), box.Y + Px(60), box.Width - Px(40), box.Height - Px(70));
        List.Text(inner with { Height = Px(24) }, title, Heading, UiTheme.Strong);
        Lines(new Box(inner.X, inner.Y + Px(30), inner.Width, inner.Height - Px(30)), text, Body, UiTheme.Soft, Px(21));
        if (touch.Focused) FocusRing(box, Px(8));
        Again |= touch.Clicked;
        return touch.Clicked;
    }

    /// <summary>A text that opens something: a web page or another page of this window. Returns its width for the next one beside it.</summary>
    public int LinkAt(int x, int y, int height, string text, out bool clicked)
    {
        var width = (int)MathF.Ceiling(Body.Measure(text));
        var box = new Box(x, y, width, height);
        var touch = Interact(Id(text), box);
        Describe(Id(text), UiRole.Button, text, box);
        if (touch.Hover) Cursor = UiCursor.Hand;
        List.Text(box, text, Body, touch.Hover ? UiTheme.Accent.Mix(Rgba.White, 0.4f) : UiTheme.Accent);
        if (touch.Focused) FocusRing(box.Inset(0, Px(4)), Px(3));
        clicked = touch.Clicked;
        Again |= clicked;
        return width;
    }

    /// <summary>The same on a line of its own.</summary>
    public bool Link(string text)
    {
        if (Filter.Length > 0) return false;
        var line = Take(Px(36));
        LinkAt(line.X, line.Y, line.Height, text, out var clicked);
        return clicked;
    }

    /// <summary>The usual choices, and the present value when somebody wrote another one into the file.</summary>
    public static IReadOnlyList<(T, string)> OrNow<T>((T Value, string)[] usual, T now, string format) where T : IFormattable =>
        usual.Any(choice => choice.Value.Equals(now)) ? usual : [(now, now.ToString(format, null)), .. usual];

    /// <summary>A large round sign at the upper left of this box: what a page has to say at a glance.</summary>
    public void Sign(Box at, int icon, Rgba color)
    {
        var circle = new Box(at.X, at.Y + Px(2), Px(56), Px(56));
        List.Fill(circle, color.WithAlpha(0.14f), circle.Width / 2f);
        List.Shape(circle.Inset(Px(14)), icon, color);
    }

    private static readonly int[] Palette =
    [
        0xF2F4F7, 0xB8C0CC, 0x8C96A5, 0x5C6572, 0x2B323C, 0x101317, 0xFFD60A, 0xFFC53D, 0xFF9F45, 0xFF7A00, 0xFF6A55, 0xD81E3C,
        0x4BE3B4, 0x3DDC8A, 0x22C55E, 0x1FA6C2, 0x5CB3FF, 0x2F7DFF, 0x1E3A5C, 0x4B52F2, 0x9C7DFF, 0xD08CFF, 0xD42A86, 0x7A3E1D,
    ];

    /// <summary>A colour as "#RRGGBB": pick one of the good ones, or type it.</summary>
    public bool Color(string title, ref string value)
    {
        if (!Row(title, "", RowControl, out var place)) return false;
        var line = new Box(place.X, place.Y + ((place.Height - Px(32)) / 2), place.Width, Px(32));
        var swatch = line with { Width = Px(48) };
        var id = Id(title);
        var touch = Interact(id, swatch);
        Describe(id, UiRole.Choice, title, swatch, value, on: _popup == id);
        if (touch.Hover) Cursor = UiCursor.Hand;
        List.Fill(swatch, Rgba.TryParse(value, out var color) ? color : UiTheme.Input, Px(6));
        List.Stroke(swatch, touch.Hover ? UiTheme.Strong : UiTheme.InputBorder, Math.Max(1, Px(1)), Px(6));
        if (touch.Focused) FocusRing(swatch, Px(6));
        if (touch.Clicked)
        {
            OpenPopup(id);
            _popupRow = Math.Max(0, Array.FindIndex(Palette, known => Rgba.Rgb(known) == color));
        }
        if (_popup == id) _popupDraw = () => DrawPalette(id, swatch);
        if (_picked.Id == id)
        {
            value = $"#{Palette[_picked.Index]:X6}";
            _picked = default;
            return Changed();
        }
        var typed = value;
        if (!TextBoxAt(Box.FromEdges(swatch.Right + Px(8), line.Y, line.Right, line.Bottom), title + " code", ref typed, "#RRGGBB", most: 7) || !Rgba.TryParse(typed, out _)) return false;
        value = typed.ToUpperInvariant();
        return true;
    }

    private void DrawPalette(int id, Box owner)
    {
        const int across = 6;
        if (_event.Kind == UiEventKind.Key)
        {
            var to = _popupRow + _event.Key switch { UiKey.Right => 1, UiKey.Left => -1, UiKey.Down => across, UiKey.Up => -across, _ => 0 };
            if (to >= 0 && to < Palette.Length) _popupRow = to;
            if (_event.Key is UiKey.Enter or UiKey.Space)
            {
                _picked = (id, _popupRow);
                ClosePopup();
            }
        }
        var cell = Px(36);
        Spread(owner, (across * cell) + Px(8), (Palette.Length / across * cell) + Px(8));
        for (var i = 0; i < Palette.Length; i++)
        {
            var box = new Box(_popupBox.X + Px(4) + (i % across * cell), _popupBox.Y + Px(4) + (i / across * cell), cell, cell).Inset(Px(4));
            var touch = Interact(HashCode.Combine(id, i), box, focusable: false);
            Describe(HashCode.Combine(id, i), UiRole.Entry, $"#{Palette[i]:X6}", box, focusable: false, parent: id);
            List.Fill(box, Rgba.Rgb(Palette[i]), Px(4));
            if (touch.Hover) List.Stroke(box.Inset(-Px(2)), UiTheme.Strong, Px(2), Px(6));
            else if (i == _popupRow) FocusRing(box, Px(4));
            if (!touch.Clicked) continue;
            _picked = (id, i);
            ClosePopup();
        }
    }
}
