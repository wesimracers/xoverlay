using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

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

/// <summary>Finds the files of Overlay Manager and InputForge. Both can also run from any folder with their settings beside them.</summary>
internal sealed class OldApps(string folder, Func<byte[], (ButtonSettings?, IReadOnlyList<string>)> readInputForge) : IOldApps
{
    private readonly string _marks = Path.Combine(folder, "marks.json");

    public IReadOnlyList<string> Folders =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OverlayApp", "Settings"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "InputForge"),
        .. RunsFrom("OverlayApp"), .. RunsFrom("InputForge"),
    ];

    public (ButtonSettings? Settings, IReadOnlyList<string> Notes) ReadInputForge(byte[] file) => readInputForge(file);

    public void Keep(IReadOnlyList<DriverMark> marks)
    {
        var all = SafeFile.Read(_marks, bytes => JsonSerializer.Deserialize(bytes, MarksJson.Default.ListDriverMark)) ?? [];
        all.AddRange(marks.Where(mark => !all.Exists(known => known.Sim == mark.Sim && known.DriverId == mark.DriverId)));
        try
        {
            SafeFile.Write(_marks, JsonSerializer.SerializeToUtf8Bytes(all, MarksJson.Default.ListDriverMark));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("keeping marked drivers", error);
        }
    }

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

[JsonSerializable(typeof(List<DriverMark>))]
internal sealed partial class MarksJson : JsonSerializerContext;

/// <summary>Stands in for the engineer, the sign-in, the shared data and the secret store until their own parts are connected in <see cref="Parts"/>.</summary>
internal sealed class NotConnectedYet : IEngineerDesk, IPlanSignIn, IDataHome, ISecretStore
{
    private readonly Dictionary<string, string> _secrets = [];

    public Crew Crew { get; } = new("Windows voice", "", "", "", "");
    public IReadOnlyList<(string Id, string Title)> Voices => [];
    public IReadOnlyList<(string Id, string Title)> Microphones => [];
    public IReadOnlyList<(string Id, string Title)> Speakers => [];
    public (decimal Session, decimal Month) Spent => default;
    public void TryKey(string service)
    {
    }

    public string KeyNote(string service) => "";
    public void SayHello()
    {
    }

    public bool SignedIn => false;
    public string Note => "";
    public void Begin()
    {
    }

    public void SignOut()
    {
    }

    public IReadOnlyList<WindowsUser> OtherUsers => [];
    public Sharing Now => Sharing.Nobody;
    public string Change(Sharing wish) => "";

    public bool Has(string name) => _secrets.ContainsKey(name);
    public string? Read(string name) => _secrets.GetValueOrDefault(name);

    public void Write(string name, string? value)
    {
        if (value is null) _secrets.Remove(name);
        else _secrets[name] = value;
    }
}
