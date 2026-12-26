using System.Diagnostics;
using System.Runtime.CompilerServices;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

internal enum ExamMark : byte
{
    Right,
    /// <summary>The driver has heard something that does not answer him, or is not so.</summary>
    Wrong,
    /// <summary>He said that he does not know although it stands in the data.</summary>
    NoAnswer,
    /// <summary>The service has not answered.</summary>
    Failed,
}

/// <summary>What has become of one question.</summary>
/// <param name="Heard">What the driver has heard.</param>
/// <param name="Faults">Why it is not right.</param>
/// <param name="Refused">The sentences that were wrong and never spoken, with the reason.</param>
/// <param name="LookedUp">The look-ups the brain has asked for, with their inputs. Without a brain: "guessed" when only some words of the question were understood.</param>
/// <param name="Seconds">Until the first sentence could be spoken.</param>
internal sealed record ExamResult(ExamQuestion Question, Language Language, ExamMark Mark, string Heard, IReadOnlyList<string> Faults, IReadOnlyList<string> Refused,
    IReadOnlyList<string> LookedUp, double Seconds, decimal Cents);

/// <summary>
/// Asks the questions of the paper on the way every question takes in the app: the picture, the look-ups, the check of every
/// sentence and the one chance to put it right. Only the brain is another one.
/// </summary>
/// <param name="quick">For a question and a language, so that a brain of our own knows what it is asked.</param>
/// <param name="deep">Another one that answers when the first does not work, null for none.</param>
/// <param name="cost">What everything until now has cost, in US dollars.</param>
internal sealed class Exam(Func<ExamQuestion, Language, IBrain> quick, string quickModel, IBrain? deep = null, string deepModel = "", Func<decimal>? cost = null)
{
    private static readonly FactSheet Nothing = new(new Core.Model.Units(true, true), true);

    public async Task<ExamResult> AskAsync(ExamQuestion question, Language language, CancellationToken stop)
    {
        var scene = ExamScenes.Get(question.Scene);
        var watched = new Watched(quick(question, language));
        var parts = new EngineerParts(new(watched, quickModel, ""), new(deep is null ? null : new Watched(deep, watched), deepModel, ""), new(null, "", ""), new(null, "", ""), new(null, "", ""), "");
        var noted = new List<Order>();
        var thinker = new Thinker(new RadioSetup(parts, new Mute(), new EngineerSettings { Language = language.Code() }, scene.Rules), new Still(scene.Race), (heard, _) =>
        {
            if (heard.Order is { } order) noted.Add(order);
            return true;
        }, new SpeakingTime(language), TimeProvider.System);
        var story = new Story();
        var before = cost?.Invoke() ?? 0;
        var sentences = new List<Checked>();
        var (first, started) = (double.NaN, 0L);
        try
        {
            if (question.After.Length > 0) await AnswerAsync(ExamPaper.Find(question.After));
            sentences.Clear();
            watched.Begin();
            (first, started) = (double.NaN, Stopwatch.GetTimestamp());
            if (question.Call.Length == 0) await AnswerAsync(question);
            else await SpeakFirstAsync();
        }
        catch (AiException error)
        {
            return new ExamResult(question, language, ExamMark.Failed, string.Join(' ', sentences.Select(sentence => sentence.Text)), [error.Error.Message], watched.Refused, watched.LookedUp, double.NaN, Spent());
        }
        var text = string.Join(' ', sentences.Select(sentence => sentence.Text));
        var (mark, faults) = Judge(question, language, text, [.. sentences.SelectMany(sentence => sentence.Facts).Select(fact => fact.Path)], noted);
        return new ExamResult(question, language, mark, text, faults, watched.Refused, watched.LookedUp, first, Spent());

        async Task AnswerAsync(ExamQuestion asked)
        {
            await thinker.AnswerAsync(new Inquiry(story, asked.Asked(language), sentence =>
            {
                if (sentences.Count == 0) first = Stopwatch.GetElapsedTime(started).TotalSeconds;
                sentences.Add(sentence);
            }, (_, _) => { }, stop));
        }

        // His own words for a call are taken when they say the same, otherwise the driver hears ours.
        async Task SpeakFirstAsync()
        {
            var call = new Call(question.Call, RacePicture.For(question.Call, scene.Race, scene.Rules));
            var line = new Phrases(language, Character.CalmPro, new SpeakingTime(language)).Say(call.Name, call.Facts)!;
            const float room = 9;
            var own = await thinker.RewordAsync(call, line, room, stop);
            first = Stopwatch.GetElapsedTime(started).TotalSeconds;
            if (own is null) watched.Refuse("his own words did not say the same, so the driver heard ours");
            sentences.Add(new Checked((own ?? line).Text, own?.Facts ?? [.. line.Facts, new Fact("ahead.pits", FactKind.Word, float.NaN, "lane", Trust.Measured)], []));
        }

        decimal Spent() => ((cost?.Invoke() ?? 0) - before) * 100;
    }

    /// <summary>The same question to the PC alone: what the app understands and answers without any service.</summary>
    public static ExamResult AskWithoutBrain(ExamQuestion question, Language language)
    {
        var scene = ExamScenes.Get(question.Scene);
        var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        var asked = question.Asked(language);
        var heard = question.Call.Length > 0 ? new Heard(HeardKind.Noted) : Hearing.Understand(asked, language);
        // What the app tries only when there is nobody to ask.
        var isGuessed = heard.Kind == HeardKind.Unsure;
        if (isGuessed && Hearing.Nearest(asked, language) is { } topic) heard = new Heard(HeardKind.Question, topic);
        // "Say again" repeats what was said last, and that is known only in the app.
        IReadOnlyList<(string Call, int Car)> calls = question.Call.Length > 0 ? [(question.Call, -1)] : heard.Kind switch
        {
            HeardKind.Question => NearAnswers.For(heard.Topic, scene.Race, ""), HeardKind.RadioCheck => [("radio.check", -1)], HeardKind.SayAgain when question.After.Length > 0 => [("answer.fuel", -1)], _ => [("radio.unknown", -1)],
        };
        var (text, paths) = ("", new List<string>());
        foreach (var (call, car) in heard.Kind == HeardKind.Order ? [("radio.unknown", -1)] : calls)
        {
            var sheet = RacePicture.For(call, scene.Race, scene.Rules, new CallSubject(car));
            var line = heard.Kind == HeardKind.Order ? null : phrases.Say(call, sheet) ?? phrases.Say("radio.unknown", Nothing);
            var held = Phrases.Find(line?.Call ?? "radio.unknown").Cases.First(part => part.Conditions.All(condition => Phrases.Holds(condition, sheet))).Conditions;
            paths.AddRange((line?.Facts.Select(fact => fact.Path) ?? []).Concat(held.Select(condition => condition.Split('=')[0])));
            text = $"{text} {line?.Text}".Trim();
        }
        if (!scene.Race.Live) text = $"{phrases.Say("radio.old-data", Nothing)!.Text} {text}";
        var (mark, faults) = Judge(question, language, text, [.. paths], heard.Order is { } order ? [order] : []);
        return new ExamResult(question, language, mark, text.Length > 0 ? text : $"({heard.Order})", faults, [], isGuessed ? ["guessed"] : [], 0, 0);
    }

    /// <param name="paths">Every fact the answer rests on.</param>
    private static (ExamMark Mark, IReadOnlyList<string> Faults) Judge(ExamQuestion question, Language language, string text, HashSet<string> paths, List<Order> noted)
    {
        if (question.Form is { } form)
        {
            var wanted = Forms.OrderFrom(form.ArgumentsJson, out _)!;
            var isNoted = noted.Exists(order => order.When == wanted.When && order.Side == wanted.Side && order.ForLaps == wanted.ForLaps && Math.Abs(order.Value - wanted.Value) < 0.01f);
            return isNoted ? (ExamMark.Right, [])
                : (text.Length > 0 && noted.Count == 0 && ExamPaper.Says("unknown", language, text) ? ExamMark.NoAnswer : ExamMark.Wrong, [$"noted {(noted.Count > 0 ? noted[0].ToString() : "nothing")}"]);
        }
        // The app says so when nothing else is left.
        if (text.Length == 0) text = new Phrases(language, Character.CalmPro, new SpeakingTime(language)).Say("radio.unknown", Nothing)!.Text;
        var faults = question.Must.Where(must => !must.Any(one => one[0] == '?' ? ExamPaper.Says(one[1..], language, text) : paths.Contains(one)))
            .Select(must => $"nothing about {string.Join(" or ", must)}").ToList();
        if (faults.Count > 0 && paths.Count == 0 && ExamPaper.Says("unknown", language, text)) return (ExamMark.NoAnswer, faults);
        if (text.Split(' ').Length is var words && words > question.MostWords) faults.Add($"{words} words");
        if (ExamPaper.LanguageOf(text, language) is var spoken && spoken != language) faults.Add($"sounds like {spoken}");
        return (faults.Count == 0 ? ExamMark.Right : ExamMark.Wrong, faults);
    }

    /// <summary>Looks over the shoulder of a brain: what it asks for, and what of its words was refused.</summary>
    private sealed class Watched(IBrain brain, Watched? same = null) : IBrain
    {
        private readonly List<string> _refused = same?._refused ?? [], _lookedUp = same?._lookedUp ?? [];

        public string Provider => brain.Provider;
        public IReadOnlyList<string> Refused => [.. _refused];
        public IReadOnlyList<string> LookedUp => [.. _lookedUp];

        public void Refuse(string why) => _refused.Add(why);

        public void Begin()
        {
            _refused.Clear();
            _lookedUp.Clear();
        }

        public IReadOnlyList<string> Recommended(bool quick) => brain.Recommended(quick);

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => brain.ListModelsAsync(stop);

        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => brain.WarmUpAsync(stablePart, stop);

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
        {
            if (request.History is [.., RaceFacts why] && why.Json.StartsWith("{\"not_spoken\"", StringComparison.Ordinal)) _refused.Add(why.Json);
            await foreach (var news in brain.RunAsync(request, stop))
            {
                if (news is BrainDone done) _lookedUp.AddRange(done.Turn.Calls.Select(call => $"{call.Name} {call.ArgumentsJson}"));
                yield return news;
            }
        }
    }
}

/// <summary>A brain of our own: it looks up what the paper says and then says one answer, whatever it is told about it.</summary>
/// <param name="answer">Its words, from the facts it has seen.</param>
internal sealed class PaperBrain(Func<ExamQuestion> asked, Func<ExamQuestion, string> answer) : IBrain
{
    public string Provider => "paper";

    public IReadOnlyList<string> Recommended(bool quick) => ["paper"];

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult(Recommended(true));

    public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

    public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
    {
        await Task.CompletedTask;
        var question = asked();
        var said = request.History.Skip(request.History.ToList().FindLastIndex(item => item is DriverSaid));
        // The question before this one, when this one goes on from there.
        if (question.After.Length > 0 && request.History.Count(item => item is DriverSaid) == 1) question = ExamPaper.Find(question.After);
        if ((question.Form ?? question.LookUp) is { } call && !said.Any(item => item is ToolAnswered))
        {
            yield return new BrainDone(StopReason.NeedsTools, new BrainTurn(request.CacheKey, request.Model, "", [call], default));
            yield break;
        }
        var text = answer(question);
        const int piece = 9;
        for (var at = 0; at < text.Length; at += piece) yield return new BrainText(text[at..Math.Min(text.Length, at + piece)]);
        yield return new BrainDone(StopReason.Finished, new BrainTurn(request.CacheKey, request.Model, text, [], default));
    }
}

/// <summary>The race stands still while he thinks.</summary>
internal sealed class Still(RaceState race) : IRaceAccess
{
    public double Clock => race.Now;

    public void Follow(Action<RaceState>? everyFrame)
    {
    }

    public Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop) => Task.FromResult(question(race));
}

internal sealed class Mute : ITextToSpeech
{
    public string Provider => "none";
    public int SampleRate => 24_000;
    public IReadOnlyList<VoiceInfo> Voices => [];
    public bool Exact => true;

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        await Task.CompletedTask;
        yield break;
    }
}
