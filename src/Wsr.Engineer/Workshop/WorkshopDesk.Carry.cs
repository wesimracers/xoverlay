using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.Engineer.Workshop;

/// <summary>
/// An update brings the program as everybody has it. The changes that were in the one before are laid over it, one after the other: where the new version has left the lines alone that
/// needs nobody. What does not fit any more, or cannot be built, an AI makes again from his words and from what it was. Until then he has the update without them, and is told so.
/// </summary>
public sealed partial class WorkshopDesk
{
    /// <summary>Seconds after the start, and how often a version is tried by itself: once in every start.</summary>
    private const int Settles = 20, MostTries = 3;
    private readonly Queue<WorkshopChange> _left = [];
    /// <summary>Those that fit, with the numbers that they have now.</summary>
    private readonly List<WorkshopChange> _carried = [];
    /// <summary>The numbers that they had, and those of changes that everybody has by now.</summary>
    private readonly List<int> _fitted = [], _common = [];
    /// <summary>What there is to say about all others.</summary>
    private readonly List<string> _news = [];
    /// <summary>The one that is just laid over the new version.</summary>
    private WorkshopChange? _now;
    private int _idle;
    private bool _hasTried;

    private string This => _with.Version.Length > 0 ? _with.Version : "this version";

    /// <summary>At the start: is it another version than the last time, and what was in that one?</summary>
    /// <returns>What there is to say about it.</returns>
    private string LookForUpdate()
    {
        var isOther = _memory.RanCommit.Length > 0 && _memory.RanCommit != _commit;
        if (isOther) _memory.Tries = 0;
        // One of our own that comes back has them already.
        if (isOther && _number == 0) _memory.Carry = [.. _memory.Changes.Where(change => _memory.Carry.Contains(change.Number) || (change.Base == _memory.RanCommit && change.IsIn(_memory.RanNumber))).Select(static change => change.Number).Order()];
        _memory.Carry.RemoveAll(number => _memory.Changes.Find(change => change.Number == number) is null or { IsGone: false, IsBack: false });
        (_memory.RanCommit, _memory.RanNumber) = (_commit, _number);
        if (_memory.Carry.Count == 0) return "";
        var missing = string.Join(", ", Waiting().Select(static change => $"\"{change.Wish}\""));
        return $"{(isOther ? $"This is {This} as everybody has it. " : "")}What was changed for you is not in it yet: {missing}. "
            + (_memory.Tries < MostTries && _tools.ToFetch == 0 ? "That goes in by itself now, and then the app starts again." : "Choose Make it again for what you still want.");
    }

    /// <summary>Those that are still to go in, the oldest first.</summary>
    private IEnumerable<WorkshopChange> Waiting() => _memory.Changes.Where(change => _memory.Carry.Contains(change.Number)).OrderBy(static change => change.Number);

    private void CarryWhenIdle()
    {
        if (State.Step != WorkshopStep.Idle || _hasTried || _memory.Carry.Count == 0 || _memory.Tries >= MostTries || _with.Drives() || ++_idle < Settles || _tools.ToFetch > 0) return;
        _hasTried = true;
        _memory.Tries++;
        Carry();
    }

    public void Again(WorkshopChange change)
    {
        if (State.Step != WorkshopStep.Idle) return;
        _memory.Carry = [change.Number];
        Carry();
    }

    private void Carry()
    {
        _left.Clear();
        foreach (var change in Waiting()) _left.Enqueue(change);
        _carried.Clear();
        _fitted.Clear();
        _common.Clear();
        _news.Clear();
        _now = null;
        Begin(Kind.Carry, "", without: null, CarryAsync);
    }

    /// <summary>Goes on with the next one. When an AI has to do it, <see cref="GoOnAsync"/> comes back here.</summary>
    private async Task CarryAsync(CancellationToken stop)
    {
        while (_left.TryDequeue(out var change))
        {
            (_now, _words, _allows, _crew) = (change, change.Words, change.Powers, null);
            Show(new(WorkshopStep.Works, $"Goes into {This}: {change.Words}", Cost: Cost), stop);
            if (Directory.Exists(FolderOf(change.Number)) && _source!.Merge(FolderOf(change.Number)))
            {
                if (_source.Changed.Count == 0)
                {
                    _common.Add(change.Number);
                    Leaves(change, $"{This} does it by itself");
                    continue;
                }
                await OutOfTheCarAsync(stop).ConfigureAwait(false);
                if ((await _tools.BuildAsync(stop).ConfigureAwait(false)).Works)
                {
                    await GoOnAsync(stop, isWritten: true).ConfigureAwait(false);
                    return;
                }
                _source.TakeBack();
            }
            if (Worker.Length == 0)
            {
                Leaves(change, "it does not fit any more, and nobody is here who can adapt it");
                continue;
            }
            _order = (worker, more) => worker.Order(change.Wish, $"This source is newer than the one in which this was made for the driver before, and it does not fit any more. Make it again here, so that it is as he had it. What was different then: {change.Words}\n"
                + $"When this version does it by itself, change nothing and say so. The change as it was:\n{PatchOf(change)}{more}");
            await GiveAsync(withKey: false, "", stop).ConfigureAwait(false);
            await GoOnAsync(stop).ConfigureAwait(false);
            return;
        }
        // All of them were looked at. For what is not in it now there is a button.
        _memory.Carry = [];
        if (_carried.Count == 0) Say(News(), stop);
        else if (await MakeAsync(News(), null, stop).ConfigureAwait(false) is { Length: > 0 } fault)
        {
            Log.Warn($"workshop: with the changes from before: {fault}");
            Say($"What was changed for you could not be put into {This}: the program with it did not pass its own check. Choose Make it again for what you still want.", stop);
        }
    }

    /// <summary>The one that is at work is done, and can be built.</summary>
    private void Fits()
    {
        var change = _now!;
        _carried.Add(Keep(Interlocked.Increment(ref _memory.Number), change.Wish, _words, change.Day) with { Cost = _crew is null ? change.Cost : Cost });
        _fitted.Add(change.Number);
    }

    private void Misses(string why)
    {
        _source!.Look();
        _source.TakeBack();
        Leaves(_now!, why);
    }

    private void Leaves(WorkshopChange change, string why) => _news.Add($"\"{change.Wish}\": {why.TrimEnd('.')}");

    private string News()
    {
        var there = _carried.Count switch { 0 => "", 1 => $"Your change is in {This} now: {_carried[0].Words}", var many => $"Your {many} changes are in {This} now." };
        return $"{there}{(_news.Count > 0 ? $"{(there.Length > 0 ? " " : "")}What did not go in: {string.Join(". ", _news)}." : "")}";
    }

    /// <summary>For the next program: they have new numbers in it, and the old ones are done with.</summary>
    private void TakeCarried(WorkshopMemory next)
    {
        next.Changes.RemoveAll(change => _fitted.Contains(change.Number) || _common.Contains(change.Number));
        next.Changes.InsertRange(0, Enumerable.Reverse(_carried));
        (next.Word, next.Lost) = (News(), $"The program with your changes did not start here, so {This} is back as everybody has it.");
    }
}
