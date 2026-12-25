using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Workshop;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>An order from his words to the new program, with an AI from a script, tools that only pretend, and a program that is exchanged on paper.</summary>
public sealed class WorkshopDeskTests : WithFolder
{
    private const string File1 = "src/Wsr.Core/A.cs", Commit = "0123456789abcdef0123456789abcdef01234567";
    private readonly ScriptedBrain _brain = new();
    private readonly Tools _tools;
    private readonly List<string> _taken = [];
    private bool _drives, _hasAi = true;
    private decimal _spent;
    private string _refuses = "", _report = "[relative] 1 | 2";
    private readonly FakeTime _clock = new();

    private static async Task WaitFor(Func<bool> happens)
    {
        for (var tries = 0; !happens(); tries++)
        {
            Assert.True(tries < 500);
            await Task.Delay(10);
        }
    }

    public WorkshopDeskTests()
    {
        _tools = new Tools(Path.Combine(_folder, "source"));
        Directory.CreateDirectory(Path.Combine(_folder, "source", "src", "Wsr.Core"));
        Directory.CreateDirectory(Path.Combine(_folder, "source", "docs"));
        File.WriteAllText(Path.Combine(_folder, "source", File1), "rows = 2;\n");
        File.WriteAllText(Path.Combine(_folder, "source", "docs", "ARCHITECTURE.md"), "THE CONTRACT");
    }

    private WorkshopDesk Desk(int number = 0, string commit = Commit) => new(new WorkshopSurroundings
    {
        Brain = () => new(_hasAi ? _brain : null, "model", ""), Spent = () => _spent, MaySpend = () => true, Limit = () => 5, Report = _ => Task.FromResult(_report), Drives = () => _drives,
        Take = program =>
        {
            if (_refuses.Length == 0) _taken.Add(program);
            return _refuses;
        },
        Post = static work => work(),
    }, _tools, _folder, commit, number, _clock);

    private string Source => File.ReadAllText(Path.Combine(_folder, "source", File1));

    private int _calls;

    private void Changes(string from, string to, string words) => _brain.Says(Call("change", $"\"file\":\"{File1}\",\"old\":\"{from}\",\"new\":\"{to}\""), Call("done", $"\"words\":\"{words}\",\"changed\":true"));

    private ToolCall Call(string name, string given) => new($"c{++_calls}", name, $"{{{given}}}");

    [Fact]
    public async Task His_change_is_in_the_program_that_starts_when_he_is_out_of_the_car()
    {
        _drives = true;
        using var desk = Desk();
        Assert.Equal(("Claude", 300), (desk.Worker, desk.ToFetch));
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.Order("Three rows, please", withReport: true);
        // Nothing is built beside somebody who drives. When it is ready he has just got in again.
        await WaitFor(() => desk.State.Text.Contains("out of the car", StringComparison.Ordinal));
        Assert.Equal((WorkshopStep.Works, 0), (desk.State.Step, _tools.Built));
        _tools.WhenMade = () => _drives = true;
        _drives = false;
        _clock.Advance(2);
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "", "rows = 3;\n"), (desk.State.Step, desk.State.Powers, Source));
        // He drives: the program that runs goes on.
        desk.Check();
        Assert.Empty(_taken);
        _drives = false;
        desk.Check();
        Assert.Equal(["program 1"], _taken);
        // The next program finds the change in its list, and he is told.
        using var next = Desk(number: 1);
        Assert.Equal(("Three rows.", "Three rows, please", 1), (next.Fresh!.Words, next.Fresh.Wish, next.Fresh.Files));
        next.Seen();
        Assert.Null(next.Fresh);
        Assert.Null(Desk(number: 1).Fresh);
        Assert.Single(Desk(number: 1).Changes);
        Assert.Contains("+rows = 3;", File.ReadAllText(Path.Combine(_folder, "changes", "1", "change.patch")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_he_takes_back_is_out_of_the_source_and_the_program_is_built_without_it()
    {
        using (var desk = Desk())
        {
            Changes("rows = 2", "rows = 3", "Three rows.");
            desk.Order("Three rows", withReport: false);
            await desk.Work;
            desk.Take();
        }
        using var next = Desk(number: 1);
        // The next order knows what was changed last: "it is not right yet" would say nothing.
        Changes("rows = 3", "rows = 4", "Four rows.");
        next.Order("One more", withReport: false);
        await next.Work;
        Assert.Contains("+rows = 3;", Assert.Single(_brain.Asked[^1].History.OfType<RaceFacts>()).Json, StringComparison.Ordinal);
        next.Take();
        using var last = Desk(number: 2);
        last.Undo();
        await last.Work;
        Assert.Equal(("rows = 3;\n", 3), (Source, _taken.Count));
        Assert.Equal([true, false], last.Changes.Select(static change => change.IsBack));
        using var again = Desk(number: 3);
        again.Undo();
        await again.Work;
        Assert.Equal(("rows = 2;\n", "program 4"), (Source, _taken[^1]));
        Assert.True(again.Changes.All(static change => change.IsBack));
    }

    [Fact]
    public async Task When_he_stops_it_nothing_stays()
    {
        using var desk = Desk();
        _brain.Says(Call("change", $"\"file\":\"{File1}\",\"old\":\"rows = 2\",\"new\":\"rows = 3\""), Call("ask", "\"question\":\"Really?\""));
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Asks, "Really?", "rows = 3;\n"), (desk.State.Step, desk.State.Text, Source));
        desk.Stop();
        await desk.Work;
        Assert.Equal((WorkshopStep.Idle, "rows = 2;\n"), (desk.State.Step, Source));
        Assert.Empty(desk.Changes);
        // And the next order begins from the start.
        Changes("rows = 2", "rows = 5", "Five.");
        desk.Order("Five rows", withReport: false);
        await desk.Work;
        Assert.Equal("rows = 5;\n", Source);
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
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.GoOn();
        await desk.Work;
        Assert.Equal(WorkshopStep.Ready, desk.State.Step);
        desk.Take();
        Assert.Equal(("More rows", "$5.20"), (Desk(1).Changes[0].Wish, Desk(1).Changes[0].Cost));
    }

    /// <summary>A program that talks to the internet or starts others because of one sentence does not start by itself.</summary>
    [Fact]
    public async Task What_a_change_can_do_beyond_the_app_he_has_to_allow()
    {
        using var desk = Desk();
        Changes("rows = 2", "rows = 2; Process.Start(x)", "It starts your music.");
        desk.Order("Start my music", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Ready, "starts other programs"), (desk.State.Step, desk.State.Powers));
        desk.Check();
        Assert.Empty(_taken);
        desk.Take();
        Assert.Single(_taken);
    }

    [Fact]
    public async Task A_program_that_does_not_pass_its_own_check_goes_back_to_the_AI_and_never_to_him()
    {
        using var desk = Desk();
        _tools.Made.Enqueue(new(false, "PROBLEM  Drawing"));
        Changes("rows = 2", "rows = 3", "Three rows.");
        Changes("rows = 3", "rows = 4", "Four rows.");
        desk.Order("More rows", withReport: false);
        await desk.Work;
        Assert.Equal(WorkshopStep.Ready, desk.State.Step);
        Assert.Contains("PROBLEM  Drawing", _brain.Asked[1].History.OfType<OperatorNote>().Single().Text, StringComparison.Ordinal);
    }

    /// <summary>The app itself has gone back to the program before. The source must do the same, or every later order would bring the fault back.</summary>
    [Fact]
    public async Task A_program_that_did_not_start_here_takes_its_change_with_it()
    {
        using (var desk = Desk())
        {
            Changes("rows = 2", "rows = 3", "Three rows.");
            desk.Order("Three rows", withReport: false);
            await desk.Work;
            desk.Take();
        }
        using var old = Desk(number: 0);
        Assert.Contains("did not start here", old.Said, StringComparison.Ordinal);
        Assert.Equal(("rows = 2;\n", true, null), (Source, old.Changes[0].IsBack, old.Fresh));
        Assert.Equal("", Desk(number: 0).Said);
    }

    [Fact]
    public async Task After_an_update_his_changes_are_offered_again()
    {
        using (var desk = Desk())
        {
            Changes("rows = 2", "rows = 3", "Three rows.");
            desk.Order("Three rows", withReport: false);
            await desk.Work;
            desk.Take();
        }
        using var updated = Desk(commit: "fedcba9876543210fedcba9876543210fedcba98");
        Assert.Equal((true, false, null), (updated.Changes[0].IsGone, updated.Changes[0].IsBack, updated.Fresh));
        updated.Undo();
        Assert.Equal(WorkshopStep.Idle, updated.State.Step);
    }

    [Fact]
    public async Task Whatever_goes_wrong_is_said_and_nothing_is_changed()
    {
        using var desk = Desk();
        _tools.Fault = "The drive needs 2.5 GB of room for the tools.";
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        Assert.Equal((WorkshopStep.Idle, _tools.Fault), (desk.State.Step, desk.Said));
        _tools.Fault = "";
        // Windows does not let the new program start.
        _refuses = "Windows does not let it start.";
        Changes("rows = 2", "rows = 3", "Three rows.");
        desk.Order("Three rows", withReport: false);
        await desk.Work;
        desk.Take();
        await desk.Work;
        Assert.Equal((_refuses, "rows = 2;\n", 0), (desk.Said, Source, desk.Changes.Count));
        _hasAi = false;
        desk.Order("Three rows", withReport: false);
        Assert.Equal(("", WorkshopStep.Idle), (desk.Worker, desk.State.Step));
        Assert.Contains(Commit, desk.ForAnotherAi("Three rows"), StringComparison.Ordinal);
    }

    private sealed class Tools(string folder) : IWorkshopTools
    {
        public Queue<BenchResult> Made { get; } = [];
        public string Fault { get; set; } = "";
        public Action WhenMade { get; set; } = static () => { };
        public int Built { get; private set; }
        public int ToFetch => 300;

        public Task<SourceFolder> PrepareAsync(Action<string, float> tells, CancellationToken stop)
        {
            tells("On its way", 0.5f);
            return Fault.Length > 0 ? throw new WorkshopException(Fault) : Task.FromResult(new SourceFolder(folder));
        }

        public Task<BenchResult> BuildAsync(CancellationToken stop)
        {
            Built++;
            return Task.FromResult(new BenchResult(true, ""));
        }

        public Task<BenchResult> TestAsync(string project, string names, CancellationToken stop) => Task.FromResult(new BenchResult(true, ""));

        public Task<BenchResult> MakeAsync(int number, CancellationToken stop)
        {
            WhenMade();
            return Task.FromResult(Made.TryDequeue(out var result) ? result : new(true, $"program {number}"));
        }
    }
}
