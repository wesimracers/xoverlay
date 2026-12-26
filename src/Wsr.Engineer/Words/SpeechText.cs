using System.Text;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>
/// Makes any text fit for a voice: no markup, no lists, no digits, no signs. Voices read "3.8s" or "**box**" in their own ways, and
/// some take brackets, bars and capitals for stage directions.
/// </summary>
public static class SpeechText
{
    public static string Clean(string text, Language language)
    {
        var lexicon = Lexicon.For(language);
        return Punctuate(Spell(WithoutMarkup(text, lexicon), lexicon, Speaker.For(language)));
    }

    /// <summary>Lists become sentences, links their text; what no voice should see goes.</summary>
    private static string WithoutMarkup(string text, Lexicon lexicon)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var raw in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var line = raw.TrimStart('-', '*', '\u2022', '>', ' ');
            if (raw[0] == '#') line = line.TrimStart('#', ' ');
            var digits = line.TakeWhile(char.IsAsciiDigit).Count();
            if (digits is 1 or 2 && line.Length > digits + 1 && line[digits] is '.' or ')' && line[digits + 1] == ' ') line = line[(digits + 2)..];
            if (line.Length == 0) continue;
            if (plain.Length > 0) plain.Append(".!?:,".Contains(plain[^1], StringComparison.Ordinal) ? " " : ". ");
            plain.Append(line);
        }
        for (var start = plain.ToString().IndexOf("](", StringComparison.Ordinal); start >= 0; start = plain.ToString().IndexOf("](", StringComparison.Ordinal))
        {
            var end = plain.ToString().IndexOf(')', start);
            plain.Remove(start, (end < 0 ? plain.Length : end + 1) - start);
        }
        return plain.Replace("->", "\u2192").Replace("&", $" {lexicon.Numbers.And.First()} ").Replace("~", $" {lexicon["about"][0]} ").Replace("\u2248", $" {lexicon["about"][0]} ").ToString();
    }

    /// <summary>Digits, signs and short forms in words, with the right gender: "2 voltas" is "duas voltas".</summary>
    private static string Spell(string text, Lexicon lexicon, Speaker speaker)
    {
        var tokens = Token.Split(text, lexicon);
        var spoken = new StringBuilder(text.Length + 32);
        var copied = 0;
        for (var at = 0; at < tokens.Count; at++)
        {
            var token = tokens[at];
            var next = at + 1 < tokens.Count ? tokens[at + 1] : Token.None;
            string? words = null;
            var last = at;
            // "He does 1:51s", "low 51s"
            var areLaps = next.Text == "s" && next.Start == token.End && speaker.Language == Language.English
                && (token.Kind == TokenKind.Clock || (token is { Kind: TokenKind.Whole, Value: > 9 and < 60 } && at > 0 && (lexicon.Numbers.Low.Contains(tokens[at - 1].Text) || lexicon.Numbers.High.Contains(tokens[at - 1].Text))));
            if (areLaps)
            {
                words = token.Kind == TokenKind.Clock ? speaker.Clock(token.Value) : speaker.Number((long)token.Value);
                (words, last) = (words.EndsWith('y') ? words[..^1] + "ies" : words + "s", at + 1);
            }
            else if (token.Kind == TokenKind.Clock)
            {
                words = text.AsSpan(token.Start, token.End - token.Start).ContainsAny('.', ',') ? speaker.LapTime(token.Value) : speaker.Clock(token.Value);
                // "Um 1:49,6" is no "um um quarenta e nove seis".
                if (at > 0 && tokens[at - 1] is { Kind: TokenKind.Word } article && words.StartsWith(article.Text + " ", StringComparison.Ordinal) && copied <= article.Start) words = words[(article.Text.Length + 1)..];
            }
            // "0.3 s" is three tenths, and "0.3 s/lap" three tenths a lap.
            else if (token is { Kind: TokenKind.Decimal, Value: > 0 and < 1 } && lexicon.Numbers.Units.TryGetValue(next.Text, out var unit) && unit is { Kind: FactKind.Seconds, Scale: 1 })
            {
                var isRate = at + 3 < tokens.Count && tokens[at + 2].Text == "/";
                (words, last) = (speaker.Say(new Fact("", isRate ? FactKind.SecondsPerLap : FactKind.Seconds, (float)token.Value, "", Trust.Measured)), isRate ? at + 3 : at + 1);
            }
            // "0.3-0.4 s" is three to four tenths.
            else if (token is { Kind: TokenKind.Decimal, Value: > 0 and < 1 } && lexicon.Numbers.Range.Contains(next.Text) && at + 3 < tokens.Count && tokens[at + 2] is { Kind: TokenKind.Decimal, Value: > 0 and < 1 } most
                && lexicon.Numbers.Units.TryGetValue(tokens[at + 3].Text, out var both) && both is { Kind: FactKind.Seconds, Scale: 1 })
            {
                var (least, noun) = (speaker.Seconds(token.Value), speaker.Seconds(most.Value).Split(' ')[^1]);
                words = least.EndsWith(" " + noun, StringComparison.Ordinal) ? least[..^(noun.Length + 1)] : least;
            }
            else if (token.Kind == TokenKind.Decimal) words = speaker.Decimal(token.Value, 4);
            else if (token.Kind == TokenKind.Whole)
            {
                var ordinal = next.Start == token.End && lexicon["ordinal-ending"].Contains(text[next.Start..next.End]) ? Ordinal((int)token.Value, text[next.Start..next.End], lexicon, speaker) : null;
                var isCar = at > 0 && (lexicon["label.car"].Contains(tokens[at - 1].Text));
                (words, last) = ordinal is not null ? (ordinal, at + 1) : (isCar ? speaker.CarDigits(token.Text) : speaker.CountOf((long)token.Value, NounAfter(at)), at);
            }
            // "MX-5": nobody says the stroke.
            else if (token.Text == "-" && next.Kind == TokenKind.Whole && at > 0 && tokens[at - 1] is { Kind: TokenKind.Word } letters && letters.End == token.Start)
            {
                Copy(token.Start);
                copied = token.End;
                continue;
            }
            else if (next.Kind == TokenKind.Whole && next.Start == token.End)
            {
                // "P4", "T5", "#63", "GT3"
                words = token.Text switch
                {
                    "p" => speaker.Place((int)next.Value),
                    "t" => speaker.Named(new Place(PlaceKind.Turn, (int)next.Value, "", 0)),
                    "s" when next.Value <= 9 => speaker.Say(new Fact("", FactKind.Sector, (float)next.Value, "", Trust.Measured)),
                    "#" => at > 0 && lexicon["label.car"].Contains(tokens[at - 1].Text) ? speaker.CarDigits(next.Text) : speaker.CarNumber(next.Text),
                    // "L32", "V32"
                    _ when token.Text == lexicon["label.lap"][0][..1] && text[token.Start] is 'L' or 'V' => speaker.Say(new Fact("", FactKind.LapNumber, (float)next.Value, "", Trust.Measured)),
                    _ when token.Kind == TokenKind.Word => $"{text[token.Start..token.End].ToUpperInvariant()} {speaker.Number((long)next.Value)}",
                    _ => null,
                };
                if (words is not null) last = at + 1;
                // "The GT3s behind you" are cars and no seconds.
                if (words is not null && token.Text.Length > 1 && at + 2 < tokens.Count && tokens[at + 2] is { Text: "s" } many && many.Start == next.End) (words, last) = (words + "s", at + 2);
                // "T1-T3"
                if (words is not null && at > 0 && IsNumber(tokens[at - 1]) && text[tokens[at - 1].End..token.Start] is "-" or "\u2013") (words, copied) = ($"{lexicon["to"][0]} {words}", token.Start);
            }
            if (words is null && token.Kind is TokenKind.Word or TokenKind.Mark) (words, last) = Short(tokens, at, text, lexicon, speaker);
            if (words is null) continue;
            Copy(token.Start);
            if (spoken.Length > 0 && !char.IsWhiteSpace(spoken[^1])) spoken.Append(' ');
            spoken.Append(token.Start == 0 || (spoken.Length > 1 && spoken[^2] is '.' or '!' or '?' or '\u2026') ? Format.Capital(words) : words);
            copied = tokens[last].End;
            if (last + 1 < tokens.Count && token.Kind == TokenKind.Clock && words.EndsWith(" " + tokens[last + 1].Text, StringComparison.Ordinal)) copied = tokens[++last].End; // "2:00.0 flat"
            if (copied < text.Length - 1 && text[copied] == '.' && lexicon.Spelled.ContainsKey(token.Text)) copied++;                                              // "vs."
            if (copied < text.Length && char.IsLetterOrDigit(text[copied])) spoken.Append(' ');
            at = last;
        }
        Copy(text.Length);
        return spoken.ToString();

        // "1 ou 2 voltas" is "uma ou duas voltas".
        string NounAfter(int at) => at + 3 < tokens.Count && lexicon.Numbers.Range.Contains(tokens[at + 1].Text) && tokens[at + 2].Kind == TokenKind.Whole ? tokens[at + 3].Text : at + 1 < tokens.Count ? tokens[at + 1].Text : "";

        void Copy(int to) => spoken.Append(text, copied, Math.Max(0, to - copied));
    }

    /// <summary>"3.8 s" is seconds, "10-12" is ten to twelve, "BOX" is a shout.</summary>
    private static (string? Words, int Last) Short(List<Token> tokens, int at, string text, Lexicon lexicon, Speaker speaker)
    {
        var token = tokens[at];
        var before = at > 0 ? tokens[at - 1] : Token.None;
        for (var length = Math.Min(3, tokens.Count - at); length > 0; length--)
        {
            var key = string.Join(' ', tokens.Skip(at).Take(length).Select(part => part.Text));
            if (lexicon.Spelled.TryGetValue(key, out var spelled)) return (spelled, at + length - 1);
            if (IsNumber(before) && lexicon["short-unit"].Contains(key)) return (speaker.UnitName(lexicon.Numbers.Units[key], one: before is { Kind: TokenKind.Whole, Value: 1 }), at + length - 1);
        }
        if (token.Text is "-" or "\u2013" && IsNumber(before) && before.End == token.Start && at + 1 < tokens.Count && IsNumber(tokens[at + 1])) return (lexicon["to"][0], at);
        // "22/25 points", and "a 50/50 call".
        var next = at + 1 < tokens.Count ? tokens[at + 1] : Token.None;
        if (token.Text == "/" && before.Kind == TokenKind.Whole && next.Kind == TokenKind.Whole && next.Value != before.Value && !(at > 1 && (tokens[at - 2].Text == "t" || lexicon["label.corner"].Contains(tokens[at - 2].Text)))) return (lexicon["of"][0], at);
        // "T1/T2", "T8/9"
        if (token.Text == "/" && (next.Kind == TokenKind.Word || (IsNumber(before) && next.Kind == TokenKind.Whole && next.Value != before.Value))) return (",", at);
        // "54.5% → 54%", "P10 → P8"
        if (token.Text == "\u2192" && (IsNumber(next) || (at + 2 < tokens.Count && tokens[at + 2] is { Kind: TokenKind.Whole } named && named.Start == next.End))) return (lexicon["to"][0], at);
        if (token.Text == "+") return (lexicon["plus"][0], at);
        var raw = text[token.Start..token.End];
        var shouted = token.Kind == TokenKind.Word && raw.Length > 1 && raw.All(char.IsUpper) && !lexicon["acronym"].Contains(token.Text) && (raw.Length > 4 || lexicon.Knows(token.Text));
        return (shouted ? raw[0] + raw[1..].ToLowerInvariant() : null, at);
    }

    private static bool IsNumber(in Token token) => token.Kind is TokenKind.Whole or TokenKind.Decimal or TokenKind.Clock;

    /// <summary>"4th", "4º", "4ª", "23rd". Where nobody counts on like that, it is the number: "trinta e três".</summary>
    private static string Ordinal(int value, string ending, Lexicon lexicon, Speaker speaker)
    {
        if (lexicon["ordinals-spoken"].Select(item => item.Split('=')).FirstOrDefault(pair => int.Parse(pair[1]) == value)?[0] is { } known)
            return ending == "\u00AA" ? string.Join(' ', known.Split(' ').Select(word => word.EndsWith('o') ? word[..^1] + "a" : word)) : known;
        if (value is > 20 and < 30 && speaker.Language != Language.English) return $"{Ordinal(20, ending, lexicon, speaker)} {Ordinal(value - 20, ending, lexicon, speaker)}";
        if (speaker.Language != Language.English || value is < 20 or > 99) return speaker.Number(value);
        return value % 10 == 0 ? speaker.Number(value)[..^1] + "ieth" : $"{speaker.Number(value - (value % 10))}-{Ordinal(value % 10, ending, lexicon, speaker)}";
    }

    /// <summary>Only letters, spaces and the marks every voice understands, each once.</summary>
    private static string Punctuate(string text)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            var mark = letter switch
            {
                '\u2019' => '\'', ';' or '(' or ')' or '\u2013' or '\u2014' or '|' or '\u2192' => ',', '\u2026' => '.', '\u00BF' or '\u00A1' => letter,
                _ => char.IsLetterOrDigit(letter) || letter is '.' or ',' or '!' or '?' or '\'' or '-' or ':' ? letter : ' ',
            };
            var last = clean.Length > 0 ? clean[^1] : ' ';
            if (mark == ' ')
            {
                if (last != ' ') clean.Append(' ');
                continue;
            }
            if (mark is '.' or ',' or '!' or '?' or ':')
            {
                while (clean.Length > 0 && clean[^1] == ' ') clean.Length--;
                if (clean.Length == 0) continue;
                if (clean[^1] is '.' or '!' or '?' or ':') continue;
                if (clean[^1] == ',') clean.Length--;
                clean.Append(mark).Append(' ');
                continue;
            }
            clean.Append(mark);
        }
        var result = clean.ToString().Trim().TrimEnd(',', ':', '-', ' ');
        return result.Length == 0 || result[^1] is '.' or '!' or '?' ? result : result + ".";
    }
}
