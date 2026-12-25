namespace Wsr.Tests;

/// <summary>Tests that need a folder. Every one gets its own, and it goes with the test.</summary>
public abstract class WithFolder : IDisposable
{
    private protected readonly string _folder = Directory.CreateTempSubdirectory("wsr-").FullName;

    public virtual void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        GC.SuppressFinalize(this);
    }
}
