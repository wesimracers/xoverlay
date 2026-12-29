using System.IO.Compression;
using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;
using Wsr.Core.Util;

namespace Wsr.Engineer.Workshop;

/// <summary>What an AI asked for cannot be done. It reads the message and tries something else.</summary>
public sealed class WorkshopException(string message) : Exception(message);

/// <param name="Added">Lines that are new, <paramref name="Removed"/> those that are gone.</param>
public readonly record struct ChangedFile(string File, int Added, int Removed);

/// <summary>
/// The source of the app on this PC, as an AI sees it and changes it for the driver. It cannot leave this folder. What says how the program is built
/// can only be read, because that would run as a command on this PC before anybody has looked at it, and so can what protects him from a bad change.
/// </summary>
public sealed partial class SourceFolder(string folder)
{
    /// <summary>In the folder of a change.</summary>
    public const string Files = "files", Patch = "change.patch";
    /// <summary>Lines of one look, hits of one search, letters of one line in it, and files of one list.</summary>
    private const int MostLines = 400, MostHits = 80, LongestLine = 240, MostFiles = 200;
    private static readonly string[] Readable = [".cs", ".md", ".txt", ".json", ".csproj", ".props", ".slnx"], Changeable = [".cs", ".md", ".txt", ".json"], Ours = ["src/", "tests/", "docs/"];

    /// <summary>
    /// The way back to the program before, the check that every new program has to pass, the seal of an update, his logins, the questions of Windows, what an AI may do by itself, and
    /// this workshop with its page and its rules. The contract is one of those: whatever one order wrote into it would be a rule for the next.
    /// </summary>
    internal static readonly string[] Closed =
    [
        "docs/ARCHITECTURE.md", "src/Wsr.App/Program.cs", "src/Wsr.App/Tools/SelfCheck.cs", "src/Wsr.Core/Settings/SettingsCheck.cs", "src/Wsr.App/Host/UpdateService.cs", "src/Wsr.Core/Update/", "src/Wsr.Core/Util/SafeFile.cs", "src/Wsr.Core/Settings/SettingsStore.cs", "src/Wsr.App/Windows/SecretStore.cs",
        "src/Wsr.Core/Util/SharedLogins.cs", "src/Wsr.App/Host/EngineerLogins.cs", "src/Wsr.Core/Guard/QuietRules.cs", "src/Wsr.Core/Ui/Hands.cs", "src/Wsr.Engineer/Talk/AppTools.cs", "src/Wsr.App/Host/AppHands.cs", "src/Wsr.Core/Ui/Pages/WorkshopPage.cs", "src/Wsr.Engineer/Workshop/", "src/Wsr.App/Workshop/",
    ];

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
    /// <summary>The files of this change as they were before it, null = there was none.</summary>
    // private readonly SortedDictionary<string, byte[]?> _before = new(StringComparer.Ordinal);  // 261227-120102 CLA
    private readonly SortedDictionary<string, byte[]?> _before = new(StringComparer.OrdinalIgnoreCase);  // 261227-120102 CLA
    /// <summary>What <see cref="Lay"/> has laid out: the pack of GitHub and the folders of changes over it.</summary>
    private string _pack = "";
    private readonly List<string> _changes = [];

    public string Folder => _root;

    /// <summary>In the paths of this PC stands the name of his Windows account, and folders are often called like people. The tools and Windows write such paths into everything.</summary>
    internal string Nameless(string text) => Home().Replace(text.Replace(_root + Path.DirectorySeparatorChar, "", StringComparison.OrdinalIgnoreCase), "~");

    [GeneratedRegex(@"[a-z]:[\\/]+users[\\/]+[^\\/\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Home();

    /// <summary>What has changed so far.</summary>
    public IReadOnlyList<ChangedFile> Changed => [.. _before.Select(entry => Count(entry.Key, Text(entry.Value), TextOf(entry.Key) ?? "")).Where(static file => file.Added + file.Removed > 0)];

    /// <summary>Those among them that an AI may only read.</summary>
    public IReadOnlyList<string> Refused => [.. _before.Keys.Where(static file => Refuses(file).Length > 0)];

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
        if (Refuses(file) is { Length: > 0 } refusal) throw new WorkshopException(refusal);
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
        Write(file, next);
        return "Changed.";

        static string Windows(string text) => text.ReplaceLineEndings("\r\n");
    }

    /// <returns>Why this file can only be read. Empty = it can be changed.</returns>
    private static string Refuses(string file) =>
        !Ours.Any(ours => file.StartsWith(ours, StringComparison.Ordinal)) || !Changeable.Contains(Path.GetExtension(file)) ? $"{file} can only be read. Files to change are {string.Join(", ", Changeable)} in {string.Join(", ", Ours)}."
        : Closed.Any(closed => file.StartsWith(closed, StringComparison.OrdinalIgnoreCase)) ? $"{file} can only be read: updates, the way back, the check of a new program, logins, and what an AI may do are not changed here. Tell the driver when his wish needs that." : "";

    /// <summary>On a full drive the file stays as it was.</summary>
    private void Write(string file, string text)
    {
        var before = BytesOf(file);
        SafeFile.Write(PlaceOf(file), Encoding.UTF8.GetBytes(text), keepOld: false);
        _before.TryAdd(file, before);
    }

    // ---- what others do in it ----

    /// <summary>Somebody has worked in the folder with tools of his own. After this it is known here what he has changed, also a file of a kind that is not read here: the tools may take it for an order.</summary>
    public void Look()
    {
        var laid = Wanted();
        foreach (var file in Everything().Union(laid.Keys).ToList())
            if (laid.GetValueOrDefault(file) is var before && (before is null || BytesOf(file) is not { } now || !now.AsSpan().SequenceEqual(before))) _before.TryAdd(file, before);
    }

    /// <summary>Files are again as they were before this change.</summary>
    /// <param name="which">Null = all of them.</param>
    public void TakeBack(IEnumerable<string>? which = null)
    {
        foreach (var file in which ?? [.. _before.Keys])
        {
            if (_before[file] is { } before) SafeFile.Write(PlaceOf(file), before, keepOld: false);
            else File.Delete(PlaceOf(file));
            _before.Remove(file);
        }
    }

    // ---- what becomes of it ----

    /// <summary>The changes as a text that people and "git apply" can read.</summary>
    public string Difference()
    {
        var text = new StringBuilder();
        foreach (var (file, before) in _before)
        {
            var (old, now) = (LinesOf(Text(before)), LinesOf(TextOf(file) ?? ""));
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

    /// <summary>What the new code could do that the app did not do in this place before, in words for the driver. Empty = nothing of the kind.</summary>
    /// <param name="withTests">Also in the tests: they run as soon as an AI wants it, before he has seen anything.</param>
    public IReadOnlyList<string> NewPowers(bool withTests = false) =>
    [
        .. CodePowers.Of(_before.Where(entry => entry.Key.StartsWith("src/", StringComparison.Ordinal) || withTests).Where(static entry => entry.Key.EndsWith(".cs", StringComparison.Ordinal)).Select(entry => (Text(entry.Value), TextOf(entry.Key) ?? ""))),
        // No AI gets this far with one of them. Whoever writes himself may, and knows it.
        .. Refused is { Count: > 0 } refused ? [$"changes what protects you or builds the program: {string.Join(", ", refused.Select(Path.GetFileName))}"] : Array.Empty<string>(),
    ];

    /// <summary>
    /// The change is done and goes into a folder: every file as it is now, for <see cref="Lay"/>, as it was before, for <see cref="Merge"/>, and the difference for people. A file that is
    /// gone is an empty one there: for the compiler that is the same. What comes after this is another change.
    /// </summary>
    public void Keep(string change)
    {
        foreach (var (file, _, _) in Changed)
        {
            SafeFile.Write(Path.Combine(change, Files, file), BytesOf(file) ?? [], keepOld: false);
            if (_before[file] is { } before) SafeFile.Write(Path.Combine(change, "before", file), before, keepOld: false);
        }
        SafeFile.Write(Path.Combine(change, Patch), Encoding.UTF8.GetBytes(Difference()), keepOld: false);
        _before.Clear();
        _changes.Add(change);
    }

    /// <summary>Lays a change that was made in another version over the source as it is here.</summary>
    /// <param name="change">A folder that <see cref="Keep"/> has made.</param>
    /// <returns>False when it does not fit: then nothing is changed.</returns>
    public bool Merge(string change)
    {
        var merged = new List<(string File, string Text)>();
        foreach (var place in Directory.EnumerateFiles(Path.Combine(change, Files), "*", SearchOption.AllDirectories))
        {
            var file = Path.GetRelativePath(Path.Combine(change, Files), place).Replace('\\', '/');
            var (before, mine, here) = (Path.Combine(change, "before", file), File.ReadAllText(place), TextOf(file));
            // One that he had made is new here as well, or somebody has had the same idea.
            var fits = File.Exists(before) ? here is null ? null : LineMerge.Of(File.ReadAllText(before), mine, here) : here is null || here == mine ? mine : null;
            if (fits is null) return false;
            if (fits != here) merged.Add((file, fits));
        }
        foreach (var (file, text) in merged) Write(file, text);
        return true;
    }

    /// <summary>
    /// Makes the folder what it has to be before an order: the source as GitHub has given it out, and over it the changes that are in the running program, the oldest first.
    /// So it does not matter what has happened to it before: whatever an order has left that broke off in any moment is gone, and nobody has to take anything back.
    /// Only what differs is written, and the tools build only that again.
    /// </summary>
    /// <param name="zip">All of it lies in one folder in there.</param>
    /// <param name="changes">Folders that <see cref="Keep"/> has made.</param>
    /// <param name="asItIs">Somebody is at work in it: nothing is written, and only <see cref="Look"/> learns what there should be.</param>
    public static SourceFolder Lay(string folder, string zip, IReadOnlyList<string> changes, bool asItIs = false)
    {
        var source = new SourceFolder(folder) { _pack = zip };
        source._changes.AddRange(changes);
        if (asItIs) return source;
        var wanted = source.Wanted();
        foreach (var (file, bytes) in wanted)
        {
            var place = Path.GetFullPath(source.PlaceOf(file));
            if (!place.StartsWith(source._root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new WorkshopException($"\"{file}\" does not belong into the source.");
            if (!File.Exists(place) || !File.ReadAllBytes(place).AsSpan().SequenceEqual(bytes)) SafeFile.Write(place, bytes, keepOld: false);
        }
        foreach (var left in source.Everything().Where(file => !wanted.ContainsKey(file)).ToList()) File.Delete(source.PlaceOf(left));
        return source;
    }

    private Dictionary<string, byte[]> Wanted()
    {
        var wanted = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using (var pack = ZipFile.OpenRead(_pack))
            foreach (var entry in pack.Entries.Where(static entry => entry.Name.Length > 0))
            {
                var bytes = new byte[entry.Length];
                using var stream = entry.Open();
                stream.ReadExactly(bytes);
                wanted[entry.FullName[(entry.FullName.IndexOf('/') + 1)..]] = bytes;
            }
        foreach (var files in _changes.Select(static change => Path.Combine(change, Files)))
            foreach (var place in Directory.EnumerateFiles(files, "*", SearchOption.AllDirectories)) wanted[Path.GetRelativePath(files, place).Replace('\\', '/')] = File.ReadAllBytes(place);
        return wanted;
    }

    // ---- places ----

    /// <summary>But for what the tools have built. A link would lead out of the folder, so nobody follows one.</summary>
    private IEnumerable<string> Everything() =>
        new FileSystemEnumerable<string>(_root, (ref FileSystemEntry entry) => Path.GetRelativePath(_root, entry.ToFullPath()).Replace('\\', '/'), new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
        {
            ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory, ShouldRecursePredicate = static (ref FileSystemEntry entry) => !IsBuilt(entry.FileName.ToString()),
        };

    private IEnumerable<string> All() => Everything().Where(static file => Readable.Contains(Path.GetExtension(file)) && !file.StartsWith('.')).Order(StringComparer.Ordinal);

    /// <summary>The tools write there, and they read some of it before they build.</summary>
    public static bool IsBuilt(string file) => file.Split('/').Any(static part => part.Equals("obj", StringComparison.OrdinalIgnoreCase) || part.Equals("bin", StringComparison.OrdinalIgnoreCase));

    /// <summary>The path as we write it. An AI may write it in many ways, but none leads out of the folder.</summary>
    private string Name(string file)
    {
        file = file.Trim().Replace('\\', '/');
        while (file.StartsWith("./", StringComparison.Ordinal)) file = file[2..];
        // Windows takes "Update." and "UPDATE~1" for "Update".
        if (file.IndexOfAny([':', '~']) >= 0 || file.Split('/').Any(static part => part.Length == 0 || part[^1] is '.' or ' ') || !Readable.Contains(Path.GetExtension(file)) || IsBuilt(file) || HasLink(file))
            throw new WorkshopException($"\"{Short(file)}\" is no file of the source. Say it like src/Wsr.Core/Overlays/RelativeOverlay.cs.");
        // return file;  // 261227-120102 CLA
        return AsItIs(file);  // 261227-120102 CLA
    }

    /// <summary>For Windows "src/wsr.core" and "src/Wsr.Core" are one folder: here a file has one name too, the one that it has on the drive. What does not exist yet keeps the name that it was given.</summary>
    private string AsItIs(string file)
    {
        var (place, parts) = (_root, file.Split('/'));
        for (var i = 0; i < parts.Length; i++)
        {
            if (!Directory.Exists(place)) break;
            var there = new DirectoryInfo(place).EnumerateFileSystemInfos().Select(static one => one.Name).Where(name => name.Equals(parts[i], StringComparison.OrdinalIgnoreCase)).ToList();
            if (there.Count > 0 && !there.Contains(parts[i])) parts[i] = there[0];
            place = Path.Combine(place, parts[i]);
        }
        return string.Join('/', parts);
    }

    private bool HasLink(string file)
    {
        for (var place = PlaceOf(file); place.Length > _root.Length; place = Path.GetDirectoryName(place)!)
            if (Path.Exists(place) && File.GetAttributes(place).HasFlag(FileAttributes.ReparsePoint)) return true;
        return false;
    }

    private string PlaceOf(string file) => Path.Combine(_root, file);

    private string? TextOf(string file) => File.Exists(PlaceOf(file)) ? File.ReadAllText(PlaceOf(file)) : null;

    private byte[]? BytesOf(string file) => File.Exists(PlaceOf(file)) ? File.ReadAllBytes(PlaceOf(file)) : null;

    /// <summary>Without the mark that some editors put in front.</summary>
    private static string Text(byte[]? file) => file is null ? "" : new StreamReader(new MemoryStream(file)).ReadToEnd();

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
