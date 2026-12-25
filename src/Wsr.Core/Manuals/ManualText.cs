using System.Globalization;
using System.Text;

namespace Wsr.Core.Manuals;

/// <summary>What a manual says about one thing.</summary>
/// <param name="Title">Its chapter and heading, as the manual writes them: "FRONT CORNERS, RIDE HEIGHT".</param>
/// <param name="Page">Of the PDF, from 1: where the heading stands.</param>
public sealed record ManualSection(string Title, string Text, int Page = 0);

/// <summary>Finds the descriptions of the settings in the text of a manual, and which numbers a new version has changed.</summary>
public static class ManualText
{
    private const int LongestTitle = 60, MostChanges = 30, MostSentences = 200;

    /// <summary>One sentence without its numbers, and the numbers. Two versions of a manual mostly differ only in the numbers.</summary>
    /// <param name="Range">"1-10" when the sentence says from where to where a setting goes. Empty when it does not, or names several.</param>
    private sealed record Sentence(string Words, List<string> Numbers, string Range);

    /// <summary>Everything under a heading in capital letters. A heading right above another one is the name of a chapter.</summary>
    public static List<ManualSection> Sections(string text)
    {
        var sections = new List<ManualSection>();
        var (part, chapter, title, body, page) = ("", "", "", new StringBuilder(), 0);
        foreach (var (number, line) in text.Split('\f').Index().SelectMany(sheet => sheet.Item.Split('\n').Select(line => (sheet.Index + 1, line))))
        {
            // At the bottom of each page stands "ACURA ARX-06 GTP | USER MANUAL", in the table of contents "Dampers » 17".
            if (line.Length == 0 || line.Contains('»') || line.Contains("USER MANUAL", StringComparison.Ordinal)) continue;
            if (line.Contains('|') || line.Contains("//", StringComparison.Ordinal))
            {
                // At the top of each page: "ACURA ARX-06 GTP | SETUP TIPS". The chapters of another part end here.
                if (line == part) continue;
                Finish();
                (part, chapter, title) = (line, "", "");
            }
            else if (!IsTitle(line)) body.Append(line).Append(' ');
            else
            {
                if (body.Length == 0) chapter = title;
                Finish();
                (title, page) = (line.TrimEnd(':'), number);
            }
        }
        Finish();
        return sections;

        void Finish()
        {
            if (body.Length > 0 && title.Length > 0) sections.Add(new ManualSection(chapter.Length > 0 ? $"{chapter}, {title}" : title, body.ToString().TrimEnd(), page));
            body.Clear();
        }
    }

    /// <summary>Words that the manuals and the drivers use for the same thing. The first is the one that is looked for.</summary>
    private static readonly string[][] SameThing =
    [
        ["heave", "third", "3rd"], ["arb", "farb", "rarb", "anti-roll", "antiroll", "sway"], ["damper", "shock", "damping"], ["compression", "comp", "bump"], ["low", "ls", "slow"], ["high", "hs", "fast"], ["bumpstop", "packer"],
        ["differential", "diff"], ["bias", "balance"], ["traction", "tc"], ["wing", "spoiler", "aerofoil"], ["toe", "toe-in", "toe-out"], ["pressure", "pressures"], ["tyre", "tire", "tyres", "tires"],
    ];

    /// <summary>The sections that are about this, the best first. Empty when none is.</summary>
    /// <param name="about">In English, as the manuals are: "third spring".</param>
    /// <returns>With each: whether its heading names all of it. Otherwise it is only near.</returns>
    public static List<(ManualSection Section, bool IsNamed)> Find(string text, string about)
    {
        const int most = 2;
        var asked = WordsIn(about, Empty).Where(word => word.Length > 1).ToHashSet();
        // "The front bar" is the anti-roll bar, and the manuals call it ARB or FARB.
        if (asked.Contains("bar") && !asked.Overlaps(["torsion", "track"]) && asked.Remove("bar")) asked.Add("arb");
        if (asked.Count == 0) return [];
        return [.. Sections(text).Select(section =>
        {
            var (title, body) = (WordsIn(section.Title, []).ToHashSet(), WordsIn(section.Text, []).ToHashSet());
            var inTitle = asked.Count(title.Contains);
            return (Section: section, InTitle: inTitle, Score: (3 * inTitle) + asked.Count(body.Contains), All: asked.All(word => title.Contains(word) || body.Contains(word)));
        }).Where(found => found.InTitle > 0 || found.All).OrderByDescending(found => found.Score).ThenByDescending(found => found.All).Take(most).Select(found => (found.Section, found.InTitle == asked.Count))];
    }

    /// <summary>Words of a question that name nothing.</summary>
    private static readonly string[] Empty = ["the", "what", "does", "say", "says", "about", "manual", "of", "in", "on", "is", "to", "my", "car", "and", "for", "how", "do", "it", "speed"];

    /// <summary>In small letters, one of a kind for each thing, without the s of the plural.</summary>
    private static IEnumerable<string> WordsIn(string text, string[] without) => text.ToLowerInvariant().Replace("bump stop", "bumpstop", StringComparison.Ordinal).Replace("bump rubber", "bumpstop", StringComparison.Ordinal)
        .Split([' ', ',', '.', ';', ':', '(', ')', '/', '?', '!', '"', '\''], StringSplitOptions.RemoveEmptyEntries).Except(without).Select(word =>
            SameThing.FirstOrDefault(same => same.Contains(word) || same.Contains(word.TrimEnd('s')))?[0] ?? (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal) ? word[..^1] : word));

    /// <summary>What another version of the same manual has changed in its numbers, one plain line for each setting.</summary>
    public static List<string> Changes(string before, string now)
    {
        var changes = new List<string>();
        var old = Sections(before).GroupBy(section => section.Title).ToDictionary(group => group.Key, group => group.ToList());
        foreach (var section in Sections(now))
        {
            if (!old.TryGetValue(section.Title, out var candidates) || candidates.Count == 0) continue;
            var changed = Compare(SentencesOf(candidates[0].Text), SentencesOf(section.Text));
            candidates.RemoveAt(0);
            if (changed.Count > 0) changes.Add($"{Shown(section.Title)}: {string.Join(", ", changed)}");
        }
        return changes.Count <= MostChanges ? changes : [.. changes.Take(MostChanges), $"and {changes.Count - MostChanges} more"];
    }

    private static List<string> Compare(List<Sentence> before, List<Sentence> now)
    {
        // What has stayed the same goes first, so that two sentences with the same words are not mixed up.
        Pairs(before, now, (was, become) => was.Numbers.SequenceEqual(become.Numbers));
        var changes = new List<string>();
        foreach (var (was, become) in Pairs(before, now, (was, become) => was.Numbers.Count == become.Numbers.Count))
        {
            if (was.Range != become.Range && was.Range.Length > 0 && become.Range.Length > 0) changes.Add($"range changed from {was.Range} to {become.Range}");
            else changes.AddRange(was.Numbers.Zip(become.Numbers).Where(pair => pair.First != pair.Second).Distinct().Select(pair => $"{pair.First} is now {pair.Second}"));
        }
        // Written anew: then only a range can be compared, and only when there is no doubt which one.
        var (from, to) = (Ranges(before), Ranges(now));
        if (from.Count == 1 && to.Count == 1 && from[0] != to[0]) changes.Add($"range changed from {from[0]} to {to[0]}");
        return changes;

        static List<string> Ranges(List<Sentence> sentences) => [.. sentences.Select(sentence => sentence.Range).Where(range => range.Length > 0).Distinct()];
    }

    /// <summary>Takes sentences with the same words out of both lists.</summary>
    private static List<(Sentence Was, Sentence Become)> Pairs(List<Sentence> before, List<Sentence> now, Func<Sentence, Sentence, bool> fits)
    {
        var pairs = new List<(Sentence, Sentence)>();
        for (var i = 0; i < now.Count;)
        {
            var at = before.FindIndex(sentence => sentence.Words == now[i].Words && fits(sentence, now[i]));
            if (at < 0)
            {
                i++;
                continue;
            }
            pairs.Add((before[at], now[i]));
            before.RemoveAt(at);
            now.RemoveAt(i);
        }
        return pairs;
    }

    private static bool IsTitle(string line) => line.Length <= LongestTitle && !line.Any(char.IsLower) && line.Count(char.IsUpper) >= 3 && !line.Contains('\t');

    private static List<Sentence> SentencesOf(string text)
    {
        var sentences = new List<Sentence>();
        for (var from = 0; from < text.Length && sentences.Count < MostSentences;)
        {
            var to = from;
            while (to < text.Length && !(text[to] is '.' or '!' or '?' or ':' or ';' && (to + 1 == text.Length || text[to + 1] == ' '))) to++;
            var sentence = SentenceOf(text.AsSpan(from, to - from));
            if (sentence.Numbers.Count > 0) sentences.Add(sentence);
            from = to + 1;
        }
        return sentences;
    }

    private static Sentence SentenceOf(ReadOnlySpan<char> text)
    {
        var (words, numbers, ranges, isPosition) = (new StringBuilder(), new List<string>(), new List<string>(), false);
        for (var i = 0; i < text.Length;)
        {
            var (number, end) = NumberAt(text, i);
            if (number.Length > 0)
            {
                // "1-10" and "1 - 10" are a range, but "1-1" is the name of a position.
                var second = end;
                while (second < text.Length && text[second] == ' ') second++;
                if (second < text.Length && text[second] is '-' or '–' && NumberAt(text, second + 1 + (second > end ? 1 : 0)).Text is { Length: > 0 } last)
                {
                    if (last == number) isPosition = true;
                    else ranges.Add(RangeOf(number, last));
                }
                numbers.Add(number);
                words.Append('#');
                i = end;
                continue;
            }
            if (char.IsLetter(text[i])) words.Append(char.ToLowerInvariant(text[i]));
            else if (words.Length > 0 && words[^1] != ' ') words.Append(' ');
            i++;
        }
        var plain = words.ToString().Trim();
        var different = numbers.Distinct().ToList();
        if (ranges.Count == 0 && !isPosition && different.Count == 2 && SpeaksOfRange(plain)) ranges.Add(RangeOf(different[0], different[1]));
        return new Sentence(plain, numbers, ranges.Count == 1 ? ranges[0] : "");
    }

    private static string RangeOf(string one, string other)
    {
        var (from, to) = double.Parse(one, CultureInfo.InvariantCulture) <= double.Parse(other, CultureInfo.InvariantCulture) ? (one, other) : (other, one);
        return from[0] == '-' ? $"({from} to {to})" : $"{from}-{to}";
    }

    /// <summary>A number that begins here, with its sign and decimals: "45.0" and "+45" are both "45". Empty when none does.</summary>
    private static (string Text, int End) NumberAt(ReadOnlySpan<char> text, int at)
    {
        var end = at;
        if (end < text.Length && text[end] is '-' or '+' && (at == 0 || text[at - 1] is ' ' or '(')) end++;
        var digits = end;
        while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
        if (end == digits || (at > 0 && char.IsAsciiDigit(text[at - 1]))) return ("", at);
        if (end + 1 < text.Length && text[end] is '.' && char.IsAsciiDigit(text[end + 1]))
            for (end++; end < text.Length && char.IsAsciiDigit(text[end]);) end++;
        return (double.Parse(text[at..end], CultureInfo.InvariantCulture).ToString("0.###", CultureInfo.InvariantCulture), end);
    }

    private static bool SpeaksOfRange(string words)
    {
        return Has("range", "ranging", "from #", "between #") || (Has("minimum", "softest", "least", "lowest") && Has("maximum", "stiffest", "most", "highest"));

        bool Has(params ReadOnlySpan<string> names)
        {
            foreach (var name in names)
                if (words.Contains(name)) return true;
            return false;
        }
    }

    /// <summary>"FRONT, ARB BLADES" becomes "Front, ARB blades".</summary>
    private static string Shown(string title) => string.Join(' ', title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select((word, i) =>
        word is "ARB" or "ABS" or "TC" or "LS" or "HS" or "RH" ? word : i == 0 ? word[..1] + word[1..].ToLowerInvariant() : word.ToLowerInvariant()));
}
