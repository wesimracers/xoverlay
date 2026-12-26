using Wsr.Core.Backup;
using Wsr.Core.Util;

namespace Wsr.Core.Scripts;

/// <summary>A folder that is only a sign to another one: a game writes here, and the files lie on another disk.</summary>
/// <param name="At">Where the sign stands, "{documents}/iRacing/paint" where that differs from PC to PC, see <see cref="IBackupPlaces"/>.</param>
/// <param name="Target">Where the files are, written the same way.</param>
public sealed record FolderLink(string At, string Target);

public enum LinkHealth : byte
{
    Good,
    /// <summary>It is there, but the folder it leads to is gone. Whoever writes there gets a fault.</summary>
    Broken,
    /// <summary>It leads to another folder than it did.</summary>
    Elsewhere,
    /// <summary>It is known from before, and there is nothing at its place.</summary>
    Missing,
    /// <summary>An ordinary folder stands in its place.</summary>
    Covered,
    /// <summary>This PC has no such place: the game is not installed.</summary>
    NoPlace,
}

/// <param name="Place">On this PC. Empty when it has none.</param>
/// <param name="Goes">Where it leads now, or shall lead.</param>
public sealed record LinkRow(FolderLink Link, string Place, string Goes, LinkHealth Health);

/// <summary>
/// Finds the links in the folders of all games and programs that the backup knows, remembers them, and says what is wrong with them. A link that leads to nowhere says nothing by itself: programs just stop to save.
/// </summary>
/// <param name="make">Makes the link of Windows that needs no administrator: place, target.</param>
public sealed class FolderLinks(IBackupPlaces places, Action<string, string> make)
{
    /// <summary>The longest name first: a folder of the driver lies in his profile as well as on the disk.</summary>
    private static readonly string[] Names = ["documents", "savedgames", "roaming", "local", "programdata", "public", "programs86", "steam"];

    /// <summary>All links that stand in the folders of the known programs now.</summary>
    public IReadOnlyList<FolderLink> Find()
    {
        var found = new Dictionary<string, FolderLink>(StringComparer.OrdinalIgnoreCase);
        foreach (var at in BackupList.Known.Programs.SelectMany(static program => program.Folders).Select(static folder => folder.At).Append("{steam}/steamapps/common").Distinct())
        {
            if (BackupList.Resolve(places, at) is not { } folder) continue;
            // The way there, from the folder of Windows downwards, and what lies right in it.
            var root = BackupList.Resolve(places, at.Split('/')[0]) ?? folder;
            for (var step = folder; step.Length > root.Length; step = Path.GetDirectoryName(step) ?? "") Take(step);
            try
            {
                if (Directory.Exists(folder)) foreach (var below in new DirectoryInfo(folder).EnumerateDirectories()) Take(below.FullName);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("looking for links", error);
            }
        }
        return [.. found.Values.OrderBy(static link => link.At, StringComparer.OrdinalIgnoreCase)];

        void Take(string place)
        {
            if (!found.ContainsKey(place) && TargetOf(place) is { } target) found[place] = new FolderLink(Tokened(place), Tokened(target));
        }
    }

    /// <summary>Null when no link stands there.</summary>
    private static string? TargetOf(string place)
    {
        try
        {
            var folder = new DirectoryInfo(place);
            return folder.LinkTarget is { Length: > 0 } target ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.Replace(@"\??\", "", StringComparison.Ordinal), folder.Parent?.FullName ?? place)) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public LinkRow Check(FolderLink link)
    {
        var (place, target) = (BackupList.Resolve(places, link.At), BackupList.Resolve(places, link.Target));
        // A link inside a game that is not installed.
        if (place is null || target is null || (link.At.StartsWith("{steam", StringComparison.Ordinal) && !Directory.Exists(Path.GetDirectoryName(place)))) return new LinkRow(link, place ?? "", target ?? link.Target, LinkHealth.NoPlace);
        if (TargetOf(place) is not { } now) return new LinkRow(link, place, target, Directory.Exists(place) ? LinkHealth.Covered : LinkHealth.Missing);
        if (!now.Equals(target, StringComparison.OrdinalIgnoreCase)) return new LinkRow(link, place, now, Directory.Exists(now) ? LinkHealth.Elsewhere : LinkHealth.Broken);
        return new LinkRow(link, place, target, Directory.Exists(target) ? LinkHealth.Good : LinkHealth.Broken);
    }

    /// <summary>Makes it, also anew. A folder with files in it is never touched.</summary>
    /// <returns>Why it did not work, for the driver. Empty = it stands.</returns>
    public string Make(FolderLink link)
    {
        if (Check(link) is not { Health: not LinkHealth.NoPlace } row || BackupList.Resolve(places, link.Target) is not { } target) return "This PC has no such place. Is the game installed?";
        try
        {
            if (row.Health == LinkHealth.Covered && Directory.EnumerateFileSystemEntries(row.Place).Any()) return $"There is a folder with files at {row.Place}. Move them to {target} yourself, then try again.";
            if (Path.GetFullPath(target).StartsWith(Path.GetFullPath(row.Place) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return "The folder it leads to lies in the link itself.";
            Directory.CreateDirectory(target);
            Directory.CreateDirectory(Path.GetDirectoryName(row.Place)!);
            // Only the sign goes, or an empty folder. What it leads to stays.
            if (Directory.Exists(row.Place) || TargetOf(row.Place) is not null) Directory.Delete(row.Place);
            make(row.Place, target);
            return "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("making a link", error);
            return $"Windows did not allow it: {error.Message}";
        }
    }

    /// <summary>"C:\Users\Max\Documents\iRacing" is "{documents}/iRacing": on the next PC he may be called otherwise.</summary>
    public string Tokened(string path)
    {
        foreach (var name in Names)
            if (places.Of(name) is { Length: > 0 } root && (path.Equals(root, StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                return $"{{{name}}}{path[Path.TrimEndingDirectorySeparator(root).Length..].Replace(Path.DirectorySeparatorChar, '/')}";
        return path.Replace(Path.DirectorySeparatorChar, '/');
    }
}
