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

    // ---- paragraphs ----

    public void Heading2(string text)
    {
        if (Filter.Length == 0) List.Text(Take(Px(30)), text, Heading, UiTheme.Strong);
    }

    public void PageTitle(string text, string help = "")
    {
        if (Filter.Length > 0) return;
        List.Text(Take(Px(40)), text, Title, UiTheme.Strong);
        if (help.Length > 0) Paragraph(help, UiTheme.Soft);
        Space();
    }

    public void Paragraph(string text) => Paragraph(text, UiTheme.Text);

    public void Paragraph(string text, Rgba color, SizedFont? font = null)
    {
        if (Filter.Length > 0) return;
        font ??= Body;
        var height = (int)MathF.Round(font.Size * 1.4f);
        var lines = CountLines(text, font, Width);
        Lines(Take(lines * height), text, font, color, height);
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
            }
            else Paragraph(line);
        }
    }

    // ---- text entry ----

    /// <summary>One line of text. Reports the change when the user is done: Enter, or leaving the box.</summary>
    public bool TextBox(string title, ref string value, string placeholder = "", string help = "", bool secret = false, int most = 256)
    {
        if (!Row(title, help, RowControl, out var place)) return false;
        return TextBoxAt(new Box(place.X, place.Y + ((place.Height - Px(32)) / 2), place.Width, Px(32)), title, ref value, placeholder, secret, most);
    }

    public bool TextBoxAt(Box box, string name, ref string value, string placeholder = "", bool secret = false, int most = 256, bool live = false)
    {
        var id = Id(name);
        var touch = Interact(id, box);
        DrawInput(box, touch);
        if (touch.Hover) Cursor = UiCursor.Text;
        var inner = box.Inset(Px(10), 0);
        if (!touch.Focused)
        {
            if (_editId == id) (_editId, _leftBehind) = (0, (id, _edit));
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
            List.Text(inner, value.Length == 0 ? placeholder : secret ? Dots(value) : value, Body, value.Length == 0 ? UiTheme.Off : UiTheme.Strong);
            return false;
        }
        if (_editId != id)
        {
            if (_editId != 0) (_leftBehind, Again) = ((_editId, _edit), true);
            (_editId, _edit, _editBefore, _caret, _mark, _editShift) = (id, value, value, value.Length, 0, 0);
            if (touch.Started) _mark = _caret;
        }
        var shown = secret ? Dots(_edit) : _edit;
        if (touch.Held && _event.Kind is UiEventKind.Down or UiEventKind.Move && touch.Held)
        {
            _caret = Nearest(shown, _mouseX - inner.X + _editShift);
            if (touch.Started && !_event.Shift) _mark = _caret;
        }
        if (_event.Kind == UiEventKind.DoubleClick && touch.Hover) (_mark, _caret) = (0, _edit.Length);
        var before = _edit;
        var done = EditKeys(secret, most);
        if (before != _edit) shown = secret ? Dots(_edit) : _edit;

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
        if (done)
        {
            _editId = 0;
            _focus = 0;
            Again = true;
        }
        if ((!done && !live) || _edit == value) return false;
        value = _edit;
        return Changed();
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

    /// <summary>Returns true when Enter was pressed; Escape restores the old text.</summary>
    private bool EditKeys(bool secret, int most)
    {
        if (_event.Kind == UiEventKind.Letter && _event.Letter >= ' ' && _event.Letter != 127)
        {
            Insert(_event.Letter.ToString(), most);
            return false;
        }
        if (_event.Kind != UiEventKind.Key) return false;
        switch (_event.Key)
        {
            case UiKey.Enter: return true;
            case UiKey.Escape:
                (_edit, _caret, _mark) = (_editBefore, _editBefore.Length, _editBefore.Length);
                return true;
            case UiKey.Left: Move(_event.Ctrl ? WordLeft() : _caret - 1); break;
            case UiKey.Right: Move(_event.Ctrl ? WordRight() : _caret + 1); break;
            case UiKey.Home: Move(0); break;
            case UiKey.End: Move(_edit.Length); break;
            case UiKey.Backspace:
                if (_mark == _caret) _mark = Math.Max(0, _event.Ctrl ? WordLeft() : _caret - 1);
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
            case UiKey.V when _event.Ctrl: Insert(string.Concat(Host.ReadClipboard().Where(letter => letter >= ' ')), most); break;
            case UiKey.Z when _event.Ctrl: (_edit, _caret, _mark) = (_editBefore, _editBefore.Length, _editBefore.Length); break;
        }
        return false;
    }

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

    private int WordLeft()
    {
        var at = _caret;
        while (at > 0 && _edit[at - 1] == ' ') at--;
        while (at > 0 && _edit[at - 1] != ' ') at--;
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
