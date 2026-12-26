using System.Buffers;
using System.IO.Compression;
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
public readonly record struct ReturnFile(BackupLine Line, string Target, ReturnKind Kind);

/// <summary>What would happen if a package were brought back. Nothing has happened yet.</summary>
public sealed record ReturnPlan(BackupNote Note, BackupProgram Program, IReadOnlyList<ReturnFile> Files)
{
    public int Count(ReturnKind kind) => Files.Count(file => file.Kind == kind);
}

/// <summary>
/// Puts files of a backup back where they belong on this PC. What was there before is kept, so that it can be taken back. A backup lies where others may get at it: it decides nothing about places. Only files that our
/// list names for this program are written, and only into the folders it names.
/// </summary>
public static class BackupReturn
{
    /// <summary>One line for each file: what its old version is called here, and where it belongs. Nothing in front of the tab = it was not there.</summary>
    private const string Undoing = "undo.txt";
    /// <summary>Not in the name of a file, for Windows. A backup that has one was changed by somebody.</summary>
    private static readonly SearchValues<char> Strange = SearchValues.Create(":\\*?\"<>|\0\t\n");

    public static ReturnPlan Plan(BackupNote note, BackupProgram program, IBackupPlaces places) => Plan(note, program, [program], places);

    /// <param name="owners">Every program that a file may belong to: logins of several lie in one package.</param>
    public static ReturnPlan Plan(BackupNote note, BackupProgram program, IReadOnlyList<BackupProgram> owners, IBackupPlaces places)
    {
        var files = note.Files.Select(line => owners.Select(owner => TargetOf(line, owner, places)).FirstOrDefault(static target => target is not null) is not { } target
            ? new ReturnFile(line, "", ReturnKind.NoPlace) : new ReturnFile(line, target, Compare(line, target))).ToList();
        // This app has two folders on a PC where several share their settings, and one everywhere else. Then what they shared is what counted.
        foreach (var shared in files.Where(static file => file.Line.At == "{data}" && file.Target.Length > 0).ToList())
            files.RemoveAll(other => other.Line.At != "{data}" && other.Target.Equals(shared.Target, StringComparison.OrdinalIgnoreCase));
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

    /// <summary>Null when this program has no such file, or no such folder on this PC.</summary>
    private static string? TargetOf(BackupLine line, BackupProgram program, IBackupPlaces places)
    {
        string[] parts = line.Path.Split('/');
        if (parts.Any(static part => part.Length == 0 || part is "." or ".." || part.AsSpan().ContainsAny(Strange))) return null;
        var folder = program.Folders.Concat(program.More.Select(static more => new BackupFolder { At = more.At, Take = more.Take })).FirstOrDefault(folder => folder.At == line.At
            && (folder.Take.Count == 0 || folder.Take.Any(take => new PathPattern(take).Takes(parts))) && !folder.Leave.Any(leave => new PathPattern(leave).Leaves(parts, isFolder: false)));
        if (folder is null || BackupList.Resolve(places, line.At) is not { } root) return null;
        // The folder of a game is there when the game is. Of all others ours can be the first file.
        if (line.At.StartsWith("{steam", StringComparison.Ordinal) && !Directory.Exists(root)) return null;
        var target = Path.GetFullPath(Path.Combine([root, .. parts]));
        return target.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? target : null;
    }

    /// <param name="keep">An empty folder of its own, for what was there before.</param>
    /// <param name="stop">Between two files. What is done by then can be undone.</param>
    /// <returns>Files that could not be written, with the reason.</returns>
    public static IReadOnlyList<string> Apply(ReturnPlan plan, ZipArchive zip, string keep, CancellationToken stop)
    {
        List<string> failed = [];
        Directory.CreateDirectory(keep);
        using var undo = new StreamWriter(Path.Combine(keep, Undoing), append: true) { AutoFlush = true };
        var count = 0;
        foreach (var file in plan.Files.Where(static file => file.Kind is ReturnKind.New or ReturnKind.Other))
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                var before = "";
                if (File.Exists(file.Target))
                {
                    before = $"{count++:D5}{Path.GetExtension(file.Target)}";
                    File.Copy(file.Target, Path.Combine(keep, before));
                }
                // First written down, then done: whatever happens now, there is a way back.
                undo.WriteLine($"{before}\t{file.Target}");
                BackupPackage.Take(zip, file.Line, file.Target);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Log.Error("bringing a file back", error);
                failed.Add($"{file.Line.Path}: {(error is InvalidDataException ? "damaged in the backup" : "another program holds it, or Windows does not allow it")}");
            }
        }
        return failed;
    }

    /// <summary>Everything as it was before <see cref="Apply"/>. Files that were not there go away again.</summary>
    /// <returns>How many files could not be put back.</returns>
    public static int Undo(string keep)
    {
        var (list, failed) = (Path.Combine(keep, Undoing), 0);
        if (!File.Exists(list)) return 0;
        foreach (var line in File.ReadAllLines(list))
        {
            if (line.Split('\t') is not [var before, var target]) continue;
            try
            {
                if (before.Length > 0) SafeFile.Patiently(() => File.Copy(Path.Combine(keep, before), target, overwrite: true));
                else SafeFile.Patiently(() => File.Delete(target));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("taking a file back", error);
                failed++;
            }
        }
        if (failed == 0) Directory.Delete(keep, recursive: true);
        return failed;
    }
}
