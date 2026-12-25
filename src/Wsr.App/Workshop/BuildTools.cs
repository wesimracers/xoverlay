using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Wsr.App.Native;
using Wsr.Core.Net;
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
internal sealed class BuildTools(IWeb web, string folder, string commit, string version, Func<bool> gameRuns) : IWorkshopTools, IDisposable
{
    /// <summary>One fixed version, with the fingerprint from Microsoft's own list.</summary>
    private static readonly EarsDownload Sdk = new("https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.405/dotnet-sdk-10.0.405-win-x64.zip",
        new EarsFile("sdk.zip", 303_609_984, "d88229e853e254122027af63a802d62bbc70e3e83779b1a7adfebb00def9c794"));

    /// <summary>Bytes on the drive for the tools, what they fetch and what they build.</summary>
    private const long Room = 2_500L << 20;
    private const int LargestSource = 80 << 20, KeptPrograms = 2;
    private static readonly TimeSpan LongestBuild = TimeSpan.FromMinutes(15), LongestCheck = TimeSpan.FromMinutes(2);
    private readonly EarsStore _store = new(web, Path.Combine(folder, "arriving"), [Sdk], TimeProvider.System, called: "build tools");

    private string Tools => Path.Combine(folder, "dotnet");
    /// <summary>Written when everything has been unpacked.</summary>
    private string ToolsMark => Path.Combine(folder, "dotnet.txt");
    private string Source => Path.Combine(folder, "source");
    private string SourceMark => Path.Combine(folder, "source.txt");

    private bool HasTools => Holds(ToolsMark, Sdk.File.Sha256);

    public int ToFetch => HasTools ? 0 : (int)(Sdk.File.Size >> 20);

    public async Task<SourceFolder> PrepareAsync(Action<string, float> tells, CancellationToken stop)
    {
        if (commit.Length != 40) throw new WorkshopException("This program was built from a source that is not on GitHub, so the workshop has nothing to work with.");
        if (!HasTools) await FetchToolsAsync(tells, stop).ConfigureAwait(false);
        if (!Holds(SourceMark, commit)) await FetchSourceAsync(tells, stop).ConfigureAwait(false);
        return new SourceFolder(Source);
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
        string[] whole =
        [
            "publish", "src/Wsr.App/Wsr.App.csproj", "-c", "Release", "-o", place, "--self-contained", "true", "-p:PublishAot=false", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
            $"-p:SourceRevisionId={commit}.own{number}", $"-p:AssemblyVersion={version}.{number}", $"-p:FileVersion={version}.{number}", .. Usual,
        ];
        var (code, lines) = await RunAsync(whole, LongestBuild, stop).ConfigureAwait(false);
        var program = Path.Combine(place, "wesimracers.exe");
        if (code != 0 || !File.Exists(program)) return new(false, Said(ToolTalk.Errors(lines, Source), lines));
        var check = Path.Combine(place, "check");
        await StartAsync(program, ["--check", check], place, LongestCheck, stop).ConfigureAwait(false);
        var told = Path.Combine(check, "check.txt");
        if (!File.Exists(told)) return new(false, "The program did not even begin to check itself.");
        var problems = (await File.ReadAllLinesAsync(told, stop).ConfigureAwait(false)).Where(static line => line.StartsWith("PROBLEM", StringComparison.Ordinal)).ToList();
        CleanUp(number);
        return problems.Count > 0 ? new(false, string.Join('\n', problems)) : new(true, program);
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

    /// <summary>Of just this version. Whatever was changed in the one before is not in the running program either.</summary>
    private async Task FetchSourceAsync(Action<string, float> tells, CancellationToken stop)
    {
        tells("The source of this version is on its way.", 0);
        var (zip, fresh) = (Path.Combine(folder, "source.zip"), Source + ".new");
        try
        {
            using var answer = await web.FollowAsync(WebCall.Get($"https://github.com/wesimracers/xoverlay/archive/{commit}.zip"), stop).ConfigureAwait(false);
            if (!answer.Good) throw new WorkshopException($"GitHub does not give out the source of this version (answer {answer.Status}). Please try again later.");
            await File.WriteAllBytesAsync(zip, (await answer.ReadAllAsync(stop, LargestSource).ConfigureAwait(false)).ToArray(), stop).ConfigureAwait(false);
        }
        catch (WebFault fault)
        {
            throw new WorkshopException($"The source could not be fetched. {fault.Message}");
        }
        Remove(fresh);
        ZipFile.ExtractToDirectory(zip, fresh);
        File.Delete(zip);
        Remove(Source);
        SafeFile.Patiently(() => Directory.Move(Directory.GetDirectories(fresh).Single(), Source));
        Remove(fresh);
        File.WriteAllText(SourceMark, commit);
    }

    private static bool Holds(string mark, string wanted) => File.Exists(mark) && File.ReadAllText(mark) == wanted;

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

    // ---- running ----

    /// <summary>Half of the processor, and beside a game two cores of it. Nothing stays behind after the end.</summary>
    private string[] Usual => ["-v", "q", "-nologo", $"-m:{(gameRuns() ? 2 : Math.Max(1, Environment.ProcessorCount / 2))}", "-nodeReuse:false", "-p:UseSharedCompilation=false"];

    private static string Said(string words, IReadOnlyList<string> lines) => words.Length > 0 ? words : string.Join('\n', lines.TakeLast(15));

    private Task<(int Code, IReadOnlyList<string> Lines)> RunAsync(string[] arguments, TimeSpan patience, CancellationToken stop) => StartAsync(Path.Combine(Tools, "dotnet.exe"), arguments, Source, patience, stop);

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
            return (-1, [$"It was not ready after {patience.TotalMinutes:F0} minutes."]);
        }
        lock (lines) return (process.ExitCode, [.. lines]);
    }
}
