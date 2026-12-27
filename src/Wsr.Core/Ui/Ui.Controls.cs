using System.Globalization;
using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

/// <summary>How loud a button is. One primary button per screen at most.</summary>
public enum ButtonLook : byte { Normal, Primary, Danger, Quiet }

public sealed partial class Ui
{
    private const int RowControl = 300;

    /// <summary>For the search: how Americans write it.</summary>
    private static readonly (string Theirs, string Ours)[] Spellings = [("color", "colour"), ("tire", "tyre"), ("licens", "licenc"), ("liter", "litre")];

    /// <summary>For the search: beginnings of words that people know from other programs.</summary>
    private static readonly (string Theirs, string Ours)[] OtherNames =
    [
        ("transparen", "seethrough"), ("translucen", "seethrough"), ("opacity", "seethrough"), ("big", "size"), ("large", "size"), ("small", "size"), ("scale", "size"), ("zoom", "size"), ("enlarge", "size"), ("fps", "less often"), ("stutter", "less often"), ("lag", "less often"), ("redline", "shift"),
        ("autostart", "start with windows"), ("startup", "start with windows"), ("money", "cost"), ("price", "cost"), ("budget", "limit"), ("drag", "move"), ("arrange", "move"), ("profile", "layout"),
        ("cpu", "processor"), ("performance", "processor"), ("ram", "memory"), ("reserve", "left over"), ("margin", "left over"), ("flash", "blink"), ("interval", "gap"), ("ibt", "telemetry"), ("delete", "erase"),
        ("blacklist", "mark"), ("headset", "headphones"), ("push", "talk"), ("spotter", "engineer"), ("openai", "chatgpt"), ("anthropic", "claude"), ("google", "gemini"),
        ("position", "place"), ("ghost", "target"), ("referen", "target"), ("coach", "target"), ("vrs", "lap file"), ("beep", "ticks"),
        ("miles", "mph"), ("imperial", "mph"), ("metric", "km/h"), ("kilomet", "km/h"), ("background", "seethrough"), ("theme", "colour"), ("radar", "side bars"), ("proximity", "side bars"), ("wear", "worn"),
        ("safety", "licence"), ("boot", "start with windows"), ("tray", "windows clock"), ("quit", "close wesimracers"), ("exit", "close wesimracers"), ("login", "sign in"), ("account", "sign in"), ("mute", "quiet"),
        ("qr", "phone"), ("reminder", "race week"), ("loud", "volume"), ("portugu", "portugu\u00EAs"), ("spanish", "espa\u00F1ol"), ("brand", "maker"), ("manufact", "maker"), ("logo", "maker"), ("average", "avg"),
        ("verbos", "talkative"), ("chatti", "talkative"), ("speak", "talk"), ("speech", "talk"), ("strict", "tough"), ("nationalit", "country"), ("tacho", "rpm"), ("personalit", "character"), ("tone", "character"), ("pulse", "heart rate"), ("pedal", "throttle"), ("consum", "used"), ("remain", "to the finish"),
        ("rotat", "way up"), ("orient", "way up"), ("notif", "popup"),
    ];

    /// <summary>A word as this program writes it, and what else it calls the same thing.</summary>
    /// <param name="isWhole">False while somebody still types it.</param>
    internal static IEnumerable<string> Meanings(string word, bool isWhole)
    {
        yield return word;
        foreach (var (theirs, ours) in Spellings) if (word.Contains(theirs, StringComparison.OrdinalIgnoreCase)) yield return word.Replace(theirs, ours, StringComparison.OrdinalIgnoreCase);
        // One of many: "columns".
        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) yield return word[..^1];
        foreach (var (theirs, ours) in OtherNames)
            if (word.StartsWith(theirs, StringComparison.OrdinalIgnoreCase) || (!isWhole && word.Length > 2 && theirs.StartsWith(word, StringComparison.OrdinalIgnoreCase))) yield return ours;
    }

    /// <summary>True when the search words are found in one of these texts, or when nobody searches.</summary>
    /// <param name="also">Seen elsewhere, for example the choices of a list.</param>
    public bool Matches(string title, string help = "", string also = "")
    {
        if (Filter.Length == 0) return true;
        var text = $"{title} {help} {_cardTitle} {also}".Replace("-", "", StringComparison.Ordinal);
        foreach (var word in Filter.Replace("-", "", StringComparison.Ordinal).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!Meanings(word, isWhole: false).Any(meaning => text.Contains(meaning, StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }

    private string Titles<T>(IReadOnlyList<(T Value, string Title)> choices) => Filter.Length == 0 ? "" : string.Join(' ', choices.Select(choice => choice.Title));

    /// <summary>A row with a name and one line of help on the left and room for a control on the right.</summary>
    /// <param name="also">See <see cref="Matches"/>.</param>
    public bool Row(string title, string help, int controlWidth, out Box control, string also = "")
    {
        control = default;
        if (!Matches(title, help, also)) return false;
        var wide = Math.Min(Px(controlWidth), Width / 2);
        var textWidth = Width - wide - Px(16);
        var lines = help.Length == 0 ? 0 : CountLines(help, Small, textWidth);
        var height = Math.Max(Px(44), Px(28) + (lines * Px(17)) + (lines > 0 ? Px(8) : 0));
        var row = Take(height);
        var titleBox = new Box(row.X, row.Y + (lines > 0 ? Px(6) : 0), textWidth, lines > 0 ? Px(20) : height);
        List.Text(titleBox, title, Body, UiTheme.Strong);
        if (lines > 0) Lines(new Box(row.X, titleBox.Bottom + Px(1), textWidth, lines * Px(17)), help, Small, UiTheme.Soft, Px(17));
        control = new Box(row.Right - wide, row.Y, wide, row.Height);
        if (Nodes is not null) Describe(new UiNode(HashCode.Combine(_scope, title, "row"), 0, UiRole.Text, title, row) { Help = help });
        return true;
    }

    /// <param name="also">See <see cref="Matches"/>.</param>
    public bool Toggle(string title, ref bool value, string help = "", string also = "")
    {
        return Row(title, help, 44, out var place, also) && SwitchIn(new Box(place.Right - Width, place.Y, Width, place.Height), title, ref value);
    }

    /// <summary>A switch with a bin behind it: not now, or not at all.</summary>
    /// <param name="isRemoved">The bin was clicked.</param>
    /// <param name="canGo">Else there is no bin, and the switch stands in one line with the others.</param>
    public bool ToggleRemove(string title, ref bool value, string help, out bool isRemoved, bool canGo = true)
    {
        isRemoved = false;
        // if (!Row(title, help, 44, out var place, also)) return false;  // 261226-121615 CLA
        if (!Row(title, help, 88, out var place)) return false;  // 261226-121615 CLA
        // var row = new Box(place.Right - Width, place.Y, Width, place.Height);  // 261226-121615 CLA
        var bin = new Box(place.Right - Px(32), place.Y + ((place.Height - Px(32)) / 2), Px(32), Px(32));  // 261226-121615 CLA
        isRemoved = canGo && IconAt(bin, $"Remove {title}", Shapes.Trash);
        return SwitchIn(Box.FromEdges(place.Right - Width, place.Y, bin.X - Px(8), place.Bottom), title, ref value);
    }

    /// <summary>The whole row is the switch, and it stands at its end.</summary>
    private bool SwitchIn(Box row, string title, ref bool value)
    {
        // var box = new Box(place.Right - Px(42), place.Y + ((place.Height - Px(22)) / 2), Px(42), Px(22));  // 261226-121615 CLA
        var box = new Box(row.Right - Px(42), row.Y + ((row.Height - Px(22)) / 2), Px(42), Px(22));  // 261226-121615 CLA
        var touch = Interact(Id(title), row);
        Describe(Id(title), UiRole.Switch, title, row, on: value);
        if (touch.Hover) Cursor = UiCursor.Hand;
        DrawSwitch(box, value, touch.Hover);
        if (touch.Focused) FocusRing(box, Px(11));
        if (!touch.Clicked) return false;
        value = !value;
        return Changed();
    }

    private void DrawSwitch(Box box, bool on, bool hover)
    {
        var radius = box.Height / 2f;
        var knob = box.Height - Px(6);
        if (on) List.Fill(box, UiTheme.Accent, radius);
        else
        {
            List.Fill(box, hover ? UiTheme.Hover : UiTheme.Input, radius);
            List.Stroke(box, UiTheme.InputBorder, Math.Max(1, Px(1)), radius);
        }
        var x = on ? box.Right - knob - Px(3) : box.X + Px(3);
        List.Fill(new Box(x, box.Y + Px(3), knob, knob), on ? UiTheme.OnAccent : UiTheme.Text, knob / 2f);
    }

    /// <summary>A switch without a row, for lists. The caller places it.</summary>
    public bool ToggleAt(Box box, string name, ref bool value)
    {
        var place = new Box(box.X, box.Y + ((box.Height - Px(22)) / 2), Px(42), Px(22));
        var touch = Interact(Id(name), place.Inset(-Px(4)));
        Describe(Id(name), UiRole.Switch, name, place, on: value);
        if (touch.Hover) Cursor = UiCursor.Hand;
        DrawSwitch(place, value, touch.Hover);
        if (touch.Focused) FocusRing(place, Px(11));
        if (!touch.Clicked) return false;
        value = !value;
        return Changed();
    }

    /// <summary>A bar for moving it roughly, and beside it a box in which he types the exact number.</summary>
    /// <param name="step">Of the bar and its keys. What is typed counts as it is.</param>
    public bool Slider(string title, ref float value, float min, float max, float step, string unit, string help = "") => Slider(title, ref value, min, max, step, unit, help, isWhole: false);

    private bool Slider(string title, ref float value, float min, float max, float step, string unit, string help, bool isWhole)
    {
        if (!Row(title, help, RowControl, out var place)) return false;
        var id = Id(title);
        var box = new Box(place.Right - Px(92), place.Y + ((place.Height - Px(30)) / 2), Px(92), Px(30));
        var track = new Box(place.X, place.Y + (place.Height / 2) - Px(2), box.X - place.X - Px(20), Px(4));
        var touch = Interact(id, new Box(track.X - Px(8), place.Y, track.Width + Px(16), place.Height), ownKeys: true);
        // An end that follows the value would run away from his hand: as long as he holds the ball, the bar stays as it was.
        if (touch.Started) _bar = (id, min, max);
        if (touch.Held && _bar.Id == id) (min, max) = (_bar.Min, _bar.Max);
        var next = value;
        var keys = !touch.Focused || _event.Kind != UiEventKind.Key || _event.Alt ? 0 : _event.Key switch { UiKey.Right or UiKey.Up => step, UiKey.Left or UiKey.Down => -step, UiKey.PageUp => step * 10, UiKey.PageDown => -step * 10, _ => 0 };
        if (touch.Held && track.Width > 0) next = min + ((_mouseX - track.X) / (float)track.Width * (max - min));
        if (touch.Held || keys != 0) next = Math.Clamp(MathF.Round((next + keys) / step) * step, min, max);
        var (decimals, most) = isWhole ? (0, 0) : (step >= 1 ? 0 : step >= 0.1f ? 1 : 2, 2);
        if (Asked(id, UiActionKind.Set)) next = Math.Clamp(MathF.Round(_asked.Number, most), min, max);
        // Usually as many as the step needs, and more only where he has typed more.
        var typed = next.ToString(MathF.Abs(next - MathF.Round(next, decimals)) < 0.004f ? "F" + decimals : "0.##", CultureInfo.InvariantCulture);
        if (Nodes is not null) Describe(new UiNode(id, 0, UiRole.Slider, title, place with { Width = box.X - place.X }) { Value = unit.Length > 0 ? $"{typed} {unit}" : typed, Number = (next, min, max, step), Focusable = true });
        if (TextBoxAt(box, $"{title}, exact", ref typed, most: 12, unit: unit) && NumberIn(typed, isWhole) is { } exact) next = Math.Clamp(MathF.Round(exact, most), min, max);
        var share = max > min ? Math.Clamp((next - min) / (max - min), 0, 1) : 0;
        var knob = Px(16);
        var at = track.X + (int)(share * track.Width);
        List.Fill(track, UiTheme.Border, Px(2));
        List.Fill(new Box(track.X, track.Y, at - track.X, track.Height), UiTheme.Accent, Px(2));
        var ball = new Box(at - (knob / 2), place.Y + ((place.Height - knob) / 2), knob, knob);
        List.Fill(ball, touch.Hover || touch.Held ? UiTheme.Strong : UiTheme.Text, knob / 2f);
        if (touch.Hover || touch.Held) Cursor = UiCursor.Hand;
        if (touch.Focused) FocusRing(ball, knob / 2f);
        if (next == value) return false;
        value = next;
        (SameStep, _dragReported) = (touch.Held && _dragReported, touch.Held);
        return Changed();
    }

    /// <summary>The bar that he holds, with the ends it had when he took it.</summary>
    private (int Id, float Min, float Max) _bar;

    /// <summary>A number as somebody types it: with a point or a comma, with its unit or without. Null = it is none.</summary>
    /// <param name="isWhole">It has no decimals, so the point in 7.300 only makes it easier to read.</param>
    internal static float? NumberIn(string text, bool isWhole)
    {
        var bare = text.Replace(" ", "", StringComparison.Ordinal).TrimStart('$').TrimEnd("%$/abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray()).Replace(',', '.');
        if (isWhole && bare.IndexOf('.') is > 0 and var at && bare.Length - at == 4) bare = bare.Remove(at, 1);
        return float.TryParse(bare, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && float.IsFinite(number) ? number : null;
    }

    public bool Slider(string title, ref int value, int min, int max, string unit = "", string help = "")
    {
        float number = value;
        if (!Slider(title, ref number, min, max, 1, unit, help, isWhole: true)) return false;
        value = (int)MathF.Round(number);
        return true;
    }

    /// <summary>A drop-down list.</summary>
    public bool Choice<T>(string title, ref T value, IReadOnlyList<(T Value, string Title)> choices, string help = "")
    {
        if (!Row(title, help, RowControl, out var place, Titles(choices))) return false;
        var box = new Box(place.X, place.Y + ((place.Height - Px(32)) / 2), place.Width, Px(32));
        return ChoiceAt(box, title, ref value, choices);
    }

    /// <param name="empty">What it says while nothing is chosen.</param>
    public bool ChoiceAt<T>(Box box, string name, ref T value, IReadOnlyList<(T Value, string Title)> choices, string empty = "Choose")
    {
        var id = Id(name);
        var current = -1;
        for (var i = 0; i < choices.Count; i++)
            if (EqualityComparer<T>.Default.Equals(choices[i].Value, value)) current = i;
        var touch = Interact(id, box, ownKeys: true);
        if (Nodes is not null) Describe(new UiNode(id, 0, UiRole.Choice, name, box) { Value = current >= 0 ? choices[current].Title : "", On = _popup == id, Focusable = true, Choices = [.. choices.Select(static choice => choice.Title)] });
        DrawInput(box, touch);
        if (touch.Hover) Cursor = UiCursor.Hand;
        List.Text(new Box(box.X + Px(10), box.Y, box.Width - Px(36), box.Height), current >= 0 ? choices[current].Title : empty, Body, current >= 0 ? UiTheme.Strong : UiTheme.Soft);
        var arrow = Px(16);
        List.Shape(new Box(box.Right - arrow - Px(8), box.Y + ((box.Height - arrow) / 2), arrow, arrow), Shapes.ChevronDown, UiTheme.Soft);
        var picked = _picked.Id == id ? _picked.Index : -1;
        if (picked >= 0) _picked = default;
        if (Asked(id, UiActionKind.Set))
        {
            for (var i = 0; i < choices.Count; i++)
                if (choices[i].Title == _asked.Text) picked = i;
        }
        else if (touch.Focused && _popup == 0 && _event is { Kind: UiEventKind.Key, Key: UiKey.Down or UiKey.Up })
            picked = Math.Clamp(current + (_event.Key == UiKey.Down ? 1 : -1), 0, choices.Count - 1);
        else if (touch.Clicked)
        {
            OpenPopup(id);
            _popupRow = Math.Max(0, current);
            _scroll[HashCode.Combine(17, "popup")] = Math.Max(0, current - 4) * Px(32);
        }
        if (_popup == id)
        {
            var titles = new string[choices.Count];
            for (var i = 0; i < titles.Length; i++) titles[i] = choices[i].Title;
            _popupDraw = () => DrawList(id, box, titles, current);
        }
        if (picked < 0 || picked == current) return false;
        value = choices[picked].Value;
        return Changed();
    }

    private (int Id, int Index) _picked;
    private int _popupRow;

    /// <summary>The ground of an open list: below its control, or above it when there is no room.</summary>
    private void Spread(Box owner, int width, int height)
    {
        var y = owner.Bottom + Px(4) + height <= List.Height ? owner.Bottom + Px(4) : Math.Max(Px(4), owner.Y - height - Px(4));
        _popupBox = new Box(Math.Min(owner.X, List.Width - width - Px(8)), y, width, height);
        List.Fill(_popupBox, UiTheme.Hover, Px(6));
        List.Stroke(_popupBox, UiTheme.InputBorder, Math.Max(1, Px(1)), Px(6));
    }

    private void DrawList(int id, Box owner, string[] titles, int current)
    {
        var row = Px(32);
        if (_event.Kind == UiEventKind.Key)
        {
            _popupRow = Math.Clamp(_popupRow + _event.Key switch { UiKey.Down => 1, UiKey.Up => -1, UiKey.PageDown => 9, UiKey.PageUp => -9, UiKey.Home => -titles.Length, UiKey.End => titles.Length, _ => 0 }, 0, titles.Length - 1);
            if (_event.Key is UiKey.Enter or UiKey.Space)
            {
                _picked = (id, _popupRow);
                ClosePopup();
            }
        }
        var most = Math.Max(1, Math.Min(titles.Length, 10));
        var width = owner.Width;
        // The tick before a line, the edge around all of them and the bar for scrolling.
        foreach (var title in titles) width = Math.Max(width, (int)MathF.Ceiling(Body.Measure(title)) + Px(26 + 4 + 8 + 12 + 2));
        Spread(owner, width, (most * row) + Px(8));
        using var scroll = Scroll("popup", _popupBox.Inset(Px(4)));
        for (var i = 0; i < titles.Length; i++)
        {
            var line = Take(row);
            var touch = Interact(HashCode.Combine(id, i), line, focusable: false);
            Describe(HashCode.Combine(id, i), UiRole.Entry, titles[i], line, on: i == current, focusable: false, parent: id);
            if (touch.Hover || i == _popupRow) List.Fill(line, UiTheme.Pressed, Px(4));
            if (i == _popupRow && _event.Kind == UiEventKind.Key) _reveal = (0, line);
            if (i == current) List.Shape(new Box(line.X + Px(6), line.Y + Px(9), Px(14), Px(14)), Shapes.Check, UiTheme.Accent);
            List.Text(new Box(line.X + Px(26), line.Y, line.Width - Px(30), line.Height), titles[i], Body, UiTheme.Strong);
            if (!touch.Clicked) continue;
            _picked = (id, i);
            ClosePopup();
        }
    }

    /// <summary>Two to four choices side by side, all visible.</summary>
    public bool Segments<T>(string title, ref T value, IReadOnlyList<(T Value, string Title)> choices, string help = "")
    {
        if (!Row(title, help, Math.Max(RowControl, choices.Count * 100), out var place, Titles(choices))) return false;
        var box = new Box(place.X, place.Y + ((place.Height - Px(32)) / 2), place.Width, Px(32));
        List.Fill(box, UiTheme.Input, Px(6));
        List.Stroke(box, UiTheme.InputBorder, Math.Max(1, Px(1)), Px(6));
        var changed = false;
        using var stop = OneStop(title, follows: true);
        for (var i = 0; i < choices.Count; i++)
        {
            var left = box.X + (box.Width * i / choices.Count);
            var part = new Box(left, box.Y, box.X + (box.Width * (i + 1) / choices.Count) - left, box.Height).Inset(Px(3));
            var on = EqualityComparer<T>.Default.Equals(choices[i].Value, value);
            var touch = Interact(HashCode.Combine(Id(title), i), part, chosen: on);
            Describe(HashCode.Combine(Id(title), i), UiRole.Radio, choices[i].Title, part, on: on);
            if (on) List.Fill(part, UiTheme.Accent, Px(4));
            else if (touch.Hover) List.Fill(part, UiTheme.Hover, Px(4));
            if (touch.Hover) Cursor = UiCursor.Hand;
            if (touch.Focused) FocusRing(part, Px(4));
            List.Text(part, choices[i].Title, on ? BodyBold : Body, on ? UiTheme.OnAccent : UiTheme.Text, TextAlign.Center);
            if (!touch.Clicked || on) continue;
            value = choices[i].Value;
            changed = Changed();
        }
        return changed;
    }

    public bool Button(string text, ButtonLook look = ButtonLook.Normal, int icon = -1, bool enabled = true)
    {
        if (!Matches(text)) return false;
        var line = Take(Px(40));
        return ButtonAt(new Box(line.X, line.Y + Px(3), ButtonWidth(text, icon), Px(34)), text, look, icon, enabled);
    }

    /// <summary>Several buttons side by side, in a second line where there is no room; returns the number of the one that was pressed, or -1.</summary>
    public int Buttons(params ReadOnlySpan<(string Text, ButtonLook Look)> buttons)
    {
        if (Filter.Length > 0) return -1;
        var line = Take(Px(40));
        var x = line.X;
        var pressed = -1;
        for (var i = 0; i < buttons.Length; i++)
        {
            var width = ButtonWidth(buttons[i].Text, -1);
            if (x > line.X && x + width > line.Right) (line, x) = (Take(Px(40)), line.X);
            if (ButtonAt(new Box(x, line.Y + Px(3), width, Px(34)), buttons[i].Text, buttons[i].Look)) pressed = i;
            x += width + Px(8);
        }
        return pressed;
    }

    public int ButtonWidth(string text, int icon) => (int)MathF.Ceiling(BodyBold.Measure(text)) + Px(28) + (icon >= 0 ? Px(24) : 0);

    public bool ButtonAt(Box box, string text, ButtonLook look = ButtonLook.Normal, int icon = -1, bool enabled = true)
    {
        var touch = enabled ? Interact(Id(text), box) : default;
        Describe(Id(text), UiRole.Button, text, box, enabled: enabled);
        if (touch.Hover) Cursor = UiCursor.Hand;
        var ink = look switch { ButtonLook.Primary => UiTheme.OnAccent, ButtonLook.Danger => Rgba.White, _ => UiTheme.Strong };
        var fill = look switch
        {
            ButtonLook.Primary => touch.Hover ? UiTheme.Accent.Mix(Rgba.White, 0.18f) : UiTheme.Accent,
            ButtonLook.Danger => touch.Hover ? UiTheme.BadFill.Mix(Rgba.White, 0.12f) : UiTheme.BadFill,
            ButtonLook.Quiet => touch.Hover ? UiTheme.Hover : Rgba.Transparent,
            _ => touch.Held ? UiTheme.Pressed : touch.Hover ? UiTheme.Pressed : UiTheme.Hover,
        };
        if (!enabled) (ink, fill) = (UiTheme.Off, look == ButtonLook.Quiet ? Rgba.Transparent : UiTheme.Hover);
        List.Fill(box, fill, Px(6));
        if (look == ButtonLook.Normal) List.Stroke(box, enabled ? UiTheme.InputBorder.Mix(UiTheme.Card, 0.45f) : UiTheme.Border, Math.Max(1, Px(1)), Px(6));
        if (touch.Focused) FocusRing(box, Px(6));
        var inner = box;
        if (icon >= 0)
        {
            var size = Px(18);
            var textWidth = (int)BodyBold.Measure(text);
            var x = box.X + ((box.Width - textWidth - size - Px(6)) / 2);
            List.Shape(new Box(x, box.Y + ((box.Height - size) / 2), size, size), icon, ink);
            inner = new Box(x + size + Px(6), box.Y, textWidth + 2, box.Height);
        }
        List.Text(inner, text, BodyBold, ink, icon >= 0 ? TextAlign.Left : TextAlign.Center);
        Again |= touch.Clicked;
        return touch.Clicked;
    }

    /// <summary>A small square button with only a picture. The name is needed for the keyboard and for tests.</summary>
    public bool IconAt(Box box, string name, int icon, Rgba? color = null, bool enabled = true)
    {
        var touch = enabled ? Interact(Id(name), box) : default;
        Describe(Id(name), UiRole.Button, name, box, enabled: enabled);
        if (touch.Hover)
        {
            Cursor = UiCursor.Hand;
            List.Fill(box, UiTheme.Pressed, Px(4));
        }
        if (touch.Focused) FocusRing(box, Px(4));
        List.Shape(box.Inset((box.Width - Px(18)) / 2, (box.Height - Px(18)) / 2), icon, enabled ? color ?? UiTheme.Text : UiTheme.Off);
        Again |= touch.Clicked;
        return touch.Clicked;
    }

    public void DrawInput(Box box, in Touch touch)
    {
        // While somebody types, a Windows field in the plain colour lies on top.
        List.Fill(box, touch.Hover && !touch.Focused ? UiTheme.Hover : UiTheme.Input, Px(6));
        List.Stroke(box, touch.Focused ? UiTheme.Accent : UiTheme.InputBorder, Math.Max(1, Px(touch.Focused ? 2 : 1)), Px(6));
    }

    /// <summary>A name with a value that cannot be changed here.</summary>
    public void Value(string title, string value, Rgba? color = null, string help = "")
    {
        if (!Row(title, help, (int)MathF.Ceiling((Body.Measure(value) + 1) / Scale), out var place)) return;
        List.Text(place, value, Body, color ?? UiTheme.Text, TextAlign.Right);
        DescribeText(title, place, value);
    }

    /// <summary>A share of something, for example memory of its limit.</summary>
    public void Meter(string title, float share, string text, Rgba color)
    {
        if (!Row(title, "", RowControl, out var place)) return;
        var textWidth = Px(110);
        var bar = new Box(place.X, place.Y + (place.Height / 2) - Px(3), place.Width - textWidth - Px(10), Px(6));
        List.Fill(bar, UiTheme.Border, Px(3));
        List.Fill(new Box(bar.X, bar.Y, (int)(bar.Width * Math.Clamp(share, 0, 1)), bar.Height), color, Px(3));
        List.Text(new Box(place.Right - textWidth, place.Y, textWidth, place.Height), text, Body, UiTheme.Text, TextAlign.Right);
        if (Nodes is not null) Describe(new UiNode(Id(title), 0, UiRole.Meter, title, place) { Value = text, Number = (share * 100, 0, 100, 1) });
    }

    /// <summary>A short state in colour with a dot, right-aligned in the box. Returns its width.</summary>
    public int Pill(Box box, string text, Rgba color)
    {
        var width = (int)MathF.Ceiling(Small.Measure(text)) + Px(30);
        var pill = new Box(box.Right - width, box.Y + ((box.Height - Px(24)) / 2), width, Px(24));
        List.Fill(pill, color.WithAlpha(0.16f), Px(12));
        List.Fill(new Box(pill.X + Px(9), pill.Y + Px(9), Px(6), Px(6)), color, Px(3));
        List.Text(new Box(pill.X + Px(20), pill.Y, pill.Width - Px(26), pill.Height), text, Small, color.Mix(Rgba.White, 0.25f));
        DescribeText(text, pill);
        return width;
    }

    /// <summary>A hint that needs attention: what it means and what to do.</summary>
    public void Notice(string text, Rgba color, int icon)
    {
        if (Filter.Length > 0) return;
        var lines = CountLines(text, Body, Width - Px(52));
        var box = Take((lines * Px(21)) + Px(20));
        List.Fill(box, color.WithAlpha(0.12f), Px(6));
        List.Fill(new Box(box.X, box.Y, Px(3), box.Height), color, Px(1.5f));
        List.Shape(new Box(box.X + Px(14), box.Y + Px(11), Px(20), Px(20)), icon, color);
        Lines(new Box(box.X + Px(44), box.Y + Px(10), box.Width - Px(52), lines * Px(21)), text, Body, UiTheme.Strong, Px(21));
        DescribeText(text, box);
        Space(8);
    }

    public void Divider()
    {
        if (Filter.Length > 0) return;
        var line = Take(Px(13));
        List.Fill(new Box(line.X, line.Y + Px(6), line.Width, Math.Max(1, Px(1))), UiTheme.Border);
    }
}
