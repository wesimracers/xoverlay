using System.IO.Enumeration;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wsr.Core.Backup;

/// <summary>A folder of a game or program, and what in it is worth keeping.</summary>
/// <remarks>These can be set, because what is missing in the file would be null otherwise, and not what stands here.</remarks>
public sealed record BackupFolder
{
    /// <summary>Where it is, with a name for what differs from PC to PC: "{documents}/iRacing". See <see cref="IBackupPlaces"/>. A folder of the driver's own stands here as it is.</summary>
    public string At { get; set; } = "";
    /// <summary>See <see cref="PathPattern"/>. Empty = everything.</summary>
    public IReadOnlyList<string> Take { get; set; } = [];
    /// <summary>What stays here. A single name counts in every folder below.</summary>
    public IReadOnlyList<string> Leave { get; set; } = [];
    /// <summary>Files that hold a login or a key: they go nowhere unlocked.</summary>
    public IReadOnlyList<string> Logins { get; set; } = [];
}

/// <summary>Something large that only goes along when the driver wants it.</summary>
public sealed record BackupExtra
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string At { get; set; } = "";
    public IReadOnlyList<string> Take { get; set; } = [];
}

/// <summary>A game or program whose settings a driver would miss after a crash of his PC.</summary>
public sealed record BackupProgram
{
    /// <summary>Never changes: choices of the driver use it.</summary>
    public string Id { get; set; } = "";
    /// <summary>Also the name of its folder in the backup, so every one has its own.</summary>
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public IReadOnlyList<BackupFolder> Folders { get; set; } = [];
    public IReadOnlyList<BackupExtra> More { get; set; } = [];
    /// <summary>Names of programs that must not run while its files are put back: they would write their own over them.</summary>
    public IReadOnlyList<string> Closed { get; set; } = [];
    /// <summary>What the driver has to look at after it was brought back.</summary>
    public string After { get; set; } = "";
    /// <summary>The driver has added it himself.</summary>
    [JsonIgnore] public bool IsOwn { get; set; }
    /// <summary>Where a folder of his own shall go on this PC, when it comes back. Empty for all others: where they belong stands in our list.</summary>
    [JsonIgnore] public string Root { get; set; } = "";
}

/// <summary>Its login stays behind: Windows ties it to this PC, or it is nobody's business to collect it.</summary>
public sealed record BackupSignIn(string Name, string Seen);

/// <summary>Where Windows and Steam keep things on this PC.</summary>
public interface IBackupPlaces
{
    /// <summary>The folder behind a name: documents, savedgames, roaming, local, profile, programdata, public, desktop, downloads, onedrive, programs86, steam, "steam:2399420" for a game, own and data for this app. Null when this PC does not have it.</summary>
    string? Of(string name);
}

/// <summary>
/// Which games and programs there are, and what in their folders is worth keeping. The facts are in programs.json. Whatever is missing there the driver can add as a folder of his own.
/// </summary>
public sealed class BackupList
{
    private static readonly Lazy<BackupList> Ours = new(static () =>
    {
        using var stream = typeof(BackupList).Assembly.GetManifestResourceStream("backup-programs.json")!;
        return JsonSerializer.Deserialize(stream, BackupJson.Default.BackupList)!;
    });

    /// <summary>The group of the games, see <see cref="BackupProgram.Group"/>.</summary>
    public const string Games = "Games";

    /// <summary>What Windows keeps for this user first, his whole profile after it.</summary>
    private static readonly string[] Names = ["documents", "savedgames", "roaming", "local", "profile", "programdata", "public", "programs86", "steam"];

    public static BackupList Known => Ours.Value;

    /// <summary>What nobody ever misses, in every folder of every program.</summary>
    public IReadOnlyList<string> Never { get; set; } = [];
    public IReadOnlyList<BackupProgram> Programs { get; set; } = [];
    public IReadOnlyList<BackupSignIn> SignIn { get; set; } = [];

    /// <summary>The folder of this PC behind "{documents}/iRacing". Null when there is none.</summary>
    public static string? Resolve(IBackupPlaces places, string at)
    {
        var (root, rest) = ("", at);
        if (at.StartsWith('{'))
        {
            var end = at.IndexOf('}', StringComparison.Ordinal);
            if (end < 0 || places.Of(at[1..end]) is not { Length: > 0 } known) return null;
            (root, rest) = (known, at[(end + 1)..].TrimStart('/'));
        }
        if (rest.Split('/').Contains("..")) return null;
        rest = rest.Replace('/', Path.DirectorySeparatorChar);
        return root.Length == 0 ? Path.IsPathFullyQualified(rest) ? rest : null : rest.Length == 0 ? root : Path.Combine(root, rest);
    }

    /// <summary>"C:\Users\Max\Documents\iRacing" is "{documents}/iRacing": on the next PC he may be called otherwise.</summary>
    public static string Tokened(IBackupPlaces places, string path)
    {
        foreach (var name in Names)
            if (places.Of(name) is { Length: > 0 } root && IsWithin(path, root)) return $"{{{name}}}{path[Path.TrimEndingDirectorySeparator(root).Length..].Replace(Path.DirectorySeparatorChar, '/')}";
        return path.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>A place on a server. Windows signs in there with the account of the driver as soon as somebody asks for a file, so nobody asks because a backup says so.</summary>
    public static bool IsOnServer(string at) => at.StartsWith("//", StringComparison.Ordinal) || at.StartsWith(@"\\", StringComparison.Ordinal);

    /// <summary>It is this folder, or lies in it.</summary>
    public static bool IsWithin(string path, string folder) =>
        // A whole drive ends with that sign, and nobody can take it away there.
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>For people who open the backup themselves: "{documents}/iRacing" lies in "Documents/iRacing", "E:/Overlays" in "E/Overlays".</summary>
    public static string InWords(string at)
    {
        var text = at.Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal).Replace(':', ' ').Replace('\\', '/').Replace("  ", " ", StringComparison.Ordinal).Trim('/', ' ');
        return string.Join('/', text.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(static part => part.Trim()));
    }
}

/// <summary>
/// Which paths are meant: "*.ini" are files that lie right in the folder, "setups/" is a folder with everything below it, "basic/*/service.json" goes a step further down. * stands for any letters, ? for one. Large and
/// small letters are the same, as for Windows.
/// </summary>
public readonly struct PathPattern
{
    private readonly string[] _parts;
    private readonly bool _isFolder;

    public PathPattern(string text) => (_parts, _isFolder) = (text.TrimEnd('/').Split('/'), text.EndsWith('/'));

    /// <param name="path">The parts of a file below the folder, its name last.</param>
    public bool Takes(ReadOnlySpan<string> path) => (_isFolder ? path.Length > _parts.Length : path.Length == _parts.Length) && Fits(path);

    /// <summary>Something below this folder may be meant.</summary>
    public bool Reaches(ReadOnlySpan<string> folder) => (_isFolder || folder.Length < _parts.Length) && Fits(folder);

    /// <summary>Exactly this folder is meant, with its name.</summary>
    public bool Names(ReadOnlySpan<string> folder) => _isFolder && folder.Length == _parts.Length && Fits(folder);

    /// <summary>As a word for what stays here: a single name counts in every folder.</summary>
    public bool Leaves(ReadOnlySpan<string> path, bool isFolder)
    {
        if (_isFolder != isFolder) return false;
        return _parts.Length == 1 ? Fits(_parts[0], path[^1]) : path.Length == _parts.Length && Fits(path);
    }

    private bool Fits(ReadOnlySpan<string> path)
    {
        for (var i = 0; i < Math.Min(path.Length, _parts.Length); i++)
            if (!Fits(_parts[i], path[i])) return false;
        return true;
    }

    private static bool Fits(string pattern, string name) => FileSystemName.MatchesSimpleExpression(pattern, name);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.KebabCaseLower, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BackupList))]
[JsonSerializable(typeof(BackupNote))]
[JsonSerializable(typeof(BackupBook))]
[JsonSerializable(typeof(OwnWish))]
[JsonSerializable(typeof(BroughtBack))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, KeyChange>>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class BackupJson : JsonSerializerContext;
