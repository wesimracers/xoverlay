using System.Text;

namespace Wsr.Engineer.Workshop;

/// <summary>What an AI asked for cannot be done. It reads the message and tries something else.</summary>
public sealed class WorkshopException(string message) : Exception(message);

/// <param name="Added">Lines that are new, <paramref name="Removed"/> those that are gone.</param>
public readonly record struct ChangedFile(string File, int Added, int Removed);

/// <summary>
/// The source of the app on this PC, as an AI sees it and changes it for the driver. It cannot leave this folder. What says how the program is built
/// can only be read, because that would run as a command on this PC before anybody has looked at it. Every change can be taken back.
/// </summary>
public sealed class SourceFolder(string folder)
{
    /// <summary>Lines of one look, hits of one search, letters of one line in it, and files of one list.</summary>
    private const int MostLines = 400, MostHits = 80, LongestLine = 240, MostFiles = 200;
    private const string News = "new.txt";
    private static readonly string[] Readable = [".cs", ".md", ".txt", ".json", ".csproj", ".props", ".slnx"], Changeable = [".cs", ".md", ".txt", ".json"], Ours = ["src/", "tests/", "docs/"];

    /// <summary>What a change may do that the driver should know before it runs: words in new lines, and what they mean to him.</summary>
    private static readonly (string[] Words, string Means)[] Powers =
    [
        (["Process.Start", "ProcessStartInfo", "ShellExecute"], "starts other programs"),
        (["IWeb", "WebCall", "HttpClient", "Socket", "http://", "https://"], "talks to the internet"),
        (["File.Delete", "Directory.Delete", "File.Move", "overwrite: true"], "deletes or replaces files"),
        (["SecretStore", "ICredentials", "secrets."], "reads your logins"),
        (["KeySender", "SendInput", "keybd_event", "mouse_event"], "presses keys"),
        (["LibraryImport", "DllImport", "Registry", "Assembly.Load"], "calls Windows directly"),
    ];

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    /// <summary>The files of this order as they were before it, null = there was none.</summary>
    private readonly SortedDictionary<string, string?> _before = new(StringComparer.Ordinal);

    public string Folder => _root;

    /// <summary>What this order has changed so far.</summary>
    public IReadOnlyList<ChangedFile> Changed => [.. _before.Select(entry => Count(entry.Key, entry.Value ?? "", TextOf(entry.Key) ?? "")).Where(static file => file.Added + file.Removed > 0)];

    // ---- what an AI can do ----

    /// <summary>Files whose path holds one of the parts, "Standings|Relative".</summary>
    public string List(string part)
    {
        var parts = PartsOf(part);
        var found = All().Where(file => parts.Length == 0 || parts.Any(wanted => file.Contains(wanted, StringComparison.OrdinalIgnoreCase))).ToList();
        if (found.Count == 0) return "No file has that in its path.";
        var text = string.Join('\n', found.Take(MostFiles));
        return found.Count > MostFiles ? $"{text}\n({found.Count - MostFiles} more, ask for less)" : text;
    }

    /// <summary>Lines that hold one of the texts, upper and lower case alike.</summary>
    /// <param name="files">Only in files whose path holds one of these parts.</param>
    public string Find(string text, string files = "")
    {
        var (wanted, parts) = (PartsOf(text), PartsOf(files));
        if (wanted.Length == 0) throw new WorkshopException("Say what to look for.");
        var (hits, all) = (new StringBuilder(), 0);
        foreach (var file in All())
        {
            if (parts.Length > 0 && !parts.Any(part => file.Contains(part, StringComparison.OrdinalIgnoreCase))) continue;
            var number = 0;
            foreach (var line in File.ReadLines(PlaceOf(file)))
            {
                number++;
                if (!wanted.Any(word => line.Contains(word, StringComparison.OrdinalIgnoreCase)) || ++all > MostHits) continue;
                hits.Append(file).Append(':').Append(number).Append(": ").AppendLine(Short(line.Trim()));
            }
        }
        return all == 0 ? "Nothing found." : all > MostHits ? $"{hits}({all - MostHits} more, look for something rarer)" : hits.ToString();
    }

    /// <summary>A file with the numbers of its lines.</summary>
    /// <param name="from">The first line, from 1.</param>
    public string Read(string file, int from = 1, int lines = MostLines)
    {
        var all = (TextOf(Name(file)) ?? throw new WorkshopException($"There is no file {file}.")).Split('\n');
        from = Math.Clamp(from, 1, all.Length);
        var to = Math.Min(all.Length, from - 1 + Math.Clamp(lines, 1, MostLines));
        var text = new StringBuilder();
        for (var i = from - 1; i < to; i++) text.Append(i + 1).Append('\t').AppendLine(all[i].TrimEnd('\r'));
        return to < all.Length ? $"{text}(line {to} of {all.Length})" : text.ToString();
    }

    /// <summary>Puts one text in the place of another one, which must stand in the file exactly once. With an empty old text it makes a new file.</summary>
    public string Change(string file, string old, string fresh)
    {
        file = Name(file);
        if (!Ours.Any(ours => file.StartsWith(ours, StringComparison.Ordinal)) || !Changeable.Contains(Path.GetExtension(file)))
            throw new WorkshopException($"{file} can only be read. Files to change are {string.Join(", ", Changeable)} in {string.Join(", ", Ours)}.");
        var text = TextOf(file);
        if (text is null && old.Length > 0) throw new WorkshopException($"There is no file {file}.");
        if (text is not null && old.Length == 0) throw new WorkshopException($"{file} exists already. Say which text in it is to be replaced.");
        if (text?.Contains("\r\n", StringComparison.Ordinal) == true) (old, fresh) = (Windows(old), Windows(fresh));
        var next = fresh;
        if (text is not null)
        {
            var at = text.IndexOf(old, StringComparison.Ordinal);
            if (at < 0) throw new WorkshopException("The old text does not stand in the file like that. Read the place again and copy it exactly, without the line numbers.");
            if (text.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0) throw new WorkshopException("The old text stands there more than once. Take some lines around it too.");
            next = string.Concat(text.AsSpan(0, at), fresh, text.AsSpan(at + old.Length));
        }
        _before.TryAdd(file, text);
        Directory.CreateDirectory(Path.GetDirectoryName(PlaceOf(file))!);
        File.WriteAllText(PlaceOf(file), next);
        return "Changed.";

        static string Windows(string text) => text.ReplaceLineEndings("\r\n");
    }

    // ---- what becomes of it ----

    /// <summary>The changes as a text that people and "git apply" can read.</summary>
    public string Difference()
    {
        var text = new StringBuilder();
        foreach (var (file, before) in _before)
        {
            var (old, now) = (LinesOf(before ?? ""), LinesOf(TextOf(file) ?? ""));
            var (head, tail) = Same(old, now);
            if (head + tail == old.Length && old.Length == now.Length) continue;
            const int around = 3;
            var (from, end) = (Math.Max(0, head - around), Math.Min(tail, around));
            var (oldCount, newCount) = (old.Length - tail + end - from, now.Length - tail + end - from);
            text.Append("--- ").AppendLine(before is null ? "/dev/null" : "a/" + file).Append("+++ b/").AppendLine(file);
            text.AppendLine($"@@ -{(oldCount == 0 ? 0 : from + 1)},{oldCount} +{(newCount == 0 ? 0 : from + 1)},{newCount} @@");
            for (var i = from; i < head; i++) text.Append(' ').AppendLine(old[i]);
            for (var i = head; i < old.Length - tail; i++) text.Append('-').AppendLine(old[i]);
            for (var i = head; i < now.Length - tail; i++) text.Append('+').AppendLine(now[i]);
            for (var i = old.Length - tail; i < old.Length - tail + end; i++) text.Append(' ').AppendLine(old[i]);
        }
        return text.ToString().ReplaceLineEndings("\n");
    }

    /// <summary>What the new lines can do that the app did not do in this place before, in words for the driver. Empty = nothing of the kind.</summary>
    public IReadOnlyList<string> NewPowers()
    {
        var added = new List<string>();
        foreach (var (file, before) in _before)
        {
            if (!file.StartsWith("src/", StringComparison.Ordinal)) continue;
            var known = LinesOf(before ?? "").Select(static line => line.Trim()).ToHashSet(StringComparer.Ordinal);
            added.AddRange(LinesOf(TextOf(file) ?? "").Select(static line => line.Trim()).Where(line => !known.Contains(line) && !line.StartsWith("//", StringComparison.Ordinal)));
        }
        return [.. Powers.Where(power => added.Exists(line => power.Words.Any(word => line.Contains(word, StringComparison.Ordinal)))).Select(static power => power.Means)];
    }

    /// <summary>Everything is as it was before this order.</summary>
    public void TakeBack()
    {
        foreach (var (file, before) in _before) Put(file, before);
        _before.Clear();
    }

    /// <summary>The order is done: its changes belong to the source now. What was there before goes into a folder, for the day on which he wants it back.</summary>
    public void Keep(string aside)
    {
        foreach (var (file, before) in _before)
        {
            if (before is null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(aside, file))!);
            File.WriteAllText(Path.Combine(aside, file), before);
        }
        Directory.CreateDirectory(aside);
        File.WriteAllLines(Path.Combine(aside, News), _before.Where(static entry => entry.Value is null).Select(static entry => entry.Key));
        _before.Clear();
    }

    /// <summary>Brings back what <see cref="Keep"/> has put aside.</summary>
    public void Restore(string aside)
    {
        foreach (var place in Directory.EnumerateFiles(aside, "*", SearchOption.AllDirectories))
        {
            var file = Path.GetRelativePath(aside, place).Replace('\\', '/');
            if (file != News) Put(Name(file), File.ReadAllText(place));
        }
        foreach (var file in File.ReadLines(Path.Combine(aside, News))) Put(Name(file), null);
    }

    // ---- places ----

    private void Put(string file, string? text)
    {
        if (text is null) File.Delete(PlaceOf(file));
        else File.WriteAllText(PlaceOf(file), text);
    }

    private IEnumerable<string> All() => Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
        .Where(static place => Readable.Contains(Path.GetExtension(place)))
        .Select(place => Path.GetRelativePath(_root, place).Replace('\\', '/'))
        .Where(static file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal) && !file.StartsWith('.'))
        .Order(StringComparer.Ordinal);

    /// <summary>The path as we write it. An AI may write it in many ways, but none leads out of the folder.</summary>
    private string Name(string file)
    {
        file = file.Trim().Replace('\\', '/');
        while (file.StartsWith("./", StringComparison.Ordinal)) file = file[2..];
        if (file.Length == 0 || file.StartsWith('/') || file.Contains(':') || file.Split('/').Any(static part => part is ".." or "." or "") || !Readable.Contains(Path.GetExtension(file)))
            throw new WorkshopException($"\"{Short(file)}\" is no file of the source. Say it like src/Wsr.Core/Overlays/RelativeOverlay.cs.");
        return Path.GetRelativePath(_root, Path.GetFullPath(PlaceOf(file))).Replace('\\', '/');
    }

    private string PlaceOf(string file) => Path.Combine(_root, file);

    private string? TextOf(string file) => File.Exists(PlaceOf(file)) ? File.ReadAllText(PlaceOf(file)) : null;

    private static string[] PartsOf(string text) => text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string Short(string text) => text.Length <= LongestLine ? text : text[..LongestLine] + "…";

    private static string[] LinesOf(string text) => text.Length == 0 ? [] : text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n');

    private static ChangedFile Count(string file, string before, string now)
    {
        var (old, fresh) = (LinesOf(before), LinesOf(now));
        var (head, tail) = Same(old, fresh);
        return new(file, fresh.Length - head - tail, old.Length - head - tail);
    }

    /// <summary>Lines that both begin with, and end with.</summary>
    private static (int Head, int Tail) Same(string[] old, string[] now)
    {
        var most = Math.Min(old.Length, now.Length);
        var (head, tail) = (0, 0);
        while (head < most && old[head] == now[head]) head++;
        while (tail < most - head && old[^(tail + 1)] == now[^(tail + 1)]) tail++;
        return (head, tail);
    }
}
