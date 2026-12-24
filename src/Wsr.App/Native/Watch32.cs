using System.Runtime.InteropServices;

namespace Wsr.App.Native;

/// <summary>Watching the windows of other programs.</summary>
internal static unsafe partial class User32
{
    public const uint EVENT_SYSTEM_FOREGROUND = 3, EVENT_SYSTEM_DESKTOPSWITCH = 0x20, EVENT_OBJECT_SHOW = 0x8002, WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;

    [LibraryImport("user32")]
    public static partial nint SetWinEventHook(uint first, uint last, nint module, delegate* unmanaged<nint, uint, nint, int, int, uint, uint, void> happened, uint process, uint thread, uint flags);

    [LibraryImport("user32")]
    public static partial int UnhookWinEvent(nint hook);

    [LibraryImport("user32")]
    public static partial nint GetAncestor(nint window, uint which);

    [LibraryImport("user32")]
    public static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(nint window);

    [LibraryImport("user32")]
    public static partial int GetWindowRect(nint window, out Rect32 place);

    [LibraryImport("user32", EntryPoint = "GetClassNameW")]
    public static partial int GetClassName(nint window, char* text, int length);

    [LibraryImport("user32", EntryPoint = "GetWindowTextW")]
    public static partial int GetWindowText(nint window, char* text, int length);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindowAsync(nint window, int command);

    [LibraryImport("user32")]
    public static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32")]
    public static partial int GetLastInputInfo(ref LastInput info);

    [LibraryImport("user32", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SystemParametersInfo(uint action, uint number, nint value, uint flags);
}

[StructLayout(LayoutKind.Sequential)]
internal struct LastInput { public uint Size, Tick; }

internal static unsafe partial class Kernel32
{
    [LibraryImport("kernel32")]
    public static partial nint OpenProcess(uint rights, int inherit, uint process);

    [LibraryImport("kernel32", EntryPoint = "QueryFullProcessImageNameW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool QueryFullProcessImageName(nint process, uint flags, char* path, ref uint length);

    [LibraryImport("kernel32")]
    public static partial uint WaitForSingleObject(nint handle, uint milliseconds);

    /// <summary>Times in units of 100 nanoseconds since 1601.</summary>
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetProcessTimes(nint process, out long started, out long ended, out long inWindows, out long inProgram);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GlobalMemoryStatusEx(ref MemoryStatus status);

    /// <summary>Times in units of 100 nanoseconds since 1601.</summary>
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetProcessTimes(nint process, out long started, out long ended, out long inWindows, out long inProgram);
}

/// <summary>Load is the share of the whole memory that is in use, percent.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct MemoryStatus { public uint Size, Load; public ulong Total, Free, TotalPages, FreePages, TotalVirtual, FreeVirtual, FreeExtended; }

/// <summary>One program in Windows' list of all that run; the threads of it follow, then the next one. Times are in units of 100 ns.</summary>
[StructLayout(LayoutKind.Explicit)]
internal unsafe struct ProcessTimes
{
    [FieldOffset(0)] public uint Next;
    [FieldOffset(40)] public long User;
    [FieldOffset(48)] public long Kernel;
    [FieldOffset(56)] public ushort NameBytes;
    [FieldOffset(64)] public char* Name;
    [FieldOffset(80)] public nint Id;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ProcessEntry
{
    public uint Size, Usage, Id;
    public nuint DefaultHeap;
    public uint Module, Threads, Parent;
    public int Priority;
    public uint Flags;
    public fixed char File[260];
}

/// <summary>Which programs run, from one look at Windows' own list. Quick and without garbage, because it happens every second while no game runs.</summary>
internal static unsafe partial class Programs
{
    private const uint LimitedInformation = 0x1000;

    [LibraryImport("kernel32")]
    private static partial nint CreateToolhelp32Snapshot(uint what, uint process);

    [LibraryImport("kernel32", EntryPoint = "Process32FirstW")]
    private static partial int First(nint list, ProcessEntry* entry);

    [LibraryImport("kernel32", EntryPoint = "Process32NextW")]
    private static partial int Next(nint list, ProcessEntry* entry);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);

    /// <param name="names">Names without ".exe".</param>
    public static bool Runs(IReadOnlyList<string> names) => FirstOf(names, null);

    /// <summary>Those of the names that run now, from one look.</summary>
    public static IReadOnlyCollection<string> Running(IReadOnlyList<string> names)
    {
        var found = new HashSet<string>();
        FirstOf(names, found);
        return found;
    }

    /// <summary>Stops at the first one, unless all are to be collected.</summary>
    private static bool FirstOf(IReadOnlyList<string> names, HashSet<string>? all)
    {
        const uint processes = 2;
        var list = CreateToolhelp32Snapshot(processes, 0);
        if (list is 0 or -1) return false;
        try
        {
            var entry = new ProcessEntry { Size = (uint)sizeof(ProcessEntry) };
            for (var more = First(list, &entry); more != 0; more = Next(list, &entry))
            {
                var file = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(entry.File);
                if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
                for (var i = 0; i < names.Count; i++)
                {
                    if (!file.Equals(names[i], StringComparison.OrdinalIgnoreCase)) continue;
                    if (all is null) return true;
                    all.Add(names[i]);
                }
            }
            return all is { Count: > 0 };
        }
        finally
        {
            CloseHandle(list);
        }
    }

    [LibraryImport("ntdll")]
    private static partial int NtQuerySystemInformation(int what, byte* answer, uint size, out uint needed);

    /// <summary>
    /// How much of the processor every other program has used since it began, by its name without ".exe". Several of one name are
    /// added up. Windows needs a few milliseconds for it: only for the background thread. Empty when it gives no answer.
    /// </summary>
    public static Dictionary<string, TimeSpan> Times()
    {
        const int processes = 5, tooSmall = unchecked((int)0xC0000004);
        var times = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
        var size = 1u << 20;
        // Between two questions more programs can have begun.
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var answer = (byte*)NativeMemory.Alloc(size);
            try
            {
                var result = NtQuerySystemInformation(processes, answer, size, out var needed);
                if (result == tooSmall)
                {
                    size = Math.Max(needed, size) + (1u << 18);
                    continue;
                }
                if (result == 0) Add(times, answer);
                return times;
            }
            finally
            {
                NativeMemory.Free(answer);
            }
        }
        return times;
    }

    private static void Add(Dictionary<string, TimeSpan> times, byte* list)
    {
        const int idle = 0;
        while (true)
        {
            var program = (ProcessTimes*)list;
            if (program->Id != idle && program->Id != Environment.ProcessId && program->Name != null)
            {
                var name = new ReadOnlySpan<char>(program->Name, program->NameBytes / sizeof(char));
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
                var key = name.ToString();
                times[key] = times.GetValueOrDefault(key) + new TimeSpan(program->User + program->Kernel);
            }
            if (program->Next == 0) return;
            list += program->Next;
        }
    }

    /// <summary>Full path of a program, empty when Windows does not tell, for example because it has more rights than we do.</summary>
    public static string PathOf(uint process)
    {
        var handle = Kernel32.OpenProcess(LimitedInformation, 0, process);
        if (handle == 0) return "";
        var text = stackalloc char[1024];
        var length = 1024u;
        var found = Kernel32.QueryFullProcessImageName(handle, 0, text, ref length);
        CloseHandle(handle);
        return found ? new string(text, 0, (int)length) : "";
    }

    /// <summary>For how many seconds it runs. Infinity when Windows does not tell.</summary>
    public static double AgeOf(uint process)
    {
        var handle = Kernel32.OpenProcess(LimitedInformation, 0, process);
        if (handle == 0) return double.PositiveInfinity;
        var known = Kernel32.GetProcessTimes(handle, out var started, out _, out _, out _);
        CloseHandle(handle);
        return known ? (DateTime.UtcNow.ToFileTimeUtc() - started) / 1e7 : double.PositiveInfinity;
    }

    /// <summary>Watches a program until it ends. The handle must be closed with <see cref="Release"/>.</summary>
    public static nint Watch(uint process)
    {
        const uint synchronize = 0x100000;
        return Kernel32.OpenProcess(synchronize, 0, process);
    }

    public static bool HasEnded(nint watched) => watched == 0 || Kernel32.WaitForSingleObject(watched, 0) == 0;

    /// <summary>Returns at once when there is no such program (any more).</summary>
    public static void WaitForEnd(uint process, uint milliseconds)
    {
        var watched = Watch(process);
        if (watched != 0) Kernel32.WaitForSingleObject(watched, milliseconds);
        Release(watched);
    }

    public static void Release(nint watched)
    {
        if (watched != 0) CloseHandle(watched);
    }
}
