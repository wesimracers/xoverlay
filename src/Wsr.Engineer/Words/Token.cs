using System.Globalization;
using System.Text;

namespace Wsr.Engineer.Words;

internal enum TokenKind : byte { None, Word, Whole, Decimal, Clock, Mark }

/// <summary>A word, a number in digits or a mark of a sentence.</summary>
/// <param name="Text">Words in lower case without accents, numbers and marks as written.</param>
/// <param name="Step">Of a number: how finely it was written, 0.1 for "1.8".</param>
internal readonly record struct Token(TokenKind Kind, string Text, int Start, int End, double Value = 0, double Step = 1)
{
    public static readonly Token None = new(TokenKind.None, "", 0, 0);

    public static List<Token> Split(string text, Lexicon lexicon)
    {
        var tokens = new List<Token>(32);
        for (var at = 0; at < text.Length;)
        {
            if (char.IsAsciiDigit(text[at]) || (text[at] is '-' or '\u2212' && Digit(text, at + 1) && (at == 0 || text[at - 1] is ' ' or '('))) tokens.Add(Number(text, ref at));
            else if (char.IsLetter(text[at])) Word(text, ref at, lexicon, tokens);
            else
            {
                if (",;.:!?()%°#+/\u2026\u2013\u2014".Contains(text[at], StringComparison.Ordinal) || (text[at] == '-' && Digit(text, at + 1)))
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
                'á' or 'à' or 'â' or 'ã' or 'ä' or 'å' => 'a', 'é' or 'ê' or 'è' or 'ë' or 'ě' => 'e', 'í' or 'ì' or 'î' or 'ï' => 'i', 'ó' or 'ô' or 'õ' or 'ò' or 'ö' or 'ø' or 'ő' => 'o',
                'ú' or 'ü' or 'ù' or 'û' or 'ů' or 'ű' => 'u', 'ç' or 'č' or 'ć' => 'c', 'ñ' or 'ń' or 'ň' => 'n', 'š' or 'ś' => 's',
                'ž' or 'ź' or 'ż' => 'z', 'ř' => 'r', 'ł' => 'l', 'ý' => 'y', '\u2019' => '\'',
                var other => other,
            });
        return plain.ToString();
    }

    private static bool Digit(string text, int at) => at < text.Length && char.IsAsciiDigit(text[at]);

    /// <summary>"12", "007", "2.3", "2,3", "1:32.4", "-3".</summary>
    private static Token Number(string text, ref int at)
    {
        var start = at;
        if (!char.IsAsciiDigit(text[at])) at++;
        var sign = at > start ? -1 : 1;
        double value = Digits(text, ref at, out _), step = 1;
        var kind = TokenKind.Whole;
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

    /// <summary>English short forms become two words: "you're" is "you are".</summary>
    private static void Word(string text, ref int at, Lexicon lexicon, List<Token> tokens)
    {
        var start = at;
        while (at < text.Length && (char.IsLetter(text[at]) || (text[at] is '\'' or '\u2019' && at + 1 < text.Length && char.IsLetter(text[at + 1])))) at++;
        var word = Fold(text.AsSpan(start, at - start));
        if (word == "se" && start > 0 && text[start - 1] == '-') return; // "aproximar-se": no "if"
        var cut = word.IndexOf('\'', StringComparison.Ordinal);
        var second = cut < 0 ? "" : word[cut..] switch { "'s" => "is", "'re" => "are", "'ve" => "have", "'ll" => "will", "'m" => "am", "'d" => "would", "'t" => "not", _ => "" };
        if (second == "not") word = word[..cut] switch { "can" => "can", "won" => "will", var other => other.TrimEnd('n') };
        else if (second.Length > 0) word = word[..cut];
        Add(word, start, second.Length > 0 ? start + cut : at);
        if (second.Length > 0) Add(second, start + cut, at);

        void Add(string part, int from, int to) => tokens.Add(new Token(TokenKind.Word, lexicon.Same.GetValueOrDefault(part, part), from, to));
    }
}
