using System.Runtime.InteropServices;

namespace Wsr.App.Native;

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct NotifyIcon
{
    public uint Size;
    public nint Window;
    public uint Id, Flags, CallbackMessage;
    public nint Icon;
    public fixed char Tip[128];
    public uint State, StateMask;
    public fixed char Info[256];
    public uint Version;
    public fixed char InfoTitle[64];
    public uint InfoFlags;
    public Guid Item;
    public nint BalloonIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct IconInfo { public int IsIcon; public uint HotX, HotY; public nint Mask, Color; }

[StructLayout(LayoutKind.Sequential)]
internal struct MinMax { public Point32 Reserved, MaxSize, MaxPosition, MinTrack, MaxTrack; }

internal static unsafe partial class Shell32
{
    [LibraryImport("shell32", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool NotifyIcon(uint action, in NotifyIcon icon);

    [LibraryImport("shell32", EntryPoint = "ShellExecuteW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint ShellExecute(nint window, string verb, string file, string? parameters, string? folder, int show);

    [LibraryImport("ole32")]
    public static partial int OleInitialize(nint reserved);

    /// <summary>Whether the user wants to be left alone: 2 to 4 = a program fills his screen.</summary>
    [LibraryImport("shell32")]
    public static partial int SHQueryUserNotificationState(out int state);
}

internal static unsafe partial class User32
{
    public const uint WS_OVERLAPPEDWINDOW = 0x00CF0000, WS_CLIPCHILDREN = 0x02000000, WS_CLIPSIBLINGS = 0x04000000, WS_CHILD = 0x40000000;
    public const uint WM_DESTROY = 2, WM_SIZE = 5, WM_SETFOCUS = 7, WM_GETMINMAXINFO = 0x24, WM_KEYDOWN = 0x100, WM_CHAR = 0x102, WM_SYSKEYDOWN = 0x104, WM_COMMAND = 0x111, WM_TIMER = 0x113,
        WM_LBUTTONDBLCLK = 0x203, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A, WM_MOUSELEAVE = 0x2A3, WM_DPICHANGED = 0x2E0, WM_POWERBROADCAST = 0x218, WM_ENDSESSION = 0x16, WM_QUERYENDSESSION = 0x11, WM_APP = 0x8000, WM_KILLFOCUS = 8, WM_NULL = 0, WM_GETOBJECT = 0x3D, WM_SETFONT = 0x30, WM_CTLCOLOREDIT = 0x133, WM_CUT = 0x300, WM_COPY = 0x301, WM_PASTE = 0x302;

    [LibraryImport("user32", EntryPoint = "GetMessageW")]
    public static partial int GetMessage(out Message message, nint window, uint first, uint last);

    [LibraryImport("user32", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessage(nint window, uint message, nuint w, nint l);

    [LibraryImport("user32")]
    public static partial void PostQuitMessage(int code);

    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindow(string className, string? title);

    [LibraryImport("user32")]
    public static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint callback);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool KillTimer(nint window, nuint id);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint window);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint window, out Rect32 area);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ScreenToClient(nint window, ref Point32 at);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AdjustWindowRectExForDpi(ref Rect32 area, uint style, int menu, uint exStyle, uint dpi);

    [LibraryImport("user32")]
    public static partial int TrackMouseEvent(ref TrackMouse track);

    [LibraryImport("user32")]
    public static partial nint CreatePopupMenu();

    [LibraryImport("user32", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AppendMenu(nint menu, uint flags, nuint id, string? text);

    [LibraryImport("user32")]
    public static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyMenu(nint menu);

    [LibraryImport("user32")]
    public static partial nint CreateIconIndirect(in IconInfo info);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32", EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint window, uint message, nuint w, nint l);

    /// <summary>0 = nobody has answered within this time, or there is no such window.</summary>
    [LibraryImport("user32", EntryPoint = "SendMessageTimeoutW")]
    public static partial nint SendMessageTimeout(nint window, uint message, nuint w, nint l, uint flags, uint milliseconds, out nint answer);

    [LibraryImport("user32", EntryPoint = "SendMessageW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint SendMessage(nint window, uint message, nuint w, string text);

    [LibraryImport("user32", EntryPoint = "CallWindowProcW")]
    public static partial nint CallWindowProc(nint procedure, nint window, uint message, nuint w, nint l);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool InvalidateRect(nint window, nint area, int erase);

    [LibraryImport("user32")]
    public static partial short GetKeyState(int key);

    [LibraryImport("user32")]
    public static partial nint SetFocus(nint window);

    [LibraryImport("user32")]
    public static partial nint GetFocus();

    /// <summary>Windows takes over the shape and frees it.</summary>
    [LibraryImport("user32")]
    public static partial int SetWindowRgn(nint window, nint shape, int redraw);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowDisplayAffinity(nint window, uint affinity);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowDisplayAffinity(nint window, out uint affinity);

    [LibraryImport("user32", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindowEx(nint parent, nint after, string className, string? title);

    /// <summary>The dialog that stands in front of this window, or the window itself.</summary>
    [LibraryImport("user32")]
    public static partial nint GetLastActivePopup(nint window);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClientToScreen(nint window, ref Point32 at);

    /// <summary>0 when nothing at all is copied.</summary>
    [LibraryImport("user32")]
    public static partial int CountClipboardFormats();

    /// <summary>Goes up by one with every change of the clipboard, whoever makes it.</summary>
    [LibraryImport("user32")]
    public static partial uint GetClipboardSequenceNumber();

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool OpenClipboard(nint window);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CloseClipboard();

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EmptyClipboard();

    [LibraryImport("user32")]
    public static partial nint GetClipboardData(uint format);

    [LibraryImport("user32")]
    public static partial nint SetClipboardData(uint format, nint memory);
}

[StructLayout(LayoutKind.Sequential)]
internal struct TrackMouse { public uint Size, Flags; public nint Window; public uint HoverTime; }

internal static partial class Kernel32
{
    [LibraryImport("kernel32")]
    public static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32")]
    public static partial nint GlobalFree(nint memory);

    [LibraryImport("kernel32")]
    public static partial nuint GlobalSize(nint memory);

    [LibraryImport("kernel32")]
    public static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalUnlock(nint memory);
}

internal static unsafe partial class Gdi32
{
    [LibraryImport("gdi32")]
    public static partial nint CreateBitmap(int width, int height, uint planes, uint bits, nint data);

    [LibraryImport("gdi32")]
    public static partial nint CreateSolidBrush(int color);

    [LibraryImport("gdi32")]
    public static partial nint CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("gdi32")]
    public static partial int SetTextColor(nint dc, int color);

    [LibraryImport("gdi32")]
    public static partial int SetBkColor(nint dc, int color);

    /// <summary>Makes a font known to this app only. Returns 0 when Windows does not understand it.</summary>
    [LibraryImport("gdi32")]
    public static partial nint AddFontMemResourceEx(void* font, uint size, nint reserved, out uint count);

    [LibraryImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool RemoveFontMemResourceEx(nint font);

    /// <param name="metrics">TEXTMETRICW: 60 bytes that begin with height and ascent.</param>
    [LibraryImport("gdi32", EntryPoint = "GetTextMetricsW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetTextMetrics(nint dc, int* metrics);
}
