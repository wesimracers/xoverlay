using System.Text;

namespace Wsr.Engineer.Workshop;

/// <summary>What an AI needs to know out of the many lines that the build tools write.</summary>
public static class ToolTalk
{
    private const int MostErrors = 30, MostLines = 90, LongestLine = 400;

    /// <summary>Every error of a build once, with the file as the source knows it: "src/Wsr.Core/A.cs(3,5): error CS1002: ; expected".</summary>
    public static string Errors(IEnumerable<string> lines, string folder)
    {
        var found = lines.Where(static line => line.Contains(": error ", StringComparison.Ordinal)).Select(line => Clean(line, folder)).Distinct().ToList();
        return found.Count == 0 ? "" : string.Join('\n', found.Take(MostErrors)) + (found.Count > MostErrors ? $"\n({found.Count - MostErrors} more)" : "");
    }

    /// <summary>The tests that failed with their messages, and how many there were.</summary>
    public static string Tests(IEnumerable<string> lines)
    {
        var (text, count, inside) = (new StringBuilder(), 0, false);
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Passed ", StringComparison.Ordinal) || trimmed.StartsWith("Skipped ", StringComparison.Ordinal)) inside = false;
            else if (trimmed.StartsWith("Failed ", StringComparison.Ordinal)) inside = true;
            var isSum = trimmed.StartsWith("Passed:", StringComparison.Ordinal) || trimmed.StartsWith("Failed:", StringComparison.Ordinal) || trimmed.StartsWith("No test matches", StringComparison.Ordinal);
            if (isSum) inside = false;
            // Where in .NET a test was started from says nothing about it.
            if ((!inside && !isSum) || trimmed.Length == 0 || trimmed.StartsWith("at System.", StringComparison.Ordinal) || trimmed.StartsWith("at InvokeStub", StringComparison.Ordinal) || ++count > MostLines) continue;
            text.AppendLine(trimmed.Length > LongestLine ? trimmed[..LongestLine] : trimmed);
        }
        return text.ToString().TrimEnd();
    }

    private static string Clean(string line, string folder)
    {
        line = line.Trim();
        if (line.EndsWith(']') && line.LastIndexOf(" [", StringComparison.Ordinal) is > 0 and var project) line = line[..project];
        line = line.Replace(folder + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase);
        // The folders of the file, not a "\n" in the text of the error.
        var end = line.IndexOf('(');
        return end < 0 ? line : line[..end].Replace('\\', '/') + (line.Length - end > LongestLine ? line[end..(end + LongestLine)] : line[end..]);
    }

    /// <summary>"Standings|Relative" as the test tool wants it. Everything that is no name is left out: this goes into a command line.</summary>
    public static string Filter(string names) => string.Join('|', names.Split('|')
        .Select(static name => string.Concat(name.Where(static letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '.')))
        .Where(static name => name.Length > 0).Select(static name => $"FullyQualifiedName~{name}"));
}
