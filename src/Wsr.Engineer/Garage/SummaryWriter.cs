using System.Text;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Verdict = Wsr.Core.Setup.Verdict;

namespace Wsr.Engineer.Garage;

/// <summary>
/// After every session of more than ten laps a short text beside its numbers, in the language of the driver: what was good, where the time
/// is, what the data shows about incidents, one or two things for next time, and what was learned. The brain that takes its time writes it
/// when there is one, and every sentence goes through the same check as a spoken one. What it leaves out, or all of it, comes from fixed
/// sentences. Never while he drives.
/// </summary>
public sealed class SummaryWriter(IRaceArchive archive, IWorker worker, SetupLab? lab = null, TimeProvider? clock = null)
{
    private static readonly string[] Parts = ["good", "time", "trouble", "next", "learned"];
    /// <summary>Sentences in one part, and entries that are looked at.</summary>
    private const int MostInPart = 3, Newest = 5;
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(1), Patience = TimeSpan.FromSeconds(120), LooksAgain = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>Those that could not be written: once is enough.</summary>
    private readonly HashSet<string> _failed = [];
    private CancellationTokenSource? _stop;
    private int _busy, _seen = -1;
    private long _lookedAt;

    /// <summary>A new text is there. On another thread.</summary>
    public event Action<SessionRecord>? Written;

    /// <summary>Call it now and then: it looks for a session of the last day without a text and begins to write. One that was cut off, because he drives again or the app was closed, is written later.</summary>
    /// <param name="deep">Who writes. Without a part: the fixed sentences.</param>
    public void Look(AppSettings settings, Chosen<IBrain> deep, bool drives)
    {
        if (drives || !settings.SetupLab.Summaries)
        {
            _stop?.CancelSoon();
            return;
        }
        var version = archive.Version;
        if (version == _seen && _clock.GetElapsedTime(_lookedAt) < LooksAgain || Interlocked.Exchange(ref _busy, 1) == 1) return;
        (_seen, _lookedAt) = (version, _clock.GetTimestamp());
        var stop = _stop = new CancellationTokenSource(Patience, _clock);
        worker.Run(() =>
        {
            var now = _clock.GetUtcNow();
            var session = archive.Newest(Newest).FirstOrDefault(session => session.Numbers.Count > 0 && now - session.At.AddMinutes(session.Minutes) < Fresh && !_failed.Contains(session.Id) && !archive.HasSummary(session));
            if (session is null || archive.NumbersOf(session) is not { } numbers) _busy = 0;
            else _ = WriteAsync(session, numbers, settings, deep, stop.Token);
        });
    }

    private async Task WriteAsync(SessionRecord session, string numbers, AppSettings settings, Chosen<IBrain> deep, CancellationToken stop)
    {
        try
        {
            var text = await TextAsync(session, numbers, settings, deep, stop).ConfigureAwait(false);
            worker.Run(() =>
            {
                archive.KeepSummary(session, text);
                // Perhaps there is another one.
                (_busy, _seen) = (0, -1);
                Written?.Invoke(session);
            });
        }
        catch (Exception error)
        {
            // He drives again: later.
            if (error is not OperationCanceledException) Log.Error("summary of a session", error);
            worker.Run(() =>
            {
                if (error is not OperationCanceledException) _failed.Add(session.Id);
                (_busy, _seen) = (0, -1);
            });
        }
    }

    /// <summary>The whole text, ready for the file.</summary>
    public async Task<string> TextAsync(SessionRecord session, string numbers, AppSettings settings, Chosen<IBrain> deep, CancellationToken stop)
    {
        var language = Languages.Parse(settings.Engineer.Language);
        var facts = RaceStory.Of(session, numbers, new Units(settings.Look.MetricUnits, settings.Look.Celsius));
        var tests = TestsOf(session);
        var parts = Parts.ToDictionary(part => part, _ => new List<string>());
        if (deep.Part is not null) await AskAsync(deep, session, facts, tests, settings.Engineer, language, parts, stop).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        var phrases = new Phrases(language, settings.Engineer.Character, new SpeakingTime(language));
        foreach (var part in Parts)
            if (parts[part].Count == 0) parts[part].AddRange(Plain(part, facts, tests, phrases).Select(sentence => CardText.Of(sentence, language)));
        return Page(session, language, parts);
    }

    private static string Page(SessionRecord session, Language language, Dictionary<string, List<string>> parts)
    {
        var titles = Lexicon.For(language)["title"].Select(item => item.Split('=')).ToDictionary(pair => pair[0], pair => Lexicon.Variant(pair[1], language));
        var page = new StringBuilder();
        page.Append(session.Track).Append(", ").AppendLine(session.Car).Append(session.At.ToString("yyyy-MM-dd HH:mm"));
        if (titles.TryGetValue(session.Kind.ToString().ToLowerInvariant(), out var kind)) page.Append(", ").Append(kind);
        if (session is { Kind: SessionKind.Race, ClassPlace: > 0 }) page.Append(", P").Append(session.ClassPlace);
        page.AppendLine();
        foreach (var part in Parts)
            if (parts[part].Count > 0) page.AppendLine().AppendLine(titles[part]).AppendLine(string.Join(' ', parts[part]));
        return page.ToString();
    }

    // ---- without a brain ----

    /// <summary>Plain and useful: the fixed sentences whose facts are there, the most important first.</summary>
    private static List<string> Plain(string part, FactSheet facts, IReadOnlyList<FactSheet> tests, Phrases phrases)
    {
        List<string> said = [];
        switch (part)
        {
            case "good":
                Add("sum.good-gained", facts);
                if (Value("race.points") == 0) Add("sum.good-points", facts);
                Add("sum.good-best", facts);
                // One lap like the other is half a percent of a lap, for a good driver less.
                if (Value("pace.spread_s") <= 0.005f * Value("pace.usual_time")) Add("sum.good-steady", facts);
                break;
            case "time":
                Add("debrief.bill", facts);
                Add("sum.time-corners", facts);
                if (Value("pace.best_time") - Value("pace.ideal_time") >= 0.2f) Add("sum.time-ideal", facts);
                if (said.Count < MostInPart) Add("sum.time-class", facts);
                break;
            case "trouble":
                if (Value("race.points") > 0 || Value("trouble.count") > 0 || Has("trouble.none")) Add("sum.trouble", facts);
                Add("sum.trouble-spot", facts);
                break;
            case "next":
                const float lateGo = 1.5f;
                if (Has("spot_1.where") && Text("spot_1.verdict") == "proven") Add("sum.next-spot", facts);
                Add("sum.next-corner", facts);
                if (said.Count < 2 && Value("pit.late_go_s") >= lateGo) Add("sum.next-go", facts);
                if (said.Count == 0) Add("sum.next-laps", facts);
                break;
            default:
                foreach (var test in tests) Add("sum.learned-test", test);
                Add("sum.learned-fuel", facts);
                Add("sum.learned-lane", facts);
                if (said.Count == 0) Add("sum.learned-nothing", facts);
                break;
        }
        return [.. said.Take(MostInPart)];

        void Add(string call, FactSheet from)
        {
            if (phrases.Say(call, from) is { } line) said.Add(line.Text);
        }

        float Value(string path) => facts.Facts.FirstOrDefault(fact => fact.Path == path) is { Path: not null } fact ? fact.Value : float.NaN;
        string Text(string path) => facts.Facts.FirstOrDefault(fact => fact.Path == path).Text ?? "";
        bool Has(string path) => facts.Facts.Any(fact => fact.Path == path);
    }

    /// <summary>What the setup tests with this car on this track say, when it was no race: at most two, the best first.</summary>
    private List<FactSheet> TestsOf(SessionRecord session)
    {
        if (session.Kind is not (SessionKind.Practice or SessionKind.Testing) || lab?.ForAi() is not { } known || known.Place != (session.CarPath, session.TrackKey)) return [];
        return [.. known.Results.Where(result => result is { Changes.Count: > 0, Time.Verdict: not (Verdict.TooEarly or Verdict.NotComparable) } && result.Changes.Any(change => !change.IsReading)).Take(2)
            .Select(result => new FactSheet(default, sendNames: false).Block("test").Change("change", result.Changes!.First(change => !change.IsReading)).Found(result.Time))];
    }

    // ---- with one ----

    /// <summary>Every sentence that rests on the facts goes into its part. What is wrong is left out: nobody is waiting, and the fixed sentences fill the gap.</summary>
    private static async Task AskAsync(Chosen<IBrain> deep, SessionRecord session, FactSheet facts, IReadOnlyList<FactSheet> tests, EngineerSettings settings, Language language, Dictionary<string, List<string>> parts, CancellationToken stop)
    {
        foreach (var (number, test) in tests.Index())
            foreach (var fact in test.Facts) facts.Take(fact with { Path = $"test_{number + 1}{fact.Path[4..]}" });
        var written = new StringBuilder();
        try
        {
            await foreach (var news in deep.Part!.RunAsync(new BrainRequest(deep.Model, ThinkDepth.Medium, Rules.ForSummary(settings), [], [new RaceFacts(facts.ToJson()), new OperatorNote(Rules.WriteSummary)], 700, $"{session.Id}-summary", MayLookUp: false), stop).ConfigureAwait(false))
                if (news is BrainText { Delta: var words }) written.Append(words);
        }
        catch (AiException)
        {
            // The limit is reached, or nobody is there: what has come is checked like everything else.
        }
        var part = "";
        foreach (var line in written.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = Array.Find(Parts, name => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
            if (name is not null) part = name;
            if (part.Length == 0) continue;
            var stream = new SentenceStream();
            var check = new SentenceCheck(language, facts);
            foreach (var sentence in stream.Add((name is null ? line : line[(name.Length + 1)..].Trim()) + "\n").Append(stream.End()))
                if (sentence.Length > 0 && parts[part].Count < MostInPart && check.Check(sentence) is { Ok: true, Text.Length: > 0 } result) parts[part].Add(CardText.Of(result.Text, language));
        }
    }
}
