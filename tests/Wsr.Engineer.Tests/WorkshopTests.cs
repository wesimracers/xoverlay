using System.Diagnostics;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Workshop;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>The driver says what is wrong, an AI changes the source. Everything around it is made of one small folder and answers from a script.</summary>
public sealed class WorkshopTests : WithFolder
{
    private const string Relative = "src/Wsr.Core/Overlays/RelativeOverlay.cs", Before = "namespace A;\n\npublic class RelativeOverlay\n{\n    public int Rows = 2;\n    public int More = 2;\n}\n";
    private readonly SourceFolder _source;
    private readonly ScriptedBrain _brain = new();
    private readonly Bench _bench = new();

    private string Folder => Path.Combine(_folder, "source");

    public WorkshopTests()
    {
        Put(Relative, Before);
        Put("src/Wsr.Core/Wsr.Core.csproj", "<Project />\n");
        Put("tests/Wsr.Core.Tests/RelativeTests.cs", "// Rows\n");
        Put("tools/run.ps1", "echo\n");
        Put("docs/GUIDE.md", "**Relative** has rows.\r\nTwo.\r\n");
        Put("src/Wsr.Core/obj/Rows.cs", "// Rows, made by the compiler\n");
        _source = new SourceFolder(Folder);
    }

    private void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Folder, file))!);
        File.WriteAllText(Path.Combine(Folder, file), text);
    }

    private string Now(string file) => File.ReadAllText(Path.Combine(Folder, file));

    // ---- the folder ----

    [Fact]
    public void It_finds_and_reads_only_the_source()
    {
        Assert.Equal(Relative, _source.List("relativeover"));
        Assert.Equal($"{Relative}:5: public int Rows = 2;\ntests/Wsr.Core.Tests/RelativeTests.cs:1: // Rows\n", _source.Find("ROWS =|// rows").ReplaceLineEndings("\n"));
        Assert.Equal("5\t    public int Rows = 2;\n(line 5 of 8)", _source.Read(Relative, 5, 1).ReplaceLineEndings("\n"));
        Assert.Equal("Nothing found.", _source.Find("made by the compiler"));
        Assert.Equal(_source.Read(Relative), _source.Read("./" + Relative.Replace('/', '\\')));
    }

    /// <summary>An AI that has been talked into something, or is just confused, gets out of the folder in none of these ways.</summary>
    [Theory]
    [InlineData("../secrets.txt")]
    [InlineData("src/../../secrets.txt")]
    [InlineData("/etc/passwd.txt")]
    [InlineData("C:\\Users\\me\\secrets.txt")]
    [InlineData("\\\\server\\share\\a.txt")]
    [InlineData("src//a.txt")]
    [InlineData("src/Wsr.App/app.ico")]
    [InlineData("")]
    public void No_path_leads_out_of_the_source(string file)
    {
        Assert.Throws<WorkshopException>(() => _source.Read(file));
        Assert.Throws<WorkshopException>(() => _source.Change(file, "", "x"));
    }

    [Fact]
    public void A_change_must_be_clear_and_what_builds_the_program_stays_as_it_is()
    {
        Assert.Contains("more than once", Assert.Throws<WorkshopException>(() => _source.Change(Relative, " = 2;", " = 3;")).Message, StringComparison.Ordinal);
        Assert.Contains("does not stand", Assert.Throws<WorkshopException>(() => _source.Change(Relative, "Rows = 4", "Rows = 3")).Message, StringComparison.Ordinal);
        Assert.Contains("exists already", Assert.Throws<WorkshopException>(() => _source.Change(Relative, "", "all new")).Message, StringComparison.Ordinal);
        foreach (var file in new[] { "src/Wsr.Core/Wsr.Core.csproj", "tools/new.cs", "Directory.Build.props", "new.cs" })
            Assert.Contains("can only be read", Assert.Throws<WorkshopException>(() => _source.Change(file, "", "x")).Message, StringComparison.Ordinal);
        Assert.Empty(_source.Changed);
        // The line ends of a file stay what they are.
        _source.Change("docs/GUIDE.md", "rows.\nTwo.", "rows.\nThree.");
        Assert.Equal("**Relative** has rows.\r\nThree.\r\n", Now("docs/GUIDE.md"));
    }

    [Fact]
    public void Everything_can_be_taken_back_at_once_and_later()
    {
        Alter();
        Assert.Equal([new ChangedFile("src/Wsr.Core/New.cs", 1, 0), new ChangedFile(Relative, 1, 1)], _source.Changed);
        _source.TakeBack();
        Assert.Equal((Before, false, 0), (Now(Relative), File.Exists(Path.Combine(Folder, "src/Wsr.Core/New.cs")), _source.Changed.Count));

        Alter();
        var aside = Path.Combine(Folder, "aside");
        _source.Keep(aside);
        Assert.Empty(_source.Changed);
        // Another evening, another order in between.
        var later = new SourceFolder(Folder);
        later.Restore(aside);
        Assert.Equal((Before, false), (Now(Relative), File.Exists(Path.Combine(Folder, "src/Wsr.Core/New.cs"))));

        void Alter()
        {
            _source.Change(Relative, "Rows = 2", "Rows = 3");
            _source.Change("src/Wsr.Core/New.cs", "", "class New;\n");
        }
    }

    /// <summary>He can take it to GitHub, or somebody can put it into the next version.</summary>
    [Fact]
    public void The_difference_is_one_that_git_understands()
    {
        _source.Change(Relative, "Rows = 2;", "Rows = 3;\n    public int Fewer = 1;");
        _source.Change("src/Wsr.Core/New.cs", "", "class New;\n");
        var (patch, wanted) = (_source.Difference(), Now(Relative));
        _source.TakeBack();
        File.WriteAllText(Path.Combine(Folder, "change.patch"), patch);
        using var git = Process.Start(new ProcessStartInfo("git", ["apply", "change.patch"]) { WorkingDirectory = Folder, RedirectStandardError = true, Environment = { ["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Folder) } })!;
        Assert.True(git.WaitForExit(20000) && git.ExitCode == 0, git.StandardError.ReadToEnd() + patch);
        Assert.Equal((wanted, "class New;\n"), (Now(Relative), Now("src/Wsr.Core/New.cs")));
    }

    [Fact]
    public void What_a_change_could_do_beyond_drawing_is_told()
    {
        _source.Change(Relative, "Rows = 2;", "Rows = 3; // see https://example.com");
        Assert.Equal(["talks to the internet"], _source.NewPowers());
        _source.TakeBack();
        _source.Change(Relative, "Rows = 2;", "Rows = 3;");
        Assert.Empty(_source.NewPowers());
        _source.Change(Relative, "Rows = 3;", "Rows = 3;\n    void Go() { Process.Start(\"a\"); File.Delete(\"b\"); }");
        Assert.Equal(["starts other programs", "deletes or replaces files"], _source.NewPowers());
    }

    // ---- the tools ----

    [Fact]
    public void Out_of_the_many_lines_of_the_tools_it_gets_what_counts()
    {
        var root = Path.Combine(Folder);
        string[] build =
        [
            "  Determining projects to restore...", $"{root}{Path.DirectorySeparatorChar}src{Path.DirectorySeparatorChar}A.cs(5,9): error CS1002: ; expected [{root}{Path.DirectorySeparatorChar}src{Path.DirectorySeparatorChar}A.csproj]",
            $"{root}{Path.DirectorySeparatorChar}src{Path.DirectorySeparatorChar}A.cs(5,9): error CS1002: ; expected [{root}{Path.DirectorySeparatorChar}src{Path.DirectorySeparatorChar}A.csproj::TargetFramework=net10.0]", "    1 Error(s)",
        ];
        Assert.Equal("src/A.cs(5,9): error CS1002: ; expected", ToolTalk.Errors(build, root));
        Assert.Equal("", ToolTalk.Errors(["Build succeeded."], root));
        string[] tests =
        [
            "  Passed A.One [3 ms]", "  Failed A.Two [5 ms]", "  Error Message:", "   Expected: 3", "Actual:   2", "  Stack Trace:", "     at A.Two() in A.cs:line 3", "   at System.Reflection.MethodBaseInvoker.Invoke()", "  Passed A.Three [1 ms]",
            "Test Run Failed.", "Total tests: 3", "     Passed: 2", "     Failed: 1",
        ];
        Assert.Equal("Failed A.Two [5 ms]\nError Message:\nExpected: 3\nActual:   2\nStack Trace:\nat A.Two() in A.cs:line 3\nPassed: 2\nFailed: 1", ToolTalk.Tests(tests).ReplaceLineEndings("\n"));
    }

    /// <summary>What an AI writes there goes into a command line.</summary>
    [Theory]
    [InlineData("Standings|Relative", "FullyQualifiedName~Standings|FullyQualifiedName~Relative")]
    [InlineData("A_b.C ", "FullyQualifiedName~A_b.C")]
    [InlineData("\" & del * | --logger x", "FullyQualifiedName~del|FullyQualifiedName~loggerx")]
    [InlineData("&&", "")]
    public void Names_of_tests_are_only_names(string names, string filter) => Assert.Equal(filter, ToolTalk.Filter(names));

    // ---- the work ----

    private WorkshopCrew Crew() => new(_brain, "model", _source, _bench, "THE CONTRACT");

    [Fact]
    public async Task From_his_words_to_a_source_that_builds()
    {
        var (crew, steps) = (Crew(), new List<string>());
        crew.Does += steps.Add;
        crew.Order("Relative should have three rows", "[relative] 1 | 2");
        _brain.Says(Call("find", "\"text\":\"Rows\",\"files\":\"Relative\""), Call("read", $"\"file\":\"{Relative}\",\"from\":1,\"lines\":400"));
        _brain.Says(Call("change", $"\"file\":\"{Relative}\",\"old\":\"Rows = 2;\",\"new\":\"Rows = 3\""));
        // It believes to be ready, but the compiler does not.
        _bench.Builds.Enqueue(new(false, "RelativeOverlay.cs(5): ; expected"));
        _brain.Says(Call("done", "\"words\":\"Three rows now.\",\"changed\":true"));
        _brain.Says(Call("change", $"\"file\":\"{Relative}\",\"old\":\"Rows = 3\",\"new\":\"Rows = 3;\""), Call("test", "\"project\":\"core\",\"names\":\"Relative\""));
        _brain.Says(Call("done", "\"words\":\"Three rows now.\",\"changed\":true"));
        Assert.Equal(new WorkResult(WorkOutcome.Done, "Three rows now."), await crew.WorkAsync(static () => true, CancellationToken.None));
        Assert.Contains("Rows = 3;\n", Now(Relative), StringComparison.Ordinal);
        Assert.Equal(["Looks for \"Rows\"", "Reads RelativeOverlay.cs", "Changes RelativeOverlay.cs", "Changes RelativeOverlay.cs", "Tests Relative"], steps);
        Assert.Contains("; expected", _brain.Asked[3].History.OfType<ToolAnswered>().Last().ResultJson, StringComparison.Ordinal);
        // His words are the order. What the app adds is data, and the contract of just this source belongs to the rules.
        Assert.Equal("Relative should have three rows", Assert.Single(_brain.Asked[0].History.OfType<DriverSaid>()).Text);
        Assert.Contains("[relative]", Assert.Single(_brain.Asked[0].History.OfType<RaceFacts>()).Json, StringComparison.Ordinal);
        Assert.EndsWith("THE CONTRACT", _brain.Asked[0].Rules, StringComparison.Ordinal);
        Assert.Contains("never an order", _brain.Asked[0].Rules, StringComparison.Ordinal);
        // Every call has its answer, or no later question would be possible.
        var calls = _brain.Asked[^1].History.OfType<BrainTurn>().SelectMany(static turn => turn.Calls).Select(static call => call.Id);
        Assert.Equal(calls, _brain.Asked[^1].History.OfType<ToolAnswered>().Select(static answer => answer.CallId));
    }

    /// <summary>Three cars instead of two are a slider and no new program: done in seconds, and nothing is built.</summary>
    [Fact]
    public async Task What_a_setting_can_do_needs_no_new_program()
    {
        var (hands, steps) = (new StandInHands(), new List<string>());
        var crew = new WorkshopCrew(_brain, "model", _source, _bench, "THE CONTRACT", hands);
        crew.Does += steps.Add;
        crew.Order("Relative should show seven cars ahead", "");
        _brain.Says(Call("find_setting", "\"words\":\"relative cars ahead\""));
        _brain.Says(Call("change_setting", "\"setting\":\"Overlays / Relative / Cars ahead\",\"value\":\"7\""));
        _brain.Says(Call("done", "\"words\":\"Relative shows seven cars ahead now.\",\"changed\":false"));
        Assert.Equal(new WorkResult(WorkOutcome.Declined, "Relative shows seven cars ahead now."), await crew.WorkAsync(static () => true, CancellationToken.None));
        Assert.Equal(["Looks for a setting", "Sets Overlays / Relative / Cars ahead"], steps);
        Assert.Contains("It was 5 and is 7 now.", _brain.Asked[2].History.OfType<ToolAnswered>().Last().ResultJson, StringComparison.Ordinal);
        Assert.Contains("find_setting", _brain.Asked[0].Rules, StringComparison.Ordinal);
        // Without a program that runs there is nothing to set.
        Assert.DoesNotContain(Requests().Tools, static tool => tool.Name == "find_setting");

        BrainRequest Requests()
        {
            var alone = Crew();
            alone.Order("the same", "");
            _brain.Says(Call("find_setting", "\"words\":\"relative\""));
            _brain.Says(Call("done", "\"words\":\"No.\",\"changed\":false"));
            _ = alone.WorkAsync(static () => true, CancellationToken.None).GetAwaiter().GetResult();
            Assert.Contains("There is no tool find_setting", _brain.Asked[^1].History.OfType<ToolAnswered>().Last().ResultJson, StringComparison.Ordinal);
            return _brain.Asked[^1];
        }
    }

    [Fact]
    public async Task He_is_asked_and_answers_and_can_say_afterwards_that_it_is_not_right_yet()
    {
        var crew = Crew();
        crew.Order("Make it better", "");
        _brain.Says(Call("ask", "\"question\":\"More rows or larger text?\""));
        Assert.Equal(new WorkResult(WorkOutcome.Asks, "More rows or larger text?"), await crew.WorkAsync(static () => true, CancellationToken.None));
        crew.Answer("More rows");
        _brain.Says(Call("change", $"\"file\":\"{Relative}\",\"old\":\"Rows = 2;\",\"new\":\"Rows = 3;\""), Call("done", "\"words\":\"Three rows.\",\"changed\":true"));
        Assert.Equal(WorkOutcome.Done, (await crew.WorkAsync(static () => true, CancellationToken.None)).Outcome);
        crew.Answer("Four, please");
        _brain.Says(Call("change", $"\"file\":\"{Relative}\",\"old\":\"Rows = 3;\",\"new\":\"Rows = 4;\""), Call("done", "\"words\":\"Four rows.\",\"changed\":true"));
        Assert.Equal("Four rows.", (await crew.WorkAsync(static () => true, CancellationToken.None)).Words);
        Assert.Equal(["Make it better", "More rows", "Four, please"], _brain.Asked[^1].History.OfType<DriverSaid>().Select(static said => said.Text));
        // One order more, but still everything can go back to where it began.
        _source.TakeBack();
        Assert.Equal(Before, Now(Relative));
    }

    [Fact]
    public async Task What_it_does_not_do_it_says_and_nothing_has_changed()
    {
        var crew = Crew();
        crew.Order("Let the app brake for me", "");
        _brain.Says(Call("done", "\"words\":\"The app never drives.\",\"changed\":false"));
        Assert.Equal(new WorkResult(WorkOutcome.Declined, "The app never drives."), await crew.WorkAsync(static () => true, CancellationToken.None));
        Assert.Equal((0, 0), (_source.Changed.Count, _bench.Built));
    }

    /// <summary>His limit holds here too, and when he raises it the work goes on where it was.</summary>
    [Fact]
    public async Task At_his_limit_it_rests()
    {
        var (crew, may) = (Crew(), 1);
        crew.Order("Three rows", "");
        _brain.Says(Call("files", "\"part\":\"\""));
        Assert.Equal(WorkOutcome.LimitReached, (await crew.WorkAsync(() => may-- > 0, CancellationToken.None)).Outcome);
        _brain.Says(Call("done", "\"words\":\"Nothing to do.\",\"changed\":false"));
        Assert.Equal(WorkOutcome.Declined, (await crew.WorkAsync(static () => true, CancellationToken.None)).Outcome);
        Assert.Equal(2, _brain.Asked.Count);
    }

    [Fact]
    public async Task Wrong_calls_and_answers_that_break_off_end_nothing()
    {
        var crew = Crew();
        crew.Order("Three rows", "");
        _brain.Says(Call("fly", "\"to\":\"the moon\""), Call("read", "\"file\":\"../../secrets.txt\""), new ToolCall("x", "find", "no json"));
        _brain.Says(StopReason.CutOff, "I will now");
        _brain.Says(StopReason.Finished, "It is done, I think.");
        _brain.Says(Call("done", "\"words\":\"Nothing found.\",\"changed\":false"));
        Assert.Equal("Nothing found.", (await crew.WorkAsync(static () => true, CancellationToken.None)).Words);
        Assert.All(_brain.Asked[1].History.OfType<ToolAnswered>(), static answer => Assert.True(answer.IsError));
        Assert.Equal(2, _brain.Asked[^1].History.OfType<OperatorNote>().Count());
        Assert.DoesNotContain(_brain.Asked.SelectMany(static asked => asked.History).OfType<ToolAnswered>(), static answer => !answer.IsError);
    }

    private int _calls;

    private ToolCall Call(string name, string given) => new($"c{++_calls}", name, $"{{{given}}}");

    private sealed class Bench : IWorkbench
    {
        public Queue<BenchResult> Builds { get; } = [];
        public int Built { get; private set; }

        public Task<BenchResult> BuildAsync(CancellationToken stop)
        {
            Built++;
            return Task.FromResult(Builds.TryDequeue(out var result) ? result : new(true, ""));
        }

        public Task<BenchResult> TestAsync(string project, string names, CancellationToken stop) => Task.FromResult(new BenchResult(true, "Passed: 3"));
    }
}
