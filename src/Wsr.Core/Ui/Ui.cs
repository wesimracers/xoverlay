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
    private readonly List<Stop> _stops = [];
    /// <summary>By group: the one in it that had the keyboard last.</summary>
    private readonly Dictionary<int, int> _lastIn = [];
    private readonly Stack<Region> _regions = new();
    private readonly Dictionary<int, float> _scroll = [];
    private Region _region = new();
    private UiEvent _event;
    /// <summary>The scope in which nobody has begun one.</summary>
    private const int Outside = 17;
    private int _mouseX = -1, _mouseY = -1, _scope, _active, _focus, _lastBox;
    /// <summary>The place of the focus among all stops, for when its control goes away. -1 = the page shows something new, so its first one comes next.</summary>
    private int _focusAt;
    /// <summary>The first stop of the page itself, behind the menu.</summary>
    private int _pageAt;
    private (int Id, bool Follows) _group;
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
        // The mouse, the wheel or the next key: from here on the page goes where they say.
        if (happened.Kind != UiEventKind.None) _stays = default;
        KeyTaken = _popup != 0;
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
        if (_popup != 0 && (_asked.Kind == UiActionKind.Close || happened is { Kind: UiEventKind.Key, Key: UiKey.Tab })) ClosePopup();
        Cursor = UiCursor.Arrow;
        Again = false;
        WakeAt = double.PositiveInfinity;
        _stops.Clear();
        (_pageAt, _group) = (-1, default);
        _regions.Clear();
        _groups.Clear();
        _described.Clear();
        Nodes?.Clear();
        ShowsSecret = false;
        _editPlace = default;
        _region = new Region { Box = new Box(0, 0, width, height) };
        // _scope = 17;  // 261226-174142 CLA
        _scope = Outside;  // 261226-174142 CLA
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
        (_asked, _reveal) = (default, default);
        if (_event.Kind == UiEventKind.Key && _popup == 0)
        {
            if (_event.Key == UiKey.Tab) MoveFocus(_event.Shift ? -1 : 1);
            else if (!_event.Alt && !_event.Ctrl) MoveInside(_event.Key);
        }
        if (_event.Kind == UiEventKind.Down && !_focusMoved) (_focus, _focusAt) = (0, 0);
        if (_event.Kind is UiEventKind.Up) _active = 0;
        // The box went away while somebody was writing in it, for example with the column it belongs to.
        if (_editPlace.IsEmpty) _editId = 0;
        if (_popupAsked != 0)
        {
            _popup = _popupAsked;
            _popupAsked = 0;
            Again = true;
        }
        var at = _focus == 0 ? -1 : _stops.FindIndex(stop => stop.Id == _focus);
        if (at >= 0) (_focusAt, _lastIn[_stops[at].Group]) = (at, _focus);
        else if (!Again) _focus = 0;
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

    /// <param name="chosen">Among several of a kind Tab comes to this one, see <see cref="OneStop"/>.</param>
    /// <param name="ownKeys">It needs the arrow keys itself, so also in a list it stands for itself.</param>
    public Touch Interact(int id, Box box, bool focusable = true, bool chosen = false, bool ownKeys = false)
    {
        var visible = box.Intersect(List.Clip);
        var covered = _popup != 0 && !_inPopup;
        var hover = !covered && (_inToast || !_toastBox.Contains(_mouseX, _mouseY)) && visible.Contains(_mouseX, _mouseY) && (_active == 0 || _active == id);
        var started = false;
        var clicked = false;
        if (focusable) _stops.Add(ownKeys ? new Stop(id, box, OwnKeys: true) : new Stop(id, box, _group.Id, _group.Follows, chosen));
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
            _reveal = (id, box);
        }
        var focused = _focus == id && !covered;
        if (focused && _stays.Id == id && _stays.Box != box) (_reveal, _stays.Box) = ((id, box), box);
        if (focused && _event is { Kind: UiEventKind.Key, Key: UiKey.Enter or UiKey.Space }) clicked = true;
        return new Touch(hover, _active == id, clicked, focused, started);
    }

    /// <summary>The mouse holds this button down.</summary>
    public bool IsHeld(string name) => _active == Id(name) && _event.Kind != UiEventKind.Up;

    public void Focus(int id)
    {
        _focus = id;
        _focusMoved = true;
    }

    /// <summary>
    /// Everything until dispose is of one kind, like the lines of a list: one stop for the Tab key, and the arrow keys go from
    /// one to the next, as everywhere in Windows. Without it somebody who uses only the keyboard walks through every line.
    /// </summary>
    /// <param name="follows">The arrow keys choose at once, without Enter: for pages and for two or three answers.</param>
    public Scoped OneStop(string name, bool follows = false)
    {
        _group = (Id(name), follows);
        return new Scoped(this, _scope, ScopeKind.Stop);
    }

    /// <summary>The page shows something else from now on: Tab begins at its top.</summary>
    public void StartOver() => (_focus, _focusAt) = (0, -1);

    /// <summary>A place where the keyboard can be.</summary>
    /// <param name="Group">Those with the same number are one stop for Tab, 0 = alone.</param>
    private readonly record struct Stop(int Id, Box Box, int Group = 0, bool Follows = false, bool Chosen = false, bool OwnKeys = false);

    private void MoveFocus(int step)
    {
        if (_stops.Count == 0) return;
        // After Enter in a text box, Tab goes on from there and not from the top. Is the control gone, then with what stands in its place.
        var from = _stops.FindIndex(stop => stop.Id == (_focus != 0 ? _focus : _lastBox));
        var group = from < 0 ? 0 : _stops[from].Group;
        var at = from >= 0 ? from : Math.Min(_focusAt < 0 ? Math.Max(0, _pageAt) : _focusAt, _stops.Count) - (step > 0 ? 1 : 0);
        for (var tries = 0; tries < _stops.Count; tries++)
        {
            at = (at + step + _stops.Count) % _stops.Count;
            if (group == 0 || _stops[at].Group != group) break;
        }
        Arrive(_stops[EntryOf(at, from)]);
    }

    /// <summary>Tab comes back to where the keyboard was in a list, else to what is chosen in it.</summary>
    private int EntryOf(int at, int from)
    {
        var (group, follows) = (_stops[at].Group, _stops[at].Follows);
        if (group == 0) return at;
        // From a text box between the lines it goes on with the next line.
        if (from >= 0 && _stops.FindIndex(stop => stop.Group == group) < from && _stops.FindLastIndex(stop => stop.Group == group) > from) return at;
        var last = follows ? -1 : _stops.FindIndex(stop => stop.Group == group && stop.Id == _lastIn.GetValueOrDefault(group));
        if (last < 0) last = _stops.FindIndex(stop => stop.Group == group && stop.Chosen);
        return last >= 0 ? last : _stops.FindIndex(stop => stop.Group == group);
    }

    /// <summary>The arrow keys within a list. Left and right follow the order, up and down the eye.</summary>
    private void MoveInside(UiKey key)
    {
        var at = _focus == 0 ? -1 : _stops.FindIndex(stop => stop.Id == _focus);
        if (at < 0 || _stops[at].Group == 0) return;
        var group = _stops[at].Group;
        var to = key switch
        {
            UiKey.Left => _stops.FindLastIndex(at, at + 1, stop => stop.Group == group && stop.Id != _focus),
            UiKey.Right => _stops.FindIndex(at, stop => stop.Group == group && stop.Id != _focus),
            UiKey.Home => _stops.FindIndex(stop => stop.Group == group),
            UiKey.End => _stops.FindLastIndex(stop => stop.Group == group),
            UiKey.Up or UiKey.Down or UiKey.PageUp or UiKey.PageDown => Beside(at, key is UiKey.Down or UiKey.PageDown ? 1 : -1, key is UiKey.PageUp or UiKey.PageDown ? 10 : 1),
            _ => -1,
        };
        if (to < 0 || to == at) return;
        Arrive(_stops[to]);
        if (_stops[to].Follows) _asked = new UiAction(_stops[to].Id, UiActionKind.Press);
    }

    /// <summary>The one in the next line above or below that stands nearest, some lines further when asked for.</summary>
    private int Beside(int at, int direction, int lines)
    {
        for (; lines > 0; lines--)
        {
            var (from, best, line, side) = (_stops[at], -1, int.MaxValue / 2, int.MaxValue);
            for (var i = 0; i < _stops.Count; i++)
            {
                if (_stops[i].Group != from.Group) continue;
                // Twice the way between the middles. Two in one line may differ by a pixel.
                var way = (_stops[i].Box.Y + _stops[i].Box.Bottom - from.Box.Y - from.Box.Bottom) * direction;
                var aside = Math.Abs(_stops[i].Box.X + _stops[i].Box.Right - from.Box.X - from.Box.Right);
                if (way <= from.Box.Height || way > line + from.Box.Height || (way >= line - from.Box.Height && aside >= side)) continue;
                (best, line, side) = (i, way, aside);
            }
            if (best < 0) break;
            at = best;
        }
        return at;
    }

    private void Arrive(in Stop stop)
    {
        Focus(stop.Id);
        // (_reveal, Again) = ((stop.Id, stop.Box), true);  // 261227-120102 CLA
        (_reveal, _stays, Again) = ((stop.Id, stop.Box), (stop.Id, stop.Box), true);  // 261227-120102 CLA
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
    /// <summary>What has to come into view, 0 = something in an open list.</summary>
    private (int Id, Box Box) _reveal;
    /// <summary>
    /// What a key has just brought the keyboard to, and where it stood then. An arrow key chooses at once, and what it chooses can make the
    /// page above it longer or shorter: the page stays with the control, or the frame that shows where the keyboard is would be out of sight.
    /// </summary>
    private (int Id, Box Box) _stays;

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
        if (_pageAt < 0) _pageAt = _stops.Count;
        _regions.Push(_region);
        var room = view.Width - Px(12);
        var width = widest > 0 ? Math.Min(room, widest) : room;
        _region = new Region { Box = new Box(view.X + ((room - width) / 2), view.Y - (int)offset, width, int.MaxValue / 4) };
        var clip = List.Clip;
        // Signs in front of a line and the frame around what has the keyboard stand out a little.
        List.Clip = clip.Intersect(view.Inset(-Px(10), -Px(3)));
        return new Scoped(this, _scope, ScopeKind.Scroll) { View = view, Clip = clip, ScrollId = id, FirstStop = _stops.Count };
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
        if (_event.Kind == UiEventKind.Key && _popup == 0 && CanScroll(scoped.FirstStop))
            offset += _event.Key switch { UiKey.PageDown => view.Height * 0.9f, UiKey.PageUp => -view.Height * 0.9f, UiKey.Home => -most, UiKey.End => most, _ => 0 };
        // Another part beside this one, or a list above it with its own scrolling, has nothing to do with it.
        if (_reveal is (var wanted, { IsEmpty: false } box) && (wanted == 0 || _stops.FindIndex(stop => stop.Id == wanted) >= scoped.FirstStop))
        {
            var before = offset;
            if (box.Y < view.Y) offset -= view.Y - box.Y + Px(16);
            else if (box.Bottom > view.Bottom) offset += box.Bottom - view.Bottom + Px(16);
            offset = Math.Clamp(offset, 0, most);
            // The part around this one may have to follow.
            _reveal.Box = box with { Y = box.Y - (int)(offset - before) };
        }
        if (ScrollTo is { } wish)
        {
            (offset, ScrollTo) = (wish, null);
            if (wish == 0 && !_focusMoved) StartOver();
        }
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

    /// <summary>With the keyboard on a control the part around it scrolls, unless the control needs these keys for itself.</summary>
    private bool CanScroll(int firstStop)
    {
        if (_focus == 0) return true;
        var at = _stops.FindIndex(stop => stop.Id == _focus);
        return at >= firstStop && _stops[at] is { Group: 0, OwnKeys: false };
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

    internal enum ScopeKind : byte { Name, Column, Card, Scroll, Stop }

    /// <summary>Ends a scope, column, card, scroll area or list.</summary>
    public struct Scoped : IDisposable
    {
        private readonly Ui _ui;
        private readonly int _before;
        private readonly ScopeKind _kind;
        internal Box View, Clip;
        internal int ScrollId, FirstStop;

        internal Scoped(Ui ui, int before, ScopeKind kind = ScopeKind.Name) => (_ui, _before, _kind, View, Clip, ScrollId, FirstStop) = (ui, before, kind, default, default, 0, 0);

        public readonly void Dispose()
        {
            switch (_kind)
            {
                case ScopeKind.Column: _ui._region = _ui._regions.Pop(); break;
                case ScopeKind.Card: _ui.EndCard(); break;
                case ScopeKind.Scroll: _ui.EndScroll(this); break;
                case ScopeKind.Stop: _ui._group = default; break;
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
        var touch = Interact(Id("toast"), button);
        _inToast = false;
        if (touch.Focused && _keyboard) List.Stroke(button.Inset(Px(3), Px(6)), Rgba.Rgb(0x0B7A69), Px(1.5f), Px(4));
        if (!touch.Clicked) return;
        (_toast, _toastBox) = ("", default);
        Again = true;
        // Last, because it may have something to say itself.
        _toastAction?.Invoke();
    }
}
