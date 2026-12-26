using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wsr.App.Guard;
using Wsr.App.Native;
using Wsr.Core.Chat;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <summary>Starts the stream with one press, on the page or on the wheel.</summary>
internal sealed class StreamService(StreamDesk desk) : IAppService
{
    public string Name => "Stream";
    public string Page => "Stream and phone";
    public ServiceState State => desk.Works ? new ServiceState(Health.Good, "Everything for your stream is starting") : ServiceState.Off;

    public void Apply(AppSettings settings)
    {
    }

    public void Check()
    {
    }

    public bool Handle(AppCommand command)
    {
        if (command.Kind != CommandKind.StartStream) return false;
        // Its windows are welcome, also in a race.
        QuietRace.DriverStarts();
        desk.Start();
        return true;
    }

    public void Dispose()
    {
    }

    /// <summary>Its installer writes down where it is. Null = there is none, or somebody has only unpacked it.</summary>
    public static string? FindObs()
    {
        using var entry = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\OBS Studio");
        return entry?.GetValue("") is string { Length: > 0 } folder && Path.Combine(folder, @"bin\64bit\obs64.exe") is var file && File.Exists(file) ? file : null;
    }

    public static ObsSetup ReadSetup() => ObsSetup.Read(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio"), LinkWords());

    /// <summary>With what his own link starts OBS: some cameras in the browser of OBS work only with a switch that stands there.</summary>
    private static string LinkWords()
    {
        foreach (var menu in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs })
        {
            var folder = Environment.GetFolderPath(menu);
            if (folder.Length == 0 || !Directory.Exists(folder)) continue;
            try
            {
                foreach (var link in Directory.EnumerateFiles(folder, "OBS Studio*.lnk", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 3 }))
                    if (ArgumentsIn(link) is { Length: > 0 } words) return words;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ExternalException)
            {
                Log.Warn($"the link of OBS cannot be read: {error.GetType().Name}");
            }
        }
        return "";
    }

    internal static unsafe string ArgumentsIn(string path)
    {
        const int most = 1024;
        Guid shellLink = new("00021401-0000-0000-C000-000000000046"), linkFace = new("000214F9-0000-0000-C000-000000000046"), fileFace = new("0000010B-0000-0000-C000-000000000046");
        nint link = Com.Create(shellLink, linkFace), file = 0;
        try
        {
            file = Com.Query(link, fileFace);
            fixed (char* place = path) Com.Check(((delegate* unmanaged<nint, char*, int, int>)Com.Method(file, 5))(file, place, 0));
            var text = stackalloc char[most];
            Com.Check(((delegate* unmanaged<nint, char*, int, int>)Com.Method(link, 10))(link, text, most));
            return new string(text);
        }
        finally
        {
            Com.Release(ref file);
            Com.Release(ref link);
        }
    }

    /// <summary>It finds its own files only from its own folder.</summary>
    public static string StartObs(string file, string arguments)
    {
        try
        {
            QuietRace.DriverStarts();
            Process.Start(new ProcessStartInfo(file, arguments) { WorkingDirectory = Path.GetDirectoryName(file)!, UseShellExecute = false })?.Dispose();
            return "";
        }
        catch (Win32Exception error)
        {
            Log.Warn($"starting OBS failed: {error.NativeErrorCode}");
            return "Windows did not start OBS. Is it still there?";
        }
    }
}
