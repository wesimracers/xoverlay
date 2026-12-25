using System.IO.Compression;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Workshop;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>An order from his words to the new program, with an AI from a script, tools that only pretend, and a program that is exchanged on paper. Every new desk is the next start of the app.</summary>
public sealed class WorkshopDeskTests : WithFolder
{
    private const string File1 = "src/Wsr.Core/A.cs", Commit = "0123456789abcdef0123456789abcdef01234567", Update = "fedcba9876543210fedcba9876543210fedcba98";
    private readonly ScriptedBrain _brain = new();
    private readonly Tools _tools;
    private readonly List<string> _taken = [];
    private readonly FakeTime _clock = new();
    private readonly StandInHands _hands = new();
    private bool _drives, _hasAi = true;
    private decimal _spent;
    private float _limit = 5;
    private string _refuses = "";
    private Action<Action> _post = static work => work();
    private int _calls;

    public WorkshopDeskTests()
    {
        _tools = new Tools(Path.Combine(_folder, "source"));
        using var zip = ZipFile.Open(_tools.Zip, ZipArchiveMode.Create);
        foreach (var (file, text) in new[] { (File1, "rows = 2;\n"), ("src/Wsr.Core/B.cs", "size = 1;\n"), ("docs/ARCHITECTURE.md", "THE CONTRACT") })
            using (var entry = new StreamWriter(zip.CreateEntry($"xoverlay-{Commit}/{file}").Open())) entry.Write(text);
    }

    private WorkshopDesk Desk(int number = 0, string commit = Commit) => new(new WorkshopSurroundings
    {
        Brain = () => new(_hasAi ? _brain : null, "model", ""), Spent = () => _spent, MaySpend = () => true, Limit = () => _limit, Report = static _ => Task.FromResult("[relative] 1 | 2"), Drives = () => _drives,
        Take = program =>
        {
            if (_refuses.Length == 0) _taken.Add(program);
            return _refuses;
        },
        Post = work => _post(work), Hands = _hands,
    }, _tools, _folder, commit, number, _clock);

    private string Source => File.ReadAllText(Path.Combine(_folder, "source", File1));

    private ToolCall Call(string name, string given) => new($"c{++_calls}", name, $"{{{given}}}");

    private ToolCall Change(string from, string to, string file = File1) => Call("change", $"\"file\":\"{file}\",\"old\":\"{from}\",\"new\":\"{to}\"");

    private void Changes(string from, string to, string words) => _brain.Says(Change(from, to), Call("done", $"\"words\":\"{words}\",\"changed\":true"));

    /// <summary>The app as it is after this order: its program has started.</summary>
    private async Task<WorkshopDesk> AfterAsync(WorkshopDesk desk, string from, string to, string words)
    {
        Changes(from, to, words);
        desk.Order(words, withReport: false);
        await desk.Work;
        desk.Check();
        desk.Dispose();
        return Desk(int.Parse(_taken[^1].Split(' ')[1]));
    }

    /// <summary>What an order finds in the source now.</summary>
    private async Task<string> SourceForNext(WorkshopDesk desk)
    {
        _brain.Says(Call("done", "\"words\":\"Nothing to do.\",\"changed\":false"));
        desk.Order("Look only", withReport: false);
        await desk.Work;
        return Source;
    }

    /// <summary>Lets time pass until it happens.</summary>
    private async Task WaitFor(Func<bool> happens)
    {
        for (var tries = 0; !happens(); tries++)
        {
            Assert.True(tries < 1000);
            _clock.Advance(1);
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task His_change_is_in_the_program_that_starts_when_he_is_out_of_the_car()
    {
        using var desk = Desk();
        Assert.Equal(("Claude", 300), (desk.Worker, desk.ToFetch));
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.Order("Three rows, please", withReport: true);
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "", "rows = 3;\n", "Three rows, please"), (desk.State.Step, desk.State.Powers, Source, desk.Wish));
        // He has got in again: the program that runs goes on.
        _drives = true;
        desk.Check();
        Assert.Empty(_taken);
        _drives = false;
        desk.Check();
        Assert.Equal(["program 1"], _taken);
        // The next program finds the change in its list, and he is told.
        using var next = Desk(number: 1);
        Assert.Equal(("Three rows.", "Three rows, please", 1, ""), (next.Fresh!.Words, next.Fresh.Wish, next.Fresh.Files, next.Said));
        next.Seen();
        Assert.Null(next.Fresh);
        Assert.Null(Desk(number: 1).Fresh);
        Assert.Single(Desk(number: 1).Changes);
        Assert.Contains("+rows = 3;", File.ReadAllText(Path.Combine(_folder, "changes", "1", "change.patch")), StringComparison.Ordinal);
    }

    /// <summary>A build takes half of the processor, the check shows a window, and the exchange takes his overlays away for seconds. He may get into the car before each of them, also when he takes something back.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_whatever_step_he_gets_into_the_car_nothing_begins_beside_him(bool isUndo)
    {
        var desk = isUndo ? await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.") : Desk();
        var (built, started) = (_tools.Made, _taken.Count);
        _drives = true;
        if (isUndo) desk.Undo();
        else
        {
            Changes("rows = 2", "rows = 3", "Three rows.");
            desk.Order("Three rows", withReport: false);
        }
        await WaitFor(() => desk.State.Text.Contains("when you are out of the car", StringComparison.Ordinal));
        Assert.Equal(built, _tools.Made);
        _tools.WhenMade = () => _drives = true;
        _drives = false;
        await WaitFor(() => _drives && desk.State.Text.Contains("when you are out of the car", StringComparison.Ordinal));
        Assert.Equal((built + 1, started), (_tools.Made, _tools.Checked));
        _tools.WhenChecked = () => _drives = true;
        _drives = false;
        await WaitFor(() => desk.Work.IsCompleted);
        desk.Check();
        Assert.Equal((WorkshopStep.Ready, started), (desk.State.Step, _taken.Count));
        _drives = false;
        desk.Check();
        Assert.Equal(started + 1, _taken.Count);
    }

    [Fact]
    public async Task What_he_takes_back_is_out_of_the_source_and_the_program_is_built_without_it()
    {
        using var first = await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        // The next order knows what was changed last: "it is not right yet" would say nothing.
        using var second = await AfterAsync(first, "rows = 3", "rows = 4", "Four rows.");
        Assert.Contains("+rows = 3;", Assert.Single(_brain.Asked[^1].History.OfType<RaceFacts>()).Json, StringComparison.Ordinal);
        second.Undo();
        await second.Work;
        Assert.Equal((WorkshopStep.Ready, true, "rows = 3;\n"), (second.State.Step, second.State.IsUndo, Source));
        second.Check();
        using var third = Desk(number: 3);
        Assert.Equal([true, false], third.Changes.Select(static change => change.IsBack));
        Assert.Null(third.Fresh);
        third.Undo();
        await third.Work;
        third.Check();
        Assert.Equal(("rows = 2;\n", "program 4"), (Source, _taken[^1]));
        Assert.True(Desk(number: 4).Changes.All(static change => change.IsBack));
    }

    /// <summary>The program that runs still has the change, so the page says that, and the next order builds on it.</summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("build")]
    [InlineData("exchange")]
    [InlineData("start")]
    public async Task When_taking_back_does_not_come_to_its_end_the_change_stays(string trouble)
    {
        using var desk = await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        if (trouble == "build") _tools.Makes.Enqueue(new(false, "error CS1002"));
        if (trouble == "exchange") _refuses = "Windows does not let it start.";
        desk.Undo();
        await desk.Work;
        if (trouble != "stop") desk.Check();
        if (trouble is "stop" or "exchange") desk.Stop();
        _refuses = "";
        using var next = trouble == "start" ? Desk(number: 1) : desk;
        Assert.Contains(trouble switch { "build" => "could not be built, so it stays", "start" => "did not start here, so the one that has it is back", _ => "The program stays as it is" }, next.Said, StringComparison.Ordinal);
        Assert.False(next.Changes[0].IsBack);
        Assert.Equal("rows = 3;\n", await SourceForNext(next));
        // And it is in the next program as well.
        using var after = await AfterAsync(next, "size = 1", "size = 2", "Larger.", "src/Wsr.Core/B.cs");
        Assert.Equal([false, false], after.Changes.Select(static change => change.IsBack));
    }

    private async Task<WorkshopDesk> AfterAsync(WorkshopDesk desk, string from, string to, string words, string file)
    {
        _brain.Says(Change(from, to, file), Call("done", $"\"words\":\"{words}\",\"changed\":true"));
        desk.Order(words, withReport: false);
        await desk.Work;
        desk.Check();
        return Desk(int.Parse(_taken[^1].Split(' ')[1]));
    }

    [Fact]
    public async Task When_he_stops_it_nothing_stays()
    {
        using var desk = Desk();
        _brain.Says(Change("rows = 2", "rows = 3"), Call("ask", "\"question\":\"Really?\""));
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Asks, "Really?", "rows = 3;\n"), (desk.State.Step, desk.State.Text, Source));
        desk.Stop();
        Assert.Equal((WorkshopStep.Idle, "Stopped. The program stays as it is.", ""), (desk.State.Step, desk.Said, desk.Wish));
        Assert.Empty(desk.Changes);
        // And the next order begins from the start.
        Changes("rows = 2", "rows = 5", "Five.");
        desk.Order("Five rows", withReport: false);
        await desk.Work;
        Assert.Equal("rows = 5;\n", Source);
    }

    /// <summary>A setting needs no new program. It counts at once, also when he stops the order afterwards, and whatever the AI says or does not say about it.</summary>
    [Fact]
    public async Task What_was_set_on_the_way_is_told_by_the_app_itself()
    {
        using var desk = Desk();
        _brain.Says(Set(7), Call("ask", "\"question\":\"Really?\""));
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        desk.Stop();
        Assert.Equal("Stopped. The program stays as it is. Settings that are different now: Relative / Cars ahead: 7, it was 5.", desk.Said);
        _brain.Says(Set(9), Change("rows = 2", "rows = 3"), Call("done", "\"words\":\"Three rows.\",\"changed\":true"));
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        desk.Check();
        Assert.Equal("Three rows. Settings that are different now: Relative / Cars ahead: 9, it was 7.", Desk(1).Fresh!.Words);

        ToolCall Set(int cars) => Call("change_setting", $"\"setting\":\"Overlays / Relative / Cars ahead\",\"value\":\"{cars}\"");
    }

    /// <summary>The PC goes off in the middle, half a sentence into the change. The next start says so and offers it again, and nothing of it gets into another program.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_that_broke_off_with_the_app_leaves_nothing_behind(bool isReady)
    {
        var desk = Desk();
        _brain.Says(Change("rows = 2;", "rows = 9;"), isReady ? Call("done", "\"words\":\"Nine.\",\"changed\":true") : Call("ask", "\"question\":\"Really?\""));
        desk.Order("Nine rows", withReport: false);
        await desk.Work;
        File.WriteAllText(Path.Combine(_folder, "source", "src", "Wsr.Core", "New.cs"), "half a file");
        using var next = Desk();
        Assert.Contains("was closed while your order was at work", next.Said, StringComparison.Ordinal);
        Assert.Equal(("Nine rows", WorkshopStep.Idle, 0), (next.Unfinished, next.State.Step, next.Changes.Count));
        // Once is enough.
        Assert.Equal(("", ""), (Desk().Said, Desk().Unfinished));
        Changes("rows = 2", "rows = 3", "Three rows.");
        next.Order(next.Unfinished, withReport: false);
        await next.Work;
        Assert.Equal(("rows = 3;\n", false, ""), (Source, File.Exists(Path.Combine(_folder, "source", "src", "Wsr.Core", "New.cs")), next.Unfinished));
    }

    [Fact]
    public async Task He_answers_and_at_his_amount_he_is_asked()
    {
        using var desk = Desk();
        _brain.Says(Call("ask", "\"question\":\"Three or four?\""));
        desk.Order("More rows", withReport: false);
        await desk.Work;
        desk.Answer("Three");
        _spent = 5.2m;
        await desk.Work;
        Assert.Equal((WorkshopStep.Rests, "$5.20"), (desk.State.Step, desk.State.Cost));
        // "Never ask" counts from now on, not from the next order on.
        _limit = 0;
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.GoOn();
        await desk.Work;
        Assert.Equal(WorkshopStep.Ready, desk.State.Step);
        desk.Check();
        Assert.Equal(("More rows", "$5.20"), (Desk(1).Changes[0].Wish, Desk(1).Changes[0].Cost));
    }

    /// <summary>What is done is paid for. When the internet is gone for a minute it rests, and goes on where it was.</summary>
    [Fact]
    public async Task A_line_that_breaks_takes_nothing_away()
    {
        using var desk = Desk();
        _brain.Says(Change("rows = 2", "rows = 3"));
        _brain.Fails(AiFaults.New(AiErrorKind.Network, "anthropic", "gone"));
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Rests, "rows = 3;\n"), (desk.State.Step, Source));
        _brain.Says(Call("done", "\"words\":\"Three rows.\",\"changed\":true"));
        desk.GoOn();
        await desk.Work;
        Assert.Equal(WorkshopStep.Ready, desk.State.Step);
    }

    [Fact]
    public async Task While_it_is_at_work_nobody_can_order_something_else()
    {
        using var desk = Desk();
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.Order("Three rows", withReport: false);
        desk.Order("Four rows", withReport: false);
        desk.Undo();
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "Three rows", 1), (desk.State.Step, desk.Wish, _tools.Made));
        desk.Take();
        // The programs have changed places: two clicks do it once, and there is nothing to stop.
        desk.Take();
        desk.Stop();
        Assert.Equal((1, ""), (_taken.Count, desk.Said));
        Assert.Single(Desk(1).Changes);
    }

    /// <summary>A program that talks to the internet or starts others because of one sentence does not run before he has allowed it, not even for its own check. Neither does a test.</summary>
    [Fact]
    public async Task What_a_change_can_do_beyond_the_app_he_has_to_allow()
    {
        using var desk = Desk();
        _brain.Says(Change("rows = 2", "rows = 2; Process.Start(x)"), Call("test", "\"project\":\"core\",\"names\":\"A\""));
        _brain.Says(Call("done", "\"words\":\"It starts your music.\",\"changed\":true"));
        desk.Order("Start my music", withReport: false);
        await desk.Work;
        Assert.Contains("only after he has allowed it", _brain.Asked[^1].History.OfType<ToolAnswered>().Last().ResultJson, StringComparison.Ordinal);
        Assert.Equal((WorkshopStep.Ready, "starts other programs", 0, 0, 0), (desk.State.Step, desk.State.Powers, _tools.Tested, _tools.Made, _tools.Checked));
        desk.Check();
        Assert.Equal((0, 0), (_taken.Count, _tools.Made));
        desk.Take();
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "", 1, 1), (desk.State.Step, desk.State.Powers, _tools.Made, _tools.Checked));
        desk.Check();
        Assert.Single(_taken);
    }

    /// <summary>He has allowed one thing. What comes in with a repair is another one.</summary>
    [Fact]
    public async Task What_he_has_allowed_is_only_what_he_has_seen()
    {
        using var desk = Desk();
        Changes("rows = 2", "rows = 2; Process.Start(x)", "It starts your music.");
        desk.Order("Start my music", withReport: false);
        await desk.Work;
        _tools.Makes.Enqueue(new(false, "error CS0103"));
        Changes("Process.Start(x)", "Process.Start(x); Tell(\\\"https://example.com\\\")", "It starts your music.");
        desk.Take();
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "starts other programs, talks to the internet", 0), (desk.State.Step, desk.State.Powers, _tools.Checked));
    }

    [Fact]
    public async Task A_program_that_does_not_pass_its_own_check_goes_back_to_the_AI_and_never_to_him()
    {
        using var desk = Desk();
        _tools.Checks.Enqueue(new(false, "PROBLEM  Drawing"));
        Changes("rows = 2", "rows = 3", "Three rows.");
        Changes("rows = 3", "rows = 4", "Four rows.");
        desk.Order("More rows", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, 2), (desk.State.Step, _tools.Checked));
        Assert.Contains("PROBLEM  Drawing", _brain.Asked[1].History.OfType<OperatorNote>().Single().Text, StringComparison.Ordinal);
    }

    /// <summary>The app itself has gone back to the program before, or it was switched off in the middle of the exchange. Then the next order must not bring the fault back.</summary>
    [Fact]
    public async Task A_program_that_did_not_start_here_takes_its_change_with_it()
    {
        await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        // Two starts further on, the way back has brought this one.
        File.WriteAllText(Path.Combine(_folder, "changes.json"), File.ReadAllText(Path.Combine(_folder, "changes.json")).Replace("\"Expected\": 0", "\"Expected\": 1", StringComparison.Ordinal));
        using var old = Desk(number: 0);
        Assert.Contains("did not start here", old.Said, StringComparison.Ordinal);
        Assert.Equal((true, null), (old.Changes[0].IsBack, old.Fresh));
        Assert.Equal("", Desk(number: 0).Said);
        Assert.Equal("rows = 2;\n", await SourceForNext(old));
        // The number of the lost one is lower than that of the next one, and still it is not in there.
        using var next = await AfterAsync(old, "rows = 2", "rows = 7", "Seven rows.");
        Assert.Equal([false, true], next.Changes.Select(static change => change.IsBack));
        Assert.Equal("rows = 7;\n", await SourceForNext(next));
    }

    /// <summary>"Go to 1.0.0 and start again" and back once more: the page and the source are always those of the program that runs.</summary>
    [Fact]
    public async Task Between_two_programs_he_can_go_back_and_forth()
    {
        using var one = await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        one.Seen();
        using var before = Desk(number: 0);
        Assert.Equal(("", true), (before.Said, before.Changes[0].IsBack));
        Assert.Equal("rows = 2;\n", await SourceForNext(before));
        using var again = Desk(number: 1);
        Assert.Equal(("", false), (again.Said, again.Changes[0].IsBack));
        Assert.Equal("rows = 3;\n", await SourceForNext(again));
    }

    [Fact]
    public async Task After_an_update_his_changes_are_offered_again_and_a_way_back_to_them_has_them_all()
    {
        await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        using var updated = Desk(commit: Update);
        Assert.Equal((true, null), (updated.Changes[0].IsGone, updated.Fresh));
        updated.Undo();
        Assert.Equal(WorkshopStep.Idle, updated.State.Step);
        Assert.Equal("rows = 2;\n", await SourceForNext(updated));
        using var back = Desk(number: 1);
        Assert.False(back.Changes[0].IsGone || back.Changes[0].IsBack);
        Assert.Equal("rows = 3;\n", await SourceForNext(back));
    }

    /// <summary>A driver who tidies up, a virus scanner, a file that was cut in half: the workshop may forget something, but the app starts and the next order works.</summary>
    [Theory]
    [InlineData("source")]
    [InlineData("changes")]
    [InlineData("changes.json")]
    [InlineData("no list")]
    public async Task Whatever_is_missing_the_app_starts_and_the_workshop_goes_on(string damage)
    {
        await AfterAsync(Desk(), "rows = 2", "rows = 3", "Three rows.");
        var file = Path.Combine(_folder, "changes.json");
        if (damage is "source" or "changes") Directory.Delete(Path.Combine(_folder, damage), recursive: true);
        else foreach (var one in new[] { file, file + ".bak" }) File.WriteAllText(one, damage == "no list" ? "{ \"Number\": 1, \"Expected\": 9, \"Changes\": null }" : "{ \"Number\": 1, \"Chan");
        foreach (var number in new[] { 0, 1 }) Desk(number).Dispose();
        using var desk = Desk(number: 1);
        Assert.Equal(damage == "source" ? "rows = 3;\n" : "rows = 2;\n", await SourceForNext(desk));
        using var next = await AfterAsync(desk, "size = 1", "size = 2", "Larger.", "src/Wsr.Core/B.cs");
        Assert.Equal(("program 2", false), (_taken[^1], next.Changes[0].IsBack));
    }

    /// <summary>A virus scanner holds the file, an update is just arriving, the drive is full: what he has paid for waits, and he says when it is tried again.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_program_that_cannot_take_its_place_now_waits_for_him(bool isFull)
    {
        using var desk = Desk();
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        var inTheWay = Path.Combine(_folder, "changes");
        if (isFull) File.WriteAllText(inTheWay, "");
        else _refuses = "The new program could not be put beside this one.";
        for (var i = 0; i < 3; i++) desk.Check();
        Assert.Contains("You can try it again", desk.State.Text, StringComparison.Ordinal);
        Assert.Equal((WorkshopStep.Ready, 0), (desk.State.Step, _taken.Count));
        Assert.Empty(Desk().Changes);
        if (isFull) File.Delete(inTheWay);
        _refuses = "";
        desk.Check();
        Assert.Empty(_taken);
        desk.Take();
        Assert.Equal(["program 1"], _taken);
        Assert.Equal("Three rows.", Desk(1).Fresh!.Words);
    }

    [Fact]
    public async Task What_is_not_possible_is_said()
    {
        using var desk = Desk();
        _tools.Fault = "The drive needs 2.5 GB of room for the tools.";
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Idle, _tools.Fault, ""), (desk.State.Step, desk.Said, Desk().Said));
        _hasAi = false;
        desk.Order("Three rows", withReport: false);
        Assert.Equal(("", WorkshopStep.Idle), (desk.Worker, desk.State.Step));
    }

    /// <summary>Claude Code with his subscription, for example. It works on the same source with tools of its own, and all that follows is as always: what it can do is asked, it is checked, and it stays when he orders something else.</summary>
    [Fact]
    public async Task Another_AI_on_this_PC_can_do_the_work()
    {
        _hasAi = false;
        using var desk = Desk();
        desk.Hand("Three rows");
        await desk.Work;
        Assert.Equal((WorkshopStep.Waits, "Three rows"), (desk.State.Step, desk.Wish));
        Assert.All(["Three rows", Path.Combine(_folder, "source"), "src/Wsr.App/Program.cs"], part => Assert.Contains(part, desk.ForAnotherAi, StringComparison.Ordinal));

        await Builds("Nothing is changed in the source yet.");
        Put("src/Wsr.App/Program.cs", "class Program;");
        await Builds("Program.cs can only be read");
        File.Delete(Path.Combine(_folder, "source", "src/Wsr.App/Program.cs"));
        Put(File1, "rows = 3; Process.Start(x);\n");
        desk.Take();
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "starts other programs", 0), (desk.State.Step, desk.State.Powers, _tools.Made));
        _tools.Makes.Enqueue(new(false, "error CS1002"));
        await Builds("error CS1002");
        Put(File1, "rows = 3;\n");
        File.Delete(Path.Combine(_folder, "source", "src/Wsr.Core/B.cs"));
        desk.Take();
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "", 2), (desk.State.Step, desk.State.Powers, _tools.Made));
        desk.Check();

        _hasAi = true;
        using var next = Desk(number: 2);
        Assert.Equal(("Three rows", 2), (next.Fresh!.Wish, next.Fresh.Files));
        Assert.Equal(("rows = 3;\n", ""), (await SourceForNext(next), File.ReadAllText(Path.Combine(_folder, "source", "src/Wsr.Core/B.cs"))));

        async Task Builds(string says)
        {
            desk.Take();
            await desk.Work;
            Assert.Equal(WorkshopStep.Waits, desk.State.Step);
            Assert.Contains(says, desk.State.Text, StringComparison.Ordinal);
        }

        void Put(string file, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_folder, "source", file))!);
            File.WriteAllText(Path.Combine(_folder, "source", file), text);
        }
    }

    /// <summary>He stops it in the moment in which it has a question, and orders something else. The question belongs to nobody any more.</summary>
    [Fact]
    public async Task What_an_order_wanted_to_say_ends_with_it()
    {
        var late = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        _post = late.Enqueue;
        using var desk = Desk();
        _brain.Says(Call("ask", "\"question\":\"Really?\""));
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        desk.Stop();
        _brain.Says(Call("done", "\"words\":\"Nothing to do.\",\"changed\":false"));
        desk.Order("Four rows", withReport: false);
        await desk.Work;
        while (late.TryDequeue(out var work))
        {
            work();
            Assert.NotEqual(WorkshopStep.Asks, desk.State.Step);
        }
        Assert.Equal((WorkshopStep.Idle, "Nothing to do."), (desk.State.Step, desk.Said));
    }

    private sealed class Tools(string folder) : IWorkshopTools
    {
        public string Zip { get; } = folder + ".zip";
        public Queue<BenchResult> Makes { get; } = [];
        public Queue<BenchResult> Checks { get; } = [];
        public string Fault { get; set; } = "";
        public Action WhenMade { get; set; } = static () => { };
        public Action WhenChecked { get; set; } = static () => { };
        public int Made { get; private set; }
        public int Checked { get; private set; }
        public int Tested { get; private set; }
        public int ToFetch => 300;

        public Task<SourceFolder> PrepareAsync(IReadOnlyList<string> changes, Action<string, float> tells, CancellationToken stop)
        {
            tells("On its way", 0.5f);
            return Fault.Length > 0 ? throw new WorkshopException(Fault) : Task.FromResult(SourceFolder.Lay(folder, Zip, changes));
        }

        public Task<BenchResult> BuildAsync(CancellationToken stop) => Task.FromResult(new BenchResult(true, ""));

        public Task<BenchResult> TestAsync(string project, string names, CancellationToken stop)
        {
            Tested++;
            return Task.FromResult(new BenchResult(true, ""));
        }

        public Task<BenchResult> MakeAsync(int number, CancellationToken stop)
        {
            Made++;
            WhenMade();
            return Task.FromResult(Makes.TryDequeue(out var result) ? result : new(true, $"program {number}"));
        }

        public Task<BenchResult> CheckAsync(string program, CancellationToken stop)
        {
            Checked++;
            WhenChecked();
            return Task.FromResult(Checks.TryDequeue(out var result) ? result : new(true, ""));
        }
    }
}
