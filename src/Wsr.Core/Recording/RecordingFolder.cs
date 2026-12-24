using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <summary>Names and limits of the recordings. A name with "marked" is kept longest: the driver marked a moment in it.</summary>
public static class RecordingFolder
{
    private const string Marked = "_marked";

    public static string NameFor(DateTimeOffset at, RaceInfo info, SessionKind kind) =>
        $"{at:yyMMdd-HHmmss}_{FileName.From($"{info.Track.Name} {info.Track.Layout}")}_{FileName.From(info.PlayerCar.Name)}_{FileName.From(kind.ToString())}";

    /// <summary>The name that this file gets when a moment in it was marked.</summary>
    public static string AsMarked(string file) => Path.GetFileNameWithoutExtension(file) + Marked + RecordingFile.Ending;

    public static IEnumerable<FileInfo> All(string folder) => Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*" + RecordingFile.Ending) : [];

    /// <summary>Deletes the oldest recordings until the rest fits, first those without a mark.</summary>
    /// <param name="inUse">Path of the file that is being written. It stays and is not counted: Windows tells its size only after it has been closed.</param>
    public static void MakeRoom(string folder, long most, string inUse = "")
    {
        var files = All(folder).Where(file => file.FullName != inUse).ToList();
        var sum = files.Sum(file => file.Length);
        foreach (var file in files.OrderBy(file => IsMarked(file.Name)).ThenBy(file => file.Name, StringComparer.Ordinal))
        {
            if (sum <= most) return;
            var size = file.Length;
            if (TryDelete(file)) sum -= size;
        }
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
