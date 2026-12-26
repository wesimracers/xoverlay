using System.Net;
using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Net;

/// <summary>Which program of this PC waits for calls at a port: "Another program" helps nobody who has to close it.</summary>
internal static unsafe partial class PortHolder
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Listener
    {
        public uint State, Address, Port, OtherAddress, OtherPort, Process;
    }

    /// <summary>Its name, for the driver. Empty when Windows does not say.</summary>
    public static string Of(int port)
    {
        const uint inet = 2, tooSmall = 122;
        const int listeners = 3;
        uint size = 0;
        if (GetExtendedTcpTable(null, ref size, 0, inet, listeners, 0) != tooSmall) return "";
        // Between the two calls others may have opened a port as well.
        size += 4096;
        var table = new byte[size];
        fixed (byte* start = table)
        {
            if (GetExtendedTcpTable(start, ref size, 0, inet, listeners, 0) != 0) return "";
            var all = new ReadOnlySpan<Listener>(start + sizeof(uint), *(int*)start);
            foreach (ref readonly var one in all)
                if ((ushort)IPAddress.NetworkToHostOrder((short)one.Port) == port) return NameOf(Path.GetFileNameWithoutExtension(Programs.PathOf(one.Process)));
        }
        return "";
    }

    private static string NameOf(string program) => program.Equals("OverlayApp", StringComparison.OrdinalIgnoreCase) ? "The old Overlay Manager" : program;

    [LibraryImport("iphlpapi")]
    private static partial uint GetExtendedTcpTable(byte* table, ref uint size, int ordered, uint family, int kind, uint reserved);
}
