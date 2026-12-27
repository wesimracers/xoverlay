using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>What a copy has done.</summary>
/// <param name="Failed">Files that could not be read or written, as they are called below the folder.</param>
public sealed record FolderCopy(int Files, long Bytes, IReadOnlyList<string> Failed);

/// <summary>
/// Where this Windows user keeps everything that the app writes after its install: settings, keys, races, laps, scripts, logs and
/// what it has fetched. Usually that is the folder that Windows gives every program. He can name another one, and this note says
/// which. The note itself always stays in the usual place, because there the app looks first.
/// Nothing is ever moved or deleted on the way: everything is copied beside the running app, the next start brings what has changed
/// since, checks it and only then uses the new place. What lay in the old place gets a folder of its own there and stays until he
/// deletes it himself.
/// </summary>
public sealed class DataFolder
{
    public const string FileName = "folder.json";
    /// <summary>Lies in a folder that is being filled. With it there the folder may be chosen again although it is not empty.</summary>
    public const string Arriving = "wesimracers is moving in.txt";
    /// <summary>How the folder begins in which the old content waits.</summary>
    public const string BeforeStart = "before the move ";
    /// <summary>The mark of the running app, see the crash watch. It belongs to one start and not to the data.</summary>
    private const string Running = "running", Half = ".arriving";

    /// <summary>Where everything lies. Empty = the usual place.</summary>
    public string Folder = "";
    /// <summary>Where it shall lie. Empty = it stays where it is.</summary>
    public string MovesTo = "";
    /// <summary>Everything has been copied there once, beside the running app. The next start brings what has changed since, and uses it.</summary>
    public bool IsCopied;
    /// <summary>Why the last move did not happen, for the driver.</summary>
    public string Problem = "";
    /// <summary>The folder with what lay in the old place before the last move. Empty when there is none, or he has deleted it.</summary>
    public string Before = "";

    public static DataFolder Load(string usual) => SafeFile.Read(Path.Combine(usual, FileName), static bytes => JsonSerializer.Deserialize(bytes, DataFolderJson.Default.DataFolder)) ?? new DataFolder();

    public void Save(string usual)
    {
        Directory.CreateDirectory(usual);
        SafeFile.Write(Path.Combine(usual, FileName), JsonSerializer.SerializeToUtf8Bytes(this, DataFolderJson.Default.DataFolder));
    }

    /// <summary>Where everything lies now.</summary>
    public string Now(string usual) => Folder is { Length: > 0 } ? Folder : usual;

    // ---- may it go there? ----

    /// <param name="now">Where everything lies.</param>
    /// <param name="taken">Folders that belong to something else: that of the program itself.</param>
    /// <returns>Why this folder cannot take it, for the driver. Empty = it can.</returns>
    public static string Check(string now, string wish, IEnumerable<string> taken)
    {
        if (!Path.IsPathFullyQualified(wish)) return "Choose a folder with its whole path.";
        if (Same(wish, now)) return "Everything lies there already.";
        if (IsWithin(wish, now) || IsWithin(now, wish)) return "Choose a folder that does not lie in the present one, and does not hold it.";
        if (taken.Any(other => Same(wish, other) || IsWithin(wish, other))) return "This folder belongs to the program itself. Choose another one.";
        if (!IsOnThisPc(wish)) return "Choose a folder on a disk that is always in this PC. One in the network or on a stick may not be there at the next start. For a copy elsewhere there is the backup.";
        try
        {
            // One that this app has begun to fill, or has left, may be taken again.
            if (Directory.Exists(wish) && !File.Exists(Path.Combine(wish, Arriving)) && Directory.EnumerateFileSystemEntries(wish).Any(static entry => !IsLeftOver(Path.GetFileName(entry))))
                return "This folder is not empty. Choose an empty one, or make a new one.";
            Directory.CreateDirectory(wish);
            using var test = new FileStream(Path.Combine(wish, $"test-{Environment.ProcessId}"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return "Windows does not let wesimracers write there. Choose another folder.";
        }
    }

    /// <summary>What the app itself leaves in a folder that it has moved out of.</summary>
    private static bool IsLeftOver(string name) => IsNote(name) || name.StartsWith(BeforeStart, StringComparison.OrdinalIgnoreCase);

    /// <summary>The note and the copy that is kept of its last version.</summary>
    private static bool IsNote(string name) => name.StartsWith(FileName, StringComparison.OrdinalIgnoreCase);

    private static bool IsOnThisPc(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).DriveType is DriveType.Fixed or DriveType.Ram;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException)
        {
            // A share in the network has no letter.
            return false;
        }
    }

    private static string Clean(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static StringComparison Letters => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool Same(string one, string other) => Clean(one).Equals(Clean(other), Letters);

    private static bool IsWithin(string folder, string outer) => Clean(folder).StartsWith(Clean(outer) + Path.DirectorySeparatorChar, Letters);

    // ---- copying ----

    /// <summary>Files and bytes that a copy would look at.</summary>
    public static (int Files, long Bytes) Measure(string folder)
    {
        var (files, bytes) = (0, 0L);
        foreach (var file in Files(folder))
        {
            files++;
            try
            {
                bytes += new FileInfo(Path.Combine(folder, file)).Length;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It has gone meanwhile.
            }
        }
        return (files, bytes);
    }

    /// <summary>
    /// Copies what is not there yet, or is another one there. It never deletes, and a file arrives under another name first, so that
    /// nothing half written ever has the name of a real one. Run again, it brings only what has changed.
    /// </summary>
    /// <param name="seen">Bytes that are there now, after every file.</param>
    public static FolderCopy Copy(string from, string to, Action<long>? seen = null, CancellationToken stop = default)
    {
        var (count, bytes, done, failed) = (0, 0L, 0L, new List<string>());
        Directory.CreateDirectory(to);
        foreach (var file in Files(from))
        {
            stop.ThrowIfCancellationRequested();
            var (source, target) = (new FileInfo(Path.Combine(from, file)), new FileInfo(Path.Combine(to, file)));
            try
            {
                if (!source.Exists) continue;
                if (!IsSame(source, target))
                {
                    Directory.CreateDirectory(target.DirectoryName!);
                    var half = target.FullName + Half;
                    // A log is still being written. What is in it so far is enough: the start brings the rest.
                    using (var read = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var write = new FileStream(half, FileMode.Create, FileAccess.Write, FileShare.None))
                        read.CopyTo(write);
                    File.SetLastWriteTimeUtc(half, source.LastWriteTimeUtc);
                    File.Move(half, target.FullName, overwrite: true);
                    count++;
                    bytes += source.Length;
                }
                done += source.Length;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                failed.Add(file);
            }
            seen?.Invoke(done);
        }
        return new FolderCopy(count, bytes, failed);
    }

    private static bool IsSame(FileInfo source, FileInfo target) => target.Exists && target.Length == source.Length && target.LastWriteTimeUtc == source.LastWriteTimeUtc;

    /// <summary>Everything in the folder that belongs to the data, as it is called below it. A link to another folder is not followed: what lies there is not ours.</summary>
    private static IEnumerable<string> Files(string folder)
    {
        var open = new Stack<string>();
        open.Push("");
        while (open.Count > 0)
        {
            var inside = open.Pop();
            string[] files, folders;
            try
            {
                var here = Path.Combine(folder, inside);
                (files, folders) = (Directory.GetFiles(here), Directory.GetDirectories(here));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var file in files)
            {
                var name = Path.GetFileName(file);
                if (inside.Length == 0 && (name is Running or Arriving || IsNote(name) || name.StartsWith("test-", StringComparison.Ordinal))) continue;
                if (!name.EndsWith(Half, StringComparison.Ordinal)) yield return Path.Combine(inside, name);
            }
            foreach (var next in folders)
            {
                var name = Path.GetFileName(next);
                if (inside.Length == 0 && name.StartsWith(BeforeStart, StringComparison.OrdinalIgnoreCase)) continue;
                if (!IsLink(next)) open.Push(Path.Combine(inside, name));
            }
        }
    }

    private static bool IsLink(string folder)
    {
        try
        {
            return (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It has gone meanwhile, and nothing can be read in there anyway.
            return true;
        }
    }

    /// <summary>Every file of the one is in the other, as long as the one.</summary>
    private static bool IsWhole(string from, string to) => Files(from).All(file => new FileInfo(Path.Combine(to, file)) is { Exists: true } copy && copy.Length == new FileInfo(Path.Combine(from, file)).Length);

    // ---- the start ----

    /// <summary>
    /// At the start, before any file is open: when a move is waiting and everything has been copied once, it brings what has changed
    /// since, checks that all of it is there, and takes the new place. Otherwise everything stays as it is.
    /// </summary>
    /// <param name="usual">The place that Windows gives the app.</param>
    /// <returns>The folder to use.</returns>
    public static string Finish(string usual, DateTime now)
    {
        var note = Load(usual);
        var here = note.Now(usual);
        if (note.MovesTo.Length == 0 || !note.IsCopied) return here;
        var to = note.MovesTo;
        try
        {
            if (Copy(here, to).Failed.Count == 0 && IsWhole(here, to))
            {
                File.Delete(Path.Combine(to, Arriving));
                (note.Folder, note.MovesTo, note.IsCopied, note.Problem) = (Same(to, usual) ? "" : to, "", false, "");
                // From here on the new place counts, whatever happens to the old one.
                note.Save(usual);
                note.Before = PutAside(here, now);
                note.Save(usual);
                return to;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("moving the files", error);
        }
        (note.MovesTo, note.IsCopied, note.Problem) = ("", false, "Your files could not all be copied to the new folder, so everything is where it was. Is there room on that disk?");
        try
        {
            note.Save(usual);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("moving the files", error);
        }
        return here;
    }

    /// <summary>What lay here goes into a folder of its own, in the same place. Nobody uses it any more, and nobody has lost it.</summary>
    /// <returns>That folder. Empty when nothing could be put there.</returns>
    private static string PutAside(string folder, DateTime now)
    {
        var aside = Path.Combine(folder, $"{BeforeStart}{now:yyyy-MM-dd HH-mm-ss}");
        var moved = 0;
        try
        {
            Directory.CreateDirectory(aside);
            foreach (var entry in Directory.GetFileSystemEntries(folder))
            {
                if (IsLeftOver(Path.GetFileName(entry))) continue;
                try
                {
                    Directory.Move(entry, Path.Combine(aside, Path.GetFileName(entry)));
                    moved++;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Another program holds it. It stays where it is and harms nobody.
                }
            }
            if (moved == 0) Directory.Delete(aside);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("putting the old files aside", error);
        }
        return moved > 0 ? aside : "";
    }

    /// <summary>His own click: the old content goes for good. Only a folder that this app has made for it. It can take a while.</summary>
    /// <param name="before">See <see cref="Before"/>.</param>
    /// <param name="now">Where everything lies.</param>
    /// <returns>False when Windows did not let all of it go.</returns>
    public static bool DeleteOld(string before, string usual, string now)
    {
        try
        {
            if (before.Length == 0 || !Path.GetFileName(before).StartsWith(BeforeStart, StringComparison.Ordinal)) return true;
            if (Directory.Exists(before)) Directory.Delete(before, recursive: true);
            // The folder that he has left is of no use to anybody when nothing else lies in it.
            if (Path.GetDirectoryName(before) is { } left && !Same(left, usual) && !Same(left, now) && Directory.Exists(left) && !Directory.EnumerateFileSystemEntries(left).Any()) Directory.Delete(left);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("deleting the old files", error);
            return false;
        }
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.KebabCaseLower)]
[JsonSerializable(typeof(DataFolder))]
public sealed partial class DataFolderJson : JsonSerializerContext;
