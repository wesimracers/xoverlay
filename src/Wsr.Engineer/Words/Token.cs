using System.Globalization;
using System.Text;

namespace Wsr.Engineer.Words;

internal enum TokenKind : byte { None, Word, Whole, Decimal, Clock, Mark }

/// <summary>A word, a number in digits or a mark of a sentence.</summary>
/// <param name="Text">Words in lower case without accents, numbers and marks as written.</param>
/// <param name="Step">Of a number: how finely it was written, 0.1 for "1.8".</param>
/// <param name="Hangs">A small pronoun that hangs on the verb before it: the "lhe" of "tirar-lhe", the "te" of "alcanzarte".</param>
internal readonly record struct Token(TokenKind Kind, string Text, int Start, int End, double Value = 0, double Step = 1, bool Hangs = false)
{
    public static readonly Token None = new(TokenKind.None, "", 0, 0);

    public static List<Token> Split(string text, Lexicon lexicon)
    {
        var tokens = new List<Token>(32);
        for (var at = 0; at < text.Length;)
        {
            if (char.IsAsciiDigit(text[at]) || (text[at] is '-' or '\u2212' && Digit(text, at + 1) && (at == 0 || text[at - 1] is ' ' or '('))) tokens.Add(Number(text, ref at, lexicon));
            else if (char.IsLetter(text[at])) Word(text, ref at, lexicon, tokens);
            // "The 41's tyres" are those of a car, and no seconds.
            else if (text[at] is '\'' or '\u2019' && at > 0 && char.IsAsciiDigit(text[at - 1]) && at + 1 < text.Length && text[at + 1] == 's' && (at + 2 == text.Length || !char.IsLetter(text[at + 2])))
            {
                tokens.Add(new Token(TokenKind.Word, "is", at, at + 2));
                at += 2;
            }
            else
            {
                if (",;.:!?()%°#+/\u2026\u2013\u2014\u2192".Contains(text[at], StringComparison.Ordinal) || (text[at] == '-' && Digit(text, at + 1)))
                    tokens.Add(new Token(TokenKind.Mark, text[at].ToString(), at, at + 1));
                at++;
            }
        }
        return tokens;
    }

    /// <summary>
    /// Lower case without accents, except in three short words that would become other words: "é" is and "e" and, "sí" yes and
    /// "si" if, "él" he and "el" the.
    /// </summary>
    public static string Fold(ReadOnlySpan<char> word)
    {
        if (word is "é" or "É") return "é";
        if (word is "sí" or "Sí" or "SÍ") return "sí";
        if (word is "él" or "Él") return "él";
        var plain = new StringBuilder(word.Length);
        foreach (var letter in word)
            plain.Append(char.ToLowerInvariant(letter) switch
            {
                'á' or 'à' or 'â' or 'ã' or 'ä' or 'å' or 'ā' or 'ă' or 'ą' => 'a', 'é' or 'ê' or 'è' or 'ë' or 'ě' or 'ē' or 'ė' or 'ę' => 'e', 'í' or 'ì' or 'î' or 'ï' or 'ī' or 'į' or 'ı' or 'İ' => 'i',
                'ó' or 'ô' or 'õ' or 'ò' or 'ö' or 'ø' or 'ő' or 'ō' => 'o', 'ú' or 'ü' or 'ù' or 'û' or 'ů' or 'ű' or 'ū' or 'ų' => 'u', 'ç' or 'č' or 'ć' => 'c', 'ñ' or 'ń' or 'ň' or 'ņ' => 'n',
                'š' or 'ś' or 'ş' or 'ș' => 's', 'ž' or 'ź' or 'ż' => 'z', 'ř' => 'r', 'ł' or 'ľ' or 'ļ' => 'l', 'ý' or 'ÿ' => 'y', 'ğ' or 'ģ' => 'g', 'ť' or 'ţ' or 'ț' => 't', 'ď' or 'đ' => 'd', 'ķ' => 'k', '\u2019' => '\'',
                var other => other,
            });
        return plain.ToString();
    }

    private static bool Digit(string text, int at) => at < text.Length && char.IsAsciiDigit(text[at]);

    /// <summary>"12", "007", "2.3", "2,3", "1:32.4", "-3", "7,000" and "7.000".</summary>
    private static Token Number(string text, ref int at, Lexicon lexicon)
    {
        var start = at;
        if (!char.IsAsciiDigit(text[at])) at++;
        var sign = at > start ? -1 : 1;
        double value = Digits(text, ref at, out var digits), step = 1;
        var kind = TokenKind.Whole;
        while (value > 0 && digits <= 3 && at < text.Length && lexicon["thousands"].Contains(text[at].ToString()) && Digit(text, at + 1) && Digit(text, at + 2) && Digit(text, at + 3) && !Digit(text, at + 4))
        {
            at++;
            value = (value * 1000) + Digits(text, ref at, out digits);
        }
        if (at < text.Length && text[at] == ':' && Digit(text, at + 1) && Digit(text, at + 2))
        {
            at++;
            value = (value * 60) + Digits(text, ref at, out _);
            kind = TokenKind.Clock;
        }
        if (at < text.Length && text[at] is '.' or ',' && Digit(text, at + 1))
        {
            at++;
            var fraction = Digits(text, ref at, out var length);
            step = 1 / Math.Pow(10, length);
            value += fraction * step;
            if (kind == TokenKind.Whole) kind = TokenKind.Decimal;
        }
        return new Token(kind, text[start..at], start, at, sign * value, step);
    }

    private static double Digits(string text, ref int at, out int length)
    {
        var start = at;
        while (Digit(text, at)) at++;
        length = at - start;
        return double.Parse(text.AsSpan(start, length), CultureInfo.InvariantCulture);
    }

    /// <summary>The last word or words of a text, in any case.</summary>
    public static bool EndsWith(string text, string word) => text.EndsWith(word, StringComparison.OrdinalIgnoreCase) && (text.Length == word.Length || !char.IsLetterOrDigit(text[^(word.Length + 1)]));

    /// <summary>
    /// What is two words in truth becomes two: "you're" is "you are", "alcanzarte" is "alcanzar te". And "a chegar" of Portugal becomes the
    /// "chegando" of Brazil, so that the lists need only one of them.
    /// </summary>
    private static void Word(string text, ref int at, Lexicon lexicon, List<Token> tokens)
    {
        var start = at;
        while (at < text.Length && (char.IsLetter(text[at]) || (text[at] is '\'' or '\u2019' && at + 1 < text.Length && char.IsLetter(text[at + 1])))) at++;
        var word = Fold(text.AsSpan(start, at - start));
        var hangs = start > 0 && text[start - 1] == '-' && lexicon.Pronouns.Contains("-" + word);
        if (hangs && word == "se") return; // "aproximar-se": no "if"
        if (Apart(word, lexicon) is var (first, second, length))
        {
            Add(first, start, at - length, false);
            Add(second, at - length, at, lexicon.Pronouns.Contains(second));
            return;
        }
        if (lexicon.Progressive == "a" && IsInfinitive(word) && tokens is [.., { Text: "a" } a])
        {
            tokens.RemoveAt(tokens.Count - 1);
            (word, start) = (word[..^1] + "ndo", a.Start);
        }
        Add(word, start, at, hangs);

        void Add(string part, int from, int to, bool hanging) => tokens.Add(new Token(TokenKind.Word, lexicon.Same.GetValueOrDefault(part, part), from, to, Hangs: hanging));
    }

    /// <summary>The two words in one, and how many letters the second takes in the text.</summary>
    private static (string First, string Second, int Length)? Apart(string word, Lexicon lexicon)
    {
        if (lexicon.Apart.TryGetValue(word, out var both)) return (both.Split(' ')[0], both.Split(' ')[1], 0);
        var cut = word.IndexOf('\'', StringComparison.Ordinal);
        if (cut > 0)
        {
            var second = word[cut..] switch { "'s" => "is", "'re" => "are", "'ve" => "have", "'ll" => "will", "'m" => "am", "'d" => "would", "'t" => "not", _ => "" };
            var first = second != "not" ? word[..cut] : word[..cut] switch { "can" => "can", "won" => "will", var other => other.TrimEnd('n') };
            return second.Length > 0 ? (first, second, word.Length - cut) : null;
        }
        foreach (var pronoun in lexicon.Pronouns) // "alcanzarte", not "parte"
            if (word.Length >= pronoun.Length + 5 && word.EndsWith(pronoun, StringComparison.Ordinal) && word[..^pronoun.Length] is var verb
                && (IsInfinitive(verb) || verb.EndsWith("ndo", StringComparison.Ordinal))) return (verb, pronoun, pronoun.Length);
        return null;
    }

    private static bool IsInfinitive(string word) => word is [_, .., 'a' or 'e' or 'i', 'r'] or "ir";
}
