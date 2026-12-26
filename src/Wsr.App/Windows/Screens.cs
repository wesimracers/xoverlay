using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;

namespace Wsr.App.Windows;

/// <summary>The monitors as Windows knows them now.</summary>
internal static unsafe class Screens
{
    private const uint InterfaceName = 1;
    private const int RawDpi = 2;

    public static List<Screen> All()
    {
        var found = new List<Screen>(4);
        var handle = GCHandle.Alloc(found);
        User32.EnumDisplayMonitors(0, 0, &Visit, GCHandle.ToIntPtr(handle));
        handle.Free();
        return found;
    }

    /// <summary>The whole desktop, the size of the first monitor and how many there are. So quick that it can be asked at every step while a window is dragged, and enough to see that they are others now.</summary>
    public static (Box Desktop, int Width, int Height, int Count) InShort()
    {
        const int width = 0, height = 1, left = 76, top = 77, allWidth = 78, allHeight = 79, monitors = 80;
        return (new Box(User32.GetSystemMetrics(left), User32.GetSystemMetrics(top), User32.GetSystemMetrics(allWidth), User32.GetSystemMetrics(allHeight)),
            User32.GetSystemMetrics(width), User32.GetSystemMetrics(height), User32.GetSystemMetrics(monitors));
    }

    public static Screen Primary(List<Screen> all) => all.Find(screen => screen.Primary) ?? (all.Count > 0 ? all[0] : new Screen(0, "", new Box(0, 0, 1920, 1080), new Box(0, 0, 1920, 1040), true, 1, float.NaN));

    /// <summary>"\\.\DISPLAY1": the number of its socket, as the graphics card knows it. Empty when it is gone.</summary>
    public static string SocketOf(Screen screen)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        return User32.GetMonitorInfo(screen.Handle, ref info) ? new string(info.Device) : "";
    }

    [UnmanagedCallersOnly]
    private static int Visit(nint monitor, nint dc, Rect32* area, nint parameter)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (GCHandle.FromIntPtr(parameter).Target is List<Screen> found && User32.GetMonitorInfo(monitor, ref info))
        {
            var scale = User32.GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96f : 1f;
            // Televisions, projectors and adapters often report nonsense, which would make text tiny or huge.
            var pitch = User32.GetDpiForMonitor(monitor, RawDpi, out var raw, out _) == 0 && raw is > 30 and < 400 ? 25.4f / raw : float.NaN;
            found.Add(new Screen(monitor, PathOf(info.Device), ToBox(info.Monitor), ToBox(info.Work), (info.Flags & 1) != 0, scale, pitch));
        }
        return 1;
    }

    /// <summary>The path of the monitor itself. "\\.\DISPLAY1" is only the number of the socket and changes.</summary>
    private static string PathOf(char* device)
    {
        var display = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        return User32.EnumDisplayDevices(device, 0, &display, InterfaceName) ? new string(display.Id) : new string(device);
    }

    private static Box ToBox(Rect32 r) => Box.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
}
