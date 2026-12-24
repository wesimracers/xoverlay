using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Recording;

/// <summary>Names and limits of the recordings. A name with "marked" is kept longest: the driver marked a moment in it.</summary>
public static class RecordingFolder
{
    private const string Marked = "_marked", Moment = "_moment";

    /// <summary>A copy for others keeps this name, so there is no name of a team in it.</summary>
    public static string NameFor(DateTimeOffset at, RaceInfo info, SessionKind kind) =>
        $"{at:yyMMdd-HHmmss}_{FileName.From($"{info.Track.Name} {info.Track.Layout}")}_{FileName.From(Nameless.IsTeam(info, info.PlayerCar.Name) ? "car" : info.PlayerCar.Name)}_{FileName.From(kind.ToString())}";

    /// <summary>The last seconds before the driver pressed the button for it, in a file of their own.</summary>
    public static string ClipFor(DateTimeOffset at) => $"{at:yyMMdd-HHmmss}{Moment}{Marked}{RecordingFile.Ending}";

    public static bool IsClip(string name) => name.EndsWith(Moment + Marked + RecordingFile.Ending, StringComparison.Ordinal);

    /// <summary>The name that this file gets when a moment in it was marked.</summary>
    public static string AsMarked(string file) => Path.GetFileNameWithoutExtension(file) + Marked + RecordingFile.Ending;

    /// <summary>The name it had before.</summary>
    public static string WithoutMark(string file) => file.Replace(Marked + RecordingFile.Ending, RecordingFile.Ending, StringComparison.Ordinal);

    public static IEnumerable<FileInfo> All(string folder) => Directory.Exists(folder) ? new DirectoryInfo(folder).EnumerateFiles("*" + RecordingFile.Ending) : [];

    /// <summary>The recordings of sessions, the newest first. The names begin with the time of the first frame, and a second one of the same session ends with "-2".</summary>
    public static IEnumerable<FileInfo> Newest(string folder) =>
        All(folder).Where(file => !IsClip(file.Name)).OrderByDescending(file => Path.GetFileNameWithoutExtension(WithoutMark(file.Name)), StringComparer.Ordinal);

    /// <summary>Deletes the oldest recordings until the rest fits, first those without a mark.</summary>
    /// <param name="inUse">Name of the file that is being written. It stays and is not counted: Windows tells its size only after it has been closed.</param>
    public static void MakeRoom(string folder, long most, string inUse = "")
    {
        var files = All(folder).Where(file => file.Name != inUse).ToList();
        var sum = files.Sum(file => file.Length);
        foreach (var file in files.OrderBy(file => IsMarked(file.Name)).ThenBy(file => file.Name, StringComparer.Ordinal))
        {
            if (sum <= most) return;
            var size = file.Length;
            if (TryDelete(file.FullName)) sum -= size;
        }
    }

    public static bool IsMarked(string name) => Path.GetFileNameWithoutExtension(name).Contains(Marked, StringComparison.Ordinal);

    /// <summary>False when somebody else holds the file.</summary>
    internal static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("deleting a file", error);
            return false;
        }
    }
}
