using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

/// <summary>What the pointer and keyboard do with one control right now.</summary>
public readonly record struct Touch(bool Hover, bool Held, bool Clicked, bool Focused, bool Started);

/// <summary>
/// The settings screens are written as plain functions: every control is one call that draws itself and reports whether
/// it was changed. The whole page runs again after every event; the display list finds out what really changed on screen.
/// That keeps pages short, and it lets the search run the same functions with a filter and show working controls as its
/// results. Belongs to the window's thread.
/// </summary>
public sealed partial class Ui
{
    private readonly FontSet _fonts;
    private readonly List<(int Id, Box Box)> _focusOrder = [];
    private readonly Stack<Region> _regions = new();
    private readonly Dictionary<int, float> _scroll = [];
    private Region _region = new();
    private UiEvent _event;
    private int _mouseX = -1, _mouseY = -1, _scope, _active, _focus, _lastBox;
    private int _popup, _popupAsked;
    private Box _popupBox;
    private Action? _popupDraw;
    private bool _inPopup, _inToast, _focusMoved, _keyboard;
    private Box _toastBox;

    public Ui(FontSet fonts, IUiHost host, float scale)
    {
        _fonts = fonts;
        Host = host;
        SetScale(scale);
    }

    public IUiHost Host { get; }
    public DisplayList List { get; private set; } = new();
    public float Scale { get; private set; }
    public SizedFont Small { get; private set; } = null!;
    public SizedFont Body { get; private set; } = null!;
    public SizedFont BodyBold { get; private set; } = null!;
    public SizedFont Heading { get; private set; } = null!;
    public SizedFont Title { get; private set; } = null!;
    public UiCursor Cursor { get; set; }
    /// <summary>A control changed something, so the page should run once more to show it.</summary>
    public bool Again { get; private set; }
    /// <summary>When set, only rows that mention these words appear. Cards without any stay away.</summary>
    public string Filter { get; set; } = "";
    /// <summary>Name of the page that is drawn now; search results show it and can be found by it.</summary>
    public string Path { get; set; } = "";
    /// <summary>Free width of the present column.</summary>
    public int Width => _region.Box.Width;
    /// <summary>Clock time at which the page wants to be drawn again by itself, or infinity.</summary>
    public double WakeAt { get; private set; } = double.PositiveInfinity;

    public void SetScale(float scale)
    {
        Scale = scale;
        Small = _fonts.Get(BuiltInFonts.Family, 500, Px(13));
        Body = _fonts.Get(BuiltInFonts.Family, 500, Px(15));
        BodyBold = _fonts.Get(BuiltInFonts.Family, 600, Px(15));
        Heading = _fonts.Get(BuiltInFonts.Family, 600, Px(18));
        Title = _fonts.Get(BuiltInFonts.Family, 600, Px(26));
    }

    /// <summary>Design pixels to screen pixels.</summary>
    public int Px(float value) => (int)MathF.Round(value * Scale);

    public void Begin(DisplayList list, int width, int height, in UiEvent happened)
    {
        List = list;
        list.Begin(width, height, UiTheme.Window);
        _event = happened;
        if (happened.Kind is UiEventKind.Move or UiEventKind.Down or UiEventKind.Up or UiEventKind.DoubleClick or UiEventKind.Wheel) (_mouseX, _mouseY) = (happened.X, happened.Y);
        if (happened.Kind == UiEventKind.Leave) _mouseX = _mouseY = -1;
        if (happened.Kind is UiEventKind.Key or UiEventKind.Down) _keyboard = happened.Kind == UiEventKind.Key;
        if (happened.Kind is UiEventKind.Down or UiEventKind.DoubleClick or UiEventKind.Key) (_dragReported, Doubled) = (false, happened.Kind == UiEventKind.DoubleClick);
        SameStep = false;
        if (happened.Kind is UiEventKind.Down or UiEventKind.DoubleClick && _popup != 0 && !_popupBox.Contains(_mouseX, _mouseY))
        {
            ClosePopup();
            _event = default;
        }
        if (happened.Kind == UiEventKind.Key && happened.Key == UiKey.Escape && _popup != 0)
        {
            ClosePopup();
            _event = default;
        }
        if (_asked.Kind == UiActionKind.Close && _popup != 0) ClosePopup();
        Cursor = UiCursor.Arrow;
        Again = false;
        WakeAt = double.PositiveInfinity;
        _focusOrder.Clear();
        _regions.Clear();
        _groups.Clear();
        _described.Clear();
        Nodes?.Clear();
        ShowsSecret = false;
        _editPlace = default;
        _region = new Region { Box = new Box(0, 0, width, height) };
        _scope = 17;
        _popupDraw = null;
        _focusMoved = false;
    }

    public void End()
    {
        if (_popupDraw is { } draw)
        {
            List.Clip = new Box(0, 0, List.Width, List.Height);
            _inPopup = true;
            draw();
            _inPopup = false;
        }
        DrawToast();
        if (_event.Kind == UiEventKind.Key && _event.Key == UiKey.Tab) MoveFocus(_event.Shift ? -1 : 1);
        if (_event.Kind == UiEventKind.Down && !_focusMoved) _focus = 0;
        if (_event.Kind is UiEventKind.Up) _active = 0;
        // The box went away while somebody was writing in it, for example with the column it belongs to.
        if (_editPlace.IsEmpty) _editId = 0;
        _asked = default;
        if (_popupAsked != 0)
        {
            _popup = _popupAsked;
            _popupAsked = 0;
            Again = true;
        }
    }

    /// <summary>Tells the page that something changed. Returns true so controls can end with "return Changed();".</summary>
    public bool Changed()
    {
        Again = true;
        return true;
    }

    private bool _dragReported;

    /// <summary>True when the running drag, or the text that is being typed, has already reported a change: join this one with the last undo step.</summary>
    public bool SameStep { get; private set; }

    /// <summary>This press followed another one at the same place at once. It was meant for what stood there before: do nothing with it that cannot be taken back.</summary>
    public bool Doubled { get; private set; }

    /// <summary>The mouse button is up, and this window may not have heard of it: another one was in front at that moment.</summary>
    public void LetGo() => _active = 0;

    public void WakeIn(double seconds) => WakeAt = Math.Min(WakeAt, Host.Clock + seconds);

    // ---- identity and touch ----

    public int Id(string label) => HashCode.Combine(_scope, label);

    /// <summary>Controls inside get their own names, so two cards may both have a "Width".</summary>
    public Scoped Scope(string name)
    {
        var before = _scope;
        _scope = HashCode.Combine(_scope, name);
        return new Scoped(this, before);
    }

    public Touch Interact(int id, Box box, bool focusable = true)
    {
        var visible = box.Intersect(List.Clip);
        var covered = _popup != 0 && !_inPopup;
        var hover = !covered && (_inToast || !_toastBox.Contains(_mouseX, _mouseY)) && visible.Contains(_mouseX, _mouseY) && (_active == 0 || _active == id);
        var started = false;
        var clicked = false;
        if (focusable) _focusOrder.Add((id, box));
        if (hover)
        {
            if (_event.Kind is UiEventKind.Down or UiEventKind.DoubleClick)
            {
                _active = id;
                started = true;
                if (focusable) Focus(id);
            }
            clicked = _event.Kind == UiEventKind.Up && _active == id;
        }
        if (!covered && (Asked(id, UiActionKind.Press) || Asked(id, UiActionKind.Focus)))
        {
            clicked = _asked.Kind == UiActionKind.Press;
            if (focusable) Focus(id);
            _reveal = box;
        }
        var focused = _focus == id && !covered;
        if (focused && _event.Kind == UiEventKind.Key && _event.Key is UiKey.Enter or UiKey.Space && _event.Kind == UiEventKind.Key && focused) clicked = true;
        return new Touch(hover, _active == id, clicked, focused, started);
    }

    public void Focus(int id)
    {
        _focus = id;
        _focusMoved = true;
    }

    private void MoveFocus(int step)
    {
        if (_focusOrder.Count == 0) return;
        // After Enter in a text box, Tab goes on from there and not from the top.
        var at = _focusOrder.FindIndex(entry => entry.Id == (_focus != 0 ? _focus : _lastBox));
        at = at < 0 ? (step > 0 ? 0 : _focusOrder.Count - 1) : (at + step + _focusOrder.Count) % _focusOrder.Count;
        _focus = _focusOrder[at].Id;
        _focusMoved = true;
        _reveal = _focusOrder[at].Box;
        Again = true;
    }

    /// <summary>Shows where the keyboard is. Whoever uses the mouse knows it already and does not see it.</summary>
    public void FocusRing(Box box, float radius)
    {
        if (!_keyboard) return;
        var gap = Px(2);
        List.Stroke(box.Inset(-gap), UiTheme.Strong, Px(1.5f), radius + gap);
    }

    // ---- layout ----

    private struct Region
    {
        public Box Box;
        public int Y;
        public int Card;
        public string Title;
        public bool Any;
    }

    /// <summary>The next piece of the present column, over its full width.</summary>
    public Box Take(int height)
    {
        var box = new Box(_region.Box.X, _region.Box.Y + _region.Y, _region.Box.Width, height);
        _region.Y += height;
        _region.Any = true;
        return box;
    }

    public void Space(float size = 12)
    {
        if (Filter.Length == 0) _region.Y += Px(size);
    }

    /// <summary>Everything until dispose is placed inside this box.</summary>
    public Scoped Column(Box box)
    {
        _regions.Push(_region);
        _region = new Region { Box = box };
        return new Scoped(this, _scope, ScopeKind.Column);
    }

    /// <summary>Columns side by side. Widths are shares; call it like: var c = ui.Split(1, 2); using (c.Next()) { ... } using (c.Next()) { ... } c.Done();</summary>
    public Splitter Split(params ReadOnlySpan<float> shares)
    {
        var sum = 0f;
        foreach (var share in shares) sum += share;
        var gap = Px(16);
        var free = _region.Box.Width - (gap * (shares.Length - 1));
        var widths = new int[shares.Length];
        for (var i = 0; i < shares.Length; i++) widths[i] = (int)(free * shares[i] / sum);
        return new Splitter(this, widths, gap);
    }

    /// <summary>A titled group of rows on its own surface.</summary>
    public Scoped Card(string title = "", string help = "")
    {
        var scope = HashCode.Combine(_scope, title);
        _regions.Push(_region);
        var pad = Px(16);
        var start = _region.Box.Y + _region.Y;
        _region = new Region { Box = new Box(_region.Box.X + pad, start + pad, _region.Box.Width - (2 * pad), int.MaxValue / 4), Card = List.FillLater() + 1, Title = title };
        if (Filter.Length > 0) _region.Y += Px(20);
        var before = _scope;
        _scope = scope;
        if (title.Length > 0 && Filter.Length == 0)
        {
            List.Text(Take(Px(24)), title, Heading, UiTheme.Strong);
            if (help.Length > 0) Paragraph(help, UiTheme.Soft, Small);
            _region.Y += Px(6);
            _region.Any = false;
        }
        _cardTitle = $"{Path} {title}";
        BeginGroup(Filter.Length > 0 ? _cardTitle : title);
        return new Scoped(this, before, ScopeKind.Card);
    }

    private string _cardTitle = "";
    private Box _reveal;

    /// <summary>How far the page is scrolled down.</summary>
    public float ScrollOffset { get; private set; }

    /// <summary>Set it while drawing to go somewhere else on the page, for example to the top when the page shows something new.</summary>
    public float? ScrollTo { get; set; }

    /// <summary>A part of the page with its own scroll position. Everything until dispose scrolls.</summary>
    /// <param name="widest">In a wider view the content stands in the middle: the eye loses a line that runs across a large monitor. 0 = no limit.</param>
    public Scoped Scroll(string name, Box view, int widest = 0)
    {
        var id = Id(name);
        _scroll.TryGetValue(id, out var offset);
        ScrollOffset = offset;
        _regions.Push(_region);
        var room = view.Width - Px(12);
        var width = widest > 0 ? Math.Min(room, widest) : room;
        _region = new Region { Box = new Box(view.X + ((room - width) / 2), view.Y - (int)offset, width, int.MaxValue / 4) };
        var clip = List.Clip;
        List.Clip = clip.Intersect(view);
        return new Scoped(this, _scope, ScopeKind.Scroll) { View = view, Clip = clip, ScrollId = id };
    }

    private void EndScroll(in Scoped scoped)
    {
        var view = scoped.View;
        var content = _region.Y > view.Height ? _region.Y + Px(24) : _region.Y;
        var offset = _scroll.GetValueOrDefault(scoped.ScrollId);
        var most = Math.Max(0, content - view.Height);
        var over = view.Contains(_mouseX, _mouseY) && (_popup == 0 || _inPopup);
        if (over && _event.Kind == UiEventKind.Wheel && most > 0)
        {
            offset -= _event.Wheel / 120f * Px(64);
            _event = default;
        }
        if (_event.Kind == UiEventKind.Key && _popup == 0 && _focus == 0)
            offset += _event.Key switch { UiKey.PageDown => view.Height * 0.9f, UiKey.PageUp => -view.Height * 0.9f, UiKey.Home => -most, UiKey.End => most, _ => 0 };
        if (!_reveal.IsEmpty && _reveal.X < view.Right && view.X < _reveal.Right)
        {
            if (_reveal.Y < view.Y) offset -= view.Y - _reveal.Y + Px(16);
            else if (_reveal.Bottom > view.Bottom) offset += _reveal.Bottom - view.Bottom + Px(16);
            _reveal = default;
        }
        if (ScrollTo is { } wish) (offset, ScrollTo) = (wish, null);
        if (most > 0)
        {
            var track = new Box(view.Right - Px(8), view.Y + Px(2), Px(6), view.Height - Px(4));
            var size = Math.Max(Px(32), (int)((long)track.Height * view.Height / content));
            var at = track.Y + (int)((track.Height - size) * Math.Clamp(offset / most, 0, 1));
            var thumb = new Box(track.X, at, track.Width, size);
            var touch = Interact(HashCode.Combine(scoped.ScrollId, 1), new Box(track.X - Px(4), track.Y, track.Width + Px(8), track.Height), focusable: false);
            if (touch.Held) offset = (_mouseY - track.Y - (size / 2)) / (float)Math.Max(1, track.Height - size) * most;
            List.Fill(thumb, touch.Hover || touch.Held ? UiTheme.Soft : UiTheme.Border, Px(3));
        }
        offset = Math.Clamp(offset, 0, most);
        if (MathF.Abs(offset - _scroll.GetValueOrDefault(scoped.ScrollId)) >= 0.5f) Again = true;
        _scroll[scoped.ScrollId] = offset;
        List.Clip = scoped.Clip;
        _region = _regions.Pop();
    }

    private void EndCard()
    {
        var pad = Px(16);
        var card = _region.Card - 1;
        var any = _region.Any || Filter.Length == 0;
        var top = _region.Box.Y - pad;
        var height = _region.Y + pad + Px(10);
        var x = _region.Box.X - pad;
        var width = _region.Box.Width + (2 * pad);
        var title = _region.Title;
        _region = _regions.Pop();
        EndGroup(new Box(x, top, width, height));
        if (!any) return;
        List.Complete(card, new Box(x, top, width, height), UiTheme.Card, Px(6));
        if (Filter.Length > 0) List.Text(new Box(x + pad, top + Px(12), width - (2 * pad), Px(20)), title.Length > 0 ? $"{Path} > {title}" : Path, Small, UiTheme.Accent);
        _region.Y += height + Px(12);
        _region.Any = true;
    }

    internal enum ScopeKind : byte { Name, Column, Card, Scroll }

    /// <summary>Ends a scope, column, card or scroll area.</summary>
    public struct Scoped : IDisposable
    {
        private readonly Ui _ui;
        private readonly int _before;
        private readonly ScopeKind _kind;
        internal Box View, Clip;
        internal int ScrollId;

        internal Scoped(Ui ui, int before, ScopeKind kind = ScopeKind.Name) => (_ui, _before, _kind, View, Clip, ScrollId) = (ui, before, kind, default, default, 0);

        public readonly void Dispose()
        {
            switch (_kind)
            {
                case ScopeKind.Column: _ui._region = _ui._regions.Pop(); break;
                case ScopeKind.Card: _ui.EndCard(); break;
                case ScopeKind.Scroll: _ui.EndScroll(this); break;
            }
            _ui._scope = _before;
        }
    }

    public sealed class Splitter(Ui ui, int[] widths, int gap)
    {
        private readonly int _x = ui._region.Box.X, _y = ui._region.Box.Y + ui._region.Y;
        private int _index, _offset, _deepest;

        public Part Next()
        {
            var box = new Box(_x + _offset, _y, widths[_index], int.MaxValue / 4);
            _offset += widths[_index++] + gap;
            ui._regions.Push(ui._region);
            ui._region = new Region { Box = box };
            return new Part(this);
        }

        /// <summary>Continues below the deepest column.</summary>
        public void Done()
        {
            ui._region.Y += _deepest;
            ui._region.Any |= _deepest > 0;
        }

        public readonly struct Part(Splitter owner) : IDisposable
        {
            public void Dispose() => owner.EndPart();
        }

        private void EndPart()
        {
            _deepest = Math.Max(_deepest, ui._region.Y);
            ui._region = ui._regions.Pop();
        }
    }

    // ---- pop-ups ----

    private void OpenPopup(int id)
    {
        _popupAsked = id;
        _popupBox = default;
    }

    private void ClosePopup()
    {
        _popup = 0;
        Again = true;
    }

    // ---- short messages ----

    private string _toast = "", _toastButton = "";
    private double _toastUntil;
    private Action? _toastAction;

    /// <summary>What the message at the bottom says now, empty when there is none.</summary>
    public string Message => _toast;

    /// <summary>A short message at the bottom, with one optional button such as "Undo".</summary>
    public void Toast(string text, string button = "", Action? action = null)
    {
        (_toast, _toastButton, _toastAction, _toastUntil) = (text, button, action, Host.Clock + 6);
        Again = true;
    }

    private void DrawToast()
    {
        _toastBox = default;
        if (Host.Clock > _toastUntil) _toast = "";
        if (_toast.Length == 0) return;
        WakeIn(_toastUntil - Host.Clock + 0.05);
        var pad = Px(16);
        var textWidth = (int)MathF.Ceiling(Body.Measure(_toast));
        var buttonWidth = _toastButton.Length == 0 ? 0 : (int)MathF.Ceiling(BodyBold.Measure(_toastButton)) + pad;
        var width = textWidth + buttonWidth + (2 * pad);
        var box = new Box((List.Width - width) / 2, List.Height - Px(72), width, Px(44));
        if (box.Overlaps(_editPlace)) box = box with { Y = Px(12) };
        _toastBox = box;
        DescribeText(_toast, box);
        List.Fill(box, UiTheme.Strong, Px(6));
        List.Text(new Box(box.X + pad, box.Y, textWidth + 1, box.Height), _toast, Body, UiTheme.OnAccent);
        if (buttonWidth == 0) return;
        var button = new Box(box.Right - buttonWidth - (pad / 2), box.Y, buttonWidth, box.Height);
        List.Text(button, _toastButton, BodyBold, Rgba.Rgb(0x0B7A69), TextAlign.Center);
        Describe(Id("toast"), UiRole.Button, _toastButton, button);
        _inToast = true;
        var clicked = Interact(Id("toast"), button).Clicked;
        _inToast = false;
        if (!clicked) return;
        (_toast, _toastBox) = ("", default);
        Again = true;
        // Last, because it may have something to say itself.
        _toastAction?.Invoke();
    }
}
