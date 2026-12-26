using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

public enum ReturnKind : byte
{
    /// <summary>Not there now.</summary>
    New,
    /// <summary>There, with something else in it.</summary>
    Other,
    Same,
    /// <summary>The game is not installed, or the backup wants to write where this program has nothing to look for.</summary>
    NoPlace,
}

/// <param name="Target">Where it goes on this PC. Empty without a place.</param>
/// <param name="Owner">The program to which it belongs, null without a place: logins of several lie in one package.</param>
public readonly record struct ReturnFile(BackupLine Line, string Target, ReturnKind Kind, BackupProgram? Owner = null);

/// <summary>What would happen if a package were brought back. Nothing has happened yet.</summary>
public sealed record ReturnPlan(BackupNote Note, BackupProgram Program, IReadOnlyList<ReturnFile> Files)
{
    public int Count(ReturnKind kind) => Files.Count(file => file.Kind == kind);

    /// <summary>Those that would be written.</summary>
    public IEnumerable<ReturnFile> Changing => Files.Where(static file => file.Kind is ReturnKind.New or ReturnKind.Other);
}

/// <summary>What has become of a way back.</summary>
/// <param name="Failed">So many files could not be put back.</param>
/// <param name="Changed">So many the driver had changed since. His are kept.</param>
/// <param name="Loose">So many of before stand in no line, because the list is damaged. They are kept too, but nobody knows any more where they belong.</param>
public readonly record struct UndoResult(int Failed, int Changed, int Loose);

/// <summary>One file that was written or put aside.</summary>
/// <param name="Owner">Id of the program to which it belongs.</param>
/// <param name="Before">What its old version is called here. Empty = it was not there.</param>
/// <param name="Sha">Of what has come out of the backup. Another one now, and the driver has worked on it since. Empty = nothing has come.</param>
/// <param name="IsFixed">It was write-protected.</param>
public sealed record UndoLine(string Owner, string Before, string Target, string Sha, bool IsFixed);

/// <summary>
/// Puts files of a backup back where they belong on this PC. What was there before is kept, so that it can be taken back. A backup lies where others may get at it: it decides nothing about places. Only files that our
/// list names for this program are written, and only into the folders it names. A folder that the driver had added himself goes where he says now.
/// </summary>
public static class BackupReturn
{
    /// <summary>One line for each file, see <see cref="UndoLine"/>.</summary>
    private const string Undoing = "undo.txt";
    private const string Scripts = "scripts";
    /// <summary>Not in the name of a file, for Windows. A backup that has one was changed by somebody.</summary>
    private static readonly SearchValues<char> Strange = SearchValues.Create([.. ":\\*?\"<>|", .. Enumerable.Range(0, 32).Select(static code => (char)code)]);
    private static readonly string[] Databases = [".db", ".db3", ".sqlite", ".sqlite3"];

    public static ReturnPlan Plan(BackupNote note, BackupProgram program, IBackupPlaces places) => Plan(note, program, [program], places);

    /// <param name="owners">Every program that a file may belong to.</param>
    /// <param name="isLocked">It was locked with his code. Only then files that hold logins are taken out of it.</param>
    public static ReturnPlan Plan(BackupNote note, BackupProgram program, IReadOnlyList<BackupProgram> owners, IBackupPlaces places, bool isLocked = false)
    {
        var (files, taken) = (new List<ReturnFile>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        // This app has two folders on a PC where several share their settings. What they shared is what counted, so it comes first, and every place is taken once.
        foreach (var line in note.Files.OrderBy(static line => line.At == "{data}" ? 0 : 1))
        {
            var (target, owner) = owners.Select(owner => (Target: TargetOf(line, owner, places, isLocked), Owner: owner)).FirstOrDefault(static found => found.Target is not null);
            if (target is null) files.Add(new ReturnFile(line, "", ReturnKind.NoPlace));
            else if (taken.Add(target)) files.Add(new ReturnFile(line, target, Compare(line, target), owner));
        }
        // The newest changes of a database can lie in a journal beside it: then it is another one, although its own file is the same.
        for (var i = 0; i < files.Count; i++)
            if (files[i].Kind == ReturnKind.Same && JournalsLeft(files[i].Target, taken).Any()) files[i] = files[i] with { Kind = ReturnKind.Other };
        return new ReturnPlan(note, program, files);
    }

    private static ReturnKind Compare(BackupLine line, string target)
    {
        try
        {
            var file = new FileInfo(target);
            return !file.Exists ? ReturnKind.New : file.Length == line.Size && BackupPackage.ShaOf(target) == line.Sha ? ReturnKind.Same : ReturnKind.Other;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return ReturnKind.Other;
        }
    }

    /// <summary>Journals that a program has left beside its database, and of which the backup knows nothing. Beside another database they would hide what comes back, or break it.</summary>
    private static IEnumerable<string> JournalsLeft(string target, HashSet<string> known) =>
        Databases.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase) ? BackupScan.Journals.Select(end => target + end).Where(journal => !known.Contains(journal) && File.Exists(journal)) : [];

    /// <summary>Null when this program has no such file, or no such folder on this PC.</summary>
    private static string? TargetOf(BackupLine line, BackupProgram program, IBackupPlaces places, bool isLocked)
    {
        string[] parts = line.Path.Split('/');
        if (parts.Any(static part => part.Length == 0 || part[^1] is '.' or ' ' || part.AsSpan().ContainsAny(Strange))) return null;
        var folder = program.Folders.Concat(program.More.Select(static more => new BackupFolder { At = more.At, Take = more.Take })).FirstOrDefault(folder => folder.At == line.At && Takes(folder, parts)
            && !folder.Leave.Any(leave => new PathPattern(leave).Leaves(parts, isFolder: false)));
        if (folder is null || (!isLocked && folder.Logins.Any(login => new PathPattern(login).Takes(parts)))) return null;
        var isOurs = program.Id == BackupDesk.OwnId;
        // Each of his scripts has a folder of its own. Whatever a changed backup lays beside one would run with it.
        if (isOurs && parts[0].Equals(Scripts, StringComparison.OrdinalIgnoreCase) && !(parts is [_, "scripts.json"] || (parts is [_, var home, var file] && home == file))) return null;
        // Where several share their settings the app reads them there, also when nobody was there to share them on the other PC.
        var at = isOurs && program.Folders.Any(shared => shared.At == "{data}" && Takes(shared, parts)) ? "{data}" : line.At;
        if ((program.Root.Length > 0 ? program.Root : BackupList.Resolve(places, at)) is not { } root) return null;
        // The folder of a game is there when the game is. Of all others ours can be the first file.
        if (at.StartsWith("{steam", StringComparison.Ordinal) && !Directory.Exists(root)) return null;
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var target = Path.GetFullPath(Path.Combine([root, .. parts]));
        if (!BackupList.IsWithin(target, root)) return null;
        // Whoever chooses a folder of Windows himself wants that. Whoever chooses a whole drive has not thought of what lies there.
        var isChosen = IsOfWindows(root) && Path.GetPathRoot(root) != root;
        return program.IsOwn && ((IsOfWindows(target) && !isChosen) || IsInOurs(target, places)) ? null : target;
    }

    private static bool Takes(BackupFolder folder, string[] parts) => folder.Take.Count == 0 || folder.Take.Any(take => new PathPattern(take).Takes(parts));

    private static bool IsInOurs(string target, IBackupPlaces places) => places.Of("own") is { } own && BackupList.IsWithin(target, own) || places.Of("data") is { } data && BackupList.IsWithin(target, data);

    /// <summary>From there Windows starts things, or programs lie there. A file of a backup does not get there on a way that the backup names.</summary>
    public static bool IsOfWindows(string folder)
    {
        string[] theirs = ["/windows", "/program files", "/program files (x86)", "/programdata/microsoft", "/appdata/roaming/microsoft", "/appdata/local/microsoft", "/appdata/local/programs", "/start menu", "/startup"];
        var plain = "/" + folder.Replace('\\', '/').Trim('/').ToLowerInvariant() + "/";
        // Without its drive.
        if (plain.IndexOf(':', StringComparison.Ordinal) is > 0 and var drive) plain = plain[(drive + 1)..];
        // What stands in there runs with every start of PowerShell.
        if (plain.EndsWith("profile.ps1/", StringComparison.Ordinal) && (plain.Contains("/windowspowershell/", StringComparison.Ordinal) || plain.Contains("/powershell/", StringComparison.Ordinal))) return true;
        return plain is "/" or "//" || theirs.Any(one => plain.StartsWith(one + "/", StringComparison.Ordinal) || (one.Count(static letter => letter == '/') > 1 || one is "/start menu" or "/startup") && plain.Contains(one + "/", StringComparison.Ordinal));
    }

    /// <param name="keep">A folder of its own, for what was there before. There can be something of the same return in it already.</param>
    /// <param name="stop">Between two files. What is done by then can be undone.</param>
    /// <returns>Files that could not be written, with the reason.</returns>
    public static IReadOnlyList<string> Apply(ReturnPlan plan, ZipArchive zip, string keep, CancellationToken stop)
    {
        var files = plan.Changing.ToList();
        if (files.Count == 0) return [];
        List<string> failed = [];
        Directory.CreateDirectory(keep);
        var known = plan.Files.Where(static file => file.Target.Length > 0).Select(static file => file.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var count = Directory.GetFiles(keep).Length;
        using var undo = new StreamWriter(Path.Combine(keep, Undoing), append: true) { AutoFlush = true };
        foreach (var file in files)
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                foreach (var journal in JournalsLeft(file.Target, known).ToList())
                {
                    Note(file, journal, "");
                    SafeFile.Patiently(() => File.Delete(journal));
                }
                Note(file, file.Target, file.Line.Sha);
                BackupPackage.Take(zip, file.Line, file.Target);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Error("bringing a file back", error);
                failed.Add($"{file.Line.Path}: {(error is InvalidDataException ? "damaged in the backup" : "another program holds it, or Windows does not allow it")}");
            }
        }
        return failed;

        // First written down, then done: whatever happens now, there is a way back.
        void Note(ReturnFile file, string target, string sha)
        {
            var (before, isFixed) = ("", false);
            if (File.Exists(target))
            {
                before = $"{count++:D5}{Path.GetExtension(target)}";
                File.Copy(target, Path.Combine(keep, before));
                isFixed = Free(Path.Combine(keep, before));
            }
            undo.WriteLine(JsonSerializer.Serialize(new UndoLine(file.Owner?.Id ?? "", before, target, sha, isFixed), UndoJson.Default.UndoLine));
        }
    }

    /// <summary>What is written down in such a folder, the last thing first: a way back begins at its end.</summary>
    private static List<UndoLine> LinesOf(string keep)
    {
        var list = Path.Combine(keep, Undoing);
        return File.Exists(list) ? [.. File.ReadAllLines(list).Reverse().Select(LineOf).OfType<UndoLine>()] : [];
    }

    private static UndoLine? LineOf(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, UndoJson.Default.UndoLine);
        }
        catch (JsonException)
        {
            // The PC went off in the middle of it. Then the file itself was not touched yet.
            return null;
        }
    }

    /// <summary>Ids of the programs whose files were brought back into such a folder.</summary>
    public static IReadOnlyList<string> OwnersIn(string keep) => [.. LinesOf(keep).Select(static line => line.Owner).Distinct()];

    /// <summary>Everything as it was before <see cref="Apply"/>. Files that were not there go away again. Nothing gets lost: what the driver has changed since is kept.</summary>
    /// <param name="aside">For that. In it every file has the way to its place before its name.</param>
    public static UndoResult Undo(string keep, string aside)
    {
        var (failed, changed, loose, lines) = (0, 0, 0, LinesOf(keep));
        var targets = lines.Select(static line => line.Target).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            try
            {
                var before = line.Before.Length > 0 ? Path.Combine(keep, line.Before) : "";
                // What its program has written since belongs to the database that goes now.
                foreach (var journal in JournalsLeft(line.Target, targets).ToList())
                {
                    PutAside(journal);
                    SafeFile.Patiently(() => File.Delete(journal));
                }
                if (File.Exists(line.Target))
                {
                    var now = BackupPackage.ShaOf(line.Target);
                    // Back already, in a first try that did not get to its end.
                    if (before.Length > 0 && now == BackupPackage.ShaOf(before)) continue;
                    if (now != line.Sha) PutAside(line.Target);
                    Free(line.Target);
                }
                // The game may be gone meanwhile, with its folder.
                if (before.Length == 0)
                {
                    if (File.Exists(line.Target)) SafeFile.Patiently(() => File.Delete(line.Target));
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(line.Target)!);
                    SafeFile.Patiently(() => File.Copy(before, line.Target, overwrite: true));
                    if (line.IsFixed) File.SetAttributes(line.Target, File.GetAttributes(line.Target) | FileAttributes.ReadOnly);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("taking a file back", error);
                failed++;
            }
        }
        if (failed > 0 || !Directory.Exists(keep)) return new UndoResult(failed, changed, loose);
        foreach (var file in Directory.GetFiles(keep).Where(file => Path.GetFileName(file) is var name && name != Undoing && !lines.Exists(line => line.Before == name)))
        {
            Directory.CreateDirectory(aside);
            File.Move(file, Path.Combine(aside, Path.GetFileName(file)), overwrite: true);
            loose++;
        }
        Directory.Delete(keep, recursive: true);
        return new UndoResult(failed, changed, loose);

        void PutAside(string file)
        {
            var other = Path.Combine(aside, file.Replace(":", "", StringComparison.Ordinal).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(other)!);
            File.Copy(file, other, overwrite: true);
            Free(other);
            changed++;
        }
    }

    /// <summary>Some drivers protect their settings against the game: then Windows lets nobody write, move or delete the file.</summary>
    /// <returns>It was protected.</returns>
    internal static bool Free(string file)
    {
        var attributes = File.GetAttributes(file);
        if ((attributes & FileAttributes.ReadOnly) == 0) return false;
        File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        return true;
    }
}

/// <summary>Each of them in one line.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.KebabCaseLower)]
[JsonSerializable(typeof(UndoLine))]
internal sealed partial class UndoJson : JsonSerializerContext;
