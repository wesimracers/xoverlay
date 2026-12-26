using System.Runtime.InteropServices;
using Wsr.Core.Games;

namespace Wsr.App.Games;

/// <summary>
/// Memory a game shares under a name, opened for reading only. Windows keeps it alive, with its last content, as long as
/// anybody holds it: close it when the game has gone.
/// </summary>
/// <param name="name">For example "Local\IRSDKMemMapFileName".</param>
/// <param name="newsEvent">The event the game sets after writing, if it has a useful one.</param>
internal sealed unsafe partial class SharedMemory(string name, string? newsEvent = null) : IGameMemory
{
    private const uint ReadMemory = 4, WaitFor = 0x00100000;
    private nint _mapping;
    private byte* _start;
    private int _length;

    public bool IsOpen => _start != null;

    public ReadOnlySpan<byte> Bytes => new(_start, _length);

    public nint NewsEvent { get; private set; }

    public bool TryOpen()
    {
        if (IsOpen) return true;
        _mapping = OpenFileMapping(ReadMemory, false, name);
        if (_mapping == 0) return false;
        _start = MapViewOfFile(_mapping, ReadMemory, 0, 0, 0);
        if (_start == null || VirtualQuery(_start, out var region, (nuint)sizeof(Region)) == 0)
        {
            Close();
            return false;
        }
        _length = (int)Math.Min(region.Size, int.MaxValue);
        if (newsEvent is not null) NewsEvent = OpenEvent(WaitFor, false, newsEvent);
        return true;
    }

    public void Close()
    {
        if (_start != null) UnmapViewOfFile(_start);
        if (_mapping != 0) CloseHandle(_mapping);
        if (NewsEvent != 0) CloseHandle(NewsEvent);
        _start = null;
        (_length, _mapping, NewsEvent) = (0, 0, 0);
    }

    public void Dispose() => Close();

    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        public nint Start, AllocationStart;
        public uint AllocationProtection;
        public ushort Partition;
        public nuint Size;
        public uint State, Protection, Kind;
    }

    [LibraryImport("kernel32", EntryPoint = "OpenFileMappingW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenFileMapping(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, string name);

    [LibraryImport("kernel32")]
    private static partial byte* MapViewOfFile(nint mapping, uint access, uint offsetHigh, uint offsetLow, nuint length);

    [LibraryImport("kernel32")]
    private static partial nuint VirtualQuery(void* address, out Region region, nuint size);

    [LibraryImport("kernel32")]
    private static partial int UnmapViewOfFile(void* start);

    [LibraryImport("kernel32", EntryPoint = "OpenEventW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenEvent(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, string name);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);
}
