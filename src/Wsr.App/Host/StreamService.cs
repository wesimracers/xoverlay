using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Wsr.App.Guard;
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
