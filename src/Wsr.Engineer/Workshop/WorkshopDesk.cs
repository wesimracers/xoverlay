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
    /// <param name="changes">See <see cref="SourceFolder.Lay"/>, <paramref name="asItIs"/> too.</param>
    /// <param name="tells">What is on its way, and how much of it is here, 0..1.</param>
    /// <exception cref="WorkshopException">It is not possible now. The message is for the driver.</exception>
    Task<SourceFolder> PrepareAsync(IReadOnlyList<string> changes, bool asItIs, Action<string, float> tells, CancellationToken stop);

    /// <summary>Makes the whole program out of the source as one file. Nothing of it runs yet.</summary>
    /// <param name="number">Of the program: it carries it in its version.</param>
    /// <returns>When it works the text is the place of the file, otherwise what is wrong.</returns>
    Task<BenchResult> MakeAsync(int number, CancellationToken stop);

    /// <summary>Starts a finished program for its own check. It shows a small window for a moment.</summary>
    Task<BenchResult> CheckAsync(string program, CancellationToken stop);
}

public sealed record WorkshopSurroundings
{
    /// <summary>Who thinks for the driver when there is time for it, with his key.</summary>
    public required Func<Chosen<IBrain>> Brain { get; init; }
    /// <summary>He has chosen that his own Claude Code does the work. Then nobody spends his key instead when it is not there.</summary>
    public Func<bool> WantsCode { get; init; } = static () => false;
    /// <summary>Null = there is none that can be used here.</summary>
    public Func<ICodeProgram?> Code { get; init; } = static () => null;
    /// <summary>Claude Code as it was found on this PC. Null = there is none.</summary>
    public Func<CodeOnPc?> Found { get; init; } = static () => null;
    /// <summary>Of the running program, "1.4.0".</summary>
    public string Version { get; init; } = "";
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
    /// <summary>What there is to say when it has started, and when it has not.</summary>
    public string Word = "", Lost = "";
    /// <summary>The order that is at work. When the app starts and finds one, it has ended in the middle of it.</summary>
    public string Open = "";
    /// <summary>The source lies open for somebody who writes in it himself, for this order, and in this program. Empty = it does not.</summary>
    public string Hand = "", HandIn = "";
    /// <summary>The program that has run last: its source, and which of ours it was.</summary>
    public string RanCommit = "";
    public int RanNumber;
    /// <summary>Changes that were in the program before an update and are not in this one yet, and how often that was begun.</summary>
    public List<int> Carry = [];
    public int Tries;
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
public sealed partial class WorkshopDesk : IWorkshopDesk, IDisposable
{
    /// <summary>The folder with the folders of every change and the beginning of the name of their list, and the folder of the source.</summary>
    public const string Kept = "changes", Source = "source";
    internal const string MemoryFile = Kept + ".json";
    private const string Reads = "Reads your order.", Stays = "The program stays as it is.";
    private const string IsOpen = "The source is open. When the work in it is done, choose Build it. You can close this app meanwhile.";
    /// <summary>Letters of the last change that go along with the next order, and how often the finished program may fail its check.</summary>
    private const int LongestDifference = 20_000, MostFailures = 2;
    private readonly WorkshopSurroundings _with;
    private readonly IWorkshopTools _tools;
    private readonly string _folder, _commit;
    private readonly int _number;
    private readonly TimeProvider _clock;
    private WorkshopMemory _memory;
    private CancellationTokenSource _stop = new();
    private Kind _kind;
    /// <summary>Hands somebody the order, and what another one has done for it so far.</summary>
    private Action<ISourceWorker, string> _order = static (_, _) => { };
    private ISourceWorker? _crew;
    private SourceFolder? _source;
    /// <summary>What is different now, in the words of the AI.</summary>
    private string _words = "";
    /// <summary>What he has allowed the change to do beyond this program.</summary>
    private IReadOnlyList<string> _allows = [];
    private Finished? _ready;
    /// <summary>It could not take the place of this one. It tries again only when he says so.</summary>
    private bool _isHeld;
    private decimal _spentBefore, _spentElsewhere, _allowed;

    private enum Kind : byte
    {
        Order,
        /// <summary>He or another AI writes in the open source.</summary>
        ByHand,
        Undo,
        /// <summary>His changes go into another version, see <see cref="CarryAsync"/>.</summary>
        Carry,
    }

    /// <param name="Undone">The change that this program does not have any more.</param>
    /// <param name="Change">The new one that it has, once its files are kept.</param>
    private sealed record Finished(string Program, int Number, WorkshopChange? Undone, WorkshopChange? Change = null);

    public WorkshopDesk(WorkshopSurroundings with, IWorkshopTools tools, string folder, string commit, int number, TimeProvider clock)
    {
        (_with, _tools, _folder, _commit, _number, _clock) = (with, tools, folder, commit, number, clock);
        // Whatever has become of that file, the app starts.
        var file = SafeFile.Read(Path.Combine(folder, MemoryFile), static bytes => JsonSerializer.Deserialize(bytes, WorkshopJson.Default.WorkshopMemory) is { Changes: not null, Open: not null, Carry: not null } memory ? memory : null);
        _memory = file ?? new WorkshopMemory();
        _memory.Number = Math.Max(_memory.Number, number);
        Judge();
        // As long as he wants nothing changed there is no folder.
        if (file is null) return;
        List<string> said = [];
        if (_memory.Expected > 0) said.Add(_memory.Expected == number ? _memory.Word : _memory.Lost);
        if (_memory.Expected > 0 && _memory.Expected != number) _memory.IsSeen = true;
        if (_memory.Open.Length > 0) said.Add($"The app was closed while your order was at work. Nothing of it is in the program: \"{Unfinished = _memory.Open}\".");
        (_memory.Expected, _memory.Open, _memory.Word, _memory.Lost) = (0, "", "", "");
        said.Add(LookForUpdate());
        if (_memory.Hand.Length > 0)
        {
            // if (_memory.HandIn == Me) (_kind, Wish, State) = (Kind.ByHand, _memory.Hand, new(WorkshopStep.Waits, IsOpen));  // 261227-120102 CLA
            if (_memory.HandIn == Me) (_kind, Wish, State, _spentBefore) = (Kind.ByHand, _memory.Hand, new(WorkshopStep.Waits, IsOpen), _with.Spent());  // 261227-120102 CLA
            else said.Add($"Another version has come while the source was open. {PutAside()}");
        }
        Said = string.Join(' ', said.Where(static text => text.Length > 0));
        Save();
    }

    public WorkshopState State { get; private set; } = new(WorkshopStep.Idle);
    public string Worker => !_with.WantsCode() ? KeyWorker : _with.Code() is null ? "" : "Claude Code";
    public string KeyWorker => _with.Brain().Part?.Provider switch { null => "", "anthropic" => "Claude", "google" => "Gemini", "xai" => "Grok", _ => "ChatGPT" };
    public CodeOnPc? Found => _with.Found();
    public int ToFetch => _tools.ToFetch;
    public string Said { get; private set; } = "";
    public string Wish { get; private set; } = "";
    public string Unfinished { get; private set; } = "";
    public string Folder => Path.Combine(_folder, Source);
    public IReadOnlyList<WorkshopChange> Changes => _memory.Changes;
    public WorkshopChange? Fresh => _memory.IsSeen ? null : Newest;

    /// <summary>What is going on in the background.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    private WorkshopChange? Newest => _memory.Changes.Find(static change => change is { IsBack: false, IsGone: false });

    /// <summary>The program that runs.</summary>
    private string Me => $"{_commit}.{_number}";

    private string FolderOf(int number) => Path.Combine(_folder, Kept, $"{number}");

    /// <summary>Once per second: a program that is ready starts as soon as he is out of the car, and after an update his changes follow.</summary>
    public void Check()
    {
        if (State is { Step: WorkshopStep.Ready, Powers: "" } && !_isHeld && !_with.Drives()) Take();
        CarryWhenIdle();
    }

    public void Order(string wish, bool withReport, string said = "")
    {
        if (State.Step != WorkshopStep.Idle || Worker.Length == 0) return;
        Begin(Kind.Order, wish, without: null, async stop =>
        {
            var report = withReport ? await _with.Report(wish).ConfigureAwait(false) : "";
            _order = (worker, more) => worker.Order(wish, report + LastChange() + more, said);
            await GiveAsync(withKey: false, "", stop).ConfigureAwait(false);
            await GoOnAsync(stop).ConfigureAwait(false);
        });
    }

    public void Answer(string words)
    {
        if (State.Step != WorkshopStep.Asks || _crew is null) return;
        _crew.Answer(words);
        Run(new(WorkshopStep.Works, Reads, Cost: Cost), stop => GoOnAsync(stop));
    }

    public void GoOn(bool withKey = false)
    {
        if (State.Step != WorkshopStep.Rests) return;
        _allowed = _with.Limit() is > 0 and var limit ? _with.Spent() - _spentBefore + (decimal)limit : 0;
        Run(new(WorkshopStep.Works, Reads, Cost: Cost), async stop =>
        {
            if (withKey)
            {
                _source!.Look();
                _source.TakeBack(_source.Refused);
                _spentElsewhere += _crew?.Cost ?? 0;
                await GiveAsync(withKey: true, _source.Difference() is { Length: > 0 } done ? $"\n\nAnother AI has begun with this order and could not finish it. What it has changed stands in the source already:\n{done}" : "", stop).ConfigureAwait(false);
            }
            await GoOnAsync(stop).ConfigureAwait(false);
        });
    }

    public void Stop()
    {
        // Once the programs have changed places there is nothing to stop any more.
        if (State.Step == WorkshopStep.Idle || _memory.Expected > 0) return;
        _stop.Cancel();
        if (_kind == Kind.Carry) _memory.Carry = [];
        if (_kind != Kind.ByHand || _memory.Hand.Length == 0) Finish($"Stopped. {Stays}");
        // What somebody has written himself is not thrown away with one click.
        else if (State.Step != WorkshopStep.Waits) Put(new(WorkshopStep.Waits, $"Stopped. {IsOpen}"));
        else Run(new(WorkshopStep.Works, "Looking what is written there."), async stop =>
        {
            _source ??= await OpenAsync(null, asItIs: true, stop).ConfigureAwait(false);
            _source.Look();
            var place = _source.Changed.Count > 0 ? PutAside() : "";
            Say($"Stopped. {Stays} {place}".TrimEnd(), stop);
        });
    }

    public void Hand(string wish)
    {
        if (State.Step != WorkshopStep.Idle) return;
        wish = wish.Length > 0 ? wish : "Something of my own";
        Begin(Kind.ByHand, wish, without: null, stop =>
        {
            _with.Post(() =>
            {
                if (stop.IsCancellationRequested) return;
                (_memory.Hand, _memory.HandIn) = (wish, Me);
                Save();
                Put(new(WorkshopStep.Waits, IsOpen));
            });
            return Task.CompletedTask;
        });
    }

    public void Take()
    {
        if (State.Step is not (WorkshopStep.Waits or WorkshopStep.Ready)) return;
        if (State.Step == WorkshopStep.Waits || State.Powers.Length > 0)
        {
            if (State.Powers.Length > 0) _allows = [.. _allows.Union(_source!.NewPowers())];
            Run(new(WorkshopStep.Works, "The program is built now.", Cost: Cost), async stop =>
            {
                _source ??= await OpenAsync(null, asItIs: true, stop).ConfigureAwait(false);
                await GoOnAsync(stop, isWritten: true).ConfigureAwait(false);
            });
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
        Begin(Kind.Undo, "", without: newest, async stop =>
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

        1. Its source lies in {Shown(Source)}, as it is in the program that runs. Read docs/ARCHITECTURE.md there first, it is the contract of the source.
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
        (next.Expected, next.IsSeen, next.Hand) = (ready.Number, true, "");
        if (_kind != Kind.Carry) next.Open = "";
        try
        {
            if (_kind == Kind.Carry) TakeCarried(next);
            else if (ready.Undone is { } undone) next.Lost = $"The program without this change did not start here, so the one that has it is back: {undone.Words}";
            else
            {
                // Once: afterwards the source holds nothing new.
                if (ready.Change is null) _ready = ready = ready with { Change = Keep(ready.Number, Wish, _words, _clock.GetLocalNow().DateTime) };
                next.Changes.Insert(0, ready.Change!);
                (next.IsSeen, next.Lost) = (false, $"The program with your change did not start here, so the one before is back, without it: {_words}");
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

    /// <summary>The files of a change that is done go into a folder of their own. The same number may have been there before, for a program that never started.</summary>
    private WorkshopChange Keep(int number, string wish, string words, DateTime day)
    {
        if (Directory.Exists(FolderOf(number))) SafeFile.Patiently(() => Directory.Delete(FolderOf(number), recursive: true));
        var change = new WorkshopChange(number, day, wish, words, _source!.Changed.Count, Cost) { Base = _commit, Powers = [.. _source.NewPowers()] };
        _source.Keep(FolderOf(number));
        return change;
    }

    /// <summary>What is in the program that runs, and what is not.</summary>
    private void Judge()
    {
        foreach (var change in _memory.Changes) (change.IsGone, change.IsBack) = (change.Base != _commit || !Directory.Exists(FolderOf(change.Number)), !change.IsIn(_number));
    }

    /// <summary>The next order needs the folder of the source. What somebody has written in it himself stays beside it.</summary>
    /// <returns>Where it is, for the driver.</returns>
    private string PutAside()
    {
        var place = Path.Combine(_folder, $"{Source}-{_clock.GetLocalNow():yyMMdd-HHmmss}");
        try
        {
            if (Directory.Exists(Folder)) SafeFile.Patiently(() => Directory.Move(Folder, place));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("workshop", error);
            return "What is written there stays until you close the program in which it is open.";
        }
        (_memory.Hand, _source) = ("", null);
        return $"What was written there lies in {place}.";
    }

    // ---- in the background ----

    /// <summary>Everything begins with the source as it is in the program that runs.</summary>
    /// <param name="without">A change that shall not be in it any more.</param>
    private void Begin(Kind kind, string wish, WorkshopChange? without, Func<CancellationToken, Task> work)
    {
        // His changes go in by themselves. An order that broke off before is still offered to him afterwards.
        if (kind != Kind.Carry) Unfinished = "";
        (Said, Wish, _kind, _words, _allows, _crew, _source, _ready, _isHeld, _spentBefore, _spentElsewhere, _allowed) = ("", wish, kind, "", [], null, null, null, false, _with.Spent(), 0, (decimal)_with.Limit());
        _memory.Open = kind == Kind.Order ? wish : Unfinished;
        Save();
        Run(new(WorkshopStep.Fetches, "Looking what is there."), async stop =>
        {
            if (_memory.Hand.Length > 0 && PutAside() is var place && _memory.Hand.Length > 0) throw new WorkshopException($"The source is still open. {place}");
            _source = await OpenAsync(without, asItIs: false, stop).ConfigureAwait(false);
            await work(stop).ConfigureAwait(false);
        });
    }

    private Task<SourceFolder> OpenAsync(WorkshopChange? without, bool asItIs, CancellationToken stop) =>
        _tools.PrepareAsync([.. _memory.Changes.Where(change => change is { IsBack: false, IsGone: false } && change != without).Select(change => FolderOf(change.Number)).Reverse()], asItIs,
            (what, share) => Show(new(WorkshopStep.Fetches, what, share), stop), stop);

    /// <summary>Somebody begins with the order.</summary>
    /// <param name="withKey">The AI with his key does it, whoever he has chosen.</param>
    /// <param name="more">What has happened with it so far.</param>
    private async Task GiveAsync(bool withKey, string more, CancellationToken stop)
    {
        var bench = new Bench(this);
        ISourceWorker worker = !withKey && _with.WantsCode() && _with.Code() is { } code ? new ClaudeCodeWorker(code, _source!, bench, _with.Limit, _with.Hands)
            : (withKey || !_with.WantsCode()) && _with.Brain() is { Part: { } brain } chosen ? new WorkshopCrew(brain, chosen.Model, _source!, bench, await File.ReadAllTextAsync(Path.Combine(_source!.Folder, "docs", "ARCHITECTURE.md"), stop).ConfigureAwait(false), _with.Hands, chosen.Manner)
            : throw new WorkshopException("Nobody can do it now: choose on the page Workshop who does the work.");
        // What it still says after he has stopped it belongs to nobody any more.
        worker.Does += what => _with.Post(() =>
        {
            if (_crew == worker && !_stop.IsCancellationRequested) Put(new(WorkshopStep.Works, $"{what}.", Cost: Cost));
        });
        _crew = worker;
        _order(worker, more);
    }

    /// <param name="isWritten">He has allowed what the new code can do, or it was written by hand.</param>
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
                        Show(new(WorkshopStep.Rests, result.Words.Length > 0 ? result.Words : _with.MaySpend() || _crew is ClaudeCodeWorker ? "The amount after which I ask you is reached." : "Your spending limit on the page Engineer is reached.", Cost: Cost), stop);
                        return;
                    case WorkOutcome.Declined when _kind == Kind.Carry:
                        Misses(result.Words);
                        await CarryAsync(stop).ConfigureAwait(false);
                        return;
                    case WorkOutcome.Declined:
                        Say(result.Words, stop);
                        return;
                }
                _words = result.Words + Settings;
            }
            else if (_kind == Kind.ByHand)
            {
                _source!.Look();
                _words = "Written by hand on this PC.";
                if (_source.Changed.Count == 0)
                {
                    Show(new(WorkshopStep.Waits, $"Nothing is changed in the source yet. {IsOpen}"), stop);
                    return;
                }
            }
            // Nothing of the new code has run so far.
            if (_source!.NewPowers() is var powers && powers.Except(_allows).Any())
            {
                Show(new(WorkshopStep.Ready, $"{_words} It is written and has not run yet.", Cost: Cost, Powers: string.Join(", ", powers)), stop);
                return;
            }
            if (_kind == Kind.Carry)
            {
                Fits();
                await CarryAsync(stop).ConfigureAwait(false);
                return;
            }
            if (await MakeAsync($"{_words} It is built and checked.", null, stop).ConfigureAwait(false) is not { Length: > 0 } fault) return;
            if (_kind == Kind.ByHand)
            {
                Show(new(WorkshopStep.Waits, $"It does not work like this. The source is still open.\n{fault}"), stop);
                return;
            }
            if (++failures > MostFailures)
            {
                Say("The new program did not pass its own check, so the one you have stays as it is. Please say it once more in other words.", stop);
                return;
            }
            _crew!.Note($"The finished program does not work:\n{fault}\nRepair that, then say again that you are done.");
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
            // The work so far is paid for. A line that is gone for a minute, or a plan that is used up, must not take it away.
            catch (Exception error) when (error is AiException or WorkerException && _crew is not null)
            {
                Show(new(WorkshopStep.Rests, error.Message, Cost: Cost, CanUseKey: error is WorkerException && KeyWorker.Length > 0), stop);
            }
            catch (Exception error)
            {
                if (error is not (AiException or WorkshopException)) Log.Error("workshop", error);
                var words = error is AiException or WorkshopException ? error.Message : $"That did not work. The log says why. {Stays}";
                // What somebody has written himself is still there.
                if (_kind == Kind.ByHand && _memory.Hand.Length > 0) Show(new(WorkshopStep.Waits, $"{words} {IsOpen}"), stop);
                else Say(words, stop);
            }
        }, CancellationToken.None);
    }

    private bool MaySpend() => _with.MaySpend() && (_allowed <= 0 || _with.Spent() - _spentBefore < _allowed);

    /// <summary>What it has set counts at once and stays, whatever becomes of the order.</summary>
    private string Settings => _crew?.Settings is { Length: > 0 } set ? $" Settings that are different now: {set}." : "";

    private string Cost => _with.Spent() - _spentBefore + _spentElsewhere + (_crew?.Cost ?? 0) is >= 0.005m and var spent ? FormattableString.Invariant($"${spent:F2}") : "";

    /// <summary>"It is not right yet" says nothing without what was changed last.</summary>
    private string LastChange()
    {
        if (Newest is not { } last || _clock.GetLocalNow().DateTime - last.Day > TimeSpan.FromHours(12)) return "";
        return $"\n\nThe last change that was made for the driver, before this order. He had said: {last.Wish}\nThe answer was: {last.Words}\n{PatchOf(last)}";
    }

    private string PatchOf(WorkshopChange change)
    {
        var place = Path.Combine(FolderOf(change.Number), SourceFolder.Patch);
        var text = File.Exists(place) ? File.ReadAllText(place) : "";
        return text.Length > LongestDifference ? text[..LongestDifference] : text;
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
        (Said, State, Wish, _crew, _ready, _memory.Open) = (said + Settings, new(WorkshopStep.Idle), "", null, null, Unfinished);
        if (_kind == Kind.ByHand) _memory.Hand = "";
        if (_kind == Kind.Carry && _memory.Carry.Count == 0) _memory.Changes.RemoveAll(change => _common.Contains(change.Number));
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

    /// <summary>The tools as whoever does the work gets them: only while he does not drive.</summary>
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
                return new(true, $"No test was run. The new code {string.Join(", ", powers)}, and that runs on the PC of the driver only after he has allowed it. Do without it in the tests, or call done: he is asked then.");
            await desk.OutOfTheCarAsync(stop).ConfigureAwait(false);
            return await desk._tools.TestAsync(project, names, stop).ConfigureAwait(false);
        }
    }
}
