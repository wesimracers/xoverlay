using System.Text;

namespace Wsr.Engineer.Ai;

/// <summary>What the voices of the services have in common.</summary>
internal static class MouthParts
{
    /// <summary>
    /// Leaves out the signs that these voices take for a laugh, a whisper, a second speaker or emphasis. They are never
    /// meant to be read aloud, but a rival may have them in his name.
    /// </summary>
    public static string Speakable(string text)
    {
        var words = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            if ("<>[]{}|*_~#^`\\".Contains(letter, StringComparison.Ordinal)) continue;
            if (!char.IsWhiteSpace(letter)) words.Append(letter);
            else if (words.Length > 0 && words[^1] != ' ') words.Append(' ');
        }
        return words.ToString().Trim();
    }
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
