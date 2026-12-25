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

    /// <summary>Fetches the tools and the source of the running version, as far as they are missing.</summary>
    /// <param name="tells">What is on its way, and how much of it is here, 0..1.</param>
    /// <exception cref="WorkshopException">It is not possible now. The message is for the driver.</exception>
    Task<SourceFolder> PrepareAsync(Action<string, float> tells, CancellationToken stop);

    /// <summary>Makes the whole program out of the source as one file and lets it check itself.</summary>
    /// <param name="number">Of the program: it carries it in its version.</param>
    /// <returns>When it works the text is the place of the file, otherwise what is wrong with it.</returns>
    Task<BenchResult> MakeAsync(int number, CancellationToken stop);
}

public sealed record WorkshopSurroundings
{
    /// <summary>Who thinks for the driver when there is time for it.</summary>
    public required Func<Chosen<IBrain>> Brain { get; init; }
    /// <summary>US dollars since the start of the app, and whether his limits allow more.</summary>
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
    /// <summary>The version of the source that the changes are in, a commit.</summary>
    public string Base = "";
    /// <summary>Of the newest program that was made here.</summary>
    public int Number;
    /// <summary>He has seen what the newest change does.</summary>
    public bool IsSeen = true;
    /// <summary>The newest first.</summary>
    public List<WorkshopChange> Changes = [];
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
[JsonSerializable(typeof(WorkshopMemory))]
internal sealed partial class WorkshopJson : JsonSerializerContext;

/// <summary>
/// The app changes itself. An order goes from the driver's words over an AI, the build and the check of the new program to the exchange, and every
/// step can be stopped and taken back. The source of all his changes stays in one folder, so the next order builds on the last one. When the new program does
/// not start, the app itself brings the old one back, and the change is taken out of the source here.
/// </summary>
/// <param name="commit">The source of the running program, <paramref name="number"/> which of our own programs it is, 0 = one that everybody has.</param>
public sealed class WorkshopDesk : IWorkshopDesk, IDisposable
{
    private const string MemoryFile = "changes.json", Difference = "change.patch";
    /// <summary>Letters of the last change that go along with the next order, and how often the finished program may fail its check.</summary>
    private const int LongestDifference = 20_000, MostFailures = 2;
    private readonly WorkshopSurroundings _with;
    private readonly IWorkshopTools _tools;
    private readonly string _folder, _commit;
    private readonly TimeProvider _clock;
    private readonly WorkshopMemory _memory;
    private CancellationTokenSource _stop = new();
    private WorkshopCrew? _crew;
    private SourceFolder? _source;
    private (string Program, string Wish, string Words) _ready;
    private decimal _spentBefore, _allowed;

    public WorkshopDesk(WorkshopSurroundings with, IWorkshopTools tools, string folder, string commit, int number, TimeProvider clock)
    {
        (_with, _tools, _folder, _commit, _clock) = (with, tools, folder, commit, clock);
        _memory = SafeFile.Read(Path.Combine(folder, MemoryFile), static bytes => JsonSerializer.Deserialize(bytes, WorkshopJson.Default.WorkshopMemory)) ?? new WorkshopMemory { Base = commit };
        if (_memory.Changes.Count == 0) _memory.Base = commit;
        else if (_memory.Base != commit)
        {
            foreach (var change in _memory.Changes) change.IsGone |= !change.IsBack;
            (_memory.Base, _memory.IsSeen) = (commit, true);
            Save();
        }
        else if (Newest is { } newest && newest.Number > number)
        {
            Said = $"The program with your last change (\"{newest.Words}\") did not start here, so the one before is back. The change is taken out again.";
            (newest.IsBack, _memory.IsSeen) = (true, true);
            // The folder of the source is there: the program was made from it.
            SafeFile.Patiently(() => new SourceFolder(Path.Combine(folder, "source")).Restore(AsideOf(newest)));
            Save();
        }
    }

    public WorkshopState State { get; private set; } = new(WorkshopStep.Idle);
    public string Worker => _with.Brain().Part?.Provider switch { null => "", "anthropic" => "Claude", "google" => "Gemini", "xai" => "Grok", _ => "ChatGPT" };
    public int ToFetch => _tools.ToFetch;
    public string Said { get; private set; } = "";
    public IReadOnlyList<WorkshopChange> Changes => _memory.Changes;
    public WorkshopChange? Fresh => _memory.IsSeen ? null : Newest;

    /// <summary>What is going on in the background.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    private WorkshopChange? Newest => _memory.Changes.Find(static change => change is { IsBack: false, IsGone: false });

    private string AsideOf(WorkshopChange change) => Path.Combine(_folder, "changes", $"{change.Number}", "before");

    /// <summary>Once per second: a program that is ready starts as soon as he is out of the car.</summary>
    public void Check()
    {
        if (State is { Step: WorkshopStep.Ready, Powers: "" } && !_with.Drives()) Take();
    }

    public void Order(string wish, bool withReport)
    {
        if (State.Step != WorkshopStep.Idle || _with.Brain() is not { Part: { } brain } chosen) return;
        (Said, _spentBefore, _allowed) = ("", _with.Spent(), (decimal)_with.Limit());
        Run(async stop =>
        {
            Show(new(WorkshopStep.Fetches, "Looking what is there."));
            _source = await _tools.PrepareAsync((what, share) => Show(new(WorkshopStep.Fetches, what, share)), stop).ConfigureAwait(false);
            // Whatever a broken order has left.
            _source.TakeBack();
            var report = withReport ? await _with.Report(wish).ConfigureAwait(false) : "";
            _crew = new WorkshopCrew(brain, chosen.Model, _source, new Bench(this), await File.ReadAllTextAsync(Path.Combine(_source.Folder, "docs", "ARCHITECTURE.md"), stop).ConfigureAwait(false), _with.Hands);
            _crew.Does += what => Show(State with { Step = WorkshopStep.Works, Text = $"{what}.", Cost = Cost, Share = 0 });
            _crew.Order(wish, report + LastChange());
            await GoOnAsync(wish, stop).ConfigureAwait(false);
        });
    }

    public void Answer(string words)
    {
        if (State.Step != WorkshopStep.Asks || _crew is null) return;
        _crew.Answer(words);
        Run(stop => GoOnAsync(_ready.Wish, stop));
    }

    public void GoOn()
    {
        if (State.Step != WorkshopStep.Rests) return;
        _allowed += (decimal)_with.Limit();
        Run(stop => GoOnAsync(_ready.Wish, stop));
    }

    public void Stop()
    {
        if (State.Step == WorkshopStep.Idle) return;
        _stop.Cancel();
        Finish("Stopped. Nothing is changed.");
    }

    public void Take()
    {
        if (State.Step != WorkshopStep.Ready || _source is not { } source) return;
        var change = new WorkshopChange(_memory.Number, _clock.GetLocalNow().DateTime, _ready.Wish, _ready.Words, source.Changed.Count, Cost);
        var aside = AsideOf(change);
        Directory.CreateDirectory(Path.GetDirectoryName(aside)!);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(aside)!, Difference), source.Difference());
        source.Keep(aside);
        _memory.Changes.Insert(0, change);
        _memory.IsSeen = false;
        Save();
        if (_with.Take(_ready.Program) is { Length: > 0 } why)
        {
            source.Restore(aside);
            _memory.Changes.RemoveAt(0);
            _memory.IsSeen = true;
            Save();
            Finish(why);
            return;
        }
        Show(new(WorkshopStep.Builds, "The new program starts now."));
    }

    public void Undo()
    {
        if (State.Step != WorkshopStep.Idle || Newest is not { } newest) return;
        Said = "";
        Run(async stop =>
        {
            Show(new(WorkshopStep.Fetches, "Looking what is there."));
            _source = await _tools.PrepareAsync((what, share) => Show(new(WorkshopStep.Fetches, what, share)), stop).ConfigureAwait(false);
            _source.Restore(AsideOf(newest));
            await OutOfTheCarAsync(stop).ConfigureAwait(false);
            Show(new(WorkshopStep.Builds, "The program is built without this change."));
            var made = await _tools.MakeAsync(++_memory.Number, stop).ConfigureAwait(false);
            _with.Post(() =>
            {
                if (stop.IsCancellationRequested) return;
                (newest.IsBack, _memory.IsSeen) = (true, true);
                Save();
                var why = made.Works ? _with.Take(made.Text) : $"The program without this change could not be built. {made.Text}";
                if (why.Length > 0) Finish(why);
            });
        });
    }

    public void Seen()
    {
        _memory.IsSeen = true;
        Save();
        _with.Changed();
    }

    public string ForAnotherAi(string wish) => $"""
        Change wesimracers, a program for sim racers that runs on this PC, for its driver. His order: "{wish}"

        1. Get https://raw.githubusercontent.com/wesimracers/xoverlay/{_commit}/tools/build-here.ps1 into {_folder}\other and run it there: powershell -ExecutionPolicy Bypass -File build-here.ps1 -Commit {_commit} -Root "{_folder}\other" -BuildOnly
           It brings Microsoft's free build tools and the source. The source is then in {_folder}\other\src\{(_commit.Length >= 8 ? _commit[..8] : _commit)}.
        2. Read docs/ARCHITECTURE.md there, it is the contract of the source. Make the smallest change that does what he has asked for, with a test where a rule changes. Do not touch what builds the program.
        3. Run the same line without -BuildOnly while he is out of the car. It builds, checks the new program, closes the one that runs and starts the new one. When that does not stay open, the old one comes back.
        4. Tell him in one to three sentences what he will see now.
        """;

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    // ---- in the background ----

    private async Task GoOnAsync(string wish, CancellationToken stop)
    {
        for (var failures = 0; ;)
        {
            Show(new(WorkshopStep.Works, "Reads your order.", Cost: Cost));
            var result = await _crew!.WorkAsync(MaySpend, stop).ConfigureAwait(false);
            _ready = ("", wish, result.Words);
            switch (result.Outcome)
            {
                case WorkOutcome.Asks:
                    Show(new(WorkshopStep.Asks, result.Words, Cost: Cost));
                    return;
                case WorkOutcome.LimitReached:
                    Show(new(WorkshopStep.Rests, _with.MaySpend() ? "The amount after which I ask you is reached." : "Your spending limit on the page Engineer is reached.", Cost: Cost));
                    return;
                case WorkOutcome.Declined:
                    Say(result.Words, stop);
                    return;
            }
            await OutOfTheCarAsync(stop).ConfigureAwait(false);
            Show(new(WorkshopStep.Builds, "The program is built and checks itself. This takes about a minute.", Cost: Cost));
            var made = await _tools.MakeAsync(++_memory.Number, stop).ConfigureAwait(false);
            if (made.Works)
            {
                _ready.Program = made.Text;
                Show(new(WorkshopStep.Ready, $"{result.Words} It is built and checked, and starts when you are out of the car.", Cost: Cost, Powers: string.Join(", ", _source!.NewPowers())));
                return;
            }
            if (++failures > MostFailures)
            {
                Say("The new program did not pass its own check, so nothing is changed. Please say it once more in other words.", stop);
                return;
            }
            _crew.Note($"The finished program does not pass its own check:\n{made.Text}\nRepair that, then call done again.");
        }
    }

    /// <summary>A build takes half of the processor, and the check of the program shows a window: nothing of that beside somebody who drives.</summary>
    private async Task OutOfTheCarAsync(CancellationToken stop)
    {
        while (_with.Drives())
        {
            Show(new(WorkshopStep.Works, "It goes on when you are out of the car.", Cost: Cost));
            await Task.Delay(TimeSpan.FromSeconds(1), _clock, stop).ConfigureAwait(false);
        }
    }

    /// <summary>One thing after the other. Whatever goes wrong ends the order, and nothing of it stays.</summary>
    private void Run(Func<CancellationToken, Task> job)
    {
        _stop.Dispose();
        var stop = _stop = new CancellationTokenSource();
        var before = Work;
        Work = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            try
            {
                await job(stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // He has stopped it himself.
            }
            catch (Exception error)
            {
                if (error is not (AiException or WorkshopException)) Log.Error("workshop", error);
                Say(error is AiException or WorkshopException ? error.Message : "That did not work. The log says why. Nothing is changed.", stop.Token);
            }
        }, CancellationToken.None);
    }

    private bool MaySpend() => _with.MaySpend() && (_allowed <= 0 || _with.Spent() - _spentBefore < _allowed);

    private string Cost => _with.Spent() - _spentBefore is >= 0.005m and var spent ? FormattableString.Invariant($"${spent:F2}") : "";

    /// <summary>"It is not right yet" says nothing without what was changed last.</summary>
    private string LastChange()
    {
        if (Newest is not { } last || _clock.GetLocalNow().DateTime - last.Day > TimeSpan.FromHours(12)) return "";
        var place = Path.Combine(_folder, "changes", $"{last.Number}", Difference);
        var text = File.Exists(place) ? File.ReadAllText(place) : "";
        return $"\n\nThe last change that was made for the driver, before this order. He had said: {last.Wish}\nThe answer was: {last.Words}\n{(text.Length > LongestDifference ? text[..LongestDifference] : text)}";
    }

    private void Show(WorkshopState state) => _with.Post(() =>
    {
        // Something that was on its way when he stopped it.
        if (_stop.IsCancellationRequested) return;
        State = state;
        _with.Changed();
    });

    private void Say(string words, CancellationToken stop) => _with.Post(() =>
    {
        if (!stop.IsCancellationRequested) Finish(words);
    });

    private void Finish(string said)
    {
        var source = _source;
        (Said, State, _crew, _ready) = (said, new(WorkshopStep.Idle), null, default);
        // The files change only when nobody works with them any more.
        var before = Work;
        Work = Task.Run(async () =>
        {
            await before.ConfigureAwait(false);
            source?.TakeBack();
        });
        _with.Changed();
    }

    private void Save() => SafeFile.Write(Path.Combine(_folder, MemoryFile), JsonSerializer.SerializeToUtf8Bytes(_memory, WorkshopJson.Default.WorkshopMemory));

    /// <summary>The tools as the AI gets them: only while he does not drive.</summary>
    private sealed class Bench(WorkshopDesk desk) : IWorkbench
    {
        public async Task<BenchResult> BuildAsync(CancellationToken stop)
        {
            await desk.OutOfTheCarAsync(stop).ConfigureAwait(false);
            return await desk._tools.BuildAsync(stop).ConfigureAwait(false);
        }

        public async Task<BenchResult> TestAsync(string project, string names, CancellationToken stop)
        {
            await desk.OutOfTheCarAsync(stop).ConfigureAwait(false);
            return await desk._tools.TestAsync(project, names, stop).ConfigureAwait(false);
        }
    }
}
