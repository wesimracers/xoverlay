using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Wsr.Core.Doctor;

namespace Wsr.Engineer.Ai;

/// <summary>
/// A brain whose questions and answers go into the debug book as long as the driver keeps one. What stands there is what we say to it and what it says to us: a key
/// belongs to the call that is made of it later, and never comes here.
/// </summary>
internal sealed class BookedBrain(IBrain brain, DebugBook book) : IBrain
{
    private const string Page = "ai.txt";
    /// <summary>In letters. When the app mends itself whole files of its source go to the AI.</summary>
    private const int Longest = 20_000;
    private static int _count;
    /// <summary>With every question the whole conversation goes along. What stands in the book already is not written again.</summary>
    private readonly ConditionalWeakTable<BrainItem, BrainItem> _written = [];
    private string _rules = "", _background = "";
    private int _folder;

    public string Provider => brain.Provider;
    public bool CostsNothing => brain.CostsNothing;
    public IReadOnlyList<string> Recommended(bool quick) => brain.Recommended(quick);
    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => brain.ListModelsAsync(stop);
    public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => brain.WarmUpAsync(stablePart, stop);

    public IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, CancellationToken stop) => book.IsOn ? KeepAsync(request, stop) : brain.RunAsync(request, stop);

    private async IAsyncEnumerable<BrainEvent> KeepAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
    {
        var (number, began, answer, end) = (Interlocked.Increment(ref _count), Stopwatch.GetTimestamp(), new StringBuilder(), "given up");
        book.Add(Page, $"---- question {number}, {DateTime.Now:HH:mm:ss}, {Provider}, {request.Model}, {ModelTraits.Of(Provider, request.Model).Fitting(request.Manner)}{(request.MayLookUp ? "" : ", may not look anything up")}\n{Question(request)}\n");
        try
        {
            await using var events = brain.RunAsync(request, stop).GetAsyncEnumerator(stop);
            while (true)
            {
                try
                {
                    if (!await events.MoveNextAsync()) break;
                }
                catch (AiException error)
                {
                    end = $"failed: {error.Error.Kind}, {error.Error.Code}";
                    throw;
                }
                if (events.Current is BrainText words) answer.Append(words.Delta);
                else if (events.Current is BrainDone done)
                {
                    end = done.Reason.ToString();
                    foreach (var call in done.Turn.Calls) answer.Append($"\nWANTS TO KNOW {call.Name} {call.ArgumentsJson}");
                }
                yield return events.Current;
            }
        }
        finally
        {
            book.Add(Page, $"---- answer {number}, after {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s, {end}\n{answer}\n\n");
        }
    }

    private string Question(BrainRequest request)
    {
        var text = new StringBuilder();
        // Whoever looks for a fault has the folder of one session.
        if (book.FolderNumber is var folder && folder != _folder)
        {
            _written.Clear();
            (_rules, _background, _folder) = ("", "", folder);
        }
        if (request.WholeRules() is var rules && rules != _rules) Line("RULES", _rules = rules);
        if (request.Background != _background) Line("RACE DATA THAT SELDOM CHANGES", _background = request.Background);
        foreach (var item in request.History)
        {
            if (!_written.TryAdd(item, item)) continue;
            switch (item)
            {
                case DriverSaid said: Line("DRIVER", said.Text); break;
                case RaceFacts facts: Line("RACE DATA", facts.Json); break;
                case OperatorNote note: Line("APP", note.Text); break;
                case EngineerSaid said: Line("HE HAS SAID", said.Text); break;
                case ToolAnswered known: Line($"LOOKED UP {known.Name}", known.ResultJson); break;
            }
        }
        return text.ToString();

        void Line(string who, string what) => text.Append(who).Append(": ").AppendLine(what.Length <= Longest ? what : $"{what[..Longest]} ... and {what.Length - Longest} letters more");
    }
}
