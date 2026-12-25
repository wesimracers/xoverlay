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
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }
}
