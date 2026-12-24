using Wsr.Core.Games.IRacing;
using Wsr.Core.Util;

namespace Wsr.Core.Shops;

/// <summary>
/// Where the games look for setups. iRacing's folder may be a link itself, but nothing below it is followed that leads
/// somewhere else.
/// </summary>
/// <param name="iRacing">"Documents\iRacing\setups".</param>
/// <param name="lmu">LMU's folder "UserData\player\Settings", empty when there is no LMU. Asked every time, because the game itself knows it best.</param>
internal sealed class SetupPlaces(string iRacing, Func<string> lmu)
{
    public bool HasIRacing => Directory.Exists(iRacing);
    public bool HasLmu => lmu() is { Length: > 0 } folder && Directory.Exists(folder);

    /// <summary>Folders of cars, those with something in them first. iRacing makes them itself, we never do.</summary>
    public IReadOnlyList<(string Folder, bool IsUsed)> Cars() =>
        !HasIRacing ? [] : [.. Folders(iRacing).Select(folder => (folder.Name, IsUsed: IsUsed(folder.Name))).OrderBy(car => !car.IsUsed).ThenBy(car => car.Name, StringComparer.OrdinalIgnoreCase)];

    public bool IsUsed(string car) => PathOf(car) is { } folder && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();

    /// <summary>
    /// Null for what is no plain name. The car can come out of a lap file that anybody has written: "//server/share" in there would
    /// make Windows sign in at that server.
    /// </summary>
    private string? PathOf(string car) => car.Length == 0 || car.AsSpan().ContainsAny('/', '\\', ':') ? null : Path.Combine(iRacing, car);

    /// <summary>The folder of a car as it is written on the disk. Null when iRacing has not made it yet, or when it leads somewhere else.</summary>
    public DirectoryInfo? CarFolder(string car) => HasIRacing ? Folders(iRacing).FirstOrDefault(folder => folder.Name.Equals(car, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>The folder of a car leads somewhere else.</summary>
    public bool IsElsewhere(string car) => PathOf(car) is { } folder && new DirectoryInfo(folder) is { Exists: true, LinkTarget: not null };

    /// <summary>
    /// The folder for a track. One that is there already wins: by its code first, then by a name that says only this track, then
    /// a short code of the driver's own in which laps of this track lie. The one written to last when there are several.
    /// Null when the usual one is a link to somewhere else.
    /// </summary>
    public static string? TrackFolder(DirectoryInfo car, SetupTrack track)
    {
        var all = Folders(car.FullName).ToList();
        var fits = all.Where(folder => SetupTracks.OfFolder(folder.Name) == track).ToList();
        if (fits.Count == 0) fits = [.. all.Where(folder => IsOwnCode(folder.Name) && TrackOfLaps(folder) == track)];
        var usual = new DirectoryInfo(Path.Combine(car.FullName, track.Code));
        return fits.MinBy(folder => (SetupTracks.PlaceOfCode(track, folder.Name), -folder.LastWriteTimeUtc.Ticks))?.FullName ?? (usual.LinkTarget is null ? usual.FullName : null);
    }

    /// <summary>"MNZ". The folders of shops and of their programs have longer names, or their own.</summary>
    private static bool IsOwnCode(string folder) => folder.Length is 2 or 3 or 4 or 5 && folder.All(char.IsAsciiLetter) && SetupTracks.OfFolder(folder) is null && !SetupShops.IsName(folder);

    /// <summary>What the lap files in a folder are of, null when there are none or when they do not agree.</summary>
    private static SetupTrack? TrackOfLaps(DirectoryInfo folder)
    {
        const int enough = 5;
        var tracks = folder.EnumerateFiles("*.blap").Take(enough).Select(file => Read(file.FullName) is { } lap && BlapFile.ReadHead(lap) is { } head ? SetupTracks.In(head.Track) : null).OfType<SetupTrack>().Distinct().ToList();
        return tracks.Count == 1 ? tracks[0] : null;
    }

    /// <summary>LMU's own folder for a track. Null when it has none yet: only the game makes them, when he has been there.</summary>
    /// <param name="words">Of the name of the file: Silverstone has four folders, one for every layout.</param>
    public string? LmuFolder(SetupTrack track, IReadOnlyCollection<string> words) => !HasLmu ? null : Folders(lmu()).Where(folder => SetupTracks.OfFolder(folder.Name) == track)
        .OrderByDescending(folder => NameWords.Of(folder.Name).Count(words.Contains)).ThenBy(folder => folder.Name.Length).FirstOrDefault()?.FullName;

    /// <summary>Tracks that have a folder in LMU.</summary>
    public IReadOnlyList<SetupTrack> LmuTracks() => !HasLmu ? [] : [.. Folders(lmu()).Select(folder => SetupTracks.OfFolder(folder.Name)).OfType<SetupTrack>().Distinct()];

    private static IEnumerable<DirectoryInfo> Folders(string folder) => new DirectoryInfo(folder).EnumerateDirectories().Where(one => (one.Attributes & FileAttributes.Hidden) == 0 && one.LinkTarget is null);

    /// <summary>The content, null when it cannot be read or lies only in the cloud.</summary>
    public static byte[]? Read(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return !file.Exists || IsOnlyInCloud(file) || file.LinkTarget is not null || file.Length > Parcel.LargestFile ? null : File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Beside its place first and then in one step, so that no game ever sees half a file. When the disk refuses, nothing stays behind.</summary>
    /// <param name="replace">False: when another program was quicker, its file stays.</param>
    public static void Write(string path, byte[] content, DateTime written, bool replace = false)
    {
        var fresh = $"{path}.new";
        try
        {
            File.WriteAllBytes(fresh, content);
            // iRacing's list shows this date.
            File.SetLastWriteTimeUtc(fresh, written);
            SafeFile.Patiently(() => File.Move(fresh, path, replace));
        }
        finally
        {
            File.Delete(fresh);
        }
    }

    public static void DeleteEmpty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }

    /// <summary>It does not lie on this PC (OneDrive): opening it would fetch it.</summary>
    public static bool IsOnlyInCloud(FileInfo file)
    {
        const FileAttributes fetchedWhenOpened = FileAttributes.Offline | (FileAttributes)0x440000;
        return (file.Attributes & fetchedWhenOpened) != 0;
    }
}
