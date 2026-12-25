using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Net;
using Wsr.App.Workshop;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Update;
using Wsr.Engineer.Workshop;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.App.Tests;

/// <summary>What the workshop needs from Windows and from the world.</summary>
public sealed class WorkshopToolsTests(ITestOutputHelper output) : WithFolder
{
    [Theory]
    [InlineData("1.0.0+0123456789abcdef0123456789abcdef01234567", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("1.0.0+0123456789abcdef0123456789abcdef01234567.own3", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("1.0.0+0123456", "")]
    [InlineData("1.0.0", "")]
    [InlineData("", "")]
    public void A_program_knows_the_source_it_was_made_from(string version, string commit) => Assert.Equal(commit, Program.CommitIn(version));

    /// <summary>The tools take more room than everything else together, and without the program nobody needs them.</summary>
    [Fact]
    public void Whoever_removes_the_program_does_not_keep_its_tools()
    {
        string[] files = ["changes.json", "changes/1/change.patch", "changes/1/files/src/A.cs", "source-0123.zip", "builds.txt", "dotnet/dotnet.exe", "packages/a/b.nupkg", "source/src/A.cs", "build/1/wesimracers.exe"];
        foreach (var file in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_folder, file))!);
            File.WriteAllText(Path.Combine(_folder, file), "x");
        }
        BuildTools.Leave(_folder);
        BuildTools.Leave(Path.Combine(_folder, "never there"));
        Assert.Equal(files[..3], Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(_folder, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// He has changed something himself in an older version, and an update comes: the real source of both from GitHub, the real tools, and nobody but the app does anything. Only where
    /// somebody asks for it, with the older commit in a second variable.
    /// </summary>
    [Fact]
    public async Task What_he_has_changed_is_in_the_next_version_by_itself()
    {
        if (Environment.GetEnvironmentVariable("WSR_WORKSHOP") is not { Length: 40 } commit || Environment.GetEnvironmentVariable("WSR_WORKSHOP_BEFORE") is not { Length: 40 } older) return;
        const string file = "src/Wsr.Core/Overlays/TableParts.cs";
        var (clock, place, taken) = (Stopwatch.StartNew(), Path.Combine(_folder, "workshop"), new List<string>());
        using var web = new WinHttpWeb();
        using (var tools = new BuildTools(web, place, older, "1.0.0", static () => false, static () => false, ""))
        using (var desk = Desk(tools, older, 0))
        {
            desk.Hand("My own heading");
            await OverAsync(desk);
            Assert.Equal((WorkshopStep.Waits, ""), (desk.State.Step, desk.Said));
            var source = Path.Combine(desk.Folder, file);
            Assert.Contains("\"±AVG\"", File.ReadAllText(source), StringComparison.Ordinal);
            File.WriteAllText(source, File.ReadAllText(source).Replace("\"±AVG\"", "\"MINE\"", StringComparison.Ordinal));
            desk.Take();
            await OverAsync(desk);
            Tell($"{desk.State.Step}: {desk.State.Text}");
            Assert.Equal(WorkshopStep.Ready, desk.State.Step);
            desk.Check();
        }
        using (var ran = new BuildTools(web, place, older, "1.0.0", static () => false, static () => false, "")) Desk(ran, older, 1).Dispose();
        Tell("he drives with it");

        using var newer = new BuildTools(web, place, commit, "1.0.1", static () => false, static () => false, "");
        using var updated = Desk(newer, commit, 0);
        Assert.Contains("That goes in by itself now", updated.Said, StringComparison.Ordinal);
        for (var second = 0; second < 25 && taken.Count < 2; second++)
        {
            await OverAsync(updated);
            updated.Check();
        }
        Tell($"{updated.State.Step}: {updated.State.Text} {updated.Said}");
        Assert.Equal(2, taken.Count);
        Assert.Contains("\"MINE\"", File.ReadAllText(Path.Combine(updated.Folder, file)), StringComparison.Ordinal);
        Assert.EndsWith($"{commit}.own3", FileVersionInfo.GetVersionInfo(taken[1]).ProductVersion, StringComparison.Ordinal);
        using var next = Desk(newer, commit, 3);
        Assert.Equal(("Your change is in 1.0.1 now: Written by hand on this PC.", false), (next.Said, next.Changes[0].IsGone || next.Changes[0].IsBack));

        static async Task OverAsync(WorkshopDesk desk)
        {
            while (desk.State.Step is WorkshopStep.Fetches or WorkshopStep.Works or WorkshopStep.Builds) await Task.Delay(200);
        }

        void Tell(string what) => output.WriteLine($"{clock.Elapsed.TotalSeconds:F0} s: {what}");

        WorkshopDesk Desk(BuildTools tools, string source, int number) => new(new WorkshopSurroundings
        {
            Brain = static () => new(null, "", ""), Spent = static () => 0, MaySpend = static () => true, Limit = static () => 0, Report = static _ => Task.FromResult(""), Drives = static () => false, Version = "1.0.1",
            Take = program =>
            {
                taken.Add(program);
                return "";
            },
            Post = static work => work(),
        }, tools, place, source, number, TimeProvider.System);
    }

    /// <summary>
    /// The whole way with the real tools, the real source and the real program: some minutes and a gigabyte, so only where somebody asks for it. The variable
    /// holds the commit that lies on GitHub.
    /// </summary>
    [Fact]
    public async Task From_the_source_on_GitHub_to_the_next_program()
    {
        if (Environment.GetEnvironmentVariable("WSR_WORKSHOP") is not { Length: 40 } commit) return;
        var clock = Stopwatch.StartNew();
        using var web = new WinHttpWeb();
        var his = new SettingsStore(_folder);
        his.Master.Look.RowSpacing = 1.3f;
        his.Commit();
        his.Flush();
        using var tools = new BuildTools(web, Path.Combine(_folder, "workshop"), commit, "1.0.0", static () => false, static () => false, Path.Combine(_folder, "settings.json"));
        Assert.Equal(289, tools.ToFetch);
        var source = await tools.PrepareAsync([], asItIs: false, static (_, _) => { }, CancellationToken.None);
        Assert.Equal(0, tools.ToFetch);
        Tell("tools and source are there");

        // What an AI would do: a change that builds, a test that no longer fits, and a mistake.
        const string file = "src/Wsr.Core/Overlays/TableParts.cs";
        source.Change(file, "\"±AVG\"", "\"MINE\"");
        var built = await tools.BuildAsync(CancellationToken.None);
        Tell($"built: {built}");
        Assert.True(built.Works, built.Text);
        var tested = await tools.TestAsync("core", "The_heading_of_the_averages|Three_letters_say", CancellationToken.None);
        Tell($"tested: {tested}");
        Assert.False(tested.Works);
        Assert.Contains("MINE", tested.Text, StringComparison.Ordinal);
        Assert.Contains("Passed: 6", tested.Text, StringComparison.Ordinal);
        source.Change(file, "\"MINE\",", "\"MINE\"");
        var broken = await tools.BuildAsync(CancellationToken.None);
        Tell($"broken: {broken}");
        Assert.False(broken.Works);
        Assert.StartsWith(file + "(", broken.Text, StringComparison.Ordinal);
        source.Change(file, "\"MINE\"", "\"MINE\",");

        // A build that is stopped in the middle leaves half files behind. The next order begins without them, and has the change of the one before.
        source.Keep(Path.Combine(_folder, "change"));
        using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8))) await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tools.MakeAsync(1, stop.Token));
        source = await tools.PrepareAsync([Path.Combine(_folder, "change")], asItIs: false, static (_, _) => { }, CancellationToken.None);
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(source.Folder, "src"), "obj", SearchOption.AllDirectories));
        Assert.Contains("\"MINE\",", source.Read(file), StringComparison.Ordinal);
        Tell("stopped and laid out again");

        var (first, second) = (await tools.MakeAsync(1, CancellationToken.None), await tools.MakeAsync(2, CancellationToken.None));
        Tell($"made: {first}, {second}, {new FileInfo(second.Text).Length >> 20} MB");
        Assert.True(first.Works && second.Works, $"{first.Text}\n{second.Text}");
        foreach (var made in new[] { first, second }) Assert.Equal(new BenchResult(true, ""), await tools.CheckAsync(made.Text, CancellationToken.None));
        // Its last words are no proof for another one: a program that dies at once has not checked itself.
        var broken2 = Path.Combine(Path.GetDirectoryName(first.Text)!, "dies.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), broken2);
        Directory.Delete(Path.Combine(Path.GetDirectoryName(first.Text)!, "check"), recursive: true);
        Assert.False((await tools.CheckAsync(broken2, CancellationToken.None)).Works);
        Tell("checked");
        Assert.Equal((new Version(1, 0, 0, 1), new Version(1, 0, 0, 2)), (Program.VersionOf(first.Text), Program.VersionOf(second.Text)));
        Assert.EndsWith($"{commit}.own2", FileVersionInfo.GetVersionInfo(second.Text).ProductVersion, StringComparison.Ordinal);

        // The first one runs, and the second takes its place while it does.
        var (place, data) = (new ProgramFile(Path.Combine(_folder, "app", "wesimracers.exe")), Path.Combine(_folder, "data"));
        Directory.CreateDirectory(Path.GetDirectoryName(place.Path)!);
        File.Copy(first.Text, place.Path);
        var known = new SettingsStore(data);
        known.Master.General.FirstRunDone = true;
        known.Commit();
        known.Flush();
        using var old = Start();
        var memory = UpdateMemory.Load(data);
        Assert.Equal("", UpdateService.TakeOwn(place, memory, second.Text, _ => true));
        Assert.Equal((new Version(1, 0, 0, 2), new Version(1, 0, 0, 1), new Version(1, 0, 0, 2)), (Program.VersionOf(place.Path), Program.VersionOf(place.Previous), memory.Trying));
        await CloseAsync(old);
        using var fresh = Start();
        Assert.False(fresh.HasExited);
        await CloseAsync(fresh);
        Assert.Contains($"wesimracers 1.0.0+{commit[..7]}", await File.ReadAllTextAsync(Path.Combine(data, "logs", "wesimracers.log")), StringComparison.Ordinal);
        Tell("exchanged");

        // Windows lets the next one not start: everything is as before.
        Assert.NotEqual("", UpdateService.TakeOwn(place, memory, first.Text, _ => false));
        Assert.Equal(new Version(1, 0, 0, 2), Program.VersionOf(place.Path));

        // One that has another name for one of his settings does not pass its check. In place it falls over, or hangs: then the one before comes back by itself.
        source.Change("src/Wsr.Core/Settings/Settings.cs", "<see cref=\"EyeDistance\"/>.</summary>\n    public", "<see cref=\"EyeDistance\"/>.</summary>\n    [JsonPropertyName(\"sizeOfTexts\")] public");
        source.Change("src/Wsr.App/Host/AppHost.cs", "        Folders = folders;\n", """
                    Folders = folders;
                    if (File.Exists(Path.Combine(folders.Own, "hangs.txt"))) Thread.Sleep(Timeout.Infinite);
                    if (demo || !demo) throw new InvalidOperationException("falls over");

            """);
        var bad = await tools.MakeAsync(3, CancellationToken.None);
        Assert.True(bad.Works, bad.Text);
        var refused = await tools.CheckAsync(bad.Text, CancellationToken.None);
        Tell($"made a bad one: {refused}");
        Assert.False(refused.Works);
        Assert.Contains("look.textSize", refused.Text, StringComparison.Ordinal);
        foreach (var way in new[] { "falls over", "hangs" })
        {
            if (way == "hangs") File.WriteAllText(Path.Combine(data, "hangs.txt"), "");
            Assert.Equal("", UpdateService.TakeOwn(place, UpdateMemory.Load(data), bad.Text, _ => true));
            using var trial = Start();
            for (var waited = 0; Program.VersionOf(place.Path) != new Version(1, 0, 0, 2); waited++)
            {
                Assert.True(waited < 100, $"{way}: {Program.VersionOf(place.Path)}");
                await Task.Delay(1000);
            }
            await Task.Delay(8000);
            Assert.True(trial.HasExited);
            // He may be in a game by now: it is there, and shows no window.
            Assert.Equal(0, Assert.Single(Process.GetProcessesByName("wesimracers")).MainWindowHandle);
            Tell($"{way}: the one before is back and runs");
            using var asks = Process.Start(new ProcessStartInfo(place.Path, ["--close"]) { UseShellExecute = false })!;
            await asks.WaitForExitAsync();
            Assert.Equal((0, true), (asks.ExitCode, UpdateMemory.Load(data).DidNotStart));
        }

        void Tell(string what) => output.WriteLine($"{clock.Elapsed.TotalSeconds:F0} s: {what}");

        Process Start()
        {
            var process = Process.Start(new ProcessStartInfo(place.Path, ["--data", data, "--background", "--no-sound"]) { UseShellExecute = false })!;
            Thread.Sleep(6000);
            return process;
        }

        async Task CloseAsync(Process process)
        {
            using var asks = Process.Start(new ProcessStartInfo(place.Path, ["--close"]) { UseShellExecute = false })!;
            await asks.WaitForExitAsync();
            Assert.Equal(0, asks.ExitCode);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }
    }
}
