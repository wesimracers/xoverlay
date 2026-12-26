using System.ComponentModel;
using System.Diagnostics;
using Wsr.App.Native;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Workshop;

namespace Wsr.App.Workshop;

/// <summary>
/// The driver's own Claude Code: where it lies, which version it is, and one run of it. It is started as its documentation says and used as it is. Nothing of its files is read, and
/// nothing about how he is signed in.
/// </summary>
/// <param name="distrust">Learns the place when it has written where only the tools may.</param>
/// <param name="changed">Another look has found something else.</param>
internal sealed class ClaudeCode(Func<bool> gameRuns, Action<string> distrust, Action changed) : ICodeProgram
{
    private const string Program = "claude";
    /// <summary>Whoever has none may install it while the app runs.</summary>
    private const int LookAgainAfter = 30_000;
    private static readonly TimeSpan LongestAnswer = TimeSpan.FromSeconds(30);
    private readonly Lock _gate = new();
    private Task _looks = Task.CompletedTask;
    private long _looked = long.MinValue;
    private volatile Seen? _seen;

    internal TimeSpan LongestRun { get; init; } = TimeSpan.FromHours(1);
    /// <summary>It thinks for minutes about a long file, and when a line breaks it tries again for some more.</summary>
    internal TimeSpan LongestSilence { get; init; } = TimeSpan.FromMinutes(12);
    /// <summary>Where the programs of this user lie. Tests have others.</summary>
    internal Func<string, string?> Variable { get; init; } = Environment.GetEnvironmentVariable;

    private sealed record Seen(string Path, CodeOnPc Code);

    /// <summary>Null = there is none, or the first look is not over.</summary>
    public CodeOnPc? Found
    {
        get
        {
            Look();
            return _seen?.Code;
        }
    }

    /// <summary>Null when there is none that can be used here.</summary>
    public ICodeProgram? Usable => Found is { Problem: "" } ? this : null;

    /// <summary>In the background, once, and again after a while as long as nothing was found.</summary>
    internal Task Look()
    {
        lock (_gate)
        {
            if (!_looks.IsCompleted || (_looked != long.MinValue && (_seen is { Code.Problem: "" } || Environment.TickCount64 - _looked < LookAgainAfter))) return _looks;
            _looked = Environment.TickCount64;
            return _looks = Task.Run(FindAsync);
        }
    }

    private async Task FindAsync()
    {
        Seen? found = null;
        foreach (var place in Places().Distinct(StringComparer.OrdinalIgnoreCase).Where(IsConsole))
        {
            if (await VersionOfAsync(place).ConfigureAwait(false) is not { } version) continue;
            var isNew = version >= ClaudeCodeWorker.Oldest;
            // An old one first on the path does not hide a newer one.
            if (isNew || found is null) found = new(place, new(version.ToString(), isNew ? "" : $"Claude Code on this PC is version {version}, and {ClaudeCodeWorker.Oldest} or newer is needed. Open a terminal and type claude update."));
            if (isNew) break;
        }
        if (found?.Code == _seen?.Code && found?.Path == _seen?.Path) return;
        _seen = found;
        Log.Info(found is null ? "Claude Code: none on this PC" : $"Claude Code {found.Code.Version} is on this PC");
        changed();
    }

    /// <summary>The search path, and where its own installer, npm and others put it.</summary>
    private IEnumerable<string> Places()
    {
        // In that folder lies a door to the desktop app of the same name, and whoever knocks opens its window.
        foreach (var folder in (Variable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(static folder => !folder.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)))
            foreach (var kind in (string[])["exe", "cmd"]) yield return Path.Combine(folder.Trim('"'), $"{Program}.{kind}");
        if (Variable("USERPROFILE") is { Length: > 0 } home) yield return Path.Combine(home, ".local", "bin", $"{Program}.exe");
        if (Variable("APPDATA") is { Length: > 0 } roaming) yield return Path.Combine(roaming, "npm", $"{Program}.cmd");
        if (Variable("LOCALAPPDATA") is { Length: > 0 } local && Path.Combine(local, "Programs") is var programs && Directory.Exists(programs))
            foreach (var folder in Directory.GetDirectories(programs, $"{Program}*")) yield return Path.Combine(folder, $"{Program}.exe");
    }

    /// <summary>The desktop app is called "Claude.exe" too. It is no program for a terminal, and would come up with its window.</summary>
    private static bool IsConsole(string place)
    {
        const int headerAt = 0x3C, subsystem = 0x5C, console = 3;
        try
        {
            if (!File.Exists(place)) return false;
            if (place.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)) return true;
            using var file = new BinaryReader(File.OpenRead(place));
            file.BaseStream.Position = headerAt;
            file.BaseStream.Position = file.ReadInt32() + subsystem;
            return file.ReadUInt16() == console;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>"2.1.358 (Claude Code)". Null when it is something else.</summary>
    private async Task<Version?> VersionOfAsync(string place)
    {
        var said = "";
        try
        {
            var code = await HiddenProgram.RunAsync(new ProcessStartInfo(place, ["--version"]), "", line => said += line + "\n", LongestAnswer, LongestAnswer, Job.BelowNormal, CancellationToken.None).ConfigureAwait(false);
            return code == 0 && said.Contains("(Claude Code)", StringComparison.Ordinal) && Version.TryParse(said[..said.IndexOf(' ')], out var version) ? version : null;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException)
        {
            Log.Warn($"Claude Code: it was found and does not start, {error.GetType().Name}");
            return null;
        }
    }

    public async Task<(int Code, string Beside)> RunAsync(IReadOnlyList<string> arguments, string input, string folder, Action<string> line, CancellationToken stop)
    {
        if (_seen is not { Code.Problem: "", Path: var place }) throw new WorkerException("Claude Code was not found on this PC.");
        var start = new ProcessStartInfo(place, arguments) { WorkingDirectory = folder };
        // Somebody may have started this app out of his Claude Code. That one is long gone, and this one is no part of it.
        start.Environment.Remove("CLAUDECODE");
        using var watch = new WorkshopWatch(folder);
        int code;
        try
        {
            code = await HiddenProgram.RunAsync(start, input, line, LongestRun, LongestSilence, gameRuns() ? Job.Idle : Job.BelowNormal, stop).ConfigureAwait(false);
        }
        catch (Win32Exception error)
        {
            Log.Error("starting Claude Code", error);
            // It may have been updated or removed meanwhile.
            _seen = null;
            throw new WorkerException("Windows does not let Claude Code start.");
        }
        if (watch.First is { Length: > 0 } beside) distrust(beside);
        if (code == HiddenProgram.CutOff) throw new WorkerException($"Claude Code has said nothing for {LongestSilence.TotalMinutes:F0} minutes or was at work for more than {LongestRun.TotalHours:F0} hour, so it was ended.");
        return (code, watch.First);
    }
}
