using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Update;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>What this Windows user has chosen for himself. A file of its own in his own folder, because settings.json may be the shared one.</summary>
public sealed class DataPlace
{
    /// <summary>From the next start on he uses settings, laps and races together with others.</summary>
    public bool Shares;
    /// <summary>He uses them already. His mark in the shared folder proves nothing: every Windows user can put a folder there with a mark for somebody else in it.</summary>
    public bool IsIn;
    /// <summary>The version that he wanted to run without installing it. Empty = he was never asked or said yes.</summary>
    public string RunsLoose = "";
    /// <summary>An installed program starts with Windows unless he says no: only then is somebody there who makes the backup when the PC goes off. The first is true when that has been switched on without him, the second when he knows of it.</summary>
    public bool StartsByItself, KnowsOfStart;

    /// <summary>Prints of the last versions of his settings.json that this app has written, the newest first. Another one he has put there himself, see <see cref="WholeSettings"/>.</summary>
    public List<string> Wrote = [];

    public static DataPlace Load(string own) => SafeFile.Read(PathIn(own), bytes => JsonSerializer.Deserialize(bytes, DataPlaceJson.Default.DataPlace)) ?? new DataPlace();

    public void Save(string own) => SafeFile.Write(PathIn(own), JsonSerializer.SerializeToUtf8Bytes(this, DataPlaceJson.Default.DataPlace));

    private static string PathIn(string own) => Path.Combine(own, "place.json");
}

/// <summary>
/// The two folders of a Windows user. They are the same as long as he shares nothing. Everybody who uses the shared one has a
/// mark there: a small file with his Windows id in its name and his version of the app in it.
/// </summary>
/// <param name="Own">Always his alone: logins, logs, what the app remembers about this PC.</param>
/// <param name="Data">Settings, laps and races.</param>
/// <param name="Problem">Why the data is not where he expects it, for the user. Empty when all is well.</param>
/// <param name="Ahead">Somebody who shares the data uses this newer version already, else null. An older one drops settings it does not know.</param>
public sealed record Folders(string Own, string Data, string Problem = "", Version? Ahead = null)
{
    private const string Mark = "used by ", Before = "before sharing", Arriving = "arriving";

    /// <summary>Beginnings of names that never go along from one folder to the other.</summary>
    // private static readonly string[] Private = ["place.json", "versions.json", "window.json", "secrets", "shared-logins", "quiet.json", "telemetry-files", "old-telemetry", "crash", "running", "logs", "notes", "voice", "debug", "shops", "ears", "workshop", "my-engineer", Mark, Before, Arriving];  // 261226-121615 CLA
    private static readonly string[] Private = ["place.json", "versions.json", "window.json", "secrets", "credentials", "shared-logins", "quiet.json", "telemetry-files", "old-telemetry", "crash", "running", "logs", "notes", "voice", "debug", "shops", "ears", "workshop", "my-engineer", "ai", "backup", "before-restore", "changed since restore", "scripts", Mark, Before, Arriving];  // 261226-224151 CLA

    /// <summary>
    /// The folders for this start. Going together and going apart happens here, before any file is open, and always by copying:
    /// nobody loses what he had. When something fails, the user stays where he was and it is tried again next time.
    /// </summary>
    /// <param name="user">Id of this Windows user.</param>
    /// <param name="version">The version that runs.</param>
    public static Folders Open(string own, string shared, string user, Version version)
    {
        var place = DataPlace.Load(own);
        if (!place.Shares && !place.IsIn) return new(own, own);
        // A program of his own workshop is no version that the others could have.
        version = new Version(version.Major, version.Minor, version.Build);
        var wasIn = place.IsIn;
        try
        {
            if (!MayWrite(shared, out var closed))
            {
                if (!closed) return new(own, own, "The shared folder cannot be opened at the moment, so you use your own settings and laps until the next start.");
                Now(shares: false, isIn: false);
                return new(own, own, "The setup that you shared with others is gone or closed to you. You use your own settings and laps from now on.");
            }
            if (!place.Shares)
            {
                BringHome(shared, own);
                Now(shares: false, isIn: false);
                Leave(shared, user);
                return new(own, own);
            }
            // The first one brings along what he has, the others use what is there. The mark comes last: once it is there, everything is.
            // if (UsersOf(shared).Count == 0) Copy(own, shared);  // 261226-224151 CLA
            if (UsersOf(shared).Count == 0)  // 261226-224151 CLA
            {
                Copy(own, shared);
                // What is his alone stays with him.
                var settings = Path.Combine(shared, WholeSettings.FileName);
                if (File.Exists(settings)) File.WriteAllBytes(settings, WholeSettings.WithoutRest(File.ReadAllBytes(settings)));
            }
            SafeFile.Patiently(() => File.WriteAllText(MarkOf(shared, user), version.ToString()));
            if (!wasIn) Now(shares: true, isIn: true);
            var newer = UsersOf(shared).Select(one => Version.TryParse(SafeFile.Read(MarkOf(shared, one), Encoding.ASCII.GetString), out var known) ? known : null).OfType<Version>().Where(version.IsOlderThan);
            return new(own, shared, Ahead: newer.Max());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("moving the data", error);
            return new(own, wasIn ? shared : own, "Your settings and laps could not be copied. Is there room on the drive? wesimracers tries again at the next start.");
        }

        void Now(bool shares, bool isIn)
        {
            (place.Shares, place.IsIn) = (shares, isIn);
            place.Save(own);
        }
    }

    /// <summary>Ids of those who use the shared folder. Others may be invited and have not come yet.</summary>
    public static IReadOnlyList<string> UsersOf(string shared) => [.. Directory.GetFiles(shared, Mark + "*").Select(file => Path.GetFileName(file)[Mark.Length..])];

    /// <summary>Whoever is not invited any more does not count any more.</summary>
    public static void KeepOnly(string shared, IEnumerable<string> invited)
    {
        foreach (var user in UsersOf(shared).Except(invited)) File.Delete(MarkOf(shared, user));
    }

    private static string MarkOf(string shared, string user) => Path.Combine(shared, Mark + user);

    /// <summary>The last one takes the folder with him. False when something could not be deleted. That does no harm: nobody uses it any more.</summary>
    public static bool Leave(string shared, string user)
    {
        try
        {
            File.Delete(MarkOf(shared, user));
            if (UsersOf(shared).Count == 0) Directory.Delete(shared, recursive: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("leaving the shared folder", error);
            return false;
        }
    }

    /// <summary>First everything arrives beside the old data, then the two change places. What the user had before he shared is kept.</summary>
    private static void BringHome(string shared, string own)
    {
        string arriving = Path.Combine(own, Arriving), before = Path.Combine(own, $"{Before} {DateTime.Now:yyyy-MM-dd HH-mm-ss}");
        if (Directory.Exists(arriving)) Directory.Delete(arriving, recursive: true);
        Copy(shared, arriving);
        Directory.CreateDirectory(before);
        foreach (var old in Shareable(own)) Directory.Move(old, Path.Combine(before, Path.GetFileName(old)));
        foreach (var fresh in Directory.GetFileSystemEntries(arriving)) Directory.Move(fresh, Path.Combine(own, Path.GetFileName(fresh)));
        Directory.Delete(arriving);
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in Shareable(from)) CopyAll(entry, Path.Combine(to, Path.GetFileName(entry)));
    }

    private static void CopyAll(string from, string to)
    {
        if (File.Exists(from))
        {
            File.Copy(from, to, overwrite: true);
            return;
        }
        Directory.CreateDirectory(to);
        foreach (var entry in Directory.GetFileSystemEntries(from)) CopyAll(entry, Path.Combine(to, Path.GetFileName(entry)));
    }

    private static IEnumerable<string> Shareable(string folder) =>
        Directory.GetFileSystemEntries(folder).Where(entry => !Array.Exists(Private, name => Path.GetFileName(entry).StartsWith(name, StringComparison.OrdinalIgnoreCase)));

    /// <param name="closed">Not a passing fault: the folder is gone, or somebody has taken this user off the list.</param>
    private static bool MayWrite(string folder, out bool closed)
    {
        closed = false;
        try
        {
            using var test = new FileStream(Path.Combine(folder, $"test-{Environment.ProcessId}"), FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            closed = error is UnauthorizedAccessException or DirectoryNotFoundException;
            return false;
        }
    }
}

[JsonSourceGenerationOptions(IncludeFields = true, WriteIndented = true)]
[JsonSerializable(typeof(DataPlace))]
public sealed partial class DataPlaceJson : JsonSerializerContext;
