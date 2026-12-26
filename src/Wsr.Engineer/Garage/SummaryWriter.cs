using System.Text;
using Wsr.Core.History;
using Wsr.Core.Model;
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
/// <para>Of a race the brain writes something better: the words of its small file, for the next race on this track (<see cref="RaceWords"/>). The page is then written without it.</para>
/// </summary>
public sealed class SummaryWriter(IRaceArchive archive, IWorker worker, SetupLab? lab = null, TimeProvider? clock = null) : IDisposable
{
    private static readonly string[] Parts = ["good", "time", "trouble", "next", "learned"];
    /// <summary>Sentences in one part, and entries that are looked at.</summary>
    private const int MostInPart = 3, Newest = 5;
    private static readonly TimeSpan Fresh = TimeSpan.FromDays(1), Patience = TimeSpan.FromSeconds(120), LooksAgain = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>Those that could not be written: once is enough. Only on the worker.</summary>
    private readonly HashSet<string> _failed = [];
    private CancellationTokenSource? _stop;
    private int _busy;
    /// <summary>The version of the archive he has looked at, -1 when he shall look again at once.</summary>
    private volatile int _seen = -1;
    /// <summary>The others of a race are still coming home: he looks again after a while. Else he reads no file until there is something new.</summary>
    private volatile bool _waits;
    private long _lookedAt;

    /// <summary>A new text is there. On the worker.</summary>
    public event Action<SessionRecord>? Written;

    /// <summary>
    /// Call it now and then: it looks for a session of the last day without a text and begins to write. What was cut off, because he drives
    /// again or the app was closed, is written later.
    /// </summary>
    /// <param name="deep">Who writes. Without a part: the fixed sentences.</param>
    public void Look(AppSettings settings, Chosen<IBrain> deep, bool drives)
    {
        if (drives || !settings.SetupLab.Summaries)
        {
            _ = _stop?.CancelAsync();
            return;
        }
        var version = archive.Version;
        if ((version == _seen && !(_waits && _clock.GetElapsedTime(_lookedAt) >= LooksAgain)) || Interlocked.Exchange(ref _busy, 1) == 1) return;
        (_seen, _waits, _lookedAt) = (version, false, _clock.GetTimestamp());
        var stop = _stop = new CancellationTokenSource();
        worker.Run(() =>
        {
            var isWriting = false;
            try
            {
                foreach (var session in archive.Newest(Newest).Where(session => IsWanted(session) || IsRaceWanted(session)))
                {
                    _waits |= !archive.IsSettled(session);
                    var numbers = archive.IsSettled(session) ? archive.NumbersOf(session) : null;
                    if (!archive.IsSettled(session) || (numbers is null && !IsRaceWanted(session))) continue;
                    isWriting = true;
                    _ = WriteAsync(session, numbers, settings, deep, stop.Token);
                    return;
                }
            }
            finally
            {
                if (!isWriting) _busy = 0;
            }
        });
    }

    public void Dispose()
    {
        _stop?.Cancel();
        _stop?.Dispose();
    }

    private bool IsWanted(SessionRecord session) =>
        session.Numbers.Count > 0 && _clock.GetUtcNow() - session.At.AddMinutes(session.Minutes) < Fresh && !_failed.Contains(session.Id) && !archive.HasSummary(session);

    /// <summary>A race whose small file has no words yet. Where nobody could write any it is tried again when the app starts the next time.</summary>
    private bool IsRaceWanted(SessionRecord session) =>
        session.Kind == SessionKind.Race && _clock.GetUtcNow() - session.At.AddMinutes(session.Minutes) < Fresh && !_failed.Contains(session.Id) && !archive.HasRaceText(session);

    private async Task WriteAsync(SessionRecord session, string? numbers, AppSettings settings, Chosen<IBrain> deep, CancellationToken stop)
    {
        string? text = null;
        RaceText? race = null;
        Exception? fault = null;
        try
        {
            if (session.Kind == SessionKind.Race)
            {
                race = await RaceTextAsync(session, numbers, settings, deep, stop).ConfigureAwait(false);
                if (numbers is not null) text = Page(session, Languages.Parse(settings.Engineer.Language), PartsOf(session, numbers, settings, []));
            }
            else text = await TextAsync(session, numbers!, settings, deep, stop).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            fault = error;
        }
        worker.Run(() =>
        {
            try
            {
                if (text is not null) archive.KeepSummary(session, text);
                if (race is not null) archive.KeepRaceText(session, race);
                else if (session.Kind == SessionKind.Race && fault is null) _failed.Add(session.Id);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                fault = error;
            }
            // When he drives again it is tried once more later.
            if (fault is not (null or OperationCanceledException))
            {
                Log.Error("summary of a session", fault);
                _failed.Add(session.Id);
            }
            // Perhaps there is another one without a text.
            (_seen, _busy) = (-1, 0);
            if (fault is null) Written?.Invoke(session);
        });
    }

    /// <summary>The words for the small file of a race: from the brain, or in fixed sentences when there is none or it does not answer.</summary>
    internal async Task<RaceText?> RaceTextAsync(SessionRecord session, string? numbers, AppSettings settings, Chosen<IBrain> deep, CancellationToken stop)
    {
        if (deep.Part is not null && archive.RaceOf(session) is { } race)
        {
            using var patience = new CancellationTokenSource(Patience, _clock);
            using var end = CancellationTokenSource.CreateLinkedTokenSource(stop, patience.Token);
            try
            {
                var earlier = archive.EarlierRaces(session.Sim, session.TrackKey, session.CarPath, RaceWords.MostEarlier + 1).Where(other => other != race).Take(RaceWords.MostEarlier).ToList();
                if (await RaceWords.AskAsync(deep, settings.Engineer, session, race, numbers, earlier, end.Token).ConfigureAwait(false) is { } text) return text;
            }
            catch (Exception error) when (error is AiException || (error is OperationCanceledException && !stop.IsCancellationRequested))
            {
                Log.Info($"the words about a race come from the app: {error.Message}");
            }
        }
        return numbers is null ? null : RaceWords.Of(PartsOf(session, numbers, settings, []));
    }

    /// <summary>What a brain has written, and fixed sentences wherever it has written nothing.</summary>
    private Dictionary<string, List<string>> PartsOf(SessionRecord session, string numbers, AppSettings settings, Dictionary<string, List<string>> written)
    {
        var language = Languages.Parse(settings.Engineer.Language);
        var facts = RaceStory.Of(session, numbers, new Units(settings.Look.MetricUnits, settings.Look.Celsius), isRead: true);
        var (tests, phrases) = (TestsOf(session), new Phrases(language, settings.Engineer.Character, new SpeakingTime(language)));
        return Parts.ToDictionary(part => part, part => written.GetValueOrDefault(part) is { Count: > 0 } lines ? lines : [.. Plain(part, facts, tests, phrases).Select(line => CardText.Of(line.Text, language, line.Facts))]);
    }

    /// <summary>The whole text, ready for the file.</summary>
    public async Task<string> TextAsync(SessionRecord session, string numbers, AppSettings settings, Chosen<IBrain> deep, CancellationToken stop)
    {
        var language = Languages.Parse(settings.Engineer.Language);
        var facts = RaceStory.Of(session, numbers, new Units(settings.Look.MetricUnits, settings.Look.Celsius), isRead: true);
        var tests = TestsOf(session);
        var parts = Parts.ToDictionary(part => part, _ => new List<string>());
        if (deep.Part is not null) await AskAsync(deep, session, facts, tests, settings.Engineer, parts, stop).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        return Page(session, language, PartsOf(session, numbers, settings, parts));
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
    private static List<Line> Plain(string part, FactSheet facts, IReadOnlyList<FactSheet> tests, Phrases phrases)
    {
        List<Line> said = [];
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
                Add("race.bill", facts);
                Add("sum.time-corners", facts);
                if (Value("pace.best_time") - Value("pace.ideal_time") >= 0.2f) Add("sum.time-ideal", facts);
                if (said.Count < MostInPart) Add("sum.time-class", facts);
                break;
            case "trouble":
                if (Text("race.end") is "disqualified" or "retired" or "left") Add("debrief.result", facts);
                if (Value("race.points") > 0 || Value("trouble.count") > 0 || Has("trouble.none")) Add("sum.trouble", facts);
                Add("sum.trouble-spot", facts);
                break;
            case "next":
                const float lateGo = 1.5f, pointsPerLap = 0.25f, often = 3;
                // More room at a place where it went wrong again and again is good advice, whether it was luck or not.
                if (Text("spot_1.verdict") == "proven" || (Value("spot_1.evenings") == 1 && Value("spot_1.times") >= often)) Add("sum.next-spot", facts);
                else if (Value("race.points") >= pointsPerLap * Value("race.laps")) Add("sum.next-clean", facts);
                Add("sum.next-corner", facts);
                if (said.Count < 2 && Value("pit.late_go_s") >= lateGo) Add("sum.next-go", facts);
                if (said.Count < 2 && !Has("corner_1.where")) Add("sum.next-pace", facts);
                // Of a race that ended too early, or of which nothing is known, he does not say "do it again like this".
                if (said.Count == 0 && Has("pace.best_time") && Text("race.end") is "" or "finished") Add("sum.next-laps", facts);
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
            if (phrases.Say(call, from) is { } line) said.Add(line);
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
    private async Task AskAsync(Chosen<IBrain> deep, SessionRecord session, FactSheet facts, IReadOnlyList<FactSheet> tests, EngineerSettings settings, Dictionary<string, List<string>> parts, CancellationToken stop)
    {
        foreach (var (number, test) in tests.Index())
            foreach (var fact in test.Facts) facts.Take(fact with { Path = $"test_{number + 1}{fact.Path[4..]}" });
        var (language, written) = (Languages.Parse(settings.Language), new StringBuilder());
        var request = new BrainRequest(deep.Model, deep.Manner, Rules.ForSummary(settings), [], [new RaceFacts(facts.ToJson()), new OperatorNote(Rules.WriteSummary)], 700, $"{session.Id}-summary", MayLookUp: false);
        using var patience = new CancellationTokenSource(Patience, _clock);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(stop, patience.Token);
        try
        {
            await foreach (var news in deep.Part!.RunAsync(request, end.Token).ConfigureAwait(false))
                if (news is BrainText { Delta: var words }) written.Append(words);
        }
        catch (Exception error) when (error is AiException || (error is OperationCanceledException && !stop.IsCancellationRequested))
        {
            // The limit is reached, or nobody answers. What has come is checked like everything else, up to its last whole sentence.
            written.Length = written.ToString().LastIndexOfAny(['.', '!', '?']) + 1;
        }
        var part = "";
        foreach (var line in written.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var name = Array.Find(Parts, name => line.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase));
            if (name is not null) part = name;
            if (part.Length == 0) continue;
            var stream = new SentenceStream();
            // It is read long afterwards, when nobody can ask back: everything in it has to stand in the data.
            var check = new SentenceCheck(language, facts, isOurs: true);
            foreach (var sentence in stream.Add((name is null ? line : line[(name.Length + 1)..].Trim()) + "\n").Append(stream.End()))
                if (sentence.Length > 0 && parts[part].Count < MostInPart && check.Check(sentence) is { Ok: true, Text.Length: > 0 } result) parts[part].Add(CardText.Of(result.Text, language, result.Facts));
        }
    }
}
