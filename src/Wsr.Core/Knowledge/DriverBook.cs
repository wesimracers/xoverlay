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
    /// <summary>In front of a line that came with a backup. Until he has said yes it is a remark, and no AI gets it.</summary>
    private const string FromBackup = "# From your backup: ";
    private static readonly string[] Explained =
    [
        "# What your engineer shall know in every talk. One thing on each line, in any language.",
        "# Lines that begin with # are only for you. The others go to the AI that you have chosen, with every question.",
        "# For example: I brake with the left foot. Or: I like a calm rear. Or: Never tell me about the cars behind me.",
    ];
    private readonly Lock _use = new();
    // private (DateTime Written, long Length, string[] Lines, string Problem) _known = (default, 0, [], "");  // 261226-140050 CLA
    private (DateTime Written, long Length, string[] Lines, string Problem, string[] Waiting) _known = (default, 0, [], "", []);  // 261226-140050 CLA

    /// <summary>What he wants, one thing after the other.</summary>
    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_use) return Look().Lines;
        }
    }

    /// <summary>What came with a backup. A backup lies where others may get at it, and what stands here goes into every talk, so it waits for his yes.</summary>
    public IReadOnlyList<string> Waiting
    {
        get
        {
            lock (_use) return Look().Waiting;
        }
    }

    /// <summary>The file has come out of a backup: whatever is new in it waits from now on.</summary>
    /// <param name="known">What stood in it on this PC.</param>
    public void AskAgain(IReadOnlyList<string> known) => Change(line => IsRemark(line) || Clean(line) is not { Length: > 0 } words || known.Any(one => IsSame(one, words)) ? line : FromBackup + words);

    /// <summary>He has read what waits.</summary>
    /// <param name="isWanted">False = none of it.</param>
    /// <returns>Why it was not done, for the driver. Empty = it was.</returns>
    public string Answer(bool isWanted)
    {
        try
        {
            Change(line => !line.StartsWith(FromBackup, StringComparison.Ordinal) ? line : isWanted ? line[FromBackup.Length..] : null);
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return NotWritten(error);
        }
    }

    private static string NotWritten(Exception error)
    {
        Log.Error("writing the notes for the engineer", error);
        return $"{FileName} cannot be written right now. Close it in other programs and try again.";
    }

    /// <param name="change">Null = the line goes.</param>
    private void Change(Func<string, string?> change)
    {
        lock (_use)
        {
            if (file.Length == 0 || !File.Exists(file)) return;
            var lines = File.ReadAllLines(file);
            string[] now = [.. lines.Select(change).OfType<string>()];
            if (now.SequenceEqual(lines)) return;
            SafeFile.Write(file, Encoding.UTF8.GetBytes(string.Join(Environment.NewLine, now) + Environment.NewLine), keepOld: false);
            _known = default;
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
                // Log.Error("writing the notes for the engineer", error);  // 261226-140050 CLA
                // removed  261226-140050 CLA
                // return $"{FileName} cannot be written right now. Close it in other programs and try again.";  // 261226-140050 CLA
                // removed  261226-140050 CLA
                return NotWritten(error);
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

    // private (DateTime Written, long Length, string[] Lines, string Problem) Look()  // 261226-140050 CLA
    private (DateTime Written, long Length, string[] Lines, string Problem, string[] Waiting) Look()  // 261226-140050 CLA
    {
        // if (file.Length == 0) return (default, 0, [], "");  // 261226-140050 CLA
        if (file.Length == 0) return (default, 0, [], "", []);  // 261226-140050 CLA
        try
        {
            var now = new FileInfo(file);
            // if (!now.Exists) return _known = (default, 0, [], "");  // 261226-140050 CLA
            if (!now.Exists) return _known = (default, 0, [], "", []);  // 261226-140050 CLA
            if (_known.Lines is not null && (now.LastWriteTimeUtc, now.Length) == (_known.Written, _known.Length)) return _known;
            // if (now.Length > LargestFile) return _known = (now.LastWriteTimeUtc, now.Length, [], $"{FileName} is larger than 100 KB, so nothing of it reaches him.");  // 261226-140050 CLA
            if (now.Length > LargestFile) return _known = (now.LastWriteTimeUtc, now.Length, [], $"{FileName} is larger than 100 KB, so nothing of it reaches him.", []);  // 261226-140050 CLA
            var all = File.ReadAllLines(file);
            // string[] lines = [.. File.ReadAllLines(file).Where(static line => !IsRemark(line)).Select(Clean).Where(static line => line.Length > 0).Select(static line => line.Length > LongestLine ? line[..LongestLine] : line)];  // 261226-140050 CLA
            string[] lines = [.. all.Where(static line => !IsRemark(line)).Select(Clean).Where(static line => line.Length > 0).Select(static line => line.Length > LongestLine ? line[..LongestLine] : line)];  // 261226-140050 CLA
            string[] waiting = [.. all.Where(static line => line.StartsWith(FromBackup, StringComparison.Ordinal)).Select(static line => line[FromBackup.Length..])];
            // return _known = (now.LastWriteTimeUtc, now.Length, lines.Length > MostLines ? lines[..MostLines] : lines, lines.Length > MostLines ? $"Only the first {MostLines} lines of {FileName} reach him." : "");  // 261226-140050 CLA
            return _known = (now.LastWriteTimeUtc, now.Length, lines.Length > MostLines ? lines[..MostLines] : lines, lines.Length > MostLines ? $"Only the first {MostLines} lines of {FileName} reach him." : "", waiting);  // 261226-140050 CLA
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // His editor may be writing it at this moment. What was known a moment ago still counts.
            Log.Error("reading the notes for the engineer", error);
            // return _known.Lines is null ? _known = (default, 0, [], "") : _known;  // 261226-140050 CLA
            return _known.Lines is null ? _known = (default, 0, [], "", []) : _known;  // 261226-140050 CLA
        }
    }

    private static bool IsRemark(string line) => line.AsSpan().TrimStart() is [Remark, ..];
    private static bool IsSame(string one, string other) => one.Equals(other, StringComparison.OrdinalIgnoreCase);

    /// <summary>On one line, and never as a remark: that one he would not get to read.</summary>
    private static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimStart(Remark, ' ');
}
