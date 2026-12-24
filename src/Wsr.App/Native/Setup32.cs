using System.Runtime.InteropServices;

namespace Wsr.App.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct SystemPower { public byte OnMains, Battery, Percent, Saving; public uint SecondsLeft, SecondsFull; }

/// <summary>Around the program itself: starting, ending, asking, the state of the PC.</summary>
internal static unsafe partial class Kernel32
{
    /// <summary>What Windows may put into its own crash report. 1 = not our memory: it can hold keys.</summary>
    [LibraryImport("kernel32")]
    public static partial int WerSetFlags(uint flags);

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetSystemPowerStatus(out SystemPower power);
}

internal static unsafe partial class User32
{
    /// <summary>The program the user has just started lends another one its right to come to the front.</summary>
    [LibraryImport("user32")]
    public static partial int AllowSetForegroundWindow(uint process);

    [LibraryImport("user32", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int MessageBox(nint window, string text, string title, uint kind);
}

internal static unsafe partial class Advapi32
{
    /// <summary>Gives a folder an owner and a list of people. Everything below follows and loses every list of its own.</summary>
    [LibraryImport("advapi32", EntryPoint = "TreeResetNamedSecurityInfoW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int TreeResetSecurity(string name, int kind, uint what, byte* owner, byte* group, byte* people, byte* audit, int keepOwnLists, nint progress, int callWhen, nint args);
}

/// <summary>Windows' own log.</summary>
internal static unsafe partial class WindowsLog
{
    [LibraryImport("wevtapi", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint EvtQuery(nint session, string path, string query, uint flags);

    [LibraryImport("wevtapi")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtNext(nint results, uint size, nint* entries, uint timeout, uint flags, out uint found);

    [LibraryImport("wevtapi")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EvtRender(nint context, nint entry, uint what, uint size, void* buffer, out uint used, out uint properties);

    [LibraryImport("wevtapi")]
    private static partial int EvtClose(nint handle);

    /// <summary>The newest entry about a crash of this program since then, as XML. Null when there is none.</summary>
    public static string? LastCrash(string program, DateTimeOffset since)
    {
        const uint channel = 1, newestFirst = 0x200, asXml = 1, wait = 2000;
        if (program.Contains('\'')) return null;
        var ours = $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[@SystemTime>='{since.UtcDateTime:yyyy-MM-ddTHH:mm:ss}Z']] and EventData[Data='{program}']]";
        var results = EvtQuery(0, "Application", ours, channel | newestFirst);
        if (results == 0) return null;
        nint entry = 0;
        try
        {
            if (!EvtNext(results, 1, &entry, wait, 0, out var found) || found == 0) return null;
            EvtRender(0, entry, asXml, 0, null, out var size, out _);
            var text = new char[size / sizeof(char)];
            fixed (char* start = text) return EvtRender(0, entry, asXml, size, start, out _, out _) ? new string(text).TrimEnd('\0') : null;
        }
        finally
        {
            if (entry != 0) EvtClose(entry);
            EvtClose(results);
        }
    }
}
