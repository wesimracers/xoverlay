using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Talk;

namespace Wsr.Engineer.Workshop;

/// <summary>Everything that makes a program out of the source on this PC.</summary>
public interface IWorkshopTools : IWorkbench
{
    /// <summary>MB that have to be fetched first, 0 = all is there.</summary>
    int ToFetch { get; }

    /// <summary>Fetches the tools and the source of the running version, as far as they are missing, and lays the source out.</summary>
    /// <param name="changes">See <see cref="SourceFolder.Lay"/>.</param>
    /// <param name="tells">What is on its way, and how much of it is here, 0..1.</param>
    /// <exception cref="WorkshopException">It is not possible now. The message is for the driver.</exception>
    Task<SourceFolder> PrepareAsync(IReadOnlyList<string> changes, Action<string, float> tells, CancellationToken stop);

    /// <summary>Makes the whole program out of the source as one file. Nothing of it runs yet.</summary>
    /// <param name="number">Of the program: it carries it in its version.</param>
    /// <returns>When it works the text is the place of the file, otherwise what is wrong.</returns>
    Task<BenchResult> MakeAsync(int number, CancellationToken stop);

    /// <summary>Starts a finished program for its own check. It shows a small window for a moment.</summary>
    Task<BenchResult> CheckAsync(string program, CancellationToken stop);
}

public sealed record WorkshopSurroundings
{
    /// <summary>Who thinks for the driver when there is time for it.</summary>
    public required Func<Chosen<IBrain>> Brain { get; init; }
    /// <summary>US dollars, a sum that only grows, and whether his limits allow more.</summary>
    public required Func<decimal> Spent { get; init; }
    public required Func<bool> MaySpend { get; init; }
    /// <summary>US dollars for one order before he is asked, 0 = he is never asked.</summary>
    public required Func<float> Limit { get; init; }
    /// <summary>What the overlays show and what the app knows, without names of people.</summary>
    public required Func<string, Task<string>> Report { get; init; }
    /// <summary>He sits in the car: whatever happens, the app goes on as it is.</summary>
    public required Func<bool> Drives { get; init; }
    /// <summary>Puts a program file in the place of the one that runs, and that one ends. Says why not, empty = it is on its way.</summary>
    public required Func<string, string> Take { get; init; }
    /// <summary>For the settings of the program that runs. Null = none runs.</summary>
    public IAppHands? Hands { get; init; }
    /// <summary>On the thread of the window, to which everything here belongs.</summary>
    public required Action<Action> Post { get; init; }
    /// <summary>The page shows something else now.</summary>
    public Action Changed { get; init; } = static () => { };
}

/// <summary>What the workshop has done on this PC.</summary>
public sealed class WorkshopMemory
{
    /// <summary>Of the newest program that was made here.</summary>
    public int Number;
    /// <summary>The program that was to start next, 0 = none. When it is another one that starts, this one did not.</summary>
    public int Expected;
    /// <summary>The order that is at work. When the app starts and finds one, it has ended in the middle of it.</summary>
    public string Open = "";
    /// <summary>He has seen what the newest change does.</summary>
    public bool IsSeen = true;
    /// <summary>The newest first.</summary>
    public List<WorkshopChange> Changes = [];
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
[JsonSerializable(typeof(WorkshopMemory))]
internal sealed partial class WorkshopJson : JsonSerializerContext;

/// <summary>
/// The app changes itself. An order goes from the driver's words over an AI, the build and the check of the new program to the exchange, and every step can be stopped.
/// Nothing has to be taken back then: the files of every change lie in a folder of their own, and before each order the source is laid out as it is in the program that runs.
/// So it does not matter where something broke off, or which program came back.
/// </summary>
/// <param name="commit">The source of the running program, <paramref name="number"/> which of our own programs it is, 0 = one that everybody has.</param>
public sealed class WorkshopDesk : IWorkshopDesk, IDisposable
{
    /// <summary>The folder with the files of every change, and the beginning of the name of their list.</summary>
    public const string Kept = "changes";
    private const string MemoryFile = Kept + ".json", Difference = "change.patch", Reads = "Reads your order.";
    /// <summary>Letters of the last change that go along with the next order, and how often the finished program may fail its check.</summary>
    private const int LongestDifference = 20_000, MostFailures = 2;
    private readonly WorkshopSurroundings _with;
    private readonly IWorkshopTools _tools;
    private readonly string _folder, _commit;
    private readonly int _number;
    private readonly TimeProvider _clock;
    private WorkshopMemory _memory;
    private CancellationTokenSource _stop = new();
    private WorkshopCrew? _crew;
    private SourceFolder? _source;
    /// <summary>What is different now, in the words of the AI.</summary>
    private string _words = "";
    /// <summary>What he has allowed the change to do beyond this program.</summary>
    private IReadOnlyList<string> _allows = [];
    private Finished? _ready;
    /// <summary>It could not take the place of this one. It tries again only when he says so.</summary>
    private bool _isHeld;
    private decimal _spentBefore, _allowed;

    /// <param name="Undone">The change that this program does not have any more. Null = it has a new one.</param>
    private sealed record Finished(string Program, int Number, WorkshopChange? Undone);

    public WorkshopDesk(WorkshopSurroundings with, IWorkshopTools tools, string folder, string commit, int number, TimeProvider clock)
    {
        (_with, _tools, _folder, _commit, _number, _clock) = (with, tools, folder, commit, number, clock);
        // Whatever has become of that file, the app starts.
        _memory = SafeFile.Read(Path.Combine(folder, MemoryFile), static bytes => JsonSerializer.Deserialize(bytes, WorkshopJson.Default.WorkshopMemory) is { Changes: not null, Open: not null } memory ? memory : null) ?? new WorkshopMemory();
        _memory.Number = Math.Max(_memory.Number, number);
        Judge();
        if (_memory is { Expected: 0, Open: "" }) return;
        if (_memory.Expected > 0 && _memory.Expected != number)
        {
            _memory.IsSeen = true;
            if (_memory.Changes.Find(change => change.Number == _memory.Expected) is { } lost) Said = $"The program with your change did not start here, so the one before is back, without it: {lost.Words}";
            else if (_memory.Changes.Find(change => change.Back == _memory.Expected) is { } kept) Said = $"The program without this change did not start here, so the one that has it is back: {kept.Words}";
        }
        if (_memory.Open.Length > 0) (Unfinished, Said) = (_memory.Open, $"The app was closed while your order was at work. Nothing of it is in the program: \"{_memory.Open}\"");
        (_memory.Expected, _memory.Open) = (0, "");
        Save();
    }

    public WorkshopState State { get; private set; } = new(WorkshopStep.Idle);
    public string Worker => _with.Brain().Part?.Provider switch { null => "", "anthropic" => "Claude", "google" => "Gemini", "xai" => "Grok", _ => "ChatGPT" };
    public int ToFetch => _tools.ToFetch;
    public string Said { get; private set; } = "";
    public string Wish { get; private set; } = "";
    public string Unfinished { get; private set; } = "";
    public IReadOnlyList<WorkshopChange> Changes => _memory.Changes;
    public WorkshopChange? Fresh => _memory.IsSeen ? null : Newest;

    /// <summary>What is going on in the background.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    private WorkshopChange? Newest => _memory.Changes.Find(static change => change is { IsBack: false, IsGone: false });

    private string FolderOf(int number) => Path.Combine(_folder, Kept, $"{number}");
    private string FilesOf(int number) => Path.Combine(FolderOf(number), "files");

    /// <summary>Once per second: a program that is ready starts as soon as he is out of the car.</summary>
    public void Check()
    {
        if (State is { Step: WorkshopStep.Ready, Powers: "" } && !_isHeld && !_with.Drives()) Take();
    }

    public void Order(string wish, bool withReport, string said = "")
    {
        if (State.Step != WorkshopStep.Idle || _with.Brain() is not { Part: { } brain } chosen) return;
        Begin(wish, without: null, async stop =>
        {
            var report = withReport ? await _with.Report(wish).ConfigureAwait(false) : "";
            _crew = new WorkshopCrew(brain, chosen.Model, _source!, new Bench(this), await File.ReadAllTextAsync(Path.Combine(_source!.Folder, "docs", "ARCHITECTURE.md"), stop).ConfigureAwait(false), _with.Hands, chosen.Manner);
            _crew.Does += what => Show(new(WorkshopStep.Works, $"{what}.", Cost: Cost), stop);
            _crew.Order(wish, report + LastChange(), said);
            await GoOnAsync(stop).ConfigureAwait(false);
        });
    }

    public void Answer(string words)
    {
        if (State.Step != WorkshopStep.Asks || _crew is null) return;
        _crew.Answer(words);
        Run(new(WorkshopStep.Works, Reads, Cost: Cost), stop => GoOnAsync(stop));
    }

    public void GoOn()
    {
        if (State.Step != WorkshopStep.Rests) return;
        _allowed = _with.Limit() is > 0 and var limit ? _with.Spent() - _spentBefore + (decimal)limit : 0;
        Run(new(WorkshopStep.Works, Reads, Cost: Cost), stop => GoOnAsync(stop));
    }

    public void Stop()
    {
        // Once the programs have changed places there is nothing to stop any more.
        if (State.Step == WorkshopStep.Idle || _memory.Expected > 0) return;
        _stop.Cancel();
        Finish("Stopped. The program stays as it is.");
    }

    public void Hand(string wish)
    {
        if (State.Step != WorkshopStep.Idle) return;
        Begin(wish, without: null, stop =>
        {
            _words = "Another AI on this PC has made it.";
            Show(new(WorkshopStep.Waits, "The source is ready. Copy the order and give it to your other AI. Choose Build it when it has finished, and leave this app open until then."), stop);
            return Task.CompletedTask;
        });
    }

    public void Take()
    {
        if (State.Step != WorkshopStep.Waits && State.Step != WorkshopStep.Ready) return;
        if (State.Step == WorkshopStep.Waits || State.Powers.Length > 0)
        {
            if (State.Powers.Length > 0) _allows = _source!.NewPowers();
            Run(new(WorkshopStep.Works, "The program is built now.", Cost: Cost), stop => GoOnAsync(stop, isWritten: true));
        }
        else if (_ready is { } ready)
        {
            var why = Exchange(ready);
            _isHeld = why.Length > 0;
            Put(why.Length == 0 ? new(WorkshopStep.Builds, "The new program starts now.") : State with { Text = $"{why} You can try it again." });
        }
    }

    public void Undo()
    {
        if (State.Step != WorkshopStep.Idle || Newest is not { } newest) return;
        Begin("", without: newest, async stop =>
        {
            if (await MakeAsync($"The program is built without this change: {newest.Words}", newest, stop).ConfigureAwait(false) is not { Length: > 0 } fault) return;
            Log.Warn($"workshop: without change {newest.Number}: {fault}");
            Say("The program without this change could not be built, so it stays as it is. The log says why.", stop);
        });
    }

    public void Seen()
    {
        _memory.IsSeen = true;
        Save();
        _with.Changed();
    }

    public string ForAnotherAi => $"""
        Change wesimracers, a program for sim racers that runs on this PC, for its driver. His order: "{Wish}"

        1. Its source lies in {Shown("source")}, as it is in the program that runs. Read docs/ARCHITECTURE.md there first, it is the contract of the source.
        2. Make the smallest change that does what he has asked for, with a test where a rule changes. Change files only in src, tests and docs, none that says how the program is built, and none of these, which protect him: {string.Join(", ", SourceFolder.Closed)}.
        3. See whether it can be built, in that folder: {Shown("dotnet", "dotnet.exe")} build src/Wsr.App/Wsr.App.csproj -c Release -p:PublishAot=false, with DOTNET_CLI_HOME={Shown("home")} and NUGET_PACKAGES={Shown("packages")}. Do not start or close the app.
        4. Then tell him in one to three sentences what will be different, and that he chooses "Build it" on the page Workshop. The app builds it itself, checks it and starts it when he is out of the car.
        """;

    /// <summary>A place in the folder of the workshop without the name of his Windows account.</summary>
    private string Shown(params string[] parts)
    {
        var place = Path.Combine([_folder, .. parts]);
        return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) is { Length: > 0 } home ? place.Replace(home, "%LocalAppData%", StringComparison.OrdinalIgnoreCase) : place;
    }

    public void Dispose() => _stop.Cancel();

    // ---- the exchange ----

    /// <summary>First everything is written down, then the programs change places: whatever breaks off in between, the next start knows which one it is and what is in it.</summary>
    /// <returns>Why it did not work. Empty = this program ends now.</returns>
    private string Exchange(Finished ready)
    {
        var next = JsonSerializer.Deserialize(Bytes(_memory), WorkshopJson.Default.WorkshopMemory)!;
        foreach (var change in next.Changes.Where(change => change.Base == _commit))
        {
            // What was not in this program is not in the next one either, and what was to go and is still here stays, unless it goes now.
            if (change.Number > _number || change.Number == ready.Undone?.Number) change.Back = ready.Number;
            else if (change.IsIn(_number)) change.Back = 0;
        }
        (next.Expected, next.IsSeen, next.Open) = (ready.Number, ready.Undone is not null, "");
        try
        {
            if (ready.Undone is null)
            {
                _source!.Keep(FilesOf(ready.Number));
                File.WriteAllText(Path.Combine(FolderOf(ready.Number), Difference), _source.Difference());
                next.Changes.Insert(0, new(ready.Number, _clock.GetLocalNow().DateTime, Wish, _words, _source.Changed.Count, Cost) { Base = _commit });
            }
            SafeFile.Write(Path.Combine(_folder, MemoryFile), Bytes(next));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("workshop", error);
            return "Windows could not write down what is changed. Is the drive full?";
        }
        if (_with.Take(ready.Program) is { Length: > 0 } why)
        {
            Save();
            return why;
        }
        _memory = next;
        Judge();
        return "";
    }

    /// <summary>What is in the program that runs, and what is not.</summary>
    private void Judge()
    {
        foreach (var change in _memory.Changes) (change.IsGone, change.IsBack) = (change.Base != _commit || !Directory.Exists(FilesOf(change.Number)), !change.IsIn(_number));
    }

    // ---- in the background ----

    /// <summary>Everything begins with the source as it is in the program that runs.</summary>
    /// <param name="without">A change that shall not be in it any more.</param>
    private void Begin(string wish, WorkshopChange? without, Func<CancellationToken, Task> work)
    {
        (Said, Unfinished, Wish, _words, _allows, _crew, _ready, _isHeld, _spentBefore, _allowed) = ("", "", wish, "", [], null, null, false, _with.Spent(), (decimal)_with.Limit());
        _memory.Open = wish;
        Save();
        string[] changes = [.. _memory.Changes.Where(change => change is { IsBack: false, IsGone: false } && change != without).Select(change => FilesOf(change.Number)).Reverse()];
        Run(new(WorkshopStep.Fetches, "Looking what is there."), async stop =>
        {
            _source = await _tools.PrepareAsync(changes, (what, share) => Show(new(WorkshopStep.Fetches, what, share), stop), stop).ConfigureAwait(false);
            await work(stop).ConfigureAwait(false);
        });
    }

    /// <param name="isWritten">He has allowed what the new code can do, or it comes from another AI.</param>
    private async Task GoOnAsync(CancellationToken stop, bool isWritten = false)
    {
        for (var failures = 0; ; isWritten = false)
        {
            if (!isWritten)
            {
                Show(new(WorkshopStep.Works, Reads, Cost: Cost), stop);
                var result = await _crew!.WorkAsync(MaySpend, stop).ConfigureAwait(false);
                switch (result.Outcome)
                {
                    case WorkOutcome.Asks:
                        Show(new(WorkshopStep.Asks, result.Words, Cost: Cost), stop);
                        return;
                    case WorkOutcome.LimitReached:
                        Show(new(WorkshopStep.Rests, _with.MaySpend() ? "The amount after which I ask you is reached." : "Your spending limit on the page Engineer is reached.", Cost: Cost), stop);
                        return;
                    case WorkOutcome.Declined:
                        Say(result.Words, stop);
                        return;
                }
                _words = result.Words + Settings;
            }
            else if (_crew is null && _source!.Look() is { Length: > 0 } wrong)
            {
                Show(new(WorkshopStep.Waits, wrong), stop);
                return;
            }
            // Nothing of the new code has run so far.
            if (_source!.NewPowers() is var powers && powers.Except(_allows).Any())
            {
                Show(new(WorkshopStep.Ready, $"{_words} It is written and has not run yet.", Cost: Cost, Powers: string.Join(", ", powers)), stop);
                return;
            }
            if (await MakeAsync($"{_words} It is built and checked.", null, stop).ConfigureAwait(false) is not { Length: > 0 } fault) return;
            if (_crew is null)
            {
                Show(new(WorkshopStep.Waits, $"It does not work like this. Tell your other AI:\n{fault}"), stop);
                return;
            }
            if (++failures > MostFailures)
            {
                Say("The new program did not pass its own check, so the one you have stays as it is. Please say it once more in other words.", stop);
                return;
            }
            _crew.Note($"The finished program does not work:\n{fault}\nRepair that, then call done again.");
        }
    }

    /// <summary>A build takes half of the processor, and the check of the program shows a window: neither begins beside somebody who drives.</summary>
    /// <returns>What is wrong with the program, for the AI. Empty = it is ready.</returns>
    private async Task<string> MakeAsync(string words, WorkshopChange? undone, CancellationToken stop)
    {
        await OutOfTheCarAsync(stop).ConfigureAwait(false);
        Show(new(WorkshopStep.Builds, "The program is built. This takes about a minute.", Cost: Cost), stop);
        var number = Interlocked.Increment(ref _memory.Number);
        var made = await _tools.MakeAsync(number, stop).ConfigureAwait(false);
        if (!made.Works) return made.Text;
        await OutOfTheCarAsync(stop).ConfigureAwait(false);
        Show(new(WorkshopStep.Builds, "The new program checks itself.", Cost: Cost), stop);
        if (await _tools.CheckAsync(made.Text, stop).ConfigureAwait(false) is { Works: false } wrong) return wrong.Text;
        _ready = new(made.Text, number, undone);
        Show(new(WorkshopStep.Ready, $"{words} It starts when you are out of the car.", Cost: Cost, IsUndo: undone is not null), stop);
        return "";
    }

    private async Task OutOfTheCarAsync(CancellationToken stop)
    {
        while (_with.Drives())
        {
            Show(new(WorkshopStep.Works, "It goes on when you are out of the car.", Cost: Cost), stop);
            await Task.Delay(TimeSpan.FromSeconds(1), _clock, stop).ConfigureAwait(false);
        }
    }

    /// <summary>One thing after the other. Whatever goes wrong ends the order, and nothing of it is in the program.</summary>
    /// <param name="state">At once, so that nobody can begin something else meanwhile.</param>
    private void Run(WorkshopState state, Func<CancellationToken, Task> job)
    {
        _stop = new CancellationTokenSource();
        Put(state);
        var (before, stop) = (Work, _stop.Token);
        Work = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            try
            {
                await job(stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // He has stopped it himself.
            }
            // The work so far is paid for. A line that is gone for a minute must not take it away.
            catch (AiException error) when (_crew is not null)
            {
                Show(new(WorkshopStep.Rests, error.Message, Cost: Cost), stop);
            }
            catch (Exception error)
            {
                if (error is not (AiException or WorkshopException)) Log.Error("workshop", error);
                Say(error is AiException or WorkshopException ? error.Message : "That did not work. The log says why. The program stays as it is.", stop);
            }
        }, CancellationToken.None);
    }

    private bool MaySpend() => _with.MaySpend() && (_allowed <= 0 || _with.Spent() - _spentBefore < _allowed);

    /// <summary>What it has set counts at once and stays, whatever becomes of the order.</summary>
    private string Settings => _crew?.Settings is { Length: > 0 } set ? $" Settings that are different now: {set}." : "";

    private string Cost => _with.Spent() - _spentBefore is >= 0.005m and var spent ? FormattableString.Invariant($"${spent:F2}") : "";

    /// <summary>"It is not right yet" says nothing without what was changed last.</summary>
    private string LastChange()
    {
        if (Newest is not { } last || _clock.GetLocalNow().DateTime - last.Day > TimeSpan.FromHours(12)) return "";
        var place = Path.Combine(FolderOf(last.Number), Difference);
        var text = File.Exists(place) ? File.ReadAllText(place) : "";
        return $"\n\nThe last change that was made for the driver, before this order. He had said: {last.Wish}\nThe answer was: {last.Words}\n{(text.Length > LongestDifference ? text[..LongestDifference] : text)}";
    }

    /// <param name="stop">Of the order that it belongs to: something may be on its way when he stops it and gives the next one.</param>
    private void Show(WorkshopState state, CancellationToken stop) => _with.Post(() =>
    {
        if (!stop.IsCancellationRequested) Put(state);
    });

    private void Put(WorkshopState state)
    {
        State = state;
        _with.Changed();
    }

    private void Say(string words, CancellationToken stop) => _with.Post(() =>
    {
        if (!stop.IsCancellationRequested) Finish(words);
    });

    private void Finish(string said)
    {
        (Said, State, Wish, _crew, _ready, _memory.Open) = (said + Settings, new(WorkshopStep.Idle), "", null, null, "");
        Save();
        _with.Changed();
    }

    /// <summary>What could not be written down is only told less well at the next start.</summary>
    private void Save()
    {
        try
        {
            SafeFile.Write(Path.Combine(_folder, MemoryFile), Bytes(_memory));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("workshop", error);
        }
    }

    private static byte[] Bytes(WorkshopMemory memory) => JsonSerializer.SerializeToUtf8Bytes(memory, WorkshopJson.Default.WorkshopMemory);

    /// <summary>The tools as the AI gets them: only while he does not drive.</summary>
    private sealed class Bench(WorkshopDesk desk) : IWorkbench
    {
        public async Task<BenchResult> BuildAsync(CancellationToken stop)
        {
            await desk.OutOfTheCarAsync(stop).ConfigureAwait(false);
            return await desk._tools.BuildAsync(stop).ConfigureAwait(false);
        }

        /// <summary>A test is a program too, and he has not seen this one yet.</summary>
        public async Task<BenchResult> TestAsync(string project, string names, CancellationToken stop)
        {
            if (desk._source!.NewPowers(withTests: true).Except(desk._allows).ToList() is { Count: > 0 } powers)
                return new(false, $"No test was run. The new code {string.Join(", ", powers)}, and that runs on the PC of the driver only after he has allowed it. Do without it in the tests, or call done: he is asked then.");
            await desk.OutOfTheCarAsync(stop).ConfigureAwait(false);
            return await desk._tools.TestAsync(project, names, stop).ConfigureAwait(false);
        }
    }
}
