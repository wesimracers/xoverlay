using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Scripts;
using Wsr.Core.Shops;
using Wsr.Core.Util;

namespace Wsr.Core.Backup;

/// <summary>A file that goes along.</summary>
/// <param name="At">See <see cref="BackupFolder.At"/>.</param>
/// <param name="Path">Below that folder, with "/" between its parts.</param>
/// <param name="File">Where it lies on this PC.</param>
/// <param name="IsLogin">It holds a login or a key: only locked.</param>
public readonly record struct BackupItem(string At, string Path, string File, long Size, DateTime Written, bool IsLogin);

/// <summary>What a program has on this PC.</summary>
/// <param name="Unread">Folders that Windows does not let us read, and files that lie only in the cloud.</param>
/// <param name="Links">Links that are not followed.</param>
/// <param name="TooMany">Files beyond the most that one program can have.</param>
/// <param name="Print">Another one as soon as a file is new, gone, larger, smaller or written again, or goes along locked and did not before.</param>
public sealed record BackupFound(BackupProgram Program, IReadOnlyList<BackupItem> Files, int Unread, int Links, int TooMany, string Print)
{
    public long Size { get; } = Files.Sum(static file => file.Size);
    /// <summary>Without the journals of databases: those come and go by themselves, with some megabytes, and nothing is lost then.</summary>
    public int Lasting { get; } = Files.Count(static file => !BackupScan.IsJournal(file.Path));
    public long LastingSize { get; } = Files.Where(static file => !BackupScan.IsJournal(file.Path)).Sum(static file => file.Size);
}

/// <summary>Looks through the folders of a program. Of most files it only reads name, size and date. Where a login may stand, <see cref="LoginSense"/> reads texts too, each of them once as long as it stays as it is.</summary>
public static class BackupScan
{
    private const int MostFiles = 60_000, Deepest = 24;
    /// <summary>What SQLite puts beside a database while a program has it open.</summary>
    public static readonly IReadOnlyList<string> Journals = ["-wal", "-shm", "-journal"];

    public static bool IsJournal(string path) => Journals.Any(end => path.EndsWith(end, StringComparison.OrdinalIgnoreCase));

    /// <param name="extras">Ids of what else shall go along, see <see cref="BackupProgram.More"/>.</param>
    public static BackupFound Look(BackupProgram program, IBackupPlaces places, IReadOnlyList<string> never, IReadOnlyCollection<string> extras, CancellationToken stop)
    {
        var (files, seen, unread, links, tooMany) = (new List<BackupItem>(), new HashSet<string>(StringComparer.OrdinalIgnoreCase), 0, 0, 0);
        var always = never.Select(static text => new PathPattern(text)).ToArray();
        foreach (var folder in program.Folders.Concat(program.More.Where(more => extras.Contains(more.Id)).Select(static more => new BackupFolder { At = more.At, Take = more.Take })))
        {
            if (BackupList.Resolve(places, folder.At) is not { } root || !Directory.Exists(root)) continue;
            var take = folder.Take.Select(static text => new PathPattern(text)).ToArray();
            // A single file that he has pointed at goes along whatever it is called, "my-laps.log" too.
            var leave = folder.Leave.Select(static text => new PathPattern(text)).Concat(program.IsOwn && take.Length > 0 ? [] : always).ToArray();
            var logins = folder.Logins.Select(static text => new PathPattern(text)).ToArray();
            bool IsLogin(FileInfo file, string[] below) => Array.Exists(logins, one => one.Takes(below)) || (MayHoldOne(program, below) && LoginSense.IsLogin(file, below, isListed: !program.IsOwn && program.Id != BackupDesk.OwnId));
            Walk(new DirectoryInfo(root), []);

            void Walk(DirectoryInfo here, string[] path)
            {
                stop.ThrowIfCancellationRequested();
                if (path.Length > Deepest)
                {
                    unread++;
                    return;
                }
                FileSystemInfo[] entries;
                try
                {
                    entries = here.GetFileSystemInfos();
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    unread++;
                    return;
                }
                foreach (var entry in entries)
                {
                    string[] below = [.. path, entry.Name];
                    if (entry is DirectoryInfo next)
                    {
                        if (Array.Exists(leave, one => one.Leaves(below, isFolder: true)) || (take.Length > 0 && !Array.Exists(take, one => one.Reaches(below)))) continue;
                        if (FolderShelf.IsOne(next.FullName)) continue;
                        // A link leads to somewhere else, mostly to a large folder on another drive, or in a circle. It is followed only where the list names it.
                        if (IsLink(next) && !Array.Exists(take, one => one.Names(below))) links++;
                        else Walk(next, below);
                    }
                    else if (entry is FileInfo file && (take.Length == 0 || Array.Exists(take, one => one.Takes(below))) && !Array.Exists(leave, one => one.Leaves(below, isFolder: false)) && seen.Add(file.FullName))
                    {
                        if (files.Count >= MostFiles) tooMany++;
                        else if (CloudFile.IsHere(file)) files.Add(new BackupItem(folder.At, string.Join('/', below), file.FullName, file.Length, file.LastWriteTimeUtc, IsLogin(file, below)));
                        else unread++;
                    }
                }
            }
        }
        files.Sort(static (a, b) => string.CompareOrdinal(a.At, b.At) is not 0 and var order ? order : string.CompareOrdinal(a.Path, b.Path));
        return new BackupFound(program, files, unread, links, tooMany, PrintOf(files));
    }

    /// <summary>Our list knows where games keep their logins, and nobody reads thousands of setups. Of this app only what comes from somebody else is looked through.</summary>
    private static bool MayHoldOne(BackupProgram program, string[] below) => program.IsOwn || (program.Id == BackupDesk.OwnId ? below[0] is ScriptBook.Folder or AddOn.Home : program.Group != BackupList.Games);

    /// <summary>The same file can go along on two ways, in a folder of his own that lies in one of a game. When it is a login on one of them, it is one on both.</summary>
    public static BackupFound WithLogins(BackupFound found, IReadOnlySet<string> logins)
    {
        if (!found.Files.Any(file => !file.IsLogin && logins.Contains(file.File))) return found;
        IReadOnlyList<BackupItem> files = [.. found.Files.Select(file => file with { IsLogin = file.IsLogin || logins.Contains(file.File) })];
        return found with { Files = files, Print = PrintOf(files) };
    }

    /// <summary>The folders of OneDrive carry the same mark of Windows as a link, and lead nowhere else: whoever has his documents there has all his games in them.</summary>
    private static bool IsLink(DirectoryInfo folder) => (folder.Attributes & FileAttributes.ReparsePoint) != 0 && folder.LinkTarget is not null;

    public static string PrintOf(IEnumerable<BackupItem> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in files) hash.AppendData(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{file.At}|{file.Path}|{file.Size}|{file.Written.Ticks}|{(file.IsLogin ? 1 : 0)}\n")));
        return Convert.ToHexStringLower(hash.GetHashAndReset())[..32];
    }
}
