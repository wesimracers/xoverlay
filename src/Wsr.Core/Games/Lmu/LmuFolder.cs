using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>Finds LMU's files while the game does not run. While it runs, it says itself where they are.</summary>
public static class LmuFolder
{
    /// <summary>LMU's folder "UserData" in one of Steam's libraries, empty when there is none.</summary>
    /// <param name="steam">Steam's own folder, empty when Steam is not installed.</param>
    public static string Find(string steam)
    {
        try
        {
            return steam.Length == 0 ? "" : Libraries(steam).Select(library => Path.Combine(library, "steamapps", "common", "Le Mans Ultimate", "UserData")).FirstOrDefault(Directory.Exists) ?? "";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("looking for LMU", error);
            return "";
        }
    }

    /// <summary>Every folder in which Steam keeps games.</summary>
    // private static IEnumerable<string> Libraries(string steam)  // 261226-110601 CLA
    internal static IEnumerable<string> Libraries(string steam)  // 261226-110601 CLA
    {
        yield return steam;
        var list = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(list)) yield break;
        // "path"		"D:\\Games\\SteamLibrary"
        foreach (var line in File.ReadLines(list))
            if (line.Split('"') is [_, "path", _, var library, ..]) yield return library.Replace(@"\\", @"\", StringComparison.Ordinal);
    }
}
