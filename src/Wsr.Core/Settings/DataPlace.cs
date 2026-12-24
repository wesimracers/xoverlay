using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Util;

namespace Wsr.Core.Settings;

/// <summary>Where this Windows user's data lives. A file of its own in %LocalAppData%\wesimracers, because settings.json is inside the folder it names.</summary>
public sealed class DataPlace
{
    /// <summary>Empty = separate. Otherwise a folder that all chosen Windows users may write to.</summary>
    public string SharedFolder = "";
    /// <summary>At the next start the shared data is copied home and this user is on his own again.</summary>
    public bool Leaving;
    /// <summary>The version that the user wanted to run without installing it. Empty = he was never asked or said yes.</summary>
    public string RunsLoose = "";

    public static DataPlace Load(string own) => SafeFile.Read(PathIn(own), bytes => JsonSerializer.Deserialize(bytes, DataPlaceJson.Default.DataPlace)) ?? new DataPlace();

    public void Save(string own) => SafeFile.Write(PathIn(own), JsonSerializer.SerializeToUtf8Bytes(this, DataPlaceJson.Default.DataPlace));

    private static string PathIn(string own) => Path.Combine(own, "place.json");
}

/// <summary>The two folders of a Windows user. They are the same as long as he shares nothing.</summary>
/// <param name="Own">Always his alone: logins, logs, what the app remembers about this PC.</param>
/// <param name="Data">Settings, laps and races.</param>
/// <param name="Problem">Why the data is not where he expects it, for the user. Empty when all is well.</param>
/// <param name="Left">The shared folder this start has taken the user out of, else empty.</param>
/// <param name="Ahead">Somebody who shares the data uses this newer version already, else null. An older one drops settings it does not know.</param>
public sealed record Folders(string Own, string Data, string Problem = "", string Left = "", Version? Ahead = null)
{
    private const string Settings = "settings.json", Before = "before sharing", Arriving = "arriving", Newest = "newest-version";

    /// <summary>Beginnings of names that never leave the own folder.</summary>
    private static readonly string[] Private = ["place.json", "versions.json", "secrets", "shared-logins", Newest, "quiet.json", "crash", "running", "logs", Before, Arriving];

    /// <summary>
    /// The folders for this start. Going together and going apart happens here, before any file is open, and always by copying:
    /// the place that is left keeps what it had. When something fails, the user stays where he was and it is tried again next time.
    /// </summary>
    /// <param name="version">The version that runs.</param>
    public static Folders Open(string own, Version version)
    {
        var place = DataPlace.Load(own);
        var shared = place.SharedFolder;
        if (shared.Length == 0) return new(own, own);
        try
        {
            if (!MayWrite(shared, out var closed))
            {
                if (!closed) return new(own, own, "The shared folder cannot be opened at the moment, so you use your own settings and laps until the next start.");
                (place.SharedFolder, place.Leaving) = ("", false);
                place.Save(own);
                return new(own, own, "The setup that you shared with others is gone or closed to you. You use your own settings and laps from now on.");
            }
            if (place.Leaving)
            {
                BringHome(shared, own);
                (place.SharedFolder, place.Leaving) = ("", false);
                place.Save(own);
                return new(own, own, Left: shared);
            }
            // The settings come last: once they are there, everything is.
            if (!File.Exists(Path.Combine(shared, Settings))) Copy(own, shared);
            var newest = Path.Combine(shared, Newest);
            var known = File.Exists(newest) && Version.TryParse(File.ReadAllText(newest), out var seen) ? seen : null;
            if (known is null || known < version) File.WriteAllText(newest, version.ToString());
            return new(own, shared, Ahead: known > version ? known : null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("moving the data", error);
            var stays = place.Leaving ? shared : own;
            return new(own, stays, "Your settings and laps could not be copied. Is there room on the drive? wesimracers tries again at the next start.");
        }
    }

    /// <summary>First everything arrives beside the old data, then the two change places. What the user had before he shared is kept.</summary>
    private static void BringHome(string shared, string own)
    {
        string arriving = Path.Combine(own, Arriving), before = Path.Combine(own, Before);
        if (Directory.Exists(arriving)) Directory.Delete(arriving, recursive: true);
        Copy(shared, arriving);
        if (Directory.Exists(before)) Directory.Delete(before, recursive: true);
        Directory.CreateDirectory(before);
        foreach (var old in Shareable(own)) Directory.Move(old, Path.Combine(before, Path.GetFileName(old)));
        foreach (var fresh in Directory.GetFileSystemEntries(arriving)) Directory.Move(fresh, Path.Combine(own, Path.GetFileName(fresh)));
        Directory.Delete(arriving);
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var entry in Shareable(from).OrderBy(entry => Path.GetFileName(entry) == Settings))
        {
            var target = Path.Combine(to, Path.GetFileName(entry));
            if (File.Exists(entry)) File.Copy(entry, target, overwrite: true);
            else CopyAll(entry, target);
        }
    }

    private static void CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (var folder in Directory.GetDirectories(from)) CopyAll(folder, Path.Combine(to, Path.GetFileName(folder)));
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
