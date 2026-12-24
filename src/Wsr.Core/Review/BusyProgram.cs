namespace Wsr.Core.Review;

/// <summary>Which other program needed the processor most between two looks at Windows' list, in words a driver knows.</summary>
public static class BusyProgram
{
    /// <summary>Cores of the processor. Less than half a one disturbs no game.</summary>
    private const double Much = 0.5;

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MsMpEng"] = "Windows' virus scanner", ["MpDefenderCoreService"] = "Windows' virus scanner", ["TiWorker"] = "Windows Update", ["TrustedInstaller"] = "Windows Update", ["MoUsoCoreWorker"] = "Windows Update",
        ["SearchIndexer"] = "The search of Windows", ["SearchProtocolHost"] = "The search of Windows", ["SearchFilterHost"] = "The search of Windows", ["CompatTelRunner"] = "Windows' own check-up", ["svchost"] = "The services of Windows",
        ["dwm"] = "The desktop of Windows", ["explorer"] = "The desktop of Windows", ["System"] = "Windows itself", ["Memory Compression"] = "Windows itself", ["Registry"] = "Windows itself", ["audiodg"] = "The sound of Windows",
        ["obs64"] = "OBS", ["chrome"] = "Chrome", ["msedge"] = "Edge", ["msedgewebview2"] = "Edge", ["firefox"] = "Firefox", ["steamwebhelper"] = "Steam", ["steam"] = "Steam", ["CrewChiefV4"] = "Crew Chief", ["SimHubWPF"] = "SimHub",
        ["vrserver"] = "SteamVR", ["vrcompositor"] = "SteamVR", ["nvcontainer"] = "The NVIDIA app", ["NVIDIA Overlay"] = "The NVIDIA app",
    };

    /// <param name="before">Processor time of every program since its start, by its name without ".exe".</param>
    /// <param name="passed">Between the two looks.</param>
    /// <param name="games">Of course they are busy.</param>
    /// <returns>Empty when nobody was busy.</returns>
    public static string Between(IReadOnlyDictionary<string, TimeSpan> before, IReadOnlyDictionary<string, TimeSpan> after, TimeSpan passed, IReadOnlyCollection<string> games)
    {
        if (before.Count == 0 || passed < TimeSpan.FromSeconds(0.2)) return "";
        var most = after.Where(program => !games.Contains(program.Key, StringComparer.OrdinalIgnoreCase))
            .GroupBy(program => Names.GetValueOrDefault(program.Key, program.Key), program => program.Value - before.GetValueOrDefault(program.Key))
            .Select(program => (program.Key, Cores: program.Sum(used => Math.Max(0, used.TotalSeconds)) / passed.TotalSeconds)).MaxBy(program => program.Cores);
        return most.Cores >= Much ? most.Key : "";
    }
}
