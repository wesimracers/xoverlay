using System.Runtime.InteropServices;

// Libraries come from Windows' own folder only. The app often runs from Downloads, where a foreign winhttp.dll may lie beside it.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Wsr.App.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct Point32 { public int X, Y; }

[StructLayout(LayoutKind.Sequential)]
internal struct Size32 { public int Width, Height; }

[StructLayout(LayoutKind.Sequential)]
internal struct Rect32
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Message { public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public Point32 At; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WindowClass
{
    public uint Size, Style;
    public delegate* unmanaged<nint, uint, nuint, nint, nint> Procedure;
    public int ClassExtra, WindowExtra;
    public nint Instance, Icon, Cursor, Background;
    public char* MenuName, ClassName;
    public nint SmallIcon;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PaintInfo
{
    public nint Dc;
    public int Erase;
    public Rect32 Area;
    public int Restore, Update;
    public ulong Reserved0, Reserved1, Reserved2, Reserved3;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct MonitorInfo { public uint Size; public Rect32 Monitor, Work; public uint Flags; public fixed char Device[32]; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DisplayDevice
{
    public uint Size;
    public fixed char Name[32], Text[128];
    public uint Flags;
    public fixed char Id[128], Key[128];
}

[StructLayout(LayoutKind.Sequential)]
internal struct BlendFunction { public byte Operation, Flags, Alpha, Format; }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct LayeredUpdate
{
    public uint Size;
    public nint TargetDc;
    public Point32* TargetAt;
    public Size32* TargetSize;
    public nint SourceDc;
    public Point32* SourceAt;
    public uint ColorKey;
    public BlendFunction* Blend;
    public uint Flags;
    public Rect32* Dirty;
}

internal static unsafe partial class User32
{
    public const uint WS_POPUP = 0x80000000, WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    public const uint WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_MOUSEMOVE = 0x200, WM_CAPTURECHANGED = 0x215, WM_SETCURSOR = 0x20, WM_DISPLAYCHANGE = 0x7E;
    public const uint WM_CLOSE = 0x10, WM_ERASEBKGND = 0x14, WM_PAINT = 0xF, WM_MOUSEACTIVATE = 0x21, WM_QUIT = 0x12;
    public const int SW_HIDE = 0, SW_SHOWNORMAL = 1, SW_SHOWMAXIMIZED = 3, SW_SHOWNOACTIVATE = 4, SW_SHOW = 5, SW_RESTORE = 9;
    /// <summary>A kind of window that is told of the second click of a double click.</summary>
    public const uint CS_DBLCLKS = 8;
    // public const uint SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_NOCOPYBITS = 0x100, SWP_NOSENDCHANGING = 0x400;  // 261226-174142 CLA
    public const uint SWP_NOSIZE = 1, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_NOCOPYBITS = 0x100, SWP_NOSENDCHANGING = 0x400;  // 261226-174142 CLA
    public const uint QS_ALLINPUT = 0x04FF, MWMO_INPUTAVAILABLE = 4, PM_REMOVE = 1;

    /// <summary>Tells Windows which function gets the messages of this kind of window. More than once does no harm; when it is refused no such window can be made.</summary>
    public static void RegisterWindow(string kind, delegate* unmanaged<nint, uint, nuint, nint, nint> procedure, uint style = 0)
    {
        fixed (char* name = kind)
            RegisterClassEx(new WindowClass { Size = (uint)sizeof(WindowClass), Style = style, Procedure = procedure, Instance = Kernel32.GetModuleHandle(0), ClassName = name });
    }

    /// <summary>A window that only gets messages. Nobody ever sees it.</summary>
    public static nint CreateUnseen(string kind, delegate* unmanaged<nint, uint, nuint, nint, nint> procedure)
    {
        RegisterWindow(kind, procedure);
        return CreateUnseen(kind);
    }

    /// <summary>The same of a kind that Windows knows already.</summary>
    public static nint CreateUnseen(string kind)
    {
        const int onlyMessages = -3;
        return CreateWindowEx(0, kind, "", 0, 0, 0, 0, 0, onlyMessages, 0, Kernel32.GetModuleHandle(0), 0);
    }

    [LibraryImport("user32", EntryPoint = "RegisterClassExW")]
    private static partial ushort RegisterClassEx(in WindowClass windowClass);

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    public static partial nint CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint window);

    [LibraryImport("user32", EntryPoint = "DefWindowProcW")]
    public static partial nint DefWindowProc(nint window, uint message, nuint w, nint l);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint window, int command);

    /// <summary>Minimised.</summary>
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint window);

    /// <summary>Maximised.</summary>
    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsZoomed(nint window);

    [LibraryImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32")]
    public static partial nint BeginPaint(nint window, out PaintInfo paint);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EndPaint(nint window, in PaintInfo paint);

    [LibraryImport("user32")]
    public static partial nint GetDC(nint window);

    [LibraryImport("user32")]
    public static partial int ReleaseDC(nint window, nint dc);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);

    [LibraryImport("user32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool UpdateLayeredWindowIndirect(nint window, in LayeredUpdate update);

    [LibraryImport("user32", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32", EntryPoint = "DispatchMessageW")]
    public static partial nint DispatchMessage(in Message message);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool TranslateMessage(in Message message);

    [LibraryImport("user32", SetLastError = true)]
    public static partial uint MsgWaitForMultipleObjectsEx(uint count, nint* handles, uint milliseconds, uint wakeMask, uint flags);

    [LibraryImport("user32")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32")]
    public static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32")]
    public static partial nint SetCapture(nint window);

    [LibraryImport("user32")]
    public static partial nint GetCapture();

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReleaseCapture();

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out Point32 at);

    [LibraryImport("user32", EntryPoint = "LoadCursorW")]
    public static partial nint LoadCursor(nint instance, nint name);

    [LibraryImport("user32", EntryPoint = "LoadIconW")]
    public static partial nint LoadIcon(nint instance, nint name);

    [LibraryImport("user32")]
    public static partial nint SetCursor(nint cursor);

    [LibraryImport("user32", EntryPoint = "SetWindowLongPtrW")]
    public static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32", EntryPoint = "GetWindowLongPtrW")]
    public static partial nint GetWindowLongPtr(nint window, int index);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplayMonitors(nint dc, nint area, delegate* unmanaged<nint, nint, Rect32*, nint, int> visit, nint parameter);

    [LibraryImport("user32", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32", EntryPoint = "EnumDisplayDevicesW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplayDevices(char* device, uint index, DisplayDevice* result, uint flags);

    [LibraryImport("user32")]
    public static partial int GetSystemMetrics(int index);

    [LibraryImport("shcore")]
    public static partial int GetDpiForMonitor(nint monitor, int kind, out uint x, out uint y);

    [LibraryImport("user32")]
    public static partial uint GetDpiForWindow(nint window);

}

[StructLayout(LayoutKind.Sequential)]
internal struct BitmapHeader
{
    public uint Size;
    public int Width, Height;
    public ushort Planes, BitCount;
    public uint Compression, ImageSize;
    public int PixelsPerMeterX, PixelsPerMeterY;
    public uint ColorsUsed, ColorsImportant;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GlyphMetrics { public uint BoxWidth, BoxHeight; public Point32 Origin; public short CellX, CellY; }

[StructLayout(LayoutKind.Sequential)]
internal struct Matrix2 { public int M11, M12, M21, M22; }

internal static unsafe partial class Gdi32
{
    public const uint SRCCOPY = 0x00CC0020;

    [LibraryImport("gdi32")]
    public static partial nint CreateCompatibleDC(nint dc);

    [LibraryImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteDC(nint dc);

    [LibraryImport("gdi32")]
    public static partial nint CreateDIBSection(nint dc, in BitmapHeader header, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32")]
    public static partial nint SelectObject(nint dc, nint value);

    [LibraryImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DeleteObject(nint value);

    [LibraryImport("gdi32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BitBlt(nint target, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);

    [LibraryImport("gdi32", EntryPoint = "CreateFontW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateFont(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);

    [LibraryImport("gdi32", EntryPoint = "GetTextFaceW")]
    public static partial int GetTextFace(nint dc, int count, char* name);

    [LibraryImport("gdi32", EntryPoint = "GetOutlineTextMetricsW")]
    public static partial uint GetOutlineTextMetrics(nint dc, uint size, void* metrics);

    [LibraryImport("gdi32", EntryPoint = "GetGlyphIndicesW")]
    public static partial uint GetGlyphIndices(nint dc, char* text, int count, ushort* glyphs, uint flags);

    [LibraryImport("gdi32", EntryPoint = "GetGlyphOutlineW")]
    public static partial uint GetGlyphOutline(nint dc, uint glyph, uint format, out GlyphMetrics metrics, uint size, void* buffer, in Matrix2 matrix);
}

internal static partial class Dwm
{
    public const int TransitionsForceDisabled = 3, ExcludedFromPeek = 12, PassiveUpdateMode = 16, CornerPreference = 33, RedirectionBitmapAlpha = 39;

    [LibraryImport("dwmapi")]
    public static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);
}

[StructLayout(LayoutKind.Sequential)]
internal struct ProcessMemory
{
    public uint Size, PageFaults;
    public nuint PeakWorkingSet, WorkingSet, QuotaPeakPaged, QuotaPaged, QuotaPeakNonPaged, QuotaNonPaged, PageFile, PeakPageFile, PrivateUsage, PrivateWorkingSet;
    public ulong SharedCommit;
}

internal static partial class Kernel32
{
    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")]
    public static partial nint GetModuleHandle(nint name);

    [LibraryImport("kernel32")]
    public static partial nint GetCurrentProcess();

    [LibraryImport("kernel32")]
    public static partial int TerminateProcess(nint process, int result);

    /// <summary>A second name for a file on the same drive.</summary>
    [LibraryImport("kernel32", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int CreateHardLink(string name, string file, nint security);

    [LibraryImport("kernel32")]
    public static partial nint GetCurrentThread();

    [LibraryImport("kernel32")]
    public static partial int SetThreadPriority(nint thread, int priority);

    /// <summary>Windows lifts a thread a little for the moment when it wakes. Not any more after this, with <paramref name="never"/> = 1.</summary>
    [LibraryImport("kernel32")]
    public static partial int SetThreadPriorityBoost(nint thread, int never);

    [LibraryImport("kernel32")]
    public static unsafe partial int SetThreadInformation(nint thread, int kind, void* information, uint size);

    [LibraryImport("kernel32")]
    public static partial int QueryProcessCycleTime(nint process, out ulong beats);

    [LibraryImport("kernel32", EntryPoint = "K32GetProcessMemoryInfo", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetProcessMemoryInfo(nint process, ref ProcessMemory memory, uint size);
}
