using System.Globalization;
using System.Text;

namespace Wsr.Core.Shops;

/// <summary>The words of a name in small letters without accents, cut wherever something else than a letter or digit stands: "VRS_26S4_Nürburgring GP" gives vrs, 26s4, nurburgring and gp.</summary>
internal static class NameWords
{
    /// <summary>One name that the cutting would take apart: before it, and after it.</summary>
    private static readonly (string Written, string Word)[] Together = [("992.1", "9921"), ("992.2", "9922")], Again = [(" mx 5 ", " mx5 "), (" m hybrid ", " mhybrid "), (" skip barber ", " skipbarber ")];
    /// <summary>No file on a disk has a longer name. The folders in a zip can, and each word more costs time.</summary>
    private const int Longest = 150;

    public static string[] Of(string text)
    {
        if (text.Length > Longest) text = text[..Longest];
        var plain = new StringBuilder(text.Length + 2);
        foreach (var letter in $" {text} ")
        {
            // A Mac writes the dots of "ü" as a letter of their own.
            if (char.GetUnicodeCategory(letter) == UnicodeCategory.NonSpacingMark) continue;
            plain.Append(char.ToLowerInvariant(letter) switch
            {
                'á' or 'à' or 'â' or 'ã' or 'ä' or 'å' => 'a', 'é' or 'è' or 'ê' or 'ë' => 'e', 'í' or 'ì' or 'î' or 'ï' => 'i', 'ó' or 'ò' or 'ô' or 'õ' or 'ö' or 'ø' => 'o', 'ú' or 'ù' or 'û' or 'ü' => 'u',
                'ç' => 'c', 'ñ' => 'n', 'ý' => 'y', var other => other,
            });
        }
        foreach (var (written, word) in Together) plain.Replace(written, word);
        for (var i = 0; i < plain.Length; i++)
            if (!char.IsAsciiLetterOrDigit(plain[i])) plain[i] = ' ';
        foreach (var (written, word) in Again) plain.Replace(written, word);
        return plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>"hung" can stand for "Hungaroring" and "mgt4" for "BMW M4 GT4": its letters come in the same order there.</summary>
    public static bool CanStandFor(string word, string name)
    {
        var (letters, at) = (string.Concat(Of(word)), 0);
        foreach (var letter in string.Concat(Of(name)))
            if (at < letters.Length && letter == letters[at]) at++;
        return letters.Length > 0 && at == letters.Length;
    }

    /// <summary>The facts in one of our tables: one array of columns for each line.</summary>
    public static IEnumerable<string[]> Table(string file)
    {
        using var stream = typeof(NameWords).Assembly.GetManifestResourceStream(file)!;
        using var text = new StreamReader(stream);
        while (text.ReadLine() is { } line)
            if (line.Length > 0 && line[0] != '#') yield return line.Split('|', StringSplitOptions.TrimEntries);
    }
}
