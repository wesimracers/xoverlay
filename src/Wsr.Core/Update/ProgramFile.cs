using Wsr.Core.Util;

namespace Wsr.Core.Update;

/// <summary>
/// The program file and what lies beside it. Windows lets a running program be renamed but not overwritten, and only names
/// change here, so no moment exists in which half a file stands in this place.
/// </summary>
public sealed class ProgramFile(string path)
{
    private readonly string _aside = Beside(path, "aside");

    public string Path { get; } = path;
    /// <summary>The version that is arriving.</summary>
    public string Next { get; } = Beside(path, "next");
    /// <summary>The version before this one, to go back to without internet. It is there as long as there is a way back.</summary>
    public string Previous { get; } = Beside(path, "previous");

    private static string Beside(string path, string name) => System.IO.Path.ChangeExtension(path, $".{name}.exe");

    /// <summary>The next version takes the place, the present one becomes the previous. When it fails, the present one stays.</summary>
    public void TakeNext() => Swap(Next, Previous);

    /// <summary>The previous version comes back.</summary>
    /// <param name="keep">The present one becomes the previous, so that both can change places again. Otherwise it is of no use and goes with the next <see cref="CleanUp"/>.</param>
    public void TakePrevious(bool keep)
    {
        Swap(Previous, _aside);
        if (keep && File.Exists(_aside)) SafeFile.Patiently(() => File.Move(_aside, Previous));
    }

    /// <summary>Removes what an interrupted or failed update has left.</summary>
    public void CleanUp()
    {
        foreach (var file in new[] { Next, _aside })
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // It still runs, or a virus scanner looks at it. The next start tries again.
            }
        }
    }

    private void Swap(string fresh, string old)
    {
        if (!File.Exists(fresh)) throw new FileNotFoundException("The other version is gone.");
        // A virus scanner may have taken the present one away.
        var here = File.Exists(Path);
        if (here) SafeFile.Patiently(() => File.Move(Path, old, overwrite: true));
        try
        {
            SafeFile.Patiently(() => File.Move(fresh, Path));
        }
        catch when (here)
        {
            SafeFile.Patiently(() => File.Move(old, Path));
            throw;
        }
    }
}
