using System.Text;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;

namespace Wsr.Core.Doctor;

/// <summary>
/// The text a user can send when something is wrong. It holds these facts and no others: no names, no folders, no ids, no
/// keys, no chat and nothing that somebody typed. He reads all of it before he copies it, and nothing is sent by itself.
/// </summary>
public sealed record ProblemReport
{
    public string Version { get; init; } = "";
    /// <summary>"installed", "portable".</summary>
    public string Place { get; init; } = "";
    public Version Windows { get; init; } = new();
    public int Cores { get; init; }
    public float MemoryGb { get; init; } = float.NaN;
    /// <summary>Only their sizes are told.</summary>
    public IReadOnlyList<Screen> Screens { get; init; } = [];
    /// <summary>As the app calls it, empty = none.</summary>
    public string Game { get; init; } = "";
    public string GameBuild { get; init; } = "";
    public TimeSpan Running { get; init; }
    public float CpuPercent { get; init; }
    public float MemoryMb { get; init; }
    /// <summary>The part of it that the free ears of the engineer have.</summary>
    public float EarsMb { get; init; }
    /// <summary>The part of it that the film of the last seconds has.</summary>
    public float ClipMb { get; init; }
    /// <summary>Ids of those that are on.</summary>
    public IReadOnlyList<string> Overlays { get; init; } = [];
    /// <summary>Only their names and health are told: their sentences may name a device or a channel.</summary>
    public IReadOnlyList<PartStatus> Parts { get; init; } = [];
    /// <summary>See <see cref="CostDiary.Last"/>, empty when it is not kept.</summary>
    public string Costs { get; init; } = "";
    /// <summary>Errors since the start.</summary>
    public IReadOnlyList<Fault> Errors { get; init; } = [];
    /// <summary>Why the app closed by itself the last time, null when it did not.</summary>
    public Fault? Crash { get; init; }

    public string Write()
    {
        var text = new StringBuilder();
        text.AppendLine($"wesimracers {Version}, {Place}");
        text.AppendLine($"Windows {Windows.ToString(3)}, {Cores} processor cores{(MemoryGb > 0 ? $", {MemoryGb:F0} GB memory" : "")}");
        text.AppendLine($"Monitors: {string.Join(", ", Screens.Select(screen => $"{screen.Area.Width} x {screen.Area.Height} at {screen.Scale * 100:F0}%"))}");
        text.AppendLine($"Game: {(Game.Length == 0 ? "none" : $"{Game} {Fault.Numbers(GameBuild)}")}");
        // text.AppendLine($"Running for {Running.TotalMinutes:F0} min, {CpuPercent:F1}% processor{(MemoryMb > 0 ? $", {MemoryMb:F0} MB memory" : "")}{(EarsMb > 0 ? $", {EarsMb:F0} MB of it for the free ears" : "")}");  // 261226-110601 CLA
        text.AppendLine($"Running for {Running.TotalMinutes:F0} min, {CpuPercent:F1}% processor{(MemoryMb > 0 ? $", {MemoryMb:F0} MB memory" : "")}{(EarsMb > 0 ? $", {EarsMb:F0} MB of it for the free ears" : "")}{(ClipMb > 0 ? $", {ClipMb:F0} MB of it for the clip" : "")}");  // 261226-110601 CLA
        text.AppendLine($"Overlays: {(Overlays.Count == 0 ? "none" : string.Join(", ", Overlays))}");
        text.AppendLine($"Parts: {string.Join(", ", Parts.Select(part => $"{part.Name} ({part.Health.ToString().ToLowerInvariant()})"))}");
        if (Costs.Length > 0) text.AppendLine(Costs.Replace(" | ", "\n- "));
        if (Crash is { } crash) Describe(text, $"Closed by itself on {crash.At.ToLocalTime():d MMM HH:mm}, version {crash.Version}", [crash]);
        if (Errors.Count > 0) Describe(text, "Errors since the start", Errors);
        return text.ToString().ReplaceLineEndings("\n").TrimEnd();
    }

    private static void Describe(StringBuilder text, string title, IReadOnlyList<Fault> faults)
    {
        text.AppendLine().AppendLine(title);
        foreach (var fault in faults)
        {
            text.AppendLine($"{fault.At.ToLocalTime():HH:mm} {fault.Kind}");
            foreach (var place in fault.Where) text.AppendLine($"- {place}");
        }
    }

    /// <summary>The page on GitHub where a report is written, with the text already in it when it is not too long for an address.</summary>
    public static string AddressFor(string report)
    {
        const int longest = 6000;
        // const string page = "https://github.com/wesimracers/xoverlay/issues/new?title=Problem%20report&body=";  // 261226-224151 CLA
        const string page = "https://github.com/wesimracers/overlay/issues/new?title=Problem%20report&body=";  // 261226-224151 CLA
        var full = page + Uri.EscapeDataString($"What happened:\n\n\n```\n{report}\n```");
        return full.Length <= longest ? full : page + Uri.EscapeDataString("What happened:\n\n\nThe report is on your clipboard: paste it here with Ctrl + V.");
    }
}
