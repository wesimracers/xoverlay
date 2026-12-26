using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Wsr.App.Native;

/// <summary>
/// Holds a script and everything that it starts, so that all of it can be ended together when it takes too long. A script that ends by itself leaves running what it has started: that is often what it was written for.
/// </summary>
internal sealed partial class Leash : IDisposable
{
    private nint _job = CreateJobObject(0, null);

    public void Add(Process process)
    {
        // One that has ended already cannot be held, and needs no holding.
        AssignProcessToJobObject(_job, process.Handle);
    }

    public void EndAll() => TerminateJobObject(_job, 1);

    public void Dispose()
    {
        if (_job != 0) CloseHandle(_job);
        _job = 0;
    }

    /// <summary>Text as the old command line writes it in the language of this Windows.</summary>
    public static unsafe string OfTheCommandLine(ReadOnlySpan<byte> text)
    {
        const uint commandLine = 1;
        if (text.IsEmpty) return "";
        fixed (byte* from = text)
        {
            var letters = new char[MultiByteToWideChar(commandLine, 0, from, text.Length, null, 0)];
            fixed (char* to = letters) return new string(letters, 0, MultiByteToWideChar(commandLine, 0, from, text.Length, to, letters.Length));
        }
    }

    [LibraryImport("kernel32", EntryPoint = "CreateJobObjectW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObject(nint security, string? name);

    [LibraryImport("kernel32")]
    private static partial int AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32")]
    private static partial int TerminateJobObject(nint job, uint code);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("kernel32")]
    private static unsafe partial int MultiByteToWideChar(uint page, uint flags, byte* text, int bytes, char* letters, int room);
}

/// <summary>A folder that leads to another one on this PC. For this kind of link nobody needs an administrator.</summary>
internal static partial class Junction
{
    public static unsafe void Make(string place, string target)
    {
        const uint write = 0x40000000, everybody = 7, existing = 3, folderItself = 0x02200000, setLink = 0x900A4, mark = 0xA0000003;
        // Windows would make one, and it would lead to nowhere.
        if (target.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(target).DriveType == DriveType.Network) throw new IOException("Such a link cannot lead to a folder in the network.");
        // Windows wants its own way of writing for the place, and a second one for people.
        var (real, shown) = (@"\??\" + target, target);
        var (first, second) = (real.Length * sizeof(char), shown.Length * sizeof(char));
        var data = new byte[8 + 8 + first + 2 + second + 2];
        BinaryPrimitives.WriteUInt32LittleEndian(data, mark);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), (ushort)(data.Length - 8));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)first);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), (ushort)(first + 2));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(14), (ushort)second);
        Encoding.Unicode.GetBytes(real, data.AsSpan(16));
        Encoding.Unicode.GetBytes(shown, data.AsSpan(16 + first + 2));
        Directory.CreateDirectory(place);
        var folder = CreateFile(place, write, everybody, 0, existing, folderItself, 0);
        var error = folder == -1 ? Marshal.GetLastPInvokeError() : 0;
        if (error == 0)
        {
            fixed (byte* start = data)
                if (DeviceIoControl(folder, setLink, start, (uint)data.Length, null, 0, out _, 0) == 0) error = Marshal.GetLastPInvokeError();
            CloseHandle(folder);
        }
        if (error == 0) return;
        // Not an empty folder in the place of a link.
        Directory.Delete(place);
        throw new IOException(new Win32Exception(error).Message);
    }

    [LibraryImport("kernel32", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateFile(string name, uint access, uint share, nint security, uint how, uint flags, nint template);

    [LibraryImport("kernel32", SetLastError = true)]
    private static unsafe partial int DeviceIoControl(nint handle, uint what, byte* data, uint size, byte* answer, uint room, out uint got, nint overlapped);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);
}

/// <summary>This visit of the driver to his PC.</summary>
internal static partial class Visit
{
    /// <summary>When he has signed in, as a text that is another one the next time. A restart of the PC is no good mark: with its quick start Windows only sleeps.</summary>
    public static unsafe string Began()
    {
        const int now = -1, info = 24;
        if (WTSQuerySessionInformation(0, now, info, out var data, out var size) == 0) return "";
        try
        {
            // Five times stand at its end: connected, left, last input, signed in, now.
            return size < 40 ? "" : new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddTicks(*(long*)(data + (int)size - 16)).ToString("yyyy-MM-dd HH:mm:ss");
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    [LibraryImport("wtsapi32", EntryPoint = "WTSQuerySessionInformationW")]
    private static partial int WTSQuerySessionInformation(nint server, int session, int kind, out nint data, out uint size);

    [LibraryImport("wtsapi32")]
    private static partial void WTSFreeMemory(nint data);
}
