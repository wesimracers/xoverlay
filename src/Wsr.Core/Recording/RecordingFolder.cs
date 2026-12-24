using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <summary>Names and limits of the recordings. A name with "marked" is kept longest: the driver marked a moment in it.</summary>
public static class RecordingFolder
{
    private const string Marked = "_marked";

    public static string NameFor(DateTimeOffset at, RaceInfo info, SessionKind kind) =>
        $"{at:yyMMdd-HHmmss}_{FileName.From($"{info.Track.Name} {info.Track.Layout}")}_{FileName.From(info.PlayerCar.Name)}_{FileName.From(kind.ToString())}";

    public static string AsMarked(string file) => Path.GetFileNameWithoutExtension(file) + Marked + RecordingFile.Ending;

    public static IEnumerable<FileInfo> All(string folder) => Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*" + RecordingFile.Ending) : [];

    /// <summary>Deletes the oldest recordings until the rest fits, first those without a mark. False when it does not fit even then.</summary>
    /// <param name="inUse">Path of the file that is being written: it counts, but it stays.</param>
    public static bool MakeRoom(string folder, long most, string inUse = "")
    {
        var files = All(folder).ToList();
        var sum = files.Sum(file => file.Length);
        foreach (var file in files.OrderBy(file => IsMarked(file.Name)).ThenBy(file => file.Name, StringComparer.Ordinal))
        {
            if (sum <= most) return true;
            var size = file.Length;
            if (file.FullName != inUse && TryDelete(file)) sum -= size;
        }
        return sum <= most;
    }

    private static bool IsMarked(string name) => Path.GetFileNameWithoutExtension(name).Contains(Marked, StringComparison.Ordinal);

    private static bool TryDelete(FileInfo file)
    {
        try
        {
            file.Delete();
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"a recording could not be deleted: {error.GetType().Name}");
            return false;
        }
    }
}
