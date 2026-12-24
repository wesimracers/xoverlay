using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Drawing;

namespace Wsr.App.Windows;

/// <param name="Scale">1.0 at 100% in the Windows display settings.</param>
internal sealed record ScreenInfo(nint Handle, Box Area, Box Work, bool Primary, float Scale);

/// <summary>The monitors as Windows knows them now.</summary>
internal static unsafe class Screens
{
    public static List<ScreenInfo> All()
    {
        var found = new List<ScreenInfo>(4);
        var handle = GCHandle.Alloc(found);
        User32.EnumDisplayMonitors(0, 0, &Visit, GCHandle.ToIntPtr(handle));
        handle.Free();
        return found;
    }

    public static ScreenInfo Primary() => All() is { Count: > 0 } all ? all.Find(screen => screen.Primary) ?? all[0] : new ScreenInfo(0, new Box(0, 0, 1920, 1080), new Box(0, 0, 1920, 1040), true, 1);

    [UnmanagedCallersOnly]
    private static int Visit(nint monitor, nint dc, Rect32* area, nint parameter)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (GCHandle.FromIntPtr(parameter).Target is List<ScreenInfo> found && User32.GetMonitorInfo(monitor, ref info))
        {
            var scale = User32.GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96f : 1f;
            found.Add(new ScreenInfo(monitor, ToBox(info.Monitor), ToBox(info.Work), (info.Flags & 1) != 0, scale));
        }
        return 1;
    }

    private static Box ToBox(Rect32 r) => Box.FromEdges(r.Left, r.Top, r.Right, r.Bottom);
}
