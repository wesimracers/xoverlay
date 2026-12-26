using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

public sealed partial class Ui
{
    private readonly List<(int Start, int Length)> _lines = [];
    private int _editId, _caret, _mark;
    private float _editShift;
    private string _edit = "", _editBefore = "";
    /// <summary>Text of a box that lost the keyboard to another box; handed over when that box is drawn next.</summary>
    private (int Id, string Text) _leftBehind;
    private Box _editPlace;
    private bool _editReported;

    /// <summary>A box for keys or passwords was drawn, so the window should be missing from recordings and screenshots.</summary>
    public bool ShowsSecret { get; private set; }

    // ---- paragraphs ----

    public void Heading2(string text)
    {
        if (Filter.Length > 0) return;
        var box = Take(Px(30));
        List.Text(box, text, Heading, UiTheme.Strong);
        DescribeText(text, box);
    }

    /// <summary>In place of the title stand the pages that belong together, see <see cref="Page.Family"/>. Set by the frame around the pages.</summary>
    public (string What, IReadOnlyList<string> Names, int Chosen)? Family { get; set; }
    public int FamilyClicked { get; set; } = -1;

    public void PageTitle(string text, string help = "")
    {
        if (Filter.Length > 0) return;
        if (Family is var (what, names, chosen))
        {
            // Which page it is says the tab that is lit.
            // They are the same on all of these pages, so the keyboard stays on them when it goes from one to the next.
            var before = _scope;
            _scope = Outside;
            FamilyClicked = Tabs(what, names, chosen);
            _scope = before;
            if (help.Length == 0) return;
            Paragraph(help, UiTheme.Soft);
            Space();
            return;
        }
        var box = Take(Px(40));
        List.Text(box, text, Title, UiTheme.Strong);
        DescribeText(text, box);
        if (help.Length > 0) Paragraph(help, UiTheme.Soft);
        Space();
    }

    /// <summary>The parts of a page, or the pages that belong together, side by side.</summary>
    /// <param name="what">What a screen reader calls all of them.</param>
    /// <returns>The one that was clicked, -1 = none.</returns>
    public int Tabs(string what, IReadOnlyList<string> names, int chosen)
    {
        var line = Take(Px(42));
        var (menu, x, clicked) = (Id(what), line.X, -1);
        List.Fill(new Box(line.X, line.Bottom - Px(1), line.Width, Px(1)), UiTheme.Border);
        Describe(menu, UiRole.Menu, what, line, focusable: false);
        using (Scope(what))
        using (OneStop("parts", follows: true))
            for (var i = 0; i < names.Count; i++)
            {
                var (name, isOn) = (names[i], i == chosen);
                var box = new Box(x, line.Y, ButtonWidth(name, -1) + Px(8), Px(34));
                var touch = Interact(Id(name), box, chosen: isOn);
                Describe(Id(name), UiRole.Entry, name, box, on: isOn, parent: menu);
                if (touch.Hover) Cursor = UiCursor.Hand;
                if (touch.Hover) List.Fill(box, UiTheme.Hover, Px(6));
                if (touch.Focused) FocusRing(box, Px(6));
                List.Text(box, name, BodyBold, UiTheme.Strong, TextAlign.Center);
                if (isOn) List.Fill(new Box(box.X + Px(8), line.Bottom - Px(3), box.Width - Px(16), Px(3)), UiTheme.Accent, Px(1.5f));
                if (touch.Clicked) clicked = i;
                x = box.Right + Px(4);
            }
        Space(14);
        return clicked;
    }

    /// <summary>The title of a page with one switch for all of it. In the search it is an ordinary row. True when it was switched.</summary>
    public bool PageSwitch(string title, string name, ref bool on, string help)
    {
        if (Filter.Length > 0)
        {
            using (Card()) return Toggle(name, ref on, help);
        }
        var line = Take(Px(40));
        List.Text(line, title, Title, UiTheme.Strong);
        DescribeText(title, line);
        List.Text(line with { Width = line.Width - Px(54) }, on ? "On" : "Off", BodyBold, on ? UiTheme.Strong : UiTheme.Soft, TextAlign.Right);
        return ToggleAt(new Box(line.Right - Px(42), line.Y, Px(42), line.Height), name, ref on);
    }

    public void Paragraph(string text) => Paragraph(text, UiTheme.Text);

    public void Paragraph(string text, Rgba color, SizedFont? font = null)
    {
        if (Filter.Length > 0) return;
        font ??= Body;
        var height = (int)MathF.Round(font.Size * 1.4f);
        var box = Take(CountLines(text, font, Width) * height);
        Lines(box, text, font, color, height);
        DescribeText(text, box);
    }

    /// <summary>How many lines the text needs at this width.</summary>
    public int CountLines(string text, SizedFont font, int width)
    {
        Wrap(text, font, width);
        return _lines.Count;
    }

    private void Lines(Box box, string text, SizedFont font, Rgba color, int height)
    {
        Wrap(text, font, box.Width);
        for (var i = 0; i < _lines.Count; i++)
            List.Text(new Box(box.X, box.Y + (i * height), box.Width + 1, height), text.AsSpan(_lines[i].Start, _lines[i].Length), font, color);
    }

    /// <summary>Breaks at spaces; a word longer than the line is broken inside.</summary>
    private void Wrap(ReadOnlySpan<char> text, SizedFont font, int width)
    {
        _lines.Clear();
        var start = 0;
        while (start < text.Length)
        {
            var end = text[start..].IndexOf('\n');
            var hard = end < 0 ? text.Length : start + end;
            var fits = start + font.Fit(text[start..hard], width);
            if (fits < hard)
            {
                var space = text[start..fits].LastIndexOf(' ');
                fits = space > 0 ? start + space : Math.Max(fits, start + 1);
            }
            _lines.Add((start, text[start..fits].TrimEnd().Length));
            start = fits;
            if (start == hard && start < text.Length) start++;
            while (start < text.Length && text[start] == ' ') start++;
        }
        if (_lines.Count == 0) _lines.Add((0, 0));
    }

    /// <summary>Simple formatted text: "# " heading, "- " point, empty line = space. For summaries, help and release notes.</summary>
    public void Document(string text)
    {
        if (Filter.Length > 0) return;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0) Space(8);
            else if (line.StartsWith('#')) Heading2(line.TrimStart('#', ' '));
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                var width = Width - Px(18);
                var lines = CountLines(line[2..], Body, width);
                var box = Take(lines * Px(21));
                List.Fill(new Box(box.X + Px(4), box.Y + Px(9), Px(4), Px(4)), UiTheme.Accent, Px(2));
                Lines(new Box(box.X + Px(18), box.Y, width, box.Height), line[2..], Body, UiTheme.Text, Px(21));
                DescribeText(line[2..], box);
            }
            else Paragraph(line);
        }
    }

    // ---- text entry ----

    /// <summary>One line of text. Reports the change when the user is done: Enter, or leaving the box.</summary>
    /// <param name="live">Reports every letter: for a box that can go away while he is writing.</param>
    public bool TextBox(string title, ref string value, string placeholder = "", string help = "", bool secret = false, int most = 256, bool live = false)
    {
        if (!Row(title, help, RowControl, out var place)) return false;
        return TextBoxAt(new Box(place.X, place.Y + ((place.Height - Px(32)) / 2), place.Width, Px(32)), title, ref value, placeholder, secret, most, live);
    }

    /// <param name="unit">It is for a number of these. A click chooses all of the number, so that what is typed takes its place, and the unit waits at the end of the box. Null = it is for text.</param>
    public bool TextBoxAt(Box box, string name, ref string value, string placeholder = "", bool secret = false, int most = 256, bool live = false, string? unit = null)
    {
        var id = Id(name);
        var touch = Interact(id, box, ownKeys: true);
        DrawInput(box, touch);
        ShowsSecret |= secret;
        if (Nodes is not null) Describe(new UiNode(id, 0, UiRole.TextBox, name, box) { Help = placeholder, Value = secret ? "" : _editId == id ? _edit : value, Secret = secret, Focusable = true });
        if (Asked(id, UiActionKind.Set) && _asked.Text.Length <= most)
        {
            value = Pasted(_asked.Text, secret);
            // Otherwise what was being typed would come back when the box is left.
            if (_editId == id) (_editId, _focus) = (0, 0);
            return Changed();
        }
        if (touch.Hover) Cursor = UiCursor.Text;
        var inner = box.Inset(Px(10), 0);
        if (!touch.Focused)
        {
            if (_editId == id)
            {
                Leave();
                _editId = 0;
            }
            if (_leftBehind.Id == id)
            {
                var typed = _leftBehind.Text;
                _leftBehind = default;
                if (typed != value)
                {
                    value = typed;
                    return Changed();
                }
            }
            List.Text(inner, value.Length == 0 ? placeholder : secret ? Dots(value) : unit is { Length: > 0 } ? $"{value} {unit}" : value, Body, value.Length == 0 ? UiTheme.Off : UiTheme.Strong);
            return false;
        }
        if (unit is { Length: > 0 })
        {
            var wide = (int)MathF.Ceiling(Small.Measure(unit));
            List.Text(new Box(inner.Right - wide, box.Y, wide + 1, box.Height), unit, Small, UiTheme.Soft);
            inner = inner with { Width = inner.Width - wide - Px(4) };
        }
        var isNew = _editId != id;
        if (isNew)
        {
            if (_editId != 0) Leave();
            (_editId, _edit, _editBefore, _caret, _mark, _editShift, _editReported) = (id, value, value, value.Length, 0, 0, false);
            if (touch.Started && unit is null) _mark = _caret;
        }
        _editPlace = box;
        var inSight = List.Clip.Intersect(inner);
        var before = _edit;
        _edit = Host.Edit(new EditBox(id, _edit, placeholder, inner, inSight, secret, most, IsNumber: unit is not null)) ?? EditHere(box, inner, touch, placeholder, secret, most, keepsAll: unit is not null && (isNew || _event.Kind != UiEventKind.Down));
        if (_edit != before && inSight != inner) (_reveal, Again) = ((id, box), true);
        var done = _event is { Kind: UiEventKind.Key, Key: UiKey.Enter or UiKey.Escape };
        if (done)
        {
            if (_event.Key == UiKey.Escape) _edit = _editBefore;
            _lastBox = id;
            _editId = 0;
            _focus = 0;
            Again = true;
        }
        if ((!done && !live) || _edit == value || (!live && _edit == _editBefore)) return false;
        value = _edit;
        (SameStep, _editReported) = (_editReported, true);
        return Changed();
    }

    /// <summary>What was typed into the open box reaches its page with the next drawing. Whoever has only looked into it has said nothing, and the value may be another one by now.</summary>
    private void Leave()
    {
        if (_edit != _editBefore) (_leftBehind, Again) = ((_editId, _edit), true);
    }

    /// <summary>The editor of the toolkit itself, for systems without a Windows text field. Returns the text as it is now.</summary>
    private string EditHere(Box box, Box inner, in Touch touch, string placeholder, bool secret, int most, bool keepsAll)
    {
        var shown = secret ? Dots(_edit) : _edit;
        if (touch.Held && !keepsAll && _event.Kind is UiEventKind.Down or UiEventKind.Move)
        {
            _caret = Nearest(shown, _mouseX - inner.X + _editShift);
            if (touch.Started && !_event.Shift) _mark = _caret;
        }
        if (_event.Kind == UiEventKind.DoubleClick && touch.Hover) (_mark, _caret) = (0, _edit.Length);
        EditKeys(secret, most);
        shown = secret ? Dots(_edit) : _edit;

        var caretX = Body.Measure(shown.AsSpan(0, _caret));
        if (caretX - _editShift > inner.Width - 2) _editShift = caretX - inner.Width + 2;
        if (caretX - _editShift < 0) _editShift = caretX;
        var clip = List.Clip;
        List.Clip = clip.Intersect(inner.Inset(-1, 0));
        if (_mark != _caret)
        {
            var from = Body.Measure(shown.AsSpan(0, Math.Min(_mark, _caret)));
            var to = Body.Measure(shown.AsSpan(0, Math.Max(_mark, _caret)));
            List.Fill(new Box((int)(inner.X + from - _editShift), box.Y + Px(6), (int)(to - from) + 1, box.Height - Px(12)), UiTheme.Selection);
        }
        var text = new Box((int)(inner.X - _editShift), box.Y, (int)Body.Measure(shown) + Px(8), box.Height);
        if (shown.Length > 0) List.Text(text, shown, Body, UiTheme.Strong);
        else List.Text(inner, placeholder, Body, UiTheme.Off);
        if ((int)(Host.Clock * 2) % 2 == 0) List.Fill(new Box((int)(inner.X + caretX - _editShift), box.Y + Px(7), Math.Max(1, Px(1.5f)), box.Height - Px(14)), UiTheme.Accent);
        List.Clip = clip;
        WakeIn(0.5);
        return _edit;
    }

    private static string Dots(string text) => new('\u2022', text.Length);

    private int Nearest(string text, float x)
    {
        var at = Body.Fit(text, x);
        if (at >= text.Length) return text.Length;
        var left = Body.Measure(text.AsSpan(0, at));
        var right = Body.Measure(text.AsSpan(0, at + 1));
        return x - left > right - x ? at + 1 : at;
    }

    private void EditKeys(bool secret, int most)
    {
        if (_event.Kind == UiEventKind.Letter && _event.Letter >= ' ' && _event.Letter != 127) Insert(_event.Letter.ToString(), most);
        if (_event.Kind != UiEventKind.Key) return;
        switch (_event.Key)
        {
            case UiKey.Left: Move(_event.Ctrl ? WordLeft(_edit, _caret) : _caret - 1); break;
            case UiKey.Right: Move(_event.Ctrl ? WordRight() : _caret + 1); break;
            case UiKey.Home: Move(0); break;
            case UiKey.End: Move(_edit.Length); break;
            case UiKey.Backspace:
                if (_mark == _caret) _mark = Math.Max(0, _event.Ctrl ? WordLeft(_edit, _caret) : _caret - 1);
                Insert("", most);
                break;
            case UiKey.Delete:
                if (_mark == _caret) _mark = Math.Min(_edit.Length, _event.Ctrl ? WordRight() : _caret + 1);
                Insert("", most);
                break;
            case UiKey.A when _event.Ctrl: (_mark, _caret) = (0, _edit.Length); break;
            case UiKey.C or UiKey.X when _event.Ctrl && !secret && _mark != _caret:
                Host.WriteClipboard(_edit[Math.Min(_mark, _caret)..Math.Max(_mark, _caret)]);
                if (_event.Key == UiKey.X) Insert("", most);
                break;
            case UiKey.V when _event.Ctrl: Insert(Pasted(Host.ReadClipboard(), secret), most); break;
            case UiKey.Z when _event.Ctrl: (_edit, _caret, _mark) = (_editBefore, _editBefore.Length, _editBefore.Length); break;
        }
    }

    /// <summary>What a box takes from the clipboard: one line. Web pages like to add spaces and line breaks around a key.</summary>
    public static string Pasted(string clipboard, bool secret)
    {
        var line = string.Concat(clipboard.Where(letter => letter >= ' '));
        return secret ? line.Trim() : line;
    }

    /// <summary>Long, without a gap, letters and digits mixed: rather a key than a name or an address.</summary>
    public static bool LooksLikeKey(string text) =>
        text.Length is >= 20 and <= 4096 && !text.Contains("://", StringComparison.Ordinal) && !text.AsSpan().ContainsAnyExceptInRange('!', '~') && text.AsSpan().ContainsAnyInRange('0', '9') && text.Any(char.IsAsciiLetter);

    private void Move(int to)
    {
        _caret = Math.Clamp(to, 0, _edit.Length);
        if (!_event.Shift) _mark = _caret;
    }

    private void Insert(string text, int most)
    {
        int from = Math.Min(_mark, _caret), to = Math.Max(_mark, _caret);
        var room = most - (_edit.Length - (to - from));
        if (text.Length > room) text = text[..Math.Max(0, room)];
        _edit = string.Concat(_edit.AsSpan(0, from), text, _edit.AsSpan(to));
        _caret = _mark = from + text.Length;
    }

    /// <summary>Where the word before this place begins.</summary>
    public static int WordLeft(string text, int at)
    {
        while (at > 0 && text[at - 1] == ' ') at--;
        while (at > 0 && text[at - 1] != ' ') at--;
        return at;
    }

    private int WordRight()
    {
        var at = _caret;
        while (at < _edit.Length && _edit[at] != ' ') at++;
        while (at < _edit.Length && _edit[at] == ' ') at++;
        return at;
    }

    /// <summary>True while the user types somewhere, so shortcuts must keep quiet.</summary>
    public bool Typing => _editId != 0;
}
