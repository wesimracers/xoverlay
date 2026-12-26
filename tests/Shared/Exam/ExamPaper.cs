using System.Globalization;
using System.Text.RegularExpressions;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>One question, with what a right answer must rest on. How it is written down stands at the top of questions.txt.</summary>
/// <param name="Must">Each needs one of its alternatives: the path of a fact, or "?list" for words of that list.</param>
internal sealed record ExamQuestion(string Name, string Scene, IReadOnlyList<string[]> Must)
{
    private readonly Dictionary<Language, string> _asked = [];
    private readonly Dictionary<Language, List<string>> _answers = [];

    /// <summary>It is asked right after this one.</summary>
    public string After { get; private set; } = "";
    public int MostWords { get; private set; } = 25;
    /// <summary>The fixed call of the engineer that a brain may say in its own words. Empty when the driver has asked.</summary>
    public string Call { get; private set; } = "";
    public ToolCall? LookUp { get; private set; }
    /// <summary>The order the driver gives, as a brain has to write it down. Then there is nothing to say.</summary>
    public ToolCall? Form { get; private set; }

    /// <summary>Answers as a good AI writes them, and sentences that are wrong at this moment: of the questions that need somebody who thinks.</summary>
    public List<(Language Language, string Text)> Good { get; } = [];
    public List<(Language Language, string Text)> Wrong { get; } = [];

    public string Asked(Language language) => _asked[language];

    /// <summary>The first good answer whose facts are in the sheet, with its {paths}. Null when there is none.</summary>
    public string? Answer(Language language, FactSheet sheet) => Chosen(language, sheet, 0).FirstOrDefault();

    /// <summary>The same answer with the words that belong to another value: "he is faster" when he is slower.</summary>
    public IEnumerable<string> TurnedAround(Language language, FactSheet sheet) => Enumerable.Range(1, 4).SelectMany(step => Chosen(language, sheet, step).Take(1)).Distinct();

    /// <summary>"&lt;behind.faster him=He is faster.|me=You are faster.&gt;": the words that belong to the value, or those so many steps further.</summary>
    private IEnumerable<string> Chosen(Language language, FactSheet sheet, int step)
    {
        foreach (var text in _answers.GetValueOrDefault(language) ?? [])
        {
            var known = step == 0 || text.Contains('<', StringComparison.Ordinal);
            var chosen = Regex.Replace(text, "<([^ ]+) ([^>]+)>", match =>
            {
                var words = match.Groups[2].Value.Split('|').Select(choice => choice.Split('=')).ToArray();
                var at = Array.FindIndex(words, choice => choice[0] == sheet.Text(match.Groups[1].Value));
                // As quick as each other means that nobody can tell who is quicker: then neither is wrong.
                known &= at >= 0 && step < words.Length && !(step > 0 && words[at][0] == "equal");
                return known ? words[(at + step) % words.Length][1] : "";
            });
            if (known && SampleFacts.Paths(chosen).All(sheet.Has)) yield return chosen;
        }
    }

    internal void Read(string line)
    {
        var (key, rest) = (line.Split(' ')[0], line[line.IndexOf(' ', StringComparison.Ordinal)..].Trim());
        switch (key)
        {
            case "after": After = rest; break;
            case "call": Call = rest; break;
            case "most": MostWords = int.Parse(rest, CultureInfo.InvariantCulture); break;
            case "look": LookUp = new ToolCall("look", rest.Split(' ')[0], rest[rest.IndexOf(' ', StringComparison.Ordinal)..].Trim()); break;
            case "form": Form = new ToolCall("form", rest.Split(' ')[0], rest[rest.IndexOf(' ', StringComparison.Ordinal)..].Trim()); break;
            // Somebody who explains something may take his time.
            case "+":
                MostWords = 90;
                Good.Add(ExamPaper.Each(rest).First());
                break;
            case "-": Wrong.Add(ExamPaper.Each(rest).First()); break;
            case "q": foreach (var (language, text) in ExamPaper.Each(rest)) _asked[language] = text; break;
            case "a": foreach (var (language, text) in ExamPaper.Each(rest)) (_answers.TryGetValue(language, out var known) ? known : _answers[language] = []).Add(text); break;
            default: throw new FormatException($"[{Name}]: {line}");
        }
    }
}

/// <summary>A wrong sentence of a kind.</summary>
/// <param name="While">The conditions of the facts under which it is wrong.</param>
internal sealed record ExamMistake(string Kind, string[] While, Dictionary<Language, string> Texts);

/// <summary>The questions, the mistakes and the words by which an answer is judged.</summary>
internal static class ExamPaper
{
    private static readonly Dictionary<(string List, Language), string[]> Lists = [];

    static ExamPaper()
    {
        var (questions, thinking, driver) = (Read("exam.questions.txt"), Read("exam.thinking.txt"), Read("exam.driver.txt"));
        var mistakes = new List<ExamMistake>();
        foreach (var line in Lines("exam.mistakes.txt"))
        {
            if (line[0] == '[')
            {
                var parts = line.Trim('[', ']').Split(' ');
                var conditions = parts.Where(part => part.Contains('.', StringComparison.Ordinal)).ToArray();
                mistakes.Add(new ExamMistake(string.Join(' ', parts.Except(conditions)), conditions, []));
            }
            else foreach (var (language, text) in Each(line)) mistakes[^1].Texts[language] = text;
        }
        (Questions, Thinking, Driver, Mistakes) = (questions, thinking, driver, mistakes);

        static List<ExamQuestion> Read(string name)
        {
            var questions = new List<ExamQuestion>();
            foreach (var line in Lines(name))
                if (line.StartsWith("words ", StringComparison.Ordinal))
                {
                    var list = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
                    foreach (var (language, text) in Each(line[(line.IndexOf(list, StringComparison.Ordinal) + list.Length)..].Trim())) Lists[(list, language)] = text.Split(" | ");
                }
                else if (line[0] == '[')
                {
                    var parts = line[(line.IndexOf(']', StringComparison.Ordinal) + 1)..].Split('|', 2);
                    questions.Add(new ExamQuestion(line[1..line.IndexOf(']', StringComparison.Ordinal)], parts[0].Trim(),
                        [.. parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(must => must.Split('|'))]));
                }
                else questions[^1].Read(line);
            return questions;
        }
    }

    /// <summary>Those with one right answer.</summary>
    public static IReadOnlyList<ExamQuestion> Questions { get; }
    /// <summary>Those that need somebody who thinks: a person has to judge the answers of a real AI.</summary>
    public static IReadOnlyList<ExamQuestion> Thinking { get; }
    /// <summary>More of these, in two languages, by somebody who has not built the check. No service is asked them.</summary>
    public static IReadOnlyList<ExamQuestion> Driver { get; }
    public static IReadOnlyList<ExamMistake> Mistakes { get; }

    public static ExamQuestion Find(string name) => Questions.Concat(Thinking).Concat(Driver).First(question => question.Name == name);

    /// <summary>The text contains words of this list.</summary>
    public static bool Says(string list, Language language, string text) => Lists[(list, language)].Any(words => text.Contains(words, StringComparison.OrdinalIgnoreCase));

    /// <summary>The language a text sounds like, or the wanted one when nothing speaks against it.</summary>
    public static Language LanguageOf(string text, Language wanted)
    {
        var words = Regex.Split(text.ToLowerInvariant(), "[^\\p{L}]+");
        var family = Enum.GetValues<Language>().Where(language => language is Language.English or Language.Portugal or Language.Spain).MaxBy(language => (Count("common", language), language.Code()[..2] == wanted.Code()[..2]));
        if (family.Code()[..2] != wanted.Code()[..2]) return family;
        // Words that are used only on the other side of the sea.
        return Count("abroad", wanted) == 0 ? wanted : wanted switch { Language.Brazil => Language.Portugal, Language.Portugal => Language.Brazil, Language.Spain => Language.LatinAmerica, _ => Language.Spain };

        int Count(string list, Language language) => words.Count(word => Lists[(list, language)].Contains(word));
    }

    /// <summary>"pt  text" is meant for Brazil and Portugal.</summary>
    internal static IEnumerable<(Language Language, string Text)> Each(string line)
    {
        var code = line.Split(' ')[0];
        var text = line[code.Length..].Trim();
        return Enum.GetValues<Language>().Where(language => language.Code() == code || (code.Length == 2 && language.Code().StartsWith(code, StringComparison.Ordinal))).Select(language => (language, text));
    }

    private static IEnumerable<string> Lines(string name)
    {
        using var stream = typeof(ExamPaper).Assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"{name} is missing.");
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
            if (line.Trim() is { Length: > 0 } text && text[0] != '#') yield return text;
    }
}
