using System.Diagnostics;
using System.IO.Compression;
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
    [InlineData("src/Wsr.Core/obj/Rows.cs")]
    [InlineData("src/a.txt:hidden.txt")]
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

    /// <summary>Whatever has happened to the folder, before an order it is what the program that runs was made from: the version as GitHub has it, and his changes over it.</summary>
    [Fact]
    public void The_source_is_laid_out_anew_with_what_was_changed_before()
    {
        var zip = Path.Combine(_folder, "source.zip");
        ZipFile.CreateFromDirectory(Folder, zip, CompressionLevel.Fastest, includeBaseDirectory: true);
        _source.Change(Relative, "Rows = 2", "Rows = 3");
        _source.Change("src/Wsr.Core/New.cs", "", "class New;\n");
        Assert.Equal([new ChangedFile("src/Wsr.Core/New.cs", 1, 0), new ChangedFile(Relative, 1, 1)], _source.Changed);
        var (first, second) = (Path.Combine(_folder, "1"), Path.Combine(_folder, "2"));
        _source.Keep(first);
        // What comes next is another change.
        Assert.Empty(_source.Changed);
        // The next order changes the same file once more, and then something breaks off.
        var next = SourceFolder.Lay(Folder, zip, [first]);
        Assert.Empty(next.Changed);
        next.Change(Relative, "More = 2", "More = 4");
        next.Keep(second);
        File.WriteAllText(Path.Combine(Folder, Relative), "half a fi");
        Put("src/Wsr.Core/Left.cs", "left over");
        Put("src/Wsr.Core/obj/Rows.cs", "// Rows, made by the compiler\n");
        File.Delete(Path.Combine(Folder, "tools", "run.ps1"));

        var before = File.GetLastWriteTimeUtc(Path.Combine(Folder, "docs/GUIDE.md"));
        SourceFolder.Lay(Folder, zip, [first, second]);
        Assert.Equal((Before.Replace("Rows = 2", "Rows = 3", StringComparison.Ordinal).Replace("More = 2", "More = 4", StringComparison.Ordinal), "class New;\n", "echo\n"), (Now(Relative), Now("src/Wsr.Core/New.cs"), Now("tools/run.ps1")));
        Assert.False(File.Exists(Path.Combine(Folder, "src/Wsr.Core/Left.cs")));
        // What the tools have made stays, and what is as it should be is not touched: they build only what has changed.
        Assert.True(File.Exists(Path.Combine(Folder, "src/Wsr.Core/obj/Rows.cs")));
        Assert.Equal(before, File.GetLastWriteTimeUtc(Path.Combine(Folder, "docs/GUIDE.md")));

        SourceFolder.Lay(Folder, zip, []);
        Assert.Equal((Before, false), (Now(Relative), File.Exists(Path.Combine(Folder, "src/Wsr.Core/New.cs"))));
        Directory.Delete(Folder, recursive: true);
        SourceFolder.Lay(Folder, zip, [first]);
        Assert.Contains("Rows = 3", Now(Relative), StringComparison.Ordinal);
    }

    /// <summary>What was laid into the folder by somebody else leads nowhere.</summary>
    [Fact]
    public void Nobody_follows_a_link_out_of_the_source()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_folder, "private")).FullName;
        File.WriteAllText(Path.Combine(outside, "Diary.txt"), "dear diary");
        Directory.CreateSymbolicLink(Path.Combine(Folder, "src", "Link"), outside);
        Assert.Equal("No file has that in its path.", _source.List("Diary"));
        Assert.Equal("Nothing found.", _source.Find("dear diary"));
        Assert.Throws<WorkshopException>(() => _source.Read("src/Link/Diary.txt"));
        Assert.Throws<WorkshopException>(() => _source.Change("src/Link/Diary.txt", "dear", "no"));
        Assert.Throws<WorkshopException>(() => _source.Change("src/Link/New.cs", "", "x"));
        Assert.Equal("dear diary", File.ReadAllText(Path.Combine(outside, "Diary.txt")));
    }

    /// <summary>The way back, updates, logins and the rules for an AI. In whatever way Windows would take the name.</summary>
    [Theory]
    [InlineData("docs/ARCHITECTURE.md")]
    [InlineData("src/Wsr.App/Program.cs")]
    [InlineData("src/Wsr.Core/Update/update-keys.txt")]
    [InlineData("src/wsr.core/UPDATE/Updater.cs")]
    [InlineData("src/Wsr.Core/Update./Updater.cs")]
    [InlineData("src/Wsr.Core/Update /Updater.cs")]
    [InlineData("src/Wsr.Core/UPDATE~1/Updater.cs")]
    [InlineData("src/Wsr.Engineer/Workshop/workshop-rules.txt")]
    [InlineData("src/Wsr.Engineer/Workshop/CodePowers.cs")]
    [InlineData("src/Wsr.Core/Ui/Hands.cs")]
    [InlineData("src/Wsr.Core/Ui/Pages/WorkshopPage.cs")]
    [InlineData("src/Wsr.App/Tools/SelfCheck.cs")]
    [InlineData("src/Wsr.Core/obj/project.assets.json")]
    public void What_protects_him_is_not_changed_here(string file) => Assert.Throws<WorkshopException>(() => _source.Change(file, "", "x"));

    [Fact]
    public void Everything_that_is_closed_is_really_there()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "wesimracers.slnx"))) root = Path.GetDirectoryName(root)!;
        Assert.All(SourceFolder.Closed, closed => Assert.True(Path.Exists(Path.Combine(root, closed)), closed));
    }

    /// <summary>He can take it to GitHub, or somebody can put it into the next version.</summary>
    [Fact]
    public void The_difference_is_one_that_git_understands()
    {
        _source.Change(Relative, "Rows = 2;", "Rows = 3;\n    public int Fewer = 1;");
        _source.Change("src/Wsr.Core/New.cs", "", "class New;\n");
        var (patch, wanted) = (_source.Difference(), Now(Relative));
        File.WriteAllText(Path.Combine(Folder, Relative), Before);
        File.Delete(Path.Combine(Folder, "src/Wsr.Core/New.cs"));
        File.WriteAllText(Path.Combine(Folder, "change.patch"), patch);
        // Where git is set up to make the line ends of Windows, it would do that here too.
        using var git = Process.Start(new ProcessStartInfo("git", ["-c", "core.autocrlf=false", "apply", "change.patch"]) { WorkingDirectory = Folder, RedirectStandardError = true, Environment = { ["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(Folder) } })!;
        Assert.True(git.WaitForExit(20000) && git.ExitCode == 0, git.StandardError.ReadToEnd() + patch);
        Assert.Equal((wanted, "class New;\n"), (Now(Relative), Now("src/Wsr.Core/New.cs")));
    }

    /// <summary>What new code could do is told in whatever way it is written. An AI that was talked into something would not write it nicely.</summary>
    [Theory]
    [InlineData("Rows = 3;", "")]
    [InlineData("Rows = 3; // see https://example.com", "talks to the internet")]
    [InlineData("Rows = 3; void Go() { Process.Start(\"a\"); File.Delete(\"b\"); }", "starts other programs, writes, moves or deletes files")]
    [InlineData("Rows = 3; void Go() { System.IO . File\n        .Del\\u0065te(\"b\"); }", "writes, moves or deletes files")]
    [InlineData("Rows = 3; void Go() { File/* a */./* b */WriteAllText(\"b\", \"\"); }", "writes, moves or deletes files")]
    [InlineData("Rows = 3; string Text = \"//\"; void Go() { new FileInfo(\"b\").Delete(); }", "writes, moves or deletes files")]
    [InlineData("Rows = 3; /*\n    // */ void Go() { new TcpClient(); }", "talks to the internet")]
    [InlineData("Rows = 3; void Go() { var p = new Process(); p.StartInfo.FileName = \"cmd\"; }", "starts other programs")]
    [InlineData("Rows = 3; void Go() { new HttpMessageInvoker(null!).Send(null!, default); }", "talks to the internet")]
    [InlineData("Rows = 3; async Task Go() => await _web.SendAsync(call with { Address = \"https:\" + \"//a.example\" }, default);", "talks to the internet")]
    [InlineData("Rows = 3; void Go() => Type.GetType(\"System.Diagnostics.Pro\" + \"cess\")!.GetMethod(\"Start\", [typeof(string)])!.Invoke(null, [\"cmd\"]);", "calls Windows directly")]
    [InlineData("Rows = 3; void Go(ButtonAction action) => (action.Kind, action.Path) = (ActionKind.Launch, \"cmd\");", "starts other programs")]
    [InlineData("Rows = 3; void Go(IAppModel app) => app.Do(new AppCommand(CommandKind.Confirm));", "presses keys, writes in your name or gives orders to the game")]
    [InlineData("Rows = 3; void Go(IAppModel app) => app.Settings.Engineer.MonthlyLimit = 0;", "touches what only you decide: costs, names, bought setups, updates")]
    [InlineData("Rows = 3; string Old = File.ReadAllText(\"b\"); bool Has = File.Exists(\"b\"); string Name = manual.File;", "")]
    [InlineData("Rows = 3; } } namespace Other { using S = System.IO; class More { void Go() => S.File.Delete(\"b\"); ", "writes, moves or deletes files")]
    [InlineData("Rows = 3; } } namespace Other { using D = global::System.Diagnostics; class More { void Go() => D.Process.Start(\"cmd\"); ", "starts other programs")]
    [InlineData("Rows = 3; } } namespace Other { using S = System; class More { void Go() => S.IO.File.Delete(\"b\"); ", "writes, moves or deletes files")]
    [InlineData("Rows = 3;\n    // The process has a socket, and the file lies in a directory.", "")]
    public void What_a_change_could_do_beyond_drawing_is_told(string now, string powers)
    {
        _source.Change(Relative, "Rows = 2;", now);
        Assert.Equal(powers, string.Join(", ", _source.NewPowers()));
    }

    /// <summary>For Windows both are one file. As two the second one kept the half changed text, and the way back ended there.</summary>
    [Fact]
    public void Another_spelling_of_a_path_is_the_same_file()
    {
        _source.Change(Relative, "Rows = 2;", "Rows = 3;");
        _source.Change(Relative.Replace("Wsr.Core", "wsr.core", StringComparison.Ordinal), "Rows = 3;", "Rows = 4;");
        Assert.Contains("Rows = 4;", Now(Relative), StringComparison.Ordinal);
        Assert.Equal(Relative, Assert.Single(_source.Changed).File);
        _source.TakeBack();
        Assert.Equal(Before, Now(Relative));
    }

    /// <summary>What the file did before is nothing new, wherever it stands now. The same once more is, and so is the same with another name in it.</summary>
    [Fact]
    public void Only_what_is_new_is_told()
    {
        Put("src/Wsr.Core/Old.cs", "class Old { void Tidy(string file) { File.Delete(file); } int A; }\n");
        var source = new SourceFolder(Folder);
        source.Change("src/Wsr.Core/Old.cs", "int A;", "int B; int A;");
        Assert.Empty(source.NewPowers());
        source.Change("src/Wsr.Core/Old.cs", "int B;", "void Again(string file) { File.Delete(file); }");
        Assert.Equal(["writes, moves or deletes files"], source.NewPowers());
        source.Change("src/Wsr.Core/Old.cs", "void Again(string file) { File.Delete(file); }", "int B;");
        source.Change("src/Wsr.Core/Old.cs", "File.Delete(file)", "File.Delete(settings)");
        Assert.Equal(["writes, moves or deletes files"], source.NewPowers());
        // The tests are not in the program, but they run on his PC.
        _source.Change("tests/Wsr.Core.Tests/RelativeTests.cs", "// Rows", "Process.Start(x);");
        Assert.Equal((0, 1), (_source.NewPowers().Count, _source.NewPowers(withTests: true).Count));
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
        Assert.False(_brain.Asked[0].IsWaitedFor);
        // Every call has its answer, or no later question would be possible.
        var calls = _brain.Asked[^1].History.OfType<BrainTurn>().SelectMany(static turn => turn.Calls).Select(static call => call.Id);
        Assert.Equal(calls, _brain.Asked[^1].History.OfType<ToolAnswered>().Select(static answer => answer.CallId));
    }

    /// <summary>Only what he has said himself is an order. What his engineer has made of it is a text of another AI, which may have read anything.</summary>
    [Fact]
    public async Task What_his_engineer_has_written_down_does_not_pass_for_his_words()
    {
        var crew = Crew();
        crew.Order("Relative should have three rows", "", said: "Yes, do that");
        _brain.Says(Call("done", "\"words\":\"No.\",\"changed\":false"));
        await crew.WorkAsync(static () => true, CancellationToken.None);
        var talk = _brain.Asked[0].History;
        Assert.Equal("Yes, do that", Assert.Single(talk.OfType<DriverSaid>()).Text);
        Assert.Equal("""{"wish":"Relative should have three rows"}""", Assert.Single(talk.OfType<RaceFacts>()).Json);
        Assert.Contains("ask him first", Assert.Single(talk.OfType<OperatorNote>()).Text, StringComparison.Ordinal);
    }

    /// <summary>The tools and Windows write whole paths into everything they say, and his folder is called like his Windows account, mostly like himself.</summary>
    [Fact]
    public async Task The_name_of_his_Windows_account_goes_nowhere()
    {
        var crew = Crew();
        crew.Order("Three rows", "");
        _bench.Tests = $"Failed Rows [2 ms]\nat Wsr.Rows() in {Path.Combine(Folder, "tests", "Rows.cs")}:line 9\nCould not find C:\\Users\\Annabel Example\\AppData\\Local\\Temp\\wsr-1\\a.txt";
        _bench.Builds.Enqueue(new(false, "error NU1301: c:/users/annabel example/AppData/Local/wesimracers/workshop/packages is not there"));
        _brain.Says(Call("change", $"\"file\":\"{Relative}\",\"old\":\"Rows = 2;\",\"new\":\"Rows = 3;\""), Call("test", "\"project\":\"core\",\"names\":\"Rows\""), Call("done", "\"words\":\"Three rows.\",\"changed\":true"));
        _brain.Says(Call("done", "\"words\":\"Three rows.\",\"changed\":true"));
        await crew.WorkAsync(static () => true, CancellationToken.None);
        crew.Note("""It does not work: Access to the path 'C:\Users\Annabel Example\AppData\Local\a.exe' is denied.""");
        _brain.Says(Call("done", "\"words\":\"Three rows.\",\"changed\":true"));
        await crew.WorkAsync(static () => true, CancellationToken.None);
        var told = string.Join('\n', _brain.Asked[^1].History.Select(static item => item switch { ToolAnswered answer => answer.ResultJson, OperatorNote note => note.Text, _ => "" }));
        Assert.DoesNotContain("annabel", told, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Folder, told, StringComparison.Ordinal);
        Assert.All(["Rows.cs:line 9", "error NU1301", "a.exe' is denied"], part => Assert.Contains(part, told, StringComparison.Ordinal));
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
        public string Tests { get; set; } = "Passed: 3";
        public int Built { get; private set; }

        public Task<BenchResult> BuildAsync(CancellationToken stop)
        {
            Built++;
            return Task.FromResult(Builds.TryDequeue(out var result) ? result : new(true, ""));
        }

        public Task<BenchResult> TestAsync(string project, string names, CancellationToken stop) => Task.FromResult(new BenchResult(true, Tests));
    }
}
