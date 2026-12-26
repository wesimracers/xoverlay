using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Windows;

/// <summary>
/// The settings window: turns Windows messages into events for the pages and paints what changed. It exists only while
/// it is open; closing it gives its memory back. Everything runs on the window thread.
/// </summary>
internal sealed unsafe class MainWindow : IUiHost, IDisposable
{
    public const int ShiftKey = 0x10, Control = 0x11, Alt = 0x12;
    private const string ClassName = "wesimracers.window";
    private const nuint WakeTimer = 1;
    private static MainWindow? _open;
    private readonly Shell _shell;
    private readonly IAppModel _app;
    private readonly FontSet _fonts;
    /// <summary>For names in scripts the built-in font does not have. The window's own: a font source belongs to one thread.</summary>
    private readonly GdiFontSource _systemFonts = new();
    private readonly Ui _ui;
    private readonly DirtyRegion _dirty = new();
    private DisplayList _now = new(), _shown = new();
    private Dib? _picture;
    private TextEditor? _editor;
    private EditBox? _wanted;
    /// <summary>The offer to take a pasted key out of the clipboard, as long as it is on the screen.</summary>
    private (string Text, uint Copied)? _offer;
    private bool _tracking, _drawing, _hiddenFromRecordings;
    /// <summary>A move of the mouse that the page has not heard of yet, and when it has heard of one last.</summary>
    private UiEvent _move;
    private double _moved;
    private string _said = "";
    /// <summary>For its place. Null = nobody will ask for it again.</summary>
    private readonly string? _folder;
    private readonly WindowPlaces _places;
    /// <summary>The monitors that are here, and the same in short.</summary>
    private List<Screen> _screens = Screens.All();
    private (Box, int, int, int) _desk = Screens.InShort();

    private MainWindow(Shell shell, IAppModel app, string? folder)
    {
        (_shell, _app, _folder, _places) = (shell, app, folder, folder is null ? new WindowPlaces() : WindowPlaces.Load(folder));
        _fonts = new FontSet([new BuiltInFonts(), _systemFonts], BuiltInFonts.Family);
        User32.RegisterWindow(ClassName, &Handler, User32.CS_DBLCLKS);
        var (place, isMaximised) = _places.Find(_screens, Screens.Primary(_screens));
        _open = this;
        Handle = User32.CreateWindowEx(0, ClassName, "wesimracers", User32.WS_OVERLAPPEDWINDOW | User32.WS_CLIPCHILDREN, place.X, place.Y, place.Width, place.Height, 0, 0, Kernel32.GetModuleHandle(0), 0);
        if (Handle == 0) throw new InvalidOperationException("Windows refused to open the settings window.");
        NotePlace();
        const int darkTitle = 20, captionColor = 35, borderColor = 34;
        Dwm.DwmSetWindowAttribute(Handle, darkTitle, 1, sizeof(int));
        Dwm.DwmSetWindowAttribute(Handle, captionColor, TextEditor.ColorRef(UiTheme.Side), sizeof(int));
        Dwm.DwmSetWindowAttribute(Handle, borderColor, TextEditor.ColorRef(UiTheme.Border), sizeof(int));
        _ui = new Ui(_fonts, this, User32.GetDpiForWindow(Handle) / 96f);
        Resize();
        Draw(default);
        User32.ShowWindow(Handle, isMaximised ? User32.SW_SHOWMAXIMIZED : User32.SW_SHOWNORMAL);
        // Whatever Windows has made of its size on the way, for example to a monitor with another scale. A link can say that it opens maximised or minimised.
        if (Covers != place && !User32.IsZoomed(Handle) && !User32.IsIconic(Handle)) User32.SetWindowPos(Handle, 0, place.X, place.Y, place.Width, place.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        User32.SetForegroundWindow(Handle);
        _places.IsHis();
    }

    public nint Handle { get; private set; }
    public double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    public static MainWindow? Current => _open;
    /// <summary>The driver looks at it now.</summary>
    public static bool IsInFront => _open is { } window && User32.GetForegroundWindow() == window.Handle;

    /// <param name="folder">Where its place is kept: that of this Windows user alone.</param>
    public static void Open(Shell shell, IAppModel app, nint icon, string? folder = null)
    {
        if (_open is { } window)
        {
            // Of a window that is there already "restore" would make a maximised one small.
            User32.ShowWindow(window.Handle, User32.IsIconic(window.Handle) ? User32.SW_RESTORE : User32.SW_SHOW);
            User32.SetForegroundWindow(window.Handle);
            return;
        }
        window = new MainWindow(shell, app, folder);
        const uint setIcon = 0x80;
        const nint ofTheProgram = 32512;
        User32.SendMessage(window.Handle, setIcon, 0, icon);
        // The taskbar shows the same one as the Start menu.
        User32.SendMessage(window.Handle, setIcon, 1, User32.LoadIcon(Kernel32.GetModuleHandle(0), ofTheProgram) is not 0 and var own ? own : icon);
    }

    /// <summary>Something outside changed: draw again.</summary>
    public void Refresh() => Draw(default);

    public string ReadClipboard() => WindowsDesktop.ReadClipboard(Handle);
    public void OpenLink(string address) => WindowsDesktop.OpenLink(address);
    public void OpenFile(string path) => WindowsDesktop.OpenFile(path);
    public string? PickFolder(string title) => PickFile(title, "");

    public string? PickFile(string title, string filter)
    {
        try
        {
            using var dialog = new FileDialog();
            dialog.Prepare(title, filter);
            return dialog.Show(Handle);
        }
        catch (ExternalException error)
        {
            Log.Error("file dialog", error);
            _ui.Toast("Windows could not open the list of files. Please try again.");
            return null;
        }
    }

    public void WriteClipboard(string text) => TellWhenBusy(WindowsDesktop.WriteClipboard(Handle, text));
    public void WriteClipboard(Surface picture) => TellWhenBusy(WindowsDesktop.WriteClipboard(Handle, picture));

    private void TellWhenBusy(bool copied)
    {
        if (!copied) _ui.Toast("Another program is using the clipboard. Please try again.");
    }

    public string? Edit(in EditBox box)
    {
        _wanted = box;
        if (_editor is not { } editor || editor.Id != box.Id) return box.Text;
        return editor.Handle != 0 ? editor.Text : null;
    }

    private void Resize()
    {
        User32.GetClientRect(Handle, out var area);
        if (area.Width <= 0 || area.Height <= 0) return;
        if (_picture is { } old && old.Surface.Width == area.Width && old.Surface.Height == area.Height) return;
        _picture?.Dispose();
        _picture = new Dib(area.Width, area.Height);
        _shown = new DisplayList();
    }

    private void Draw(UiEvent happened)
    {
        if (_picture is null || _drawing) return;
        _drawing = true;
        if (happened.Kind != UiEventKind.None) _move = default;
        var clicked = happened.Kind == UiEventKind.Down;
        try
        {
            const int mostPasses = 5;
            for (var pass = 0; pass < mostPasses && _picture is { } sheet; pass++)
            {
                _wanted = null;
                _shell.Draw(_ui, _app, _now, sheet.Surface.Width, sheet.Surface.Height, happened);
                happened = default;
                KeepOffer();
                // A page may have shown a dialog, and meanwhile the window got another size.
                if (!_ui.Again && sheet == _picture) break;
            }
        }
        catch (Exception error)
        {
            Log.Error($"page {_shell.Current.Title}", error);
            return;
        }
        finally
        {
            _drawing = false;
        }
        // Or it was closed.
        if (_picture is not { } picture) return;
        LendEditor(clicked);
        HideFromRecordings(_ui.ShowsSecret);
        _dirty.Compare(_shown, _now);
        Painter.Paint(picture.Surface, _now, _fonts, _dirty.Boxes);
        if (!_dirty.IsEmpty)
        {
            var dc = User32.GetDC(Handle);
            foreach (var box in _dirty.Boxes) Gdi32.BitBlt(dc, box.X, box.Y, box.Width, box.Height, picture.Dc, box.X, box.Y, Gdi32.SRCCOPY);
            User32.ReleaseDC(Handle, dc);
        }
        (_now, _shown) = (_shown, _now);
        if (_ui.Nodes is { } nodes) TellScreenReader([.. nodes]);
        var wait = Math.Min(_ui.WakeAt - Clock, _shell.RefreshEvery);
        if (double.IsPositiveInfinity(wait)) User32.KillTimer(Handle, WakeTimer);
        else User32.SetTimer(Handle, WakeTimer, (uint)Math.Clamp(wait * 1000, 15, 60000), 0);
    }

    /// <summary>Puts the text field where the page wants it, or takes it away.</summary>
    private void LendEditor(bool clicked)
    {
        if (_editor is { } old && old.Id != _wanted?.Id)
        {
            var typing = User32.GetFocus() == old.Handle;
            old.Dispose();
            _editor = null;
            if (typing && _wanted is null) User32.SetFocus(Handle);
        }
        if (_wanted is not { } box) return;
        var isNew = _editor is null;
        _editor ??= new TextEditor(Handle, box, _ui.Body, Draw, Pasted);
        if (_editor.Handle == 0) return;
        if (_editor.Follow(box)) User32.InvalidateRect(Handle, 0, 0);
        if (isNew) _editor.TakeKeyboard(selectAll: !clicked || box.IsNumber);
    }

    private void TellScreenReader(UiNode[] nodes)
    {
        if (_editor is { Handle: not 0 } editor && Array.Find(nodes, node => node.Id == editor.Id) is { } box)
        {
            editor.Name(box);
            nodes = Array.FindAll(nodes, node => node != box);
        }
        ScreenReader.Show(new ScreenReader.Picture(Handle, nodes, _ui.Focused));
        if (_ui.Message != _said && _ui.Message.Length > 0) ScreenReader.Say(_ui.Message);
        _said = _ui.Message;
    }

    /// <summary>Whoever types a key and closes the window at once means it.</summary>
    private void FinishTyping()
    {
        _ui.Focus(0);
        Draw(default);
    }

    private void Pasted(string text, bool tooLong)
    {
        if (tooLong) _ui.Toast($"That is too long. This box takes {_wanted?.Most} letters.");
        else if (text.Length > 0 && (_wanted is { Secret: true } || Ui.LooksLikeKey(text)))
            OfferToClear($"{(_wanted is { Secret: true } ? "Your key" : "That looks like a key. It")} is still in the clipboard, where every program can read it.", User32.GetClipboardSequenceNumber());
        Draw(default);
    }

    private void OfferToClear(string text, uint copied)
    {
        _offer = (text, copied);
        _ui.Toast(text, "Clear it", () => ClearClipboard(copied));
    }

    /// <summary>Most people paste and press Enter at once. Then the page says that the key is saved, and the offer goes on behind that.</summary>
    private void KeepOffer()
    {
        if (_offer is not { } offer || _ui.Message == offer.Text) return;
        _offer = null;
        if (_ui.Message.Length > 0 && User32.GetClipboardSequenceNumber() == offer.Copied) OfferToClear($"{_ui.Message} The key is still in the clipboard.", offer.Copied);
    }

    /// <summary>Only when nothing else was copied since.</summary>
    private void ClearClipboard(uint copied)
    {
        _offer = null;
        if (User32.GetClipboardSequenceNumber() == copied && !WindowsDesktop.WriteClipboard(Handle, "")) _ui.Toast("Another program is using the clipboard.", "Try again", () => ClearClipboard(copied));
        else _ui.Toast(WindowsDesktop.KeepsClipboardHistory ? "Your key is gone from the clipboard. Windows + V still lists it, please delete it there too." : "Your key is gone from the clipboard.");
    }

    /// <summary>Recordings, streams and screenshots then show what lies behind the window.</summary>
    private void HideFromRecordings(bool hide)
    {
        if (hide == _hiddenFromRecordings) return;
        const uint invisible = 0x11, black = 1;
        _hiddenFromRecordings = hide;
        if (!User32.SetWindowDisplayAffinity(Handle, hide ? invisible : 0) && hide) User32.SetWindowDisplayAffinity(Handle, black);
    }

    [UnmanagedCallersOnly]
    private static nint Handler(nint handle, uint message, nuint w, nint l)
    {
        try
        {
            if (_open is { _ui: not null } window && window.Handle == handle && window.Receive(message, w, l) is { } answer) return answer;
        }
        catch (Exception error)
        {
            Log.Error("settings window", error);
        }
        return User32.DefWindowProc(handle, message, w, l);
    }

    private nint? Receive(uint message, nuint w, nint l)
    {
        var (x, y) = ((int)(short)l, (int)(short)(l >> 16));
        switch (message)
        {
            case User32.WM_ERASEBKGND: return 1;
            case User32.WM_PAINT:
                var dc = User32.BeginPaint(Handle, out var paint);
                if (_picture is { } picture) Gdi32.BitBlt(dc, paint.Area.Left, paint.Area.Top, paint.Area.Width, paint.Area.Height, picture.Dc, paint.Area.Left, paint.Area.Top, Gdi32.SRCCOPY);
                User32.EndPaint(Handle, paint);
                return 0;
            case User32.WM_SIZE:
                NotePlace();
                Resize();
                Draw(default);
                return 0;
            case User32.WM_MOVE:
                NotePlace();
                return 0;
            case User32.WM_DISPLAYCHANGE:
                NoteDesk();
                NotePlace();
                _places.IsHis();
                return null;
            case User32.WM_GETMINMAXINFO:
                ref var limits = ref *(MinMax*)l;
                limits.MinTrack = new Point32 { X = (int)(WindowPlaces.LeastWidth * _ui.Scale), Y = (int)(WindowPlaces.LeastHeight * _ui.Scale) };
                return 0;
            case User32.WM_DPICHANGED:
                NoteDesk();
                _ui.SetScale((ushort)w / 96f);
                _editor?.UseFont(_ui.Body);
                var wish = *(Rect32*)l;
                User32.SetWindowPos(Handle, 0, wish.Left, wish.Top, wish.Width, wish.Height, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
                Draw(default);
                return 0;
            case User32.WM_MOUSEMOVE:
                const uint leftButton = 1;
                const double soon = 0.01;
                var holds = (w & leftButton) != 0;
                if (!holds) _ui.LetGo();
                TrackLeaving();
                _move = new UiEvent(UiEventKind.Move, x, y);
                // A quick mouse moves up to eight thousand times a second. Only what it holds has to follow every time.
                if (holds || Clock - _moved > soon) FollowMouse();
                else User32.SetTimer(Handle, WakeTimer, (uint)(soon * 1000), 0);
                return 0;
            case User32.WM_MOUSELEAVE:
                _tracking = false;
                Draw(new UiEvent(UiEventKind.Leave));
                return 0;
            case User32.WM_LBUTTONDOWN:
                var before = _editor;
                User32.SetCapture(Handle);
                Draw(new UiEvent(UiEventKind.Down, x, y, Shift: Pressed(ShiftKey), Ctrl: Pressed(Control)));
                if (_editor is null || _editor == before) return 0;
                // From here on the mouse belongs to the text field, so the page would never hear of the release.
                Draw(new UiEvent(UiEventKind.Up, x, y));
                // In a number the click has chosen all of it. A second one puts the cursor between its digits.
                if (_wanted is not { IsNumber: true }) _editor?.Click(x);
                return 0;
            case User32.WM_SETFOCUS when _editor is { Handle: not 0 } editor:
                User32.SetFocus(editor.Handle);
                return 0;
            case User32.WM_COMMAND when _editor is { } editor && l == editor.Handle:
                const uint textChanged = 0x300;
                if (w >> 16 != textChanged) return 0;
                editor.Changed();
                Draw(default);
                return 0;
            case User32.WM_CTLCOLOREDIT when _editor is { } editor: return editor.Paint((nint)w);
            case User32.WM_LBUTTONDBLCLK:
                Draw(new UiEvent(UiEventKind.DoubleClick, x, y));
                return 0;
            case User32.WM_LBUTTONUP:
                User32.ReleaseCapture();
                Draw(new UiEvent(UiEventKind.Up, x, y));
                return 0;
            case User32.WM_MOUSEWHEEL:
                var at = new Point32 { X = x, Y = y };
                User32.ScreenToClient(Handle, ref at);
                Draw(new UiEvent(UiEventKind.Wheel, at.X, at.Y, (short)(w >> 16)));
                return 0;
            case User32.WM_KEYDOWN or User32.WM_SYSKEYDOWN when KeyOf((int)w) is { } key and not UiKey.None:
                Draw(KeyEvent(key) with { Alt = message == User32.WM_SYSKEYDOWN });
                return message == User32.WM_KEYDOWN ? 0 : null;
            // The back button of the mouse and of some keyboards, also when it was pressed over the text field.
            case User32.WM_APPCOMMAND when ((l >> 16) & 0xFFF) == 1:
                FinishTyping();
                Draw(KeyEvent(UiKey.Back));
                return 1;
            case User32.WM_CHAR when w >= 32:
                Draw(new UiEvent(UiEventKind.Letter, Letter: (char)w));
                return 0;
            case User32.WM_TIMER:
                FollowMouse();
                return 0;
            case User32.WM_GETOBJECT when ScreenReader.IsQuestion(l):
                if (_ui.Nodes is null)
                {
                    _ui.Nodes = [];
                    Draw(default);
                }
                return ScreenReader.Answer(Handle, w, l);
            case ScreenReader.Wish:
                while (ScreenReader.TryTake(out var action))
                {
                    _ui.Act(action);
                    Draw(default);
                }
                return 0;
            // The text field asks here first and has its own pointer.
            case User32.WM_SETCURSOR when (l & 0xFFFF) == 1 && (nint)w == Handle:
                User32.SetCursor(User32.LoadCursor(0, _ui.Cursor switch { UiCursor.Hand => 32649, UiCursor.Text => 32513, UiCursor.Move => 32646, UiCursor.SizeColumn => 32644, _ => 32512 }));
                return 1;
            case User32.WM_CLOSE:
                FinishTyping();
                return null;
            case User32.WM_DESTROY:
                if (_ui.Nodes is not null) ScreenReader.Close(Handle);
                Release();
                return 0;
        }
        return null;
    }

    /// <summary>Draws again, and if the mouse has moved, the page hears where it is.</summary>
    private void FollowMouse()
    {
        _moved = Clock;
        Draw(_move);
    }

    private void TrackLeaving()
    {
        if (_tracking) return;
        const uint leave = 2;
        var track = new TrackMouse { Size = (uint)sizeof(TrackMouse), Flags = leave, Window = Handle };
        _tracking = User32.TrackMouseEvent(ref track) != 0;
    }

    /// <summary>As it was when the present message was sent. A quick hand may have let go since.</summary>
    public static bool Pressed(int key) => User32.GetKeyState(key) < 0;

    public static UiEvent KeyEvent(UiKey key) => new(UiEventKind.Key, Key: key, Shift: Pressed(ShiftKey), Ctrl: Pressed(Control));

    public static UiKey KeyOf(int key) => key switch
    {
        0x09 => UiKey.Tab, 0x0D => UiKey.Enter, 0x1B => UiKey.Escape, 0x20 => UiKey.Space, 0x25 => UiKey.Left, 0x26 => UiKey.Up, 0x27 => UiKey.Right, 0x28 => UiKey.Down,
        0x24 => UiKey.Home, 0x23 => UiKey.End, 0x21 => UiKey.PageUp, 0x22 => UiKey.PageDown, 0x08 => UiKey.Backspace, 0x2E => UiKey.Delete, 0x74 => UiKey.F5,
        'A' => UiKey.A, 'C' => UiKey.C, 'F' => UiKey.F, 'K' => UiKey.K, 'V' => UiKey.V, 'X' => UiKey.X, 'Y' => UiKey.Y, 'Z' => UiKey.Z,
        _ => UiKey.None,
    };

    /// <summary>He has moved it, or Windows has. That is only remembered; the file is written when it closes.</summary>
    private void NotePlace()
    {
        // Windows takes it out of the way first, and only then says that the monitors are others.
        if (Screens.InShort() is var desk && desk != _desk)
        {
            _desk = desk;
            NoteDesk();
        }
        if (!User32.IsIconic(Handle)) _places.Follow(Covers, User32.IsZoomed(Handle));
    }

    private Box Covers
    {
        get
        {
            User32.GetWindowRect(Handle, out var now);
            return Box.FromEdges(now.Left, now.Top, now.Right, now.Bottom);
        }
    }

    private void NoteDesk()
    {
        var before = _screens;
        _screens = Screens.All();
        // Another task bar moves nothing.
        if (!_screens.Select(Desk).SequenceEqual(before.Select(Desk))) _places.DeskChanges(before);

        static (string, Box, float) Desk(Screen screen) => (screen.Id, screen.Area, screen.Scale);
    }

    private void KeepPlace()
    {
        if (_folder is null) return;
        try
        {
            _places.Close(_folder, Screens.All());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("keeping the place of the window", error);
        }
    }

    private void Release()
    {
        Handle = 0;
        _open = null;
        _editor?.Dispose();
        _editor = null;
        _picture?.Dispose();
        _picture = null;
        _systemFonts.Dispose();
        KeepPlace();
    }

    public void Dispose()
    {
        if (Handle == 0) return;
        FinishTyping();
        User32.DestroyWindow(Handle);
    }
}
