using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Wsr.App.Native;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Workshop;

namespace Wsr.App.Workshop;

/// <summary>
/// Microsoft's free build tools and the source of the running version, both in the folder of the workshop: nothing is installed in Windows, and no
/// administrator is needed. Whatever is started here lies in a box behind all other programs that Windows empties when the app ends.
/// </summary>
/// <param name="commit">The source of the running program.</param>
/// <param name="version">Of the running program, without our own number: "1.0.0".</param>
/// <param name="drives">He sits in the car: then nothing large is fetched.</param>
/// <param name="settings">His settings file, which a new program has to understand.</param>
internal sealed class BuildTools(IWeb web, string folder, string commit, string version, Func<bool> gameRuns, Func<bool> drives, string settings) : IWorkshopTools, IDisposable
{
    /// <summary>Beside the other things of this Windows user.</summary>
    public const string Place = "workshop";

    /// <summary>One fixed version, with the fingerprint from Microsoft's own list.</summary>
    private static readonly EarsDownload Sdk = new("https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-win-x64.zip",
        new EarsFile("sdk.zip", 303_609_984, "d88229e853e254122027af63a802d62bbc70e3e83779b1a7adfebb00def9c794"));

    /// <summary>Bytes on the drive for the tools, what they fetch and what they build.</summary>
    private const long Room = 2_500L << 20, RoomToBuild = 700L << 20;
    private const int LargestSource = 80 << 20, KeptPrograms = 2, CutOff = -1;
    private static readonly TimeSpan LongestBuild = TimeSpan.FromMinutes(15), LongestCheck = TimeSpan.FromMinutes(2);
    private readonly EarsStore _store = new(web, Path.Combine(folder, "arriving"), [Sdk], TimeProvider.System, called: "build tools");

    private string Tools => Path.Combine(folder, "dotnet");
    /// <summary>Written when everything has been unpacked.</summary>
    private string ToolsMark => Path.Combine(folder, "dotnet.txt");
    private string DotNet => Path.Combine(Tools, "dotnet.exe");
    private string Source => Path.Combine(folder, "source");
    /// <summary>As GitHub gives out this version.</summary>
    private string SourceZip => Path.Combine(folder, $"source-{commit}.zip");
    /// <summary>There as long as the tools work. When it is there before they begin, they were cut off and what they have built is not to be trusted.</summary>
    private string BuildsMark => Path.Combine(folder, "builds.txt");

    private bool HasTools => File.Exists(DotNet) && File.Exists(ToolsMark) && File.ReadAllText(ToolsMark) == Sdk.File.Sha256;

    public int ToFetch => HasTools ? 0 : (int)(Sdk.File.Size >> 20);

    public async Task<SourceFolder> PrepareAsync(IReadOnlyList<string> changes, Action<string, float> tells, CancellationToken stop)
    {
        if (commit.Length != 40) throw new WorkshopException("This program was built from a source that is not on GitHub, so the workshop has nothing to work with.");
        if (!HasTools) await FetchToolsAsync(tells, stop).ConfigureAwait(false);
        // After every order: before a race he would not know why his drive is full.
        if (SafeFile.FreeSpace(folder) < RoomToBuild) throw new WorkshopException($"To build the program {RoomToBuild >> 20} MB of room are needed on the drive of {folder}.");
        if (!File.Exists(SourceZip)) await FetchSourceAsync(tells, stop).ConfigureAwait(false);
        if (File.Exists(BuildsMark)) ForgetBuilt();
        try
        {
            return SourceFolder.Lay(Source, SourceZip, changes);
        }
        catch (InvalidDataException)
        {
            File.Delete(SourceZip);
            throw new WorkshopException("The source of this version is damaged. It is fetched again the next time.");
        }
    }

    public async Task<BenchResult> BuildAsync(CancellationToken stop)
    {
        var (code, lines) = await RunAsync(["build", "src/Wsr.App/Wsr.App.csproj", "-c", "Release", "-p:PublishAot=false", "-clp:NoSummary", .. Usual], LongestBuild, stop).ConfigureAwait(false);
        return new(code == 0, code == 0 ? "" : Said(ToolTalk.Errors(lines, Source), lines));
    }

    public async Task<BenchResult> TestAsync(string project, string names, CancellationToken stop)
    {
        if (ToolTalk.Filter(names) is not { Length: > 0 } filter) throw new WorkshopException("Say which tests, by a part of their names.");
        var name = project switch { "engineer" => "Wsr.Engineer.Tests", "app" => "Wsr.App.Tests", _ => "Wsr.Core.Tests" };
        var (code, lines) = await RunAsync(["test", $"tests/{name}/{name}.csproj", "--filter", filter, "--logger", "console;verbosity=normal", .. Usual], LongestBuild, stop).ConfigureAwait(false);
        var errors = ToolTalk.Errors(lines, Source);
        return new(code == 0, errors.Length > 0 ? errors : Said(ToolTalk.Tests(lines), lines));
    }

    public async Task<BenchResult> MakeAsync(int number, CancellationToken stop)
    {
        var place = Path.Combine(folder, "build", $"{number}");
        // An app that was closed before the exchange gives the same number again. An old program, or what its check had said, must not pass for the new one.
        Remove(place);
        string[] whole =
        [
            "publish", "src/Wsr.App/Wsr.App.csproj", "-c", "Release", "-o", place, "--self-contained", "true", "-p:PublishAot=false", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
            $"-p:SourceRevisionId={commit}.own{number}", $"-p:AssemblyVersion={version}.{number}", $"-p:FileVersion={version}.{number}", .. Usual,
        ];
        var (code, lines) = await RunAsync(whole, LongestBuild, stop).ConfigureAwait(false);
        var program = Path.Combine(place, "wesimracers.exe");
        CleanUp(number);
        return code == 0 && File.Exists(program) ? new(true, program) : new(false, Said(ToolTalk.Errors(lines, Source), lines));
    }

    public async Task<BenchResult> CheckAsync(string program, CancellationToken stop)
    {
        var place = Path.GetDirectoryName(program)!;
        var check = Path.Combine(place, "check");
        var copy = Path.Combine(check, "settings.json");
        Directory.CreateDirectory(check);
        if (SettingsCheck.AsHeHasThem(settings) is { } his) File.WriteAllBytes(copy, his);
        var (code, lines) = await StartAsync(program, ["--check", check], place, LongestCheck, stop).ConfigureAwait(false);
        File.Delete(copy);
        var told = Path.Combine(check, "check.txt");
        if (!File.Exists(told)) return new(false, "The program did not even begin to check itself.");
        // The last line of a program that has died in the middle says what it was trying.
        var problems = (await File.ReadAllLinesAsync(told, stop).ConfigureAwait(false)).Where(static line => line.StartsWith("PROBLEM", StringComparison.Ordinal) || line.StartsWith("TRYING", StringComparison.Ordinal)).ToList();
        return code == 0 && problems.Count == 0 ? new(true, "") : new(false, problems.Count > 0 ? string.Join('\n', problems) : Said("", [$"It ended with {code}.", .. lines]));
    }

    public void Dispose() => _store.Dispose();

    // ---- fetching ----

    private async Task FetchToolsAsync(Action<string, float> tells, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        if (SafeFile.FreeSpace(folder) < Room) throw new WorkshopException($"The tools need {Room >> 20} MB of room on the drive of {folder}.");
        _store.Get();
        while (!_store.IsReady)
        {
            // It waits while he drives, and begins again when something has stopped it.
            _store.Look(drives);
            var state = _store.State;
            if (state.Step == EarsStep.Stopped) throw new WorkshopException(state.Text);
            tells(state.Text.Length > 0 ? state.Text : "Microsoft's free build tools are on their way.", state.Share);
            try
            {
                await Task.Delay(400, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // What has arrived stays for the next time.
                _store.Dispose();
                throw;
            }
        }
        tells("The tools are unpacked.", 1);
        var fresh = Tools + ".new";
        Remove(fresh);
        ZipFile.ExtractToDirectory(Path.Combine(_store.Folder, Sdk.File.Name), fresh);
        stop.ThrowIfCancellationRequested();
        Remove(Tools);
        SafeFile.Patiently(() => Directory.Move(fresh, Tools));
        File.WriteAllText(ToolsMark, Sdk.File.Sha256);
        _store.Remove();
    }

    /// <summary>Of just this version. That of the one before is of no use any more.</summary>
    private async Task FetchSourceAsync(Action<string, float> tells, CancellationToken stop)
    {
        tells("The source of this version is on its way.", 0);
        try
        {
            using var answer = await web.FollowAsync(WebCall.Get($"https://github.com/wesimracers/xoverlay/archive/{commit}.zip"), stop).ConfigureAwait(false);
            if (!answer.Good) throw new WorkshopException($"GitHub does not give out the source of this version (answer {answer.Status}). Please try again later.");
            var zip = await answer.ReadAllAsync(stop, LargestSource).ConfigureAwait(false);
            foreach (var old in Directory.EnumerateFiles(folder, "source-*.zip")) File.Delete(old);
            SafeFile.Write(SourceZip, zip.Span, keepOld: false);
        }
        catch (WebFault fault)
        {
            throw new WorkshopException($"The source could not be fetched. {fault.Message}");
        }
    }

    /// <summary>What the tools have made of the source. They look at the time of a file only, and would build on one that is half written.</summary>
    private void ForgetBuilt()
    {
        if (Directory.Exists(Source))
            foreach (var built in Directory.EnumerateDirectories(Source, "*", SearchOption.AllDirectories).Where(static place => Path.GetFileName(place) is "obj" or "bin").ToList()) Remove(built);
        File.Delete(BuildsMark);
    }

    private static void Remove(string place)
    {
        if (Directory.Exists(place)) SafeFile.Patiently(() => Directory.Delete(place, recursive: true));
    }

    /// <summary>A program is large. The one that runs lies in its own place, so of these only the newest are of use.</summary>
    private void CleanUp(int number)
    {
        foreach (var old in Directory.EnumerateDirectories(Path.Combine(folder, "build")).Where(place => int.TryParse(Path.GetFileName(place), out var made) && made <= number - KeptPrograms))
        {
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // A virus scanner looks at it. The next one goes with the next build.
            }
        }
    }

    /// <summary>The program goes. What was changed for him is his; everything else, some gigabytes, can be fetched again.</summary>
    public static void Leave(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var part in Directory.GetFileSystemEntries(folder).Where(static part => !Path.GetFileName(part).StartsWith(WorkshopDesk.Kept, StringComparison.Ordinal)))
        {
            Remove(part);
            File.Delete(part);
        }
    }

    // ---- running ----

    /// <summary>Half of the processor, and beside a game two cores of it. Nothing stays behind after the end.</summary>
    private string[] Usual => ["-v", "q", "-nologo", $"-m:{(gameRuns() ? 2 : Math.Max(1, Environment.ProcessorCount / 2))}", "-nodeReuse:false", "-p:UseSharedCompilation=false"];

    private static string Said(string words, IReadOnlyList<string> lines) => words.Length > 0 ? words : string.Join('\n', lines.TakeLast(15));

    private async Task<(int Code, IReadOnlyList<string> Lines)> RunAsync(string[] arguments, TimeSpan patience, CancellationToken stop)
    {
        File.WriteAllText(BuildsMark, "");
        var end = await StartAsync(DotNet, arguments, Source, patience, stop).ConfigureAwait(false);
        if (end.Code != CutOff) File.Delete(BuildsMark);
        return end;
    }

    private async Task<(int Code, IReadOnlyList<string> Lines)> StartAsync(string program, string[] arguments, string place, TimeSpan patience, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(patience);
        using var box = new Job(gameRuns() ? Job.Idle : Job.BelowNormal);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(program, arguments)
            {
                WorkingDirectory = place, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                Environment =
                {
                    ["DOTNET_ROOT"] = Tools, ["DOTNET_CLI_HOME"] = Path.Combine(folder, "home"), ["NUGET_PACKAGES"] = Path.Combine(folder, "packages"), ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1", ["DOTNET_NOLOGO"] = "1",
                    ["DOTNET_MULTILEVEL_LOOKUP"] = "0", ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1", ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "0",
                },
            },
        };
        var lines = new List<string>();
        void Take(object sender, DataReceivedEventArgs line)
        {
            if (line.Data is null) return;
            lock (lines) lines.Add(line.Data);
        }
        process.OutputDataReceived += Take;
        process.ErrorDataReceived += Take;
        try
        {
            process.Start();
            box.Add(process.Handle);
        }
        catch (Win32Exception error)
        {
            Log.Error("starting the build tools", error);
            throw new WorkshopException("Windows does not let the build tools run on this PC. A virus scanner or Smart App Control may be the reason.");
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return (CutOff, [$"It was not ready after {patience.TotalMinutes:F0} minutes."]);
        }
        lock (lines) return (process.ExitCode, [.. lines]);
    }
}
