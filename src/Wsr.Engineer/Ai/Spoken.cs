using System.Globalization;
using System.Text;

namespace Wsr.Engineer.Ai;

/// <summary>What the ears and mouths of the services have in common.</summary>
internal static class Spoken
{
    /// <summary>
    /// Leaves out what nobody can say, although a rival may have it in his name. The voices take some signs for a laugh, a
    /// whisper or a second speaker, and one strange letter can make a recogniser refuse the whole list of words.
    /// </summary>
    public static string Only(string text)
    {
        var words = new StringBuilder(text.Length);
        foreach (var letter in text.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(letter)) words.Append(words.Length > 0 && words[^1] != ' ' ? " " : "");
            else if (IsSpoken(letter)) words.Append(letter.ToString());
        }
        return words.ToString().Trim();
    }

    private static bool IsSpoken(Rune letter) => Rune.GetUnicodeCategory(letter) switch
    {
        // Emoji are here too, and half an emoji.
        UnicodeCategory.OtherSymbol => letter.Value == '°',
        UnicodeCategory.ModifierSymbol or UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned => false,
        _ => letter.Value is not ('<' or '>' or '[' or ']' or '{' or '}' or '|' or '*' or '_' or '~' or '#' or '\\'),
    };
}

/// <summary>
/// Sound has two bytes per sample. If a piece ended in the middle of one, everything after it would be loud noise in the
/// driver's ears: so the half waits for its other half.
/// </summary>
internal sealed class WholeSamples
{
    private byte[] _half = [];

    public ReadOnlyMemory<byte> Take(byte[] piece)
    {
        if (_half.Length > 0) piece = [.. _half, .. piece];
        _half = piece.Length % 2 == 0 ? [] : [piece[^1]];
        return piece.AsMemory(0, piece.Length - _half.Length);
    }
}
