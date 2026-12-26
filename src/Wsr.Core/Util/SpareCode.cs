using System.Security.Cryptography;

namespace Wsr.Core.Util;

/// <summary>
/// A code that somebody writes down and types in once on another PC. Without I, L, O and U, which are easily mistaken when a code is written by hand. 25 letters are 125 bits: nobody guesses that.
/// </summary>
public static class SpareCode
{
    private const string Letters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 25;

    public static string New() => RandomNumberGenerator.GetString(Letters, Length);

    /// <summary>"7KQF2-9M2XA-..."</summary>
    public static string Shown(string code) => string.Join('-', code.Chunk(5).Select(static part => new string(part)));

    /// <summary>As it was made. Small letters, spaces and mistaken letters do no harm. Null when something is missing or too much.</summary>
    public static string? From(string typed)
    {
        var code = string.Concat(typed.ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1').Where(static letter => Letters.Contains(letter, StringComparison.Ordinal)));
        return code.Length == Length ? code : null;
    }
}
