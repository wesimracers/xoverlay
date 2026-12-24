using System.Text;

namespace Wsr.Core.Util;

/// <summary>Names of files and folders made from game text: only lower-case letters, digits and "-", never longer than 48.</summary>
public static class FileName
{
    private const int Longest = 48;

    /// <summary>For people who read it: "Nürburgring - GP / Combined" becomes "nürburgring-gp-combined". Different texts can give the same name.</summary>
    public static string From(string text)
    {
        var name = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            if (char.IsLetterOrDigit(letter)) name.Append(char.ToLowerInvariant(letter));
            else if (name.Length > 0 && name[^1] != '-') name.Append('-');
            if (name.Length == Longest) break;
        }
        while (name.Length > 0 && name[^1] == '-') name.Length--;
        return name.Length == 0 ? "unknown" : name.ToString();
    }

    /// <summary>For finding things again: like <see cref="From"/>, but different texts always give different names.</summary>
    public static string Unique(string text)
    {
        var name = From(text);
        if (name == text && !IsReserved(name)) return name;
        var hash = 2166136261u;
        foreach (var letter in text) hash = (hash ^ letter) * 16777619u;
        return $"{name}-{hash:x8}";
    }

    /// <summary>Windows gives these names to devices, whatever stands behind a dot.</summary>
    private static bool IsReserved(string name) =>
        name is "con" or "prn" or "aux" or "nul" || (name.Length == 4 && char.IsDigit(name[3]) && (name.StartsWith("com", StringComparison.Ordinal) || name.StartsWith("lpt", StringComparison.Ordinal)));
}
