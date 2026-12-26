using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Buttons;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;

namespace Wsr.App.Host;

/// <summary>Monitors and fonts for the settings pages. A page asks on every mouse move, so the answers are kept for a while.</summary>
internal sealed unsafe partial class Desktop : IDesktop
{
    private const uint TrueType = 4;
    private List<Screen> _screens = [];
    private long _looked = long.MinValue;

    public IReadOnlyList<Screen> Screens
    {
        get
        {
            if (_screens.Count > 0 && Environment.TickCount64 - _looked < 2000) return _screens;
            _looked = Environment.TickCount64;
            var all = Windows.Screens.All();
            var game = Windows.Screens.Primary(all);
            return _screens = [game, .. all.Where(screen => screen != game)];
        }
    }

    public IReadOnlyList<string> Fonts => field ??= Installed();

    private static string[] Installed()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var handle = GCHandle.Alloc(names);
        var dc = Gdi32.CreateCompatibleDC(0);
        const byte everyAlphabet = 1;
        var wanted = new LogFont { CharSet = everyAlphabet };
        EnumFontFamiliesEx(dc, &wanted, &Visit, GCHandle.ToIntPtr(handle), 0);
        Gdi32.DeleteDC(dc);
        handle.Free();
        return [.. names];
    }

    [UnmanagedCallersOnly]
    private static int Visit(LogFont* font, nint metrics, uint type, nint parameter)
    {
        // Our text engine reads outlines. Names with "@" are the same fonts turned for vertical writing.
        if ((type & TrueType) != 0 && font->Name[0] is not ('@' or '\0') && GCHandle.FromIntPtr(parameter).Target is SortedSet<string> names) names.Add(new string(&font->Name.First));
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        public FaceName Name;
    }

    [InlineArray(32)]
    private struct FaceName
    {
        public char First;
    }

    [LibraryImport("gdi32", EntryPoint = "EnumFontFamiliesExW")]
    private static partial int EnumFontFamiliesEx(nint dc, LogFont* wanted, delegate* unmanaged<LogFont*, nint, uint, nint, int> visit, nint parameter, uint flags);
}

/// <summary>Finds the files of Overlay Manager and InputForge. Settings beside the program count first, as in the old apps themselves.</summary>
internal sealed class OldApps(Func<byte[], (ButtonSettings?, IReadOnlyList<string>)> readInputForge, Action<IReadOnlyList<DriverMark>> keep) : IOldApps
{
    public IReadOnlyList<string> Folders
    {
        get
        {
            string[] inputForge = [.. RunsFrom("InputForge"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InputForge")];
            return [.. RunsFrom("OverlayApp"), .. inputForge.SelectMany(StartedFrom), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OverlayApp", "Settings"), .. inputForge];
        }
    }

    /// <summary>The widget with which Overlay Manager shows his pulse, empty = none.</summary>
    public string Widget => Folders.Select(OldFiles.Read).OfType<OldFiles>().Select(OldImport.WidgetIn).FirstOrDefault(widget => widget.Length > 0) ?? "";

    public string Chat
    {
        get
        {
            try
            {
                return File.ReadAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OverlayRaceChat", "settings.json"));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return "";
            }
        }
    }

    /// <summary>Whoever starts Overlay Manager with a button of InputForge need not have it running now.</summary>
    private static IEnumerable<string> StartedFrom(string inputForge)
    {
        try
        {
            return InputForgeImport.OverlayFolders(File.ReadAllBytes(Path.Combine(inputForge, "config.json"))).Select(Environment.ExpandEnvironmentVariables);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public (ButtonSettings? Settings, IReadOnlyList<string> Notes) ReadInputForge(byte[] file) => readInputForge(file);

    public void Keep(IReadOnlyList<DriverMark> marks) => keep(marks);

    private static List<string> RunsFrom(string program)
    {
        var folders = new List<string>();
        foreach (var process in Process.GetProcessesByName(program))
        {
            try
            {
                if (Path.GetDirectoryName(process.MainModule?.FileName) is { } found) folders.Add(found);
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                // It runs with other rights, or has just ended.
            }
            process.Dispose();
        }
        return folders;
    }
}
