namespace Wsr.Core.Chat;

/// <param name="CanStream">A service is set up in it: else OBS starts, and nobody sees anything.</param>
public sealed record ObsProfile(string Name, bool CanStream, DateTime Changed);

/// <summary>
/// How OBS is set up on this PC, as far as the press for the stream has to know it. Keys of streams lie in the same folder: of the files with them only the size is looked at, and of the others two lines with names.
/// </summary>
/// <param name="Last">The profile it had the last time. That can be one that only records.</param>
/// <param name="Words">What the driver's own link in the Start menu gives it to start with.</param>
public sealed record ObsSetup(IReadOnlyList<ObsProfile> Profiles, string Last, string Words)
{
    public static readonly ObsSetup Unknown = new([], "", "");
    /// <summary>They stand in our own line already, or would start something else beside the stream.</summary>
    private static readonly string[] Ours = ["--startstreaming", "--startrecording", "--startreplaybuffer", "--startvirtualcam", "--minimize-to-tray", "--multi", "--profile", "--collection", "--scene"];

    /// <summary>The chosen one, else the one of the last time, else the one that was changed last: always one that can stream. Null when there is none.</summary>
    public ObsProfile? For(string chosen)
    {
        var able = Profiles.Where(static profile => profile.CanStream).ToList();
        return able.Find(profile => profile.Name == chosen) ?? able.Find(profile => profile.Name == Last) ?? able.MaxBy(static profile => profile.Changed);
    }

    /// <param name="folder">"%AppData%\obs-studio".</param>
    /// <param name="link">The arguments in the link of the driver.</param>
    public static ObsSetup Read(string folder, string link = "")
    {
        try
        {
            var all = new DirectoryInfo(Path.Combine(folder, "basic", "profiles"));
            if (!all.Exists) return Unknown;
            var profiles = all.GetDirectories().Select(static place =>
            {
                var (about, service) = (new FileInfo(Path.Combine(place.FullName, "basic.ini")), new FileInfo(Path.Combine(place.FullName, "service.json")));
                // "{}" is what is left when nothing was chosen.
                return new ObsProfile(LineIn(about, "General", "Name") is { Length: > 0 } name ? name : place.Name, service is { Exists: true, Length: > 2 }, about.Exists ? about.LastWriteTimeUtc : place.LastWriteTimeUtc);
            }).OrderBy(static profile => profile.Name, StringComparer.OrdinalIgnoreCase).ToList();
            var last = new[] { "user.ini", "global.ini" }.Select(name => LineIn(new FileInfo(Path.Combine(folder, name)), "Basic", "Profile")).FirstOrDefault(static found => found.Length > 0) ?? "";
            return new ObsSetup(profiles, last, WordsOf(link));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Unknown;
        }
    }

    /// <summary>Only plain switches: nothing that names a file or a page.</summary>
    internal static string WordsOf(string arguments) => string.Join(' ', arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(static word => word.StartsWith("--", StringComparison.Ordinal) && word.Length > 2 && word.AsSpan(2).IndexOfAnyExceptInRange('-', 'z') < 0 && !word.Contains('=') && !Ours.Contains(word)).Distinct());

    /// <summary>One value of an old settings file of Windows. The other lines are not kept: logins can stand among them.</summary>
    private static string LineIn(FileInfo file, string part, string name)
    {
        if (!file.Exists) return "";
        var isHere = false;
        foreach (var line in File.ReadLines(file.FullName))
        {
            if (line.StartsWith('[')) isHere = line.TrimEnd() == $"[{part}]";
            else if (isHere && line.StartsWith(name + "=", StringComparison.Ordinal)) return line[(name.Length + 1)..].Trim();
        }
        return "";
    }
}
