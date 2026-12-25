using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Wsr.BadEvening;

/// <summary>What a bad evening needs from Windows.</summary>
internal static unsafe partial class Win
{
    public readonly record struct Place(int X, int Y, int Width, int Height);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct Time { public ushort Year, Month, DayOfWeek, Day, Hour, Minute, Second, Milliseconds; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct Mode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint Orientation, FixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency, A, B, C, D, E, F, G, H;
    }

    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int EnumDisplaySettingsW(string? device, int number, ref Mode mode);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string? device, ref Mode mode, nint window, uint flags, nint more);
    [LibraryImport("user32")] private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> visit, nint parameter);
    [LibraryImport("user32", EntryPoint = "GetClassNameW")] private static partial int GetClassName(nint window, char* text, int most);
    [LibraryImport("user32", EntryPoint = "GetWindowTextW")] private static partial int GetWindowText(nint window, char* text, int most);
    [LibraryImport("user32")] public static partial uint GetWindowThreadProcessId(nint window, out uint process);
    [LibraryImport("user32")] public static partial int IsWindowVisible(nint window);
    [LibraryImport("user32")] private static partial int GetWindowRect(nint window, out Rect place);
    [LibraryImport("user32", EntryPoint = "SendMessageTimeoutW")] public static partial nint SendMessageTimeout(nint window, uint message, nint w, nint l, uint flags, uint milliseconds, out nint answer);
    [LibraryImport("user32", EntryPoint = "PostMessageW")] public static partial int PostMessage(nint window, uint message, nint w, nint l);
    [LibraryImport("user32")] public static partial nint GetForegroundWindow();
    [LibraryImport("user32")] public static partial int SetForegroundWindow(nint window);
    [LibraryImport("user32")] public static partial uint GetGuiResources(nint process, uint kind);
    [LibraryImport("user32")] public static partial short GetAsyncKeyState(int key);
    [LibraryImport("user32")] private static partial void keybd_event(byte key, byte scan, uint flags, nuint extra);
    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW")] public static partial int SystemParametersInfo(uint action, uint w, nint l, uint how);
    [LibraryImport("user32")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32", EntryPoint = "CreateDesktopW", StringMarshalling = StringMarshalling.Utf16)] private static partial nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint security);
    [LibraryImport("user32")] private static partial nint OpenInputDesktop(uint flags, int inherit, uint access);
    [LibraryImport("user32")] private static partial int SwitchDesktop(nint desktop);
    [LibraryImport("user32")] private static partial int CloseDesktop(nint desktop);
    [LibraryImport("ntdll")] public static partial int NtSuspendProcess(nint process);
    [LibraryImport("ntdll")] public static partial int NtResumeProcess(nint process);
    [LibraryImport("kernel32")] public static partial int SetSystemTime(in Time time);
    [LibraryImport("user32")] public static partial int SetProcessDpiAwarenessContext(nint context);
    [LibraryImport("user32", EntryPoint = "ShowWindow")] public static partial int ShowWindow(nint window, int how);
    [LibraryImport("user32")] public static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [ThreadStatic] private static List<nint>? _found;

    [UnmanagedCallersOnly]
    private static int Visit(nint window, nint parameter)
    {
        _found!.Add(window);
        return 1;
    }

    public static List<nint> WindowsOf(uint process, string type)
    {
        _found = [];
        EnumWindows(&Visit, 0);
        return _found.FindAll(window =>
        {
            GetWindowThreadProcessId(window, out var owner);
            return owner == process && (type.Length == 0 || ClassOf(window) == type);
        });
    }

    public static string ClassOf(nint window)
    {
        var text = stackalloc char[128];
        return new string(text, 0, GetClassName(window, text, 128));
    }

    public static string TitleOf(nint window)
    {
        var text = stackalloc char[200];
        return new string(text, 0, GetWindowText(window, text, 200));
    }

    public static Place PlaceOf(nint window)
    {
        GetWindowRect(window, out var at);
        return new Place(at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top);
    }

    /// <summary>Milliseconds until the thread of this window has answered, -1 = not at all.</summary>
    public static double Answers(nint window, uint patience)
    {
        var began = Stopwatch.GetTimestamp();
        return SendMessageTimeout(window, 0, 0, 0, 0, patience, out _) == 0 ? -1 : Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    }

    public static (int Width, int Height) Screen => (GetSystemMetrics(0), GetSystemMetrics(1));

    public static List<(int Width, int Height)> Modes()
    {
        var modes = new List<(int, int)>();
        var mode = new Mode { Size = (ushort)Marshal.SizeOf<Mode>() };
        for (var i = 0; EnumDisplaySettingsW(null, i, ref mode) != 0; i++)
            if (!modes.Contains(((int)mode.PelsWidth, (int)mode.PelsHeight))) modes.Add(((int)mode.PelsWidth, (int)mode.PelsHeight));
        return modes;
    }

    public static int Show(int width, int height)
    {
        const int now = -1;
        const uint size = 0x180000;
        var mode = new Mode { Size = (ushort)Marshal.SizeOf<Mode>() };
        EnumDisplaySettingsW(null, now, ref mode);
        (mode.PelsWidth, mode.PelsHeight, mode.Fields) = ((uint)width, (uint)height, size);
        return ChangeDisplaySettingsExW(null, ref mode, 0, 0, 0);
    }

    /// <summary>Another desktop for a while, as for a question about administrator rights or the lock screen.</summary>
    public static bool OtherDesktop(int milliseconds)
    {
        const uint all = 0x10000000;
        var before = OpenInputDesktop(0, 0, all);
        var other = CreateDesktop("wsr-secure", 0, 0, 0, all, 0);
        if (before == 0 || other == 0) return false;
        var worked = SwitchDesktop(other) != 0;
        Thread.Sleep(milliseconds);
        SwitchDesktop(before);
        CloseDesktop(other);
        CloseDesktop(before);
        return worked;
    }

    public static void Key(int key, bool down) => keybd_event((byte)key, 0, down ? 0u : 2u, 0);

    public static void SetClock(DateTime utc)
    {
        var time = new Time { Year = (ushort)utc.Year, Month = (ushort)utc.Month, Day = (ushort)utc.Day, Hour = (ushort)utc.Hour, Minute = (ushort)utc.Minute, Second = (ushort)utc.Second, Milliseconds = (ushort)utc.Millisecond };
        SetSystemTime(time);
    }

    public static List<int> KeysDown() => [.. Enumerable.Range(8, 247).Where(key => GetAsyncKeyState(key) < 0)];
}
