using System.Text;
using Wsr.Core.Util;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// Remembers which telemetry files were written because this app asked for them. Only those are ever deleted, and one that the
/// driver has moved or renamed is his.
/// </summary>
/// <param name="list">Our file with their names, one per line.</param>
public sealed class OwnFiles(string folder, string list)
{
    /// <summary>Notes the file iRacing has just begun.</summary>
    /// <param name="since">When we asked for it: a file last touched before that is another one.</param>
    public void Note(DateTime since)
    {
        if (!Directory.Exists(folder) || new DirectoryInfo(folder).EnumerateFiles("*.ibt").MaxBy(file => file.LastWriteTimeUtc) is not { } newest || newest.LastWriteTimeUtc < since) return;
        var names = Names();
        if (!names.Contains(newest.Name)) Keep([.. names, newest.Name]);
    }

    /// <param name="days">0 = never.</param>
    public void DeleteOld(int days)
    {
        if (days <= 0) return;
        var names = Names();
        var left = names.Where(name => !IsDone(Path.Combine(folder, name), DateTime.UtcNow.AddDays(-days))).ToArray();
        if (left.Length < names.Length) Keep(left);
    }

    private static bool IsDone(string path, DateTime before)
    {
        try
        {
            if (!File.Exists(path)) return true;
            if (File.GetLastWriteTimeUtc(path) > before) return false;
            File.Delete(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("deleting an old telemetry file", error);
            return false;
        }
    }

    /// <summary>Only names: whatever else stands in the list, nothing outside the folder is touched.</summary>
    private string[] Names() => SafeFile.Read(list, bytes => Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        ?.Where(name => name.EndsWith(".ibt", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(name) == name).ToArray() ?? [];

    private void Keep(string[] names) => SafeFile.Write(list, Encoding.UTF8.GetBytes(string.Join('\n', names)));
}
