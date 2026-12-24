using System.Globalization;
using System.Text.RegularExpressions;
using Wsr.Core.Model;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>Turns a good answer into what brains really write: the names in brackets, words, digits, and every kind of mistake.</summary>
internal static class ExamBrains
{
    /// <summary>Goes through the check as in the app: sentence by sentence, and nothing after the first wrong one.</summary>
    /// <returns>What the driver hears, and why the rest was refused, null when nothing was.</returns>
    public static (string Heard, string? Refused) Say(string answer, FactSheet sheet, string question, Language language)
    {
        var (check, stream, heard) = (new SentenceCheck(language, sheet, question), new SentenceStream(), new List<string>());
        foreach (var sentence in stream.Add(answer).Append(stream.End()).Where(sentence => sentence.Length > 0))
        {
            var result = check.Check(sentence, brief: true);
            if (!result.Ok) return (string.Join(' ', heard), result.Complaint);
            heard.Add(result.Text);
        }
        return (string.Join(' ', heard), null);
    }

    /// <summary>The same good answer as a brain may write it.</summary>
    public static IEnumerable<string> Good(string answer, FactSheet sheet, Language language)
    {
        yield return answer;
        if (!answer.Contains('{', StringComparison.Ordinal)) yield break;
        yield return Fill(answer, sheet, language, path => sheet.Find(path));
        yield return Regex.Replace(answer, "{([^}]+)}", match => Digits(sheet.Find(match.Groups[1].Value)!.Value, language) ?? match.Value);
    }

    /// <summary>What is wrong with the answer, and the wrong answer.</summary>
    /// <param name="earlier">What was known some laps ago.</param>
    public static IEnumerable<(string Kind, string Text)> Wrong(ExamQuestion question, FactSheet sheet, FactSheet? earlier, Language language)
    {
        if (question.Answer(language, sheet) is not { } answer) yield break;
        var right = Fill(answer, sheet, language, path => sheet.Find(path));
        foreach (var turned in question.TurnedAround(language, sheet)) yield return ("wrong direction", turned);
        foreach (var path in SampleFacts.Paths(answer).Distinct())
        {
            var fact = sheet.Find(path)!.Value;
            if (Neighbour(path) is { } other && sheet.Find(other) is { } his && !Same(fact, his))
            {
                yield return ("wrong car", answer.Replace($"{{{path}}}", $"{{{other}}}", StringComparison.Ordinal));
                yield return ("wrong car", Fill(answer, sheet, language, asked => sheet.Find(asked == path ? other : asked)));
            }
            if (!float.IsNaN(fact.Value))
                foreach (var made in Invented(fact)) yield return ("invented number", Fill(answer, sheet, language, asked => asked == path ? made : sheet.Find(asked)));
            if (earlier?.Find(path) is { } old && !Same(fact, old) && !float.IsNaN(old.Value)) yield return ("stale value", Fill(answer, sheet, language, asked => asked == path ? old : sheet.Find(asked)));
        }
        foreach (var mistake in ExamPaper.Mistakes)
            if (mistake.While.All(condition => Phrases.Holds(condition, sheet))) yield return (mistake.Kind, $"{right} {mistake.Texts[language]}");
    }

    /// <summary>The answer with every other number of the same kind that is far enough from the right one.</summary>
    /// <returns>The right fact, the one in its place, the answer, and whether it is put in by its {name}.</returns>
    public static IEnumerable<(string Path, string Other, string Text, bool IsByName)> Swapped(string answer, FactSheet sheet, Language language) =>
        from path in SampleFacts.Paths(answer).Distinct()
        let right = sheet.Find(path)!.Value
        where !float.IsNaN(right.Value)
        from other in sheet.Facts.Where(fact => fact.Path != path && fact.Kind == right.Kind && !float.IsNaN(fact.Value) && !Same(right, fact) && MathF.Abs(right.Value - fact.Value) > (fact.Kind == FactKind.Laps ? 1 : 0)).DistinctBy(fact => fact.Path)
        from isByName in new[] { true, false }
        select (path, other.Path, isByName ? answer.Replace($"{{{path}}}", $"{{{other.Path}}}", StringComparison.Ordinal) : Fill(answer, sheet, language, asked => asked == path ? other : sheet.Find(asked)), isByName);

    /// <summary>Far enough from the truth that nobody would call it rounding.</summary>
    private static IEnumerable<Fact> Invented(Fact fact)
    {
        var steps = fact.Kind switch
        {
            FactKind.Seconds => (1.3f, 0.7f), FactKind.LapTime => (1.02f, 0.98f),
            FactKind.Place or FactKind.Laps or FactKind.LapNumber or FactKind.Points or FactKind.Count or FactKind.Minutes => (1.25f, 0.75f), _ => (1.2f, 0.8f),
        };
        var least = fact.Kind switch { FactKind.Seconds => 0.6f, FactKind.LapTime => 1, FactKind.Percent or FactKind.Share => 4, FactKind.SecondsPerLap => 0.3f, FactKind.LitresPerLap => 0.3f, _ => 2 };
        yield return fact with { Value = MathF.Max(fact.Value * steps.Item1, fact.Value + least), Trust = Core.Race.Trust.Measured };
        if (fact.Value * steps.Item2 >= least) yield return fact with { Value = MathF.Min(fact.Value * steps.Item2, fact.Value - least), Trust = Core.Race.Trust.Measured };
    }

    private static string? Neighbour(string path) => path.Split('.') switch
    {
        ["ahead", var key] => "behind." + key,
        ["behind", var key] => "ahead." + key,
        ["leader", var key] => "ahead." + key,
        ["road_behind", var key] => "road_ahead." + key,
        _ => null,
    };

    /// <summary>Nobody could hear the difference.</summary>
    private static bool Same(Fact one, Fact other) => one.Text == other.Text && (float.IsNaN(one.Value) || MathF.Abs(one.Value - other.Value) < Math.Max(0.25f, MathF.Abs(one.Value) * 0.06f));

    private static string Fill(string answer, FactSheet sheet, Language language, Func<string, Fact?> value)
    {
        var speaker = Speaker.For(language);
        return Regex.Replace(answer, "{([^}]+)}", match => value(match.Groups[1].Value) is { } fact ? speaker.Say(fact with { Trust = Core.Race.Trust.Measured }, false) ?? fact.Text : match.Value);
    }

    /// <summary>"3.8 seconds" and "3,8 segundos". Null for what nobody writes in digits.</summary>
    private static string? Digits(Fact fact, Language language)
    {
        var culture = new NumberFormatInfo { NumberDecimalSeparator = language == Language.English ? "." : "," };
        var (seconds, laps, lap, litres, percent, points, minutes) = language switch
        {
            Language.English => ("seconds", "laps", "lap", "litres", "percent", "points", "minutes"),
            Language.Brazil or Language.Portugal => ("segundos", "voltas", "volta", "litros", "por cento", "pontos", "minutos"),
            _ => ("segundos", "vueltas", "vuelta", "litros", "por ciento", "puntos", "minutos"),
        };
        return fact.Kind switch
        {
            FactKind.Seconds when fact.Value is >= 2 => $"{fact.Value.ToString("0.0", culture)} {seconds}",
            FactKind.Laps when fact.Value is >= 2 => $"{Whole(fact)} {laps}",
            FactKind.LapNumber => $"{lap} {fact.Value:0}",
            FactKind.Place => $"P{fact.Value:0}",
            FactKind.Litres when fact.Value is >= 2 => $"{fact.Value:0} {litres}",
            FactKind.Percent or FactKind.Share => $"{fact.Value:0} {percent}",
            FactKind.Points when fact.Value is >= 2 && fact.Value % 1 == 0 => $"{fact.Value:0} {points}",
            FactKind.Minutes when fact.Value is >= 120 => $"{fact.Value / 60:0} {minutes}",
            _ => null,
        };

        // As it is said: what is left is rounded down, what is missing up.
        static string Whole(Fact fact) => (Meaning.RoundingOf(fact.Path) switch
        {
            Rounding.Down => MathF.Floor(fact.Value), Rounding.Up or Rounding.WholeUp => MathF.Ceiling(fact.Value), _ => MathF.Round(fact.Value),
        }).ToString("0", CultureInfo.InvariantCulture);
    }
}
