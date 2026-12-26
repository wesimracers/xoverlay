using System.Text;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// The setups the driver has saved. LMU does not say which of them is on the car, but that file has the same content, or
/// nearly the same when he has turned something since.
/// </summary>
internal sealed class SavedSetups
{
    private const long LargestFile = 256 * 1024;
    /// <summary>Two setups of one car always have much in common. With less than this it is another one, and no name is better than a wrong one.</summary>
    private const float Near = 0.9f;
    private readonly Dictionary<string, (DateTime Written, SetupSheet? Sheet)> _read = [];
    private string _car = "";

    /// <summary>The file it was loaded from, empty when none is like it. Slow the first time: it reads them all, later only what is new.</summary>
    /// <param name="onCar">As the game wrote it, with its own name for the car.</param>
    public string NameOf(SetupSheet onCar, DirectoryInfo folder)
    {
        if (_car != onCar.CarPath) _read.Clear();
        _car = onCar.CarPath;
        var (name, best, newest) = ("", Near, DateTime.MinValue);
        try
        {
            if (!folder.Exists) return "";
            foreach (var file in folder.EnumerateFiles("*.svm", SearchOption.AllDirectories))
            {
                if (SheetOf(file) is not { } sheet) continue;
                var alike = SetupShelf.Alike(sheet, onCar);
                if (alike > best || (alike == best && file.LastWriteTimeUtc > newest)) (name, best, newest) = (Path.GetFileNameWithoutExtension(file.Name), alike, file.LastWriteTimeUtc);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("looking for the name of a setup", error);
        }
        return name;
    }

    /// <summary>Null for the setups of other cars.</summary>
    private SetupSheet? SheetOf(FileInfo file)
    {
        if (_read.TryGetValue(file.FullName, out var known) && known.Written == file.LastWriteTimeUtc) return known.Sheet;
        try
        {
            var sheet = SheetIn(file, _car);
            if (sheet?.CarPath != _car) sheet = null;
            _read[file.FullName] = (file.LastWriteTimeUtc, sheet);
            return sheet;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Not a word in the log: the error names the file, and names of bought setups are written down nowhere.
            return null;
        }
    }

    /// <summary>Null when it is no setup. The game may write or replace the file meanwhile.</summary>
    /// <param name="car">Only one for this car: a driver can have a thousand for others, and looking for its name is much quicker than taking them all apart.</param>
    public static SetupSheet? SheetIn(FileInfo file, string car = "")
    {
        if (file.Length > LargestFile) return null;
        using var open = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var content = new byte[open.Length];
        open.ReadExactly(content);
        return content.AsSpan().IndexOf(Encoding.UTF8.GetBytes(car)) < 0 ? null : SvmFile.Read(content, "");
    }
}
