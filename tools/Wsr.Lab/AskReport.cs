using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Wsr.Core.Net;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests.FactTests;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>
/// One conversation with the engineer at one moment of a race, on the way it takes in the app: first without a brain, then with
/// one, every sentence checked. The brain is a real service, or one that says what stands on the command line. A key is used and
/// forgotten: it is neither written down nor printed.
/// </summary>
internal static class AskReport
{
    /// <param name="answers">For a brain of our own: what it says or looks up, one after the other, separated by "||".</param>
    public static async Task<int> RunAsync(string[] questions, (RaceState Race, PictureRules Rules) moment, string language, string character, string service, string key, string quick, string deep, string answers)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var ((race, rules), spoken) = (moment, Languages.Parse(language));
        if (service.Length > 0 && key.Length == 0)
        {
            Console.WriteLine($"For {service} there has to be a key: key=<your key>. It is used for this run and kept nowhere.");
            return 2;
        }
        using var web = new DotNetWeb();
        var (clock, purse) = (Stopwatch.StartNew(), new ExamReport.Purse());
        var settings = new EngineerSettings
        {
            Language = language, Character = Enum.Parse<Character>(character, ignoreCase: true), Voice = new() { Provider = "none" },
            QuickBrain = new() { Provider = service.Length > 0 ? service : "none", Model = quick }, DeepBrain = new() { Provider = service.Length > 0 ? service : "none", Model = deep },
        };
        var keys = new ExamReport.OneKey(service, key);
        var parts = new AiServices(web, keys, purse, new Mute()).Make(settings);
        if (answers.Length > 0) parts = parts with { Quick = new(new Scripted(answers.Split("||", StringSplitOptions.TrimEntries)), "script", "") };
        if (parts.Quick.Part is { } one) parts = parts with { Quick = parts.Quick with { Part = new Watched(one, "quick", Print) } };
        if (parts.Deep.Part is { } other) parts = parts with { Deep = parts.Deep with { Part = new Watched(other, "deep", Print) } };

        var phrases = new Phrases(spoken, settings.Character, new SpeakingTime(spoken));
        var thinker = new Thinker(new RadioSetup(parts, null!, settings, rules), new Still(race), (heard, _) => Direct(heard), new SpeakingTime(spoken), TimeProvider.System);
        var story = new Story();
        var failed = false;
        foreach (var question in questions)
        {
            Console.WriteLine($"\nDriver: {question}");
            clock.Restart();
            var heard = Hearing.Understand(question, spoken);
            if (heard.Kind != HeardKind.Unsure && Direct(heard))
            {
                story.Asked(question);
                continue;
            }
            try
            {
                if (!thinker.CanThink) throw new AiException(new AiError(AiErrorKind.BadKey, "no_brain", "There is no brain here.", null, Retryable: false));
                using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                var outcome = await thinker.AnswerAsync(new Inquiry(story, question, sentence => Say(sentence.Text, sentence.Facts),
                    (_, _) => Print("noted the forecast"), patience.Token));
                Print($"{outcome}, {purse.Usd * 100:0.000} cents until now");
            }
            catch (AiException error)
            {
                failed = parts.Quick.Part is not null;
                Print(error.Message);
                if (Hearing.Nearest(question, spoken) is not { } topic || !Direct(new Heard(HeardKind.Question, topic))) Print(phrases.Say("radio.not-understood", new FactSheet(rules.Units, rules.Names))!.Text);
            }
        }
        return failed ? 1 : 0;

        void Print(string what) => Console.WriteLine($"{clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture),5} s  {(key.Length > 0 ? what.Replace(key, "(key)", StringComparison.Ordinal) : what)}");

        void Say(string text, IReadOnlyList<Fact> facts) => Print($"Engineer: {text}   [{string.Join(", ", facts.Select(fact => fact.Path))}]");

        // What the director does with words that need no brain.
        bool Direct(Heard heard)
        {
            if (heard.Kind == HeardKind.Order)
            {
                Print($"noted: {heard.Order}");
                return true;
            }
            var calls = heard.Kind switch { HeardKind.Question => NearAnswers.For(heard.Topic, race, ""), HeardKind.RadioCheck => [("radio.check", -1)], _ => [("radio.copy", -1)] };
            var lines = calls.Select(answer => phrases.Say(answer.Call, RacePicture.For(answer.Call, race, rules, new CallSubject(answer.Car)))).OfType<Line>().ToList();
            if (lines.Count == 0) return false;
            Print($"without a brain: {heard.Kind} {heard.Topic}");
            foreach (var line in lines) Say(line.Text, line.Facts);
            return true;
        }
    }

    /// <summary>Tells what a brain is asked, what it looks up, and which of its sentences was refused.</summary>
    private sealed class Watched(IBrain brain, string name, Action<string> print) : IBrain
    {
        public string Provider => brain.Provider;
        public IReadOnlyList<string> Recommended(bool quick) => brain.Recommended(quick);
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => brain.ListModelsAsync(stop);
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => brain.WarmUpAsync(stablePart, stop);

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
        {
            if (request.History is [.., RaceFacts why] && why.Json.StartsWith("{\"not_spoken\"", StringComparison.Ordinal)) print($"wrong: {why.Json}");
            var data = request.History.OfType<RaceFacts>().Sum(facts => facts.Json.Length);
            print($"{name} ({brain.Provider}, {request.Model}) is asked. Letters that come again: rules {request.Rules.Length}, look-ups {request.Tools.Sum(tool => tool.Name.Length + tool.Description.Length + tool.Schema.GetRawText().Length)}, "
                + $"background {request.Background.Length}. New: data {data}, and {request.History.Count} parts of the talk");
            await foreach (var news in brain.RunAsync(request, stop))
            {
                if (news is BrainDone done) foreach (var call in done.Turn.Calls) print($"looks up {call.Name} {call.ArgumentsJson}");
                yield return news;
            }
        }
    }

    /// <summary>Says what it was told to say, word by word.</summary>
    private sealed class Scripted(IEnumerable<string> answers) : IBrain
    {
        private readonly Queue<string> _answers = new(answers);

        public string Provider => "script";
        public IReadOnlyList<string> Recommended(bool quick) => ["script"];
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult(Recommended(true));
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
        {
            var answer = _answers.TryDequeue(out var next) ? next : "";
            if (answer.StartsWith("tool:", StringComparison.Ordinal))
            {
                var (name, input) = answer[5..].Split(' ', 2) is [var tool, var json] ? (tool, json) : (answer[5..], "{}");
                yield return new BrainDone(StopReason.NeedsTools, new BrainTurn(request.CacheKey, request.Model, "", [new ToolCall($"call{_answers.Count}", name, input)], default));
                yield break;
            }
            foreach (var word in answer.Split(' '))
            {
                await Task.Delay(20, stop);
                yield return new BrainText(word + " ");
            }
            yield return new BrainDone(StopReason.Finished, new BrainTurn(request.CacheKey, request.Model, answer, [], default));
        }
    }
}
