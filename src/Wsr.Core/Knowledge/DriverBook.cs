using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Knowledge;

/// <summary>
/// What his engineer shall know in every talk: how he drives, what he likes, what he does not want to hear. One thing on each line of a text file that belongs to this
/// Windows user alone. He writes it on the page Engineer or into the file itself, or says "remember that ...". Any thread.
/// </summary>
/// <param name="file">Empty = there is none, and nothing can be written down.</param>
public sealed class DriverBook(string file = "")
{
    public const string FileName = "my-engineer.txt";
    /// <summary>An AI reads all of it with every question, and nobody keeps to a hundred wishes.</summary>
    public const int MostLines = 40, LongestLine = 300;
    private const int LargestFile = 100_000;
    private const char Remark = '#';
    private static readonly string[] Explained =
    [
        "# What your engineer shall know in every talk. One thing on each line, in any language.",
        "# Lines that begin with # are only for you. The others go to the AI that you have chosen, with every question.",
        "# For example: I brake with the left foot. Or: I like a calm rear. Or: Never tell me about the cars behind me.",
    ];
    private readonly Lock _use = new();
    private (DateTime Written, long Length, string[] Lines, string Problem) _known = (default, 0, [], "");

    /// <summary>What he wants, one thing after the other.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_use) return Look().Lines;
        }
    }

    /// <summary>Why his engineer does not get all of it. Empty when he does.</summary>
    public string Problem
    {
        get
        {
            lock (_use) return Look().Problem;
        }
    }

    /// <summary>One thing more, or another one instead of a line that stands there. Without words that line goes.</summary>
    /// <returns>Why it was not done, for the driver. Empty = it stands there as he wants it.</returns>
    public string Write(string words, string instead = "")
    {
        var (line, old) = (Clean(words), Clean(instead));
        if (file.Length == 0 || (line.Length == 0 && old.Length == 0)) return "There is nothing to write down.";
        if (line.Length > LongestLine) return $"That is too long: {LongestLine} letters at most.";
        lock (_use)
        {
            var known = Look().Lines;
            if (old.Length == 0 && Array.Exists(known, one => IsSame(one, line))) return "";
            if (old.Length == 0 && known.Length >= MostLines) return $"His notes are full: {MostLines} lines are all that he keeps in mind. Take one out on the page Engineer.";
            try
            {
                List<string> all = File.Exists(file) ? [.. File.ReadAllLines(file)] : [.. Explained];
                var at = old.Length == 0 ? all.Count : all.FindIndex(one => IsSame(Clean(one), old) && !IsRemark(one));
                if (at < 0) return "There is no such line in his notes.";
                if (at < all.Count) all.RemoveAt(at);
                if (line.Length > 0) all.Insert(at, line);
                // What he has taken out shall not live on in a second file.
                SafeFile.Write(file, Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, all) + Environment.NewLine), keepOld: false);
                _known = default;
                return "";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("writing the notes for the engineer", error);
                return $"{FileName} cannot be written right now. Close it in other programs and try again.";
            }
        }
    }

    /// <summary>The file for his editor. It is made when there is none.</summary>
    public string Prepare()
    {
        lock (_use)
        {
            if (!File.Exists(file)) SafeFile.Write(file, Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, Explained) + Environment.NewLine));
            return file;
        }
    }

    private (DateTime Written, long Length, string[] Lines, string Problem) Look()
    {
        if (file.Length == 0) return (default, 0, [], "");
        try
        {
            var now = new FileInfo(file);
            if (!now.Exists) return _known = (default, 0, [], "");
            if (_known.Lines is not null && (now.LastWriteTimeUtc, now.Length) == (_known.Written, _known.Length)) return _known;
            if (now.Length > LargestFile) return _known = (now.LastWriteTimeUtc, now.Length, [], $"{FileName} is larger than 100 KB, so nothing of it reaches him.");
            string[] lines = [.. File.ReadAllLines(file).Where(static line => !IsRemark(line)).Select(Clean).Where(static line => line.Length > 0).Select(static line => line.Length > LongestLine ? line[..LongestLine] : line)];
            return _known = (now.LastWriteTimeUtc, now.Length, lines.Length > MostLines ? lines[..MostLines] : lines, lines.Length > MostLines ? $"Only the first {MostLines} lines of {FileName} reach him." : "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // His editor may be writing it at this moment. What was known a moment ago still counts.
            Log.Error("reading the notes for the engineer", error);
            return _known.Lines is null ? _known = (default, 0, [], "") : _known;
        }
    }

    private static bool IsRemark(string line) => line.AsSpan().TrimStart() is [Remark, ..];
    private static bool IsSame(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>On one line, and never as a remark: that one he would not get to read.</summary>
    private static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimStart(Remark, ' ');
}
