using System.Globalization;
using System.Text;

namespace Wsr.Core.Util;

/// <summary>A word or a name that the driver has made up himself. Voices say it and an AI reads it, so it may be nothing but that.</summary>
public static class OwnText
{
    public const int Longest = 24;

    /// <summary>Letters, digits and single spaces, with an apostrophe, a point or a hyphen only behind a letter. Empty when nothing is left.</summary>
    public static string Clean(string text)
    {
        var clean = new StringBuilder(Longest);
        foreach (var letter in text)
        {
            if (clean.Length == Longest) break;
            var isAfterLetter = clean.Length > 0 && char.IsLetterOrDigit(clean[^1]);
            if (char.IsLetterOrDigit(letter) || (isAfterLetter && letter is '\'' or '\u2019' or '.' or '-')) clean.Append(letter == '\u2019' ? '\'' : letter);
            else if (clean.Length > 0 && clean[^1] != ' ' && char.GetUnicodeCategory(letter) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)) clean.Append(' ');
        }
        return clean.ToString().TrimEnd(' ', '\'', '.', '-');
    }

    /// <summary>"5", "T5", "Turn 5" and "Curva 5" are the number of a corner and no name. 0 when it is a name.</summary>
    public static int TurnIn(string name)
    {
        var digits = name.AsSpan().TrimStart("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ ");
        if (digits.Length > 2 || !int.TryParse(digits, NumberStyles.None, null, out var number)) return 0;
        var word = name.AsSpan(0, name.Length - digits.Length).TrimEnd();
        foreach (var turn in (ReadOnlySpan<string>)["", "t", "turn", "corner", "curva"])
            if (word.Equals(turn, StringComparison.OrdinalIgnoreCase)) return number;
        return 0;
    }
}
