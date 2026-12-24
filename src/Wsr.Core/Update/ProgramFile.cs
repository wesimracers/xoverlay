using Wsr.Core.Util;

namespace Wsr.Core.Update;

/// <summary>
/// The program file and what lies beside it. Windows lets a running program be renamed but not overwritten, and only names
/// change here, so no moment exists in which half a file stands in this place.
/// </summary>
public sealed class ProgramFile(string path)
{
    public string Path { get; } = path;
    /// <summary>The version that is arriving.</summary>
    public string Next { get; } = Beside(path, "next");
    /// <summary>The version before this one, to go back to without internet.</summary>
    public string Previous { get; } = Beside(path, "previous");

    private static string Beside(string path, string name) => System.IO.Path.ChangeExtension(path, $".{name}.exe");

    /// <summary>The next version takes the place, the present one becomes the previous. When it fails, everything is as before.</summary>
    public void TakeNext()
    {
        File.Delete(Previous);
        Swap(Next, Previous);
    }

    /// <summary>The previous version and the present one change places.</summary>
    public void TakePrevious()
    {
        var aside = Beside(Path, "aside");
        File.Delete(aside);
        Swap(Previous, aside);
        if (File.Exists(aside)) SafeFile.Patiently(() => File.Move(aside, Previous));
    }

    /// <summary>Removes what an interrupted update has left, and the previous version when nobody knows it any more.</summary>
    public void CleanUp(bool keepPrevious)
    {
        foreach (var file in (string[])[Next, Beside(Path, "aside"), .. keepPrevious ? Array.Empty<string>() : [Previous]])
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
        if (here) SafeFile.Patiently(() => File.Move(Path, old));
        try
        {
            SafeFile.Patiently(() => File.Move(fresh, Path));
        }
        catch when (here)
        {
            File.Move(old, Path);
            throw;
        }
    }
}
