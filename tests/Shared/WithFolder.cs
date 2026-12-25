namespace Wsr.Tests;

/// <summary>Tests that need a folder. Every one gets its own, and it goes with the test.</summary>
public abstract class WithFolder : IDisposable
{
    private protected readonly string _folder = Directory.CreateTempSubdirectory("wsr-").FullName;

    /// <summary>A place where nothing can be written: a file lies where the folder should be.</summary>
    private protected string RefusingDisk()
    {
        var file = Path.Combine(_folder, "refuses");
        File.WriteAllText(file, "");
        return file;
    }

    public virtual void Dispose()
    {
        // The virus scanner of Windows may look into a new file for a moment longer than the test needed it.
        for (var tries = 1; Directory.Exists(_folder); tries++)
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (Exception fault) when (tries < 20 && fault is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        GC.SuppressFinalize(this);
    }
}
