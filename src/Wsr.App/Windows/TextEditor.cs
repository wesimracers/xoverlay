using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Drawing;
using Wsr.Core.Ui;

namespace Wsr.App.Windows;

/// <summary>
/// A real text field of Windows that lies over the drawn box while somebody types. It brings the input methods of every
/// language, undo, a menu and its own voice for screen readers. It is made when a box gets the keyboard and destroyed when
/// the box loses it, so no text stays behind in its memory.
/// </summary>
internal sealed unsafe class TextEditor : IDisposable
{
    private const string FontName = "Fira Sans Condensed Medium";
    private const int Procedure = -4, DoubleClickMs = 500;
    private const uint GetSelection = 0xB0, SetSelection = 0xB1, ReplaceSelection = 0xC2;
    private static TextEditor? _open;
    private readonly nint _parent, _windowsOwn, _fontData, _back;
    private readonly bool _secret, _isNumber;
    private bool _named;
    private readonly int _most;
    private readonly Action<UiEvent> _key;
    private readonly Action<string, bool> _pasted;
    private nint _font;
    private int _fontHeight, _fontAscent, _capHeight;
    private Box _place, _inSight;
    private string? _text;
    private long _clicked = -DoubleClickMs;

    /// <param name="font">The one the boxes are drawn with, so that nothing moves when the field appears.</param>
    /// <param name="key">Gets the keys that leave the box.</param>
    /// <param name="pasted">Gets what was put in from the clipboard, and whether something had to be left out.</param>
    public TextEditor(nint parent, in EditBox box, SizedFont font, Action<UiEvent> key, Action<string, bool> pasted)
    {
        const uint scrollsSideways = 0x80, password = 0x20, setPasswordChar = 0xCC, setMost = 0xC5, setCueBanner = 0x1501;
        (Id, _parent, _secret, _isNumber, _most, _key, _pasted) = (box.Id, parent, box.Secret, box.IsNumber, box.Most, key, pasted);
        _fontData = LoadFont();
        _back = Gdi32.CreateSolidBrush(ColorRef(UiTheme.Input));
        // Fields of Windows may paint anywhere on their parent. Only one that respects its neighbours respects its own shape too, see Follow.
        Handle = User32.CreateWindowEx(0, "EDIT", box.Text, User32.WS_CHILD | User32.WS_CLIPSIBLINGS | scrollsSideways | (box.Secret ? password : 0), 0, 0, 0, 0, parent, 0, Kernel32.GetModuleHandle(0), 0);
        if (Handle == 0) return;
        _open = this;
        _windowsOwn = User32.SetWindowLongPtr(Handle, Procedure, (nint)(delegate* unmanaged<nint, uint, nuint, nint, nint>)&Handler);
        UseFont(font);
        User32.SendMessage(Handle, setMost, (nuint)box.Most, 0);
        User32.SendMessage(Handle, setCueBanner, 1, box.Placeholder);
        if (box.Secret) User32.SendMessage(Handle, setPasswordChar, '\u2022', 0);
        User32.ShowWindow(Handle, User32.SW_SHOWNOACTIVATE);
    }

    /// <summary>0 when Windows gave no field.</summary>
    public nint Handle { get; private set; }

    /// <summary>The box it belongs to.</summary>
    public int Id { get; }

    public string Text => _text ??= ReadText();

    /// <summary>For people who hear the window.</summary>
    public void Name(UiNode box)
    {
        if (!_named) ScreenReader.Name(Handle, box);
        _named = true;
    }

    /// <summary>Also for a monitor with another size of letters.</summary>
    public void UseFont(SizedFont font)
    {
        const int smoothGray = 4;
        const uint setMargins = 0xD3, both = 3;
        var old = _font;
        _font = Gdi32.CreateFont(-font.Size, 0, 0, 0, font.Weight, 0, 0, 0, 1, 0, 0, smoothGray, 0, FontName);
        (_fontHeight, _fontAscent) = Measure(_font);
        _capHeight = font.CapHeight;
        _place = default;
        User32.SendMessage(Handle, User32.WM_SETFONT, (nuint)_font, 1);
        User32.SendMessage(Handle, setMargins, both, 0);
        Gdi32.DeleteObject(old);
    }

    /// <summary>Follows the box over the page. Whatever is scrolled away is cut off, because our drawing cannot cover it. True when the field moved, so the window has to paint what it left behind.</summary>
    public bool Follow(in EditBox box)
    {
        if (box.Place == _place && box.InSight == _inSight) return false;
        (_place, _inSight) = (box.Place, box.InSight);
        // On the same line as the letters that were drawn there, see Painter.
        var top = _place.Y + ((_place.Height + _capHeight + 1) / 2) - _fontAscent;
        var seen = _inSight.Offset(-_place.X, -top);
        // Cut first and move then, or it would show for a moment where it must not be seen.
        User32.SetWindowRgn(Handle, _inSight == _place ? 0 : Gdi32.CreateRectRgn(seen.X, seen.Y, seen.Right, seen.Bottom), 0);
        User32.SetWindowPos(Handle, 0, _place.X, top, _place.Width, _fontHeight, User32.SWP_NOZORDER | User32.SWP_NOACTIVATE | User32.SWP_NOCOPYBITS);
        return true;
    }

    /// <param name="selectAll">For somebody who came with the keyboard. After a click the text must stay where it was seen.</param>
    public void TakeKeyboard(bool selectAll)
    {
        User32.SetFocus(Handle);
        if (selectAll) SelectAll();
    }

    /// <summary>The click that opened the box also puts the cursor between the right letters. In a number it has chosen all of it, and a second one puts the cursor there.</summary>
    public void Click(int x)
    {
        if (!_isNumber) User32.SendMessage(Handle, User32.WM_LBUTTONDOWN, 1, (_fontHeight / 2 << 16) | Math.Clamp(x - _place.X, 0, 0xFFFF));
        _clicked = Environment.TickCount64;
    }

    /// <summary>The text was changed, by the user or by a screen reader.</summary>
    public void Changed() => _text = null;

    /// <summary>Answers Windows' question for the colours.</summary>
    public nint Paint(nint dc)
    {
        Gdi32.SetTextColor(dc, ColorRef(UiTheme.Strong));
        Gdi32.SetBkColor(dc, ColorRef(UiTheme.Input));
        return _back;
    }

    public static int ColorRef(Rgba color) => color.R | (color.G << 8) | (color.B << 16);

    [UnmanagedCallersOnly]
    private static nint Handler(nint handle, uint message, nuint w, nint l)
    {
        if (_open is not { } editor || editor.Handle != handle) return User32.DefWindowProc(handle, message, w, l);
        // Looked up first: after some keys the editor is gone.
        var windowsOwn = editor._windowsOwn;
        try
        {
            if (editor.Receive(message, w, l)) return 0;
        }
        catch (Exception error)
        {
            Core.Util.Log.Error("text field", error);
        }
        return User32.CallWindowProc(windowsOwn, handle, message, w, l);
    }

    /// <summary>True when the message is done with.</summary>
    private bool Receive(uint message, nuint w, nint l)
    {
        const int controlA = 1, controlF = 6, controlK = 11, controlBackspace = 127, backspace = 8;
        switch (message)
        {
            case User32.WM_KEYDOWN when MainWindow.KeyOf((int)w) is var key && LeavesBox(key):
                _key(MainWindow.KeyEvent(key));
                return true;
            case User32.WM_KEYDOWN when w == backspace && MainWindow.Pressed(MainWindow.Control) && !MainWindow.Pressed(MainWindow.Alt):
                DeleteWord();
                return true;
            // The letters that belong to those keys. Windows would beep or write a box.
            case User32.WM_CHAR when w is '\t' or '\r' or '\n' or 27 or controlF or controlK or controlBackspace: return true;
            case User32.WM_CHAR when w == controlA:
                SelectAll();
                return true;
            case User32.WM_PASTE:
                Paste();
                return true;
            case User32.WM_COPY or User32.WM_CUT: return _secret;
            case User32.WM_LBUTTONDOWN when Environment.TickCount64 - _clicked < DoubleClickMs:
                // The first click went to the window below, so Windows does not see that this is the second one.
                _clicked = -DoubleClickMs;
                if (_isNumber) SelectAll();
                else User32.SendMessage(Handle, User32.WM_LBUTTONDBLCLK, w, l);
                return true;
            case User32.WM_MOUSEWHEEL:
                User32.SendMessage(_parent, message, w, l);
                return true;
            default: return false;
        }
    }

    /// <summary>The way out of the box and to the search. With AltGr, Control and Alt together, they are letters.</summary>
    private static bool LeavesBox(UiKey key) => key is UiKey.Tab or UiKey.Enter or UiKey.Escape || (key is UiKey.F or UiKey.K && MainWindow.Pressed(MainWindow.Control) && !MainWindow.Pressed(MainWindow.Alt));

    private void Paste()
    {
        var text = Ui.Pasted(WindowsDesktop.ReadClipboard(Handle), _secret);
        var (from, to) = Selection();
        var room = Math.Max(0, _most - (Text.Length - (to - from)));
        var tooLong = text.Length > room;
        // Never half of a letter that needs two places.
        if (tooLong) text = text[..(room > 0 && char.IsHighSurrogate(text[room - 1]) ? room - 1 : room)];
        if (text.Length > 0) Replace(text);
        _pasted(text, tooLong);
    }

    private void DeleteWord()
    {
        var (from, to) = Selection();
        if (from == to) Select(Ui.WordLeft(Text, to), to);
        Replace("");
    }

    private void SelectAll() => Select(0, -1);

    private void Select(int from, int to) => User32.SendMessage(Handle, SetSelection, (nuint)from, to);

    /// <summary>Like typing: it can be undone.</summary>
    private void Replace(string text) => User32.SendMessage(Handle, ReplaceSelection, 1, text);

    private (int From, int To) Selection()
    {
        int from = 0, to = 0;
        User32.SendMessage(Handle, GetSelection, (nuint)(&from), (nint)(&to));
        return (from, to);
    }

    private string ReadText()
    {
        const uint getText = 0xD, getLength = 0xE;
        var length = (int)User32.SendMessage(Handle, getLength, 0, 0);
        var text = new char[length + 1];
        fixed (char* start = text) length = (int)User32.SendMessage(Handle, getText, (nuint)text.Length, (nint)start);
        return new string(text, 0, length);
    }

    private static nint LoadFont()
    {
        using var file = typeof(BuiltInFonts).Assembly.GetManifestResourceStream("FiraSansCondensed-Medium.ttf")!;
        var data = new byte[file.Length];
        file.ReadExactly(data);
        fixed (byte* start = data) return Gdi32.AddFontMemResourceEx(start, (uint)data.Length, 0, out _);
    }

    private static (int Height, int Ascent) Measure(nint font)
    {
        var dc = Gdi32.CreateCompatibleDC(0);
        var before = Gdi32.SelectObject(dc, font);
        var metrics = stackalloc int[15];
        Gdi32.GetTextMetrics(dc, metrics);
        Gdi32.SelectObject(dc, before);
        Gdi32.DeleteDC(dc);
        return (metrics[0], metrics[1]);
    }

    public void Dispose()
    {
        if (_open == this) _open = null;
        var handle = Handle;
        Handle = 0;
        if (handle != 0)
        {
            if (_named) ScreenReader.Unname(handle);
            // Its own procedure has to see the end of it.
            User32.SetWindowLongPtr(handle, Procedure, _windowsOwn);
            User32.DestroyWindow(handle);
        }
        Gdi32.DeleteObject(_font);
        Gdi32.DeleteObject(_back);
        if (_fontData != 0) Gdi32.RemoveFontMemResourceEx(_fontData);
    }
}
