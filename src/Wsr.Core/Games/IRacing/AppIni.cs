using Wsr.Core.Util;

namespace Wsr.Core.Games.IRacing;

/// <summary>iRacing's own settings file, Documents\iRacing\app.ini. We only look into it to explain why something is missing; we never write it.</summary>
public static class AppIni
{
    public static string UsualPlace => Path.Combine(IRacingFolder.Place, "app.ini");

    /// <summary>What the driver has to do when iRacing runs but gives no data, null when this file is not the reason.</summary>
    public static string? WhyNoData(string file) => IsOff(file, "irsdkEnableMem")
        ? @"iRacing is set to give no data to other programs. Close iRacing, open app.ini in Documents\iRacing, change irsdkEnableMem to 1 and start iRacing again."
        : null;

    /// <summary>The same for iRacing's telemetry files.</summary>
    public static string? WhyNoFiles(string file) => IsOff(file, "irsdkEnableDisk")
        ? @"iRacing is set to write no telemetry files. Close iRacing, open app.ini in Documents\iRacing, change irsdkEnableDisk to 1 and start iRacing again."
        : null;

    /// <summary>The same for the setup on the car.</summary>
    public static string? WhyNoSetup(string file) => IsOff(file, "irsdkLogSetup")
        ? @"iRacing is set to keep your setup to itself, so nothing can be compared. Close iRacing, open app.ini in Documents\iRacing, change irsdkLogSetup to 1 and start iRacing again."
        : null;

    /// <summary>Lines look like "irsdkEnableMem=1   ; Enable memory telemetry".</summary>
    private static bool IsOff(string file, string name)
    {
        try
        {
            if (!File.Exists(file)) return false;
            // The game writes this file when it starts, which is when we look: never stand in its way.
            using var lines = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            while (lines.ReadLine() is { } line)
            {
                var text = line.AsSpan().TrimStart();
                if (!text.StartsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
                var value = text[name.Length..].TrimStart();
                if (value.StartsWith("=")) return value[1..].TrimStart().StartsWith("0");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("app.ini", error);
        }
        return false;
    }
}
