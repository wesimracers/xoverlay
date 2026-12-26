using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;
using Wsr.Core.Backup;
using Wsr.Core.Games;
using Wsr.Core.Settings;

namespace Wsr.App.Windows;

/// <summary>Where this PC keeps what the backup looks for. In a test run all of it lies below the folder of the test.</summary>
internal sealed class BackupPlaces(UserFolders user, Folders ours, string test) : IBackupPlaces
{
    /// <summary>As Google calls the folder of its program in the languages of most drivers.</summary>
    private static readonly string[] MyDrive = ["My Drive", "Meu Drive", "O meu disco", "Mi unidad", "Mon Drive", "Meine Ablage", "Il mio Drive", "Mijn Drive", "Mój dysk", "Min enhet"];

    public string? Of(string name) => name switch
    {
        "own" => ours.Own,
        "data" => ours.Data,
        "documents" => user.Documents,
        "savedgames" => user.SavedGames,
        "roaming" => In("Roaming", Environment.SpecialFolder.ApplicationData),
        "local" => In("Local", Environment.SpecialFolder.LocalApplicationData),
        "profile" => test.Length > 0 ? test : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        "programdata" => In("ProgramData", Environment.SpecialFolder.CommonApplicationData),
        "public" => test.Length > 0 ? Path.Combine(test, "Public") : Environment.GetEnvironmentVariable("PUBLIC"),
        "desktop" => In("Desktop", Environment.SpecialFolder.DesktopDirectory),
        "downloads" => user.Downloads,
        "onedrive" => test.Length > 0 ? null : Environment.GetEnvironmentVariable("OneDrive"),
        "programs86" => In("Programs86", Environment.SpecialFolder.ProgramFilesX86),
        "steam" => Steam,
        _ when name.StartsWith("steam:", StringComparison.Ordinal) && int.TryParse(name.AsSpan("steam:".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var game) => SteamLibrary.FolderOf(Steam ?? "", game),
        _ => null,
    };

    /// <summary>Every Windows user can have a Steam of his own.</summary>
    private string? Steam => test.Length > 0 ? Path.Combine(test, "Steam") : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "") is string { Length: > 0 } place ? Path.GetFullPath(place) : null;

    private string In(string name, Environment.SpecialFolder folder) => test.Length > 0 ? Path.Combine(test, name) : Environment.GetFolderPath(folder);

    /// <summary>Folders that a program on this PC brings into its cloud. It asks every drive, and one that sleeps takes its time: not on the thread of the window.</summary>
    public IReadOnlyList<CloudFolder> Clouds()
    {
        if (test.Length > 0) return [];
        List<CloudFolder> found = [];
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive is { DriveType: DriveType.Fixed or DriveType.Removable, IsReady: true } && drive.VolumeLabel.StartsWith(CloudFolder.Google, StringComparison.OrdinalIgnoreCase)) Add(CloudFolder.Google, MyDrive.Select(name => Path.Combine(drive.Name, name)));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It has just been taken out.
            }
        }
        if (found.Count == 0) Add(CloudFolder.Google, MyDrive.Select(static name => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name)));
        Add("OneDrive", [Environment.GetEnvironmentVariable("OneDrive") ?? ""]);
        Add("Dropbox", [Dropbox()]);
        return found;

        void Add(string name, IEnumerable<string> places)
        {
            if (places.FirstOrDefault(static place => place.Length > 0 && Directory.Exists(place)) is { } there) found.Add(new CloudFolder(name, there));
        }
    }

    /// <summary>The program of Google makes a drive of its own for its cloud, and that one is gone as soon as the program ends. It asks the drive, so not on the thread of the window.</summary>
    public static bool Vanishes(string folder)
    {
        try
        {
            return Path.GetPathRoot(folder) is { Length: 3 } root && new DriveInfo(root) is { IsReady: true } drive && drive.VolumeLabel.StartsWith(CloudFolder.Google, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Dropbox writes down where its folder is.</summary>
    private static string Dropbox()
    {
        try
        {
            var note = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dropbox", "info.json");
            if (!File.Exists(note)) return "";
            using var json = JsonDocument.Parse(File.ReadAllBytes(note));
            return json.RootElement.TryGetProperty("personal", out var mine) && mine.TryGetProperty("path", out var path) ? path.GetString() ?? "" : "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return "";
        }
    }
}
