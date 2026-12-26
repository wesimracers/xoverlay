using Wsr.Core.Games.Lmu;
using Wsr.Core.Util;

namespace Wsr.Core.Games;

/// <summary>Where Steam has put a game.</summary>
public static class SteamLibrary
{
    /// <param name="steam">Steam's own folder, empty when Steam is not installed.</param>
    /// <param name="game">Its number at Steam.</param>
    /// <returns>Null when the game is not installed.</returns>
    public static string? FolderOf(string steam, int game)
    {
        if (steam.Length == 0) return null;
        try
        {
            foreach (var library in LmuFolder.Libraries(steam))
            {
                var note = Path.Combine(library, "steamapps", $"appmanifest_{game}.acf");
                if (!File.Exists(note)) continue;
                // "installdir"		"Le Mans Ultimate"
                foreach (var line in File.ReadLines(note))
                    if (line.Split('"') is [_, "installdir", _, var name, ..] && Path.Combine(library, "steamapps", "common", name) is var folder && Directory.Exists(folder)) return folder;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("looking for a game of Steam", error);
        }
        return null;
    }
}
