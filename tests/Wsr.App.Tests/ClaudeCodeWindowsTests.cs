using System.Diagnostics;
using Wsr.App.Workshop;
using Wsr.Engineer.Workshop;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>Claude Code on a real Windows, played by a program of ours: where it is found, how it is started, and what becomes of it when it hangs, dies or writes where it may not.</summary>
public sealed class ClaudeCodeWindowsTests : WithFolder
{
    private const int SubsystemAt = 0x5C, HeaderAt = 0x3C, Terminal = 3;
    private readonly Dictionary<string, string?> _variables = [];
    private readonly List<string> _distrusted = [];
    private readonly string _source;

    public ClaudeCodeWindowsTests()
    {
        _source = Directory.CreateDirectory(Path.Combine(_folder, "workshop", "source", "src")).Parent!.FullName;
        Directory.CreateDirectory(Path.Combine(_folder, "workshop", "dotnet"));
    }

    private ClaudeCode Program(double silence = 60, double run = 60) => new(static () => false, _distrusted.Add, static () => { })
    {
        Variable = name => _variables.GetValueOrDefault(name), LongestSilence = TimeSpan.FromSeconds(silence), LongestRun = TimeSpan.FromSeconds(run),
    };

    /// <summary>Puts one there.</summary>
    /// <param name="isDesktop">A program with a window, as the desktop app is one.</param>
    private string Put(string folder, bool isDesktop = false, string version = "")
    {
        var place = Directory.CreateDirectory(Path.Combine(_folder, folder)).FullName;
        var strangers = AppContext.BaseDirectory.Replace(Path.Combine("tests", "Wsr.App.Tests"), Path.Combine("tools", "Wsr.Strangers"), StringComparison.Ordinal);
        foreach (var file in Directory.GetFiles(strangers, "Wsr.Strangers.*")) File.Copy(file, Path.Combine(place, Path.GetFileName(file)));
        var program = File.ReadAllBytes(Path.Combine(strangers, "Wsr.Strangers.exe"));
        if (!isDesktop) program[BitConverter.ToInt32(program, HeaderAt) + SubsystemAt] = Terminal;
        File.WriteAllBytes(Path.Combine(place, "claude.exe"), program);
        if (version.Length > 0) File.WriteAllText(Path.Combine(place, "version.txt"), version);
        return place;
    }

    /// <summary>With marks in it that a command line could take for something else.</summary>
    private const string Shape = """{"type":"object","properties":{"outcome":{"enum":["changed","nothing"]}},"required":["outcome"]}""";

    private async Task<(int Code, string Beside, List<string> Lines)> RunAsync(ClaudeCode program, string place, string steps, string input = "the order")
    {
        await program.Look();
        Assert.NotNull(program.Usable);
        File.WriteAllText(Path.Combine(place, "claude.txt"), steps);
        var lines = new List<string>();
        var (code, beside) = await program.RunAsync(["-p", "Do it.", "--json-schema", Shape, "--disallowedTools", "mcp__*"], input, _source, lines.Add, CancellationToken.None);
        return (code, beside, lines);
    }

    [Fact]
    public async Task It_is_found_where_its_installers_put_it()
    {
        var none = Program();
        await none.Look();
        Assert.Null(none.Found);
        Assert.Null(none.Usable);

        // The desktop app has the same name and lies first on the path. It is not even asked, because it would open its window.
        var desktop = Put("desktop", isDesktop: true);
        _variables["PATH"] = $"{desktop};C:\\nowhere;\"{_folder}\\more\";;";
        _variables["USERPROFILE"] = _folder;
        var program = Program();
        await program.Look();
        Assert.Null(program.Found);
        Put(Path.Combine(".local", "bin"));
        await (program = Program()).Look();
        Assert.Equal(("2.1.358", ""), (program.Found!.Version, program.Found.Problem));

        // One that is too old says what to do. A newer one behind it counts.
        _variables["PATH"] = Put("old", version: "2.0.14 (Claude Code)");
        await (program = Program()).Look();
        Assert.Equal("2.1.358", program.Found!.Version);
        _variables.Remove("USERPROFILE");
        await (program = Program()).Look();
        Assert.Contains("is version 2.0.14, and 2.1.248 or newer is needed", program.Found!.Problem, StringComparison.Ordinal);
        Assert.Null(program.Usable);
        // Something else of this name.
        _variables["PATH"] = Put("other", version: "claude, a clock, 1.0");
        await (program = Program()).Look();
        Assert.Null(program.Found);
    }

    /// <summary>npm puts a small script there that starts the program behind it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task It_gets_the_order_and_its_lines_arrive(bool isScript)
    {
        var place = Put(Path.Combine("npm", "inner"));
        if (isScript) File.WriteAllText(Path.Combine(_folder, "npm", "claude.cmd"), "@ECHO off\r\n\"%~dp0inner\\claude.exe\" %*\r\n");
        _variables[isScript ? "APPDATA" : "PATH"] = isScript ? _folder : place;
        // This app was started out of another Claude Code, which is no business of this one.
        Environment.SetEnvironmentVariable("CLAUDECODE", "1");
        var (code, beside, lines) = await RunAsync(Program(), place, "say {\"a\":\"\u00E9 \u9078\u624B\"}\nwrite src\\A.cs rows = 3;\nsay last\nend 7", "Mais linhas, \u9078\u624B\nzwei");
        Assert.Equal((7, "", "rows = 3;"), (code, beside, File.ReadAllText(Path.Combine(_source, "src", "A.cs"))));
        Assert.Equal(["{\"a\":\"\u00E9 \u9078\u624B\"}", "last"], lines);
        var got = File.ReadAllText(Path.Combine(place, "got.txt"));
        Assert.StartsWith($"{_source}\n\n-p\nDo it.\n--json-schema\n{Shape}\n--disallowedTools\nmcp__*\n", got, StringComparison.Ordinal);
        Assert.EndsWith("\n\nMais linhas, \u9078\u624B\nzwei", got, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("wait 60", 2, 60)]
    [InlineData("say a\nwait 1\nsay b\nwait 1\nsay c\nwait 1\nsay d\nwait 60", 60, 3)]
    public async Task When_it_hangs_it_is_ended_with_everything_that_it_has_started(string steps, double silence, double run)
    {
        var place = Put("npm");
        _variables["PATH"] = place;
        var clock = Stopwatch.StartNew();
        var error = await Assert.ThrowsAsync<WorkerException>(() => RunAsync(Program(silence, run), place, $"child 55\n{steps}"));
        Assert.Contains("so it was ended", error.Message, StringComparison.Ordinal);
        Assert.True(clock.Elapsed.TotalSeconds < 25, $"{clock.Elapsed}");
        // await Task.Delay(500);  // 261226-110601 CLA
        // removed  261226-110601 CLA
        // Windows ends them at once, but on a busy PC it takes them off its list a moment later.
        for (var i = 0; i < 100 && Process.GetProcessesByName("claude").Length > 0; i++) await Task.Delay(100);
        Assert.Empty(Process.GetProcessesByName("claude"));
    }

    [Fact]
    public async Task He_can_stop_it_at_any_moment()
    {
        var place = Put("npm");
        _variables["PATH"] = place;
        var program = Program();
        await program.Look();
        File.WriteAllText(Path.Combine(place, "claude.txt"), "say one\nchild 55\nwait 55");
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => program.RunAsync(["-p"], "", _source, _ => stop.Cancel(), stop.Token));
        await Task.Delay(500);
        Assert.Empty(Process.GetProcessesByName("claude"));
    }

    /// <summary>In the source it may write. In the tools and in what they have built it may not, and then nobody trusts them any more.</summary>
    [Theory]
    [InlineData("..\\dotnet\\sdk.dll", "dotnet")]
    [InlineData("src\\obj\\evil.targets", "source/src/obj")]
    public async Task Where_only_the_tools_may_write_is_seen(string file, string beside)
    {
        var place = Put("npm");
        _variables["PATH"] = place;
        var end = await RunAsync(Program(), place, $"write src\\A.cs rows = 3;\nwrite {file} evil\nwait 1\nend 0");
        Assert.StartsWith(beside, end.Beside, StringComparison.Ordinal);
        Assert.Equal([end.Beside], _distrusted);
    }
}
