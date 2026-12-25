using Wsr.App.Native;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;

namespace Wsr.App.Windows;

/// <summary>How a window shows what lies behind it.</summary>
internal enum Glass
{
    /// <summary>No transparency: the cheapest for Windows to put on the screen.</summary>
    Solid,
    /// <summary>Per-pixel transparency from the bitmap itself (Windows 11 24H2 and later).</summary>
    Bitmap,
    /// <summary>Per-pixel transparency through a layered window (older Windows).</summary>
    Layered,
}

/// <summary>
/// One small window on top of the game. It never takes focus, never draws by itself and only copies the rectangles it is
/// told to. All calls must come from the thread that created it.
/// </summary>
internal sealed unsafe class OverlayWindow : IDisposable
{
    private const string ClassName = "wesimracers.overlay";
    private const uint LWA_ALPHA = 2, ULW_ALPHA = 2;
    /// <summary>Every piece that is handed over costs as much as so many pixels: Windows needs 20 microseconds for the call and one for 1400 pixels.</summary>
    public const int PieceCosts = 28_000;
    private static readonly Dictionary<nint, OverlayWindow> Open = [];
    private readonly bool _clickThrough;
    private Dib _picture;
    /// <summary>What is on the screen while the picture for another size is not painted yet, and where.</summary>
    private Dib? _shown;
    private Box _at;
    /// <summary>What he holds: a point of the window, or some of its edges and where the mouse was then.</summary>
    private (int X, int Y, Edges Edges)? _grip;
    private bool _hasMoved;

    public OverlayWindow(string title, Box place, Glass glass, bool clickThrough, bool passive)
    {
        User32.RegisterWindow(ClassName, &Handler, User32.CS_DBLCLKS);
        _clickThrough = clickThrough;
        Glass = glass;
        Place = _at = place;
        _picture = new Dib(place.Width, place.Height);
        var style = User32.WS_EX_TOPMOST | User32.WS_EX_TOOLWINDOW | User32.WS_EX_NOACTIVATE;
        if (glass == Glass.Layered || clickThrough) style |= User32.WS_EX_LAYERED;
        if (clickThrough) style |= User32.WS_EX_TRANSPARENT;
        Handle = User32.CreateWindowEx(style, ClassName, title, User32.WS_POPUP, place.X, place.Y, place.Width, place.Height, 0, 0, Kernel32.GetModuleHandle(0), 0);
        if (Handle == 0) throw new InvalidOperationException("Windows refused to create an overlay window.");
        Open[Handle] = this;
        if (clickThrough && glass != Glass.Layered) User32.SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
        Set(Dwm.TransitionsForceDisabled, 1);
        Set(Dwm.ExcludedFromPeek, 1);
        Set(Dwm.CornerPreference, 1);
        if (passive) Set(Dwm.PassiveUpdateMode, 1);
        if (glass == Glass.Bitmap) Set(Dwm.RedirectionBitmapAlpha, 1);
    }

    public nint Handle { get; private set; }
    public Glass Glass { get; }
    /// <summary>Where it belongs. In another size it gets there together with its picture.</summary>
    public Box Place { get; private set; }
    public Surface Surface => _picture.Surface;
    public bool Visible { get; private set; }
    /// <summary>The driver arranges overlays: the window can be dragged, and pulled at its edges.</summary>
    public bool Movable { get; private set; }
    /// <summary>He has it in his hand right now.</summary>
    public bool Held => _grip is not null;
    /// <summary>So many pixels inside of its edges he holds the edge.</summary>
    public int Reach { get; init; } = 8;
    /// <summary>While dragging: a proposed place goes in, the place to use comes out (snapping).</summary>
    public Func<OverlayWindow, Box, Box>? Dragging { get; set; }
    /// <summary>He pulls these edges, and has moved the mouse so far since he took them. It must be quick: with every message of a mouse it comes again.</summary>
    public Action<Edges, int, int>? Pulling { get; set; }
    /// <summary>He has let go of what he has moved or pulled.</summary>
    public Action<OverlayWindow>? Dropped { get; set; }
    public Action? DoubleClicked { get; set; }
    public Action<OverlayWindow, int, int>? Clicked { get; set; }
    /// <summary>Another program wants this app to end, and asks it through this window.</summary>
    public Action? AskedToEnd { get; set; }

    private void Set(int attribute, int value) => Dwm.DwmSetWindowAttribute(Handle, attribute, value, sizeof(int));

    public void Show(bool visible)
    {
        if (Visible == visible) return;
        Visible = visible;
        User32.ShowWindow(Handle, visible ? User32.SW_SHOWNOACTIVATE : User32.SW_HIDE);
    }

    /// <summary>
    /// Moves it. For another size it gets an empty picture: true then, and all of that has to be painted. The window itself stays as it is until <see cref="Present"/>, or he would see an empty one: black, with
    /// the old picture in its corner.
    /// </summary>
    public bool Move(Box place)
    {
        Place = place;
        if ((place.Width, place.Height) == (Surface.Width, Surface.Height))
        {
            if (_shown is null && place != _at) GoThere();
            return false;
        }
        if (_shown is null) _shown = _picture;
        else _picture.Dispose();
        _picture = new Dib(place.Width, place.Height);
        return true;
    }

    private void GoThere()
    {
        _at = Place;
        User32.SetWindowPos(Handle, 0, _at.X, _at.Y, _at.Width, _at.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_NOSENDCHANGING);
    }

    /// <summary>Switches between "clicks go to the game" and "can be dragged".</summary>
    public void SetMovable(bool movable)
    {
        if (Movable == movable) return;
        Movable = movable;
        _grip = null;
        if (!_clickThrough) return;
        const int exStyle = -20;
        var style = User32.GetWindowLongPtr(Handle, exStyle);
        User32.SetWindowLongPtr(Handle, exStyle, movable ? style & ~(nint)User32.WS_EX_TRANSPARENT : style | (nint)User32.WS_EX_TRANSPARENT);
    }

    private void MouseDown(nint l, bool isSecond)
    {
        int x = (short)l, y = (short)(l >> 16);
        if (!Movable) Clicked?.Invoke(this, x, y);
        else if (isSecond) DoubleClicked?.Invoke();
        else
        {
            var edges = Placement.EdgesAt(_at with { X = 0, Y = 0 }, x, y, Reach);
            _grip = edges == Edges.None ? (x, y, edges) : (_at.X + x, _at.Y + y, edges);
            _hasMoved = false;
            User32.SetCapture(Handle);
        }
    }

    private void MouseMove()
    {
        if (_grip is not { } grip || !User32.GetCursorPos(out var at)) return;
        if (grip.Edges != Edges.None)
        {
            _hasMoved |= (at.X, at.Y) != (grip.X, grip.Y);
            if (_hasMoved) Pulling?.Invoke(grip.Edges, at.X - grip.X, at.Y - grip.Y);
            return;
        }
        var place = Place with { X = at.X - grip.X, Y = at.Y - grip.Y };
        _hasMoved |= place != Place;
        Move(Dragging?.Invoke(this, place) ?? place);
    }

    private void MouseUp()
    {
        if (_grip is null) return;
        _grip = null;
        User32.ReleaseCapture();
        // A click alone changes nothing.
        if (_hasMoved) Dropped?.Invoke(this);
    }

    /// <summary>What the mouse would do here: pull an edge or a corner, or move all of it.</summary>
    private bool ShowCursor()
    {
        if (!Movable || !User32.GetCursorPos(out var at)) return false;
        const int all = 32646, across = 32644, down = 32645, fallingCorner = 32642, risingCorner = 32643;
        User32.SetCursor(User32.LoadCursor(0, Placement.EdgesAt(_at, at.X, at.Y, Reach) switch
        {
            Edges.Left or Edges.Right => across, Edges.Top or Edges.Bottom => down, Edges.Left | Edges.Top or Edges.Right | Edges.Bottom => fallingCorner, Edges.None => all, _ => risingCorner,
        }));
        return true;
    }

    /// <summary>Copies the changed rectangles of the picture to the screen. One of another size takes the window along, at the same moment.</summary>
    public void Present(ReadOnlySpan<Box> changed)
    {
        if (changed.IsEmpty) return;
        if (_shown is not null)
        {
            _shown.Dispose();
            _shown = null;
            // This kind of window gets its place and its picture in one go.
            if (Glass == Glass.Layered) _at = Place;
            else GoThere();
        }
        if (Glass == Glass.Layered)
        {
            PresentLayered(changed);
            return;
        }
        var dc = User32.GetDC(Handle);
        foreach (var box in changed) Gdi32.BitBlt(dc, box.X, box.Y, box.Width, box.Height, _picture.Dc, box.X, box.Y, Gdi32.SRCCOPY);
        User32.ReleaseDC(Handle, dc);
    }

    private void PresentLayered(ReadOnlySpan<Box> changed)
    {
        var all = default(Box);
        foreach (var box in changed) all = all.Union(box);
        var dirty = new Rect32 { Left = all.X, Top = all.Y, Right = all.Right, Bottom = all.Bottom };
        var size = new Size32 { Width = Place.Width, Height = Place.Height };
        Point32 origin = default, at = new() { X = Place.X, Y = Place.Y };
        var blend = new BlendFunction { Alpha = 255, Format = 1 };
        var update = new LayeredUpdate
        {
            Size = (uint)sizeof(LayeredUpdate), TargetAt = &at, TargetSize = &size, SourceDc = _picture.Dc, SourceAt = &origin, Blend = &blend, Flags = ULW_ALPHA, Dirty = &dirty,
        };
        User32.UpdateLayeredWindowIndirect(Handle, update);
    }

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static nint Handler(nint handle, uint message, nuint w, nint l)
    {
        const int noActivate = 3;
        try
        {
            if (message is User32.WM_LBUTTONDOWN or User32.WM_LBUTTONDBLCLK or User32.WM_LBUTTONUP or User32.WM_MOUSEMOVE && Open.TryGetValue(handle, out var touched))
            {
                if (message == User32.WM_LBUTTONUP) touched.MouseUp();
                else if (message == User32.WM_MOUSEMOVE) touched.MouseMove();
                else touched.MouseDown(l, isSecond: message == User32.WM_LBUTTONDBLCLK);
                return 0;
            }
            switch (message)
            {
                case User32.WM_MOUSEACTIVATE: return noActivate;
                case User32.WM_ERASEBKGND: return 1;
                case User32.WM_SETCURSOR when Open.TryGetValue(handle, out var pointed) && pointed.ShowCursor(): return 1;
                case User32.WM_CLOSE when Open.TryGetValue(handle, out var asked):
                    // Windows would take away this window alone, and the app would go on with a hole in its picture.
                    asked.AskedToEnd?.Invoke();
                    return 0;
                case User32.WM_PAINT when Open.TryGetValue(handle, out var window):
                    var dc = User32.BeginPaint(handle, out var paint);
                    if (window.Glass != Glass.Layered)
                        Gdi32.BitBlt(dc, paint.Area.Left, paint.Area.Top, paint.Area.Width, paint.Area.Height, (window._shown ?? window._picture).Dc, paint.Area.Left, paint.Area.Top, Gdi32.SRCCOPY);
                    User32.EndPaint(handle, paint);
                    return 0;
            }
        }
        catch (Exception)
        {
            // An exception must not leave a window procedure: Windows would end the whole app.
        }
        return User32.DefWindowProc(handle, message, w, l);
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        Open.Remove(Handle);
        User32.DestroyWindow(Handle);
        Handle = 0;
        _picture.Dispose();
        _shown?.Dispose();
    }
}
