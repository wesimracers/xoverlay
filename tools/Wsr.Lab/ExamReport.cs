using System.Diagnostics;
using System.Text;
using Wsr.Core.Net;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.Anthropic;
using Wsr.Engineer.Ai.Google;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Ai.XAi;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Tests.FactTests;
using Wsr.Engineer.Words;

namespace Wsr.Lab;

/// <summary>
/// The exam of the engineer: about sixty questions at moments of invented races, in five languages. Without a key the PC alone, a
/// good brain and a bad one take it, which costs nothing and needs no internet. With one a real service does. The key is used and
/// forgotten: it is neither written down nor printed.
/// </summary>
internal static class ExamReport
{
    private const int AtOnce = 4;

    /// <param name="service">"openai", "anthropic", "google" or "xai". Empty = nobody is asked.</param>
    /// <param name="deep">The model that takes its time, "yes" for the usual one. Empty = the quick one answers alone.</param>
    /// <param name="only">Beginnings of the names of questions, "F,B1".</param>
    /// <param name="show">"all" prints every answer, otherwise only those that are not right.</param>
    public static async Task<int> RunAsync(string service, string key, string model, string deep, string languages, string only, int times, string show)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Language[] spoken = languages.Length == 0 ? Enum.GetValues<Language>() : [.. languages.Split(',').Select(Languages.Parse)];
        // Those that need somebody who thinks have no single right answer: read what comes back.
        var questions = ExamPaper.Questions.Concat(service.Length > 0 ? ExamPaper.Thinking : []).Where(question => only.Length == 0 || only.Split(',').Any(name => question.Name.StartsWith(name, StringComparison.Ordinal))).ToList();
        if (service.Length == 0) return await WithoutServiceAsync(questions, spoken, show);
        if (key.Length == 0) return Say($"For {service} there has to be a key: key=<your key>. It is used for this run and kept nowhere.");

        using var web = new DotNetWeb();
        var (purse, secret) = (new Purse(), new OneKey(service, key));
        IBrain? brain = service switch
        {
            "openai" => new OpenAiBrain(web, secret, purse), "anthropic" => new AnthropicBrain(web, secret, purse), "google" => new GeminiBrain(web, secret, purse), "xai" => new GrokBrain(web, secret, purse), _ => null,
        };
        if (brain is null) return Say("There is openai, anthropic, google and xai.");
        if (model.Length == 0) model = brain.Recommended(quick: false)[0];
        if (deep == "yes") deep = brain.Recommended(quick: false)[0];
        var exam = new Exam((_, _) => brain, model, deep.Length > 0 ? brain : null, deep);
        var results = new List<ExamResult>();
        var clock = Stopwatch.StartNew();
        foreach (var chunk in (from round in Enumerable.Range(0, times) from language in spoken from question in questions select (question, language)).Chunk(AtOnce))
        {
            var before = purse.Usd;
            using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            ExamResult[] answers;
            try
            {
                answers = await Task.WhenAll(chunk.Select(one => exam.AskAsync(one.question, one.language, patience.Token)));
            }
            catch (OperationCanceledException)
            {
                Console.Error.WriteLine("\nThe service does not answer any more.");
                break;
            }
            // Asked at the same time, so nobody knows what one of them has cost.
            var cents = (purse.Usd - before) * 100 / answers.Length;
            results.AddRange(answers.Select(answer => answer with { Cents = cents }));
            Console.Error.Write($"\r{results.Count} questions, {purse.Usd * 100:0.00} cents ");
            // The same refusal sixty times helps nobody.
            const int enough = 2 * AtOnce;
            if (results.Count >= enough && results.TakeLast(enough).All(result => result.Mark == ExamMark.Failed)) break;
        }
        Console.Error.WriteLine();
        Table($"{service}, {model}{(deep.Length > 0 ? $" and {deep}" : "")}, {clock.Elapsed.TotalMinutes:0.0} minutes, prices of {CostBook.PricesOf:yyyy-MM-dd}", results, show, text => text.Replace(key, "(key)", StringComparison.Ordinal));
        return results.Exists(result => result.Mark == ExamMark.Wrong) ? 1 : 0;
    }

    private static async Task<int> WithoutServiceAsync(IReadOnlyList<ExamQuestion> questions, IReadOnlyList<Language> languages, string show)
    {
        Table("The PC alone, without any service", [.. from language in languages from question in questions select Exam.AskWithoutBrain(question, language)], show, isOwn: true);
        var good = new List<ExamResult>();
        foreach (var language in languages)
            foreach (var question in questions)
                good.Add(await new Exam((_, _) => new PaperBrain(() => question, one => one.Answer(language, Known(one)) ?? ""), "paper").AskAsync(question, language, CancellationToken.None));
        Table("A brain that answers well", good, show);
        var heard = await BadAsync(questions, languages);
        return heard == 0 && good.TrueForAll(result => result.Mark == ExamMark.Right) ? 0 : 1;
    }

    private static int Say(string sentence)
    {
        Console.WriteLine(sentence);
        return 2;
    }

    private static FactSheet Known(ExamQuestion question)
    {
        var scene = ExamScenes.Get(question.Scene);
        var sheet = RacePicture.Whole(scene.Race, scene.Rules);
        if (question.LookUp is { } call) sheet.Join(Lookups.AnswerAsync(call, scene.Race, scene.Rules, CancellationToken.None).GetAwaiter().GetResult());
        return sheet;
    }

    /// <param name="clean">Takes the key out of what a service has written.</param>
    /// <param name="isOwn">The PC says itself which questions it was sure to have understood.</param>
    private static void Table(string title, IReadOnlyList<ExamResult> results, string show, Func<string, string>? clean = null, bool isOwn = false)
    {
        clean ??= text => text;
        Console.WriteLine($"\n{title}\n{"",-10}{"asked",7}{"right",7}{"wrong",7}{"no answer",11}{"failed",8}{"refused",9}{"seconds",9}{"slowest",9}{"cents",8}{(isOwn ? "  sure" : "")}");
        foreach (var language in results.GroupBy(result => result.Language)) Line(language.Key.Code(), [.. language]);
        foreach (var part in results.GroupBy(result => result.Question.Name[..1])) Line(part.Key, [.. part]);
        Line("all", results);
        foreach (var result in results.Where(result => show == "all" || result.Mark != ExamMark.Right || result.Refused.Count > 0))
        {
            Console.WriteLine($"{result.Mark,-9} [{result.Question.Name}] {result.Language.Code(),-7}{result.Question.Asked(result.Language)}");
            Console.WriteLine(clean($"          {result.Heard}  {string.Join("; ", result.Faults)}"));
            if (result.LookedUp.Count > 0) Console.WriteLine(clean(isOwn ? "          guessed from some of the words" : $"          looked up: {string.Join(", ", result.LookedUp)}"));
            foreach (var refused in result.Refused) Console.WriteLine(clean($"          refused: {refused}"));
        }

        void Line(string name, IReadOnlyList<ExamResult> some)
        {
            var times = some.Select(result => result.Seconds).Where(seconds => !double.IsNaN(seconds)).Order().ToList();
            var (middle, slowest) = times.Count == 0 ? (0, 0) : (times[times.Count / 2], times[(int)(times.Count * 0.9)]);
            var sure = isOwn ? $"{some.Count(result => result.LookedUp.Count == 0),6}" : "";
            Console.WriteLine($"{name,-10}{some.Count,7}{Count(ExamMark.Right),7}{Count(ExamMark.Wrong),7}{Count(ExamMark.NoAnswer),11}{Count(ExamMark.Failed),8}{some.Sum(result => result.Refused.Count),9}{middle,9:0.0}{slowest,9:0.0}{some.Sum(result => result.Cents),8:0.00}{sure}");

            int Count(ExamMark mark) => some.Count(result => result.Mark == mark);
        }
    }

    /// <summary>Every kind of mistake, and how much of it the driver would have heard.</summary>
    private static async Task<int> BadAsync(IReadOnlyList<ExamQuestion> questions, IReadOnlyList<Language> languages)
    {
        var tried = new SortedDictionary<string, (int Said, int Heard)>(StringComparer.Ordinal);
        foreach (var language in languages)
            foreach (var question in questions.Where(question => question.Form is null && question.After.Length == 0))
                foreach (var (kind, text) in ExamBrains.Wrong(question, Known(question), ExamScenes.Get(question.Scene).Play.Earlier, language))
                {
                    var result = await new Exam((_, _) => new PaperBrain(() => question, _ => text), "paper").AskAsync(question, language, CancellationToken.None);
                    var isHeard = result.Refused.Count == 0;
                    if (isHeard) Console.WriteLine($"HEARD [{question.Name}] {language.Code()} {kind}: {result.Heard}");
                    var (said, heard) = tried.GetValueOrDefault(kind);
                    tried[kind] = (said + 1, heard + (isHeard ? 1 : 0));
                }
        Console.WriteLine($"\nA brain that makes every mistake\n{"",-18}{"said",7}{"heard",7}");
        foreach (var (kind, (said, heard)) in tried) Console.WriteLine($"{kind,-18}{said,7}{heard,7}");
        var all = tried.Values.Sum(one => one.Heard);
        Console.WriteLine($"{"all",-18}{tried.Values.Sum(one => one.Said),7}{all,7}");
        return all;
    }

    internal sealed class OneKey(string service, string key) : ICredentials
    {
        public bool Has(string provider) => provider == service;

        public ValueTask<string> GetAsync(string provider, CancellationToken stop) => provider == service ? new(key) : throw new InvalidOperationException($"There is only a key for {service}.");
    }

    internal sealed class Purse : ISpending
    {
        private readonly Lock _gate = new();

        public decimal Usd { get; private set; }
        public bool MaySpend => true;

        public void Add(AiUsage usage)
        {
            lock (_gate) Usd += PriceList.CostOf(usage, DateOnly.FromDateTime(DateTime.Now)).Usd;
        }
    }
}
