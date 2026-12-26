using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Windows;

/// <summary>
/// The folders of this Windows user, where Windows says they are: people move them to another drive or into OneDrive. In a test
/// run they lie below the folder of the test, so that nothing real is ever touched.
/// </summary>
/// <param name="test">The folder of a test run, empty otherwise.</param>
internal sealed unsafe partial class UserFolders(string test)
{
    // private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B");  // 261226-110601 CLA
    private static readonly Guid DownloadsId = new("374DE290-123F-4565-9164-39C4925E467B"), SavedGamesId = new("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4");  // 261226-110601 CLA

    public string Documents => test.Length > 0 ? Path.Combine(test, "Documents") : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public string Downloads => test.Length > 0 ? Path.Combine(test, "Downloads") : Known(DownloadsId) is { Length: > 0 } place ? place : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public string SavedGames => test.Length > 0 ? Path.Combine(test, "Saved Games") : Known(SavedGamesId) is { Length: > 0 } place ? place : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games");

    public string Videos => test.Length > 0 ? Path.Combine(test, "Videos") : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos) is { Length: > 0 } place ? place : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos");

    /// <summary>LMU's folder "UserData".</summary>
    /// <param name="found">Where it really is.</param>
    public string Lmu(string found) => test.Length > 0 ? Path.Combine(test, "UserData") : found;

    private static string Known(in Guid folder) => SHGetKnownFolderPath(folder, 0, 0, out var text) < 0 ? "" : Com.TakeText(text);

    [LibraryImport("shell32")]
    private static partial int SHGetKnownFolderPath(in Guid folder, uint flags, nint user, out char* path);
}
