using System.Diagnostics;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class SafeFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>At the start the app reads about twenty files. When Windows lets it into none of them, he must not wait two seconds for each.</summary>
    [Fact]
    public void A_folder_that_refuses_everything_costs_one_wait_and_not_twenty()
    {
        var files = Enumerable.Range(0, 8).Select(i => new FileStream(Path.Combine(_folder, $"{i}.json"), FileMode.Create, FileAccess.ReadWrite, FileShare.None)).ToList();
        var began = Stopwatch.GetTimestamp();
        foreach (var file in files) Assert.Null(SafeFile.Read(file.Name, bytes => bytes));
        Assert.InRange(Stopwatch.GetElapsedTime(began).TotalSeconds, 1.9, 4);
        files.ForEach(file => file.Dispose());
        Assert.NotNull(SafeFile.Read(files[0].Name, bytes => bytes));
    }

    /// <summary>A virus scanner looks into every new file, and lets go of it after a moment.</summary>
    [Fact]
    public void A_file_that_somebody_holds_for_a_moment_is_read_all_the_same()
    {
        var path = Path.Combine(_folder, "held.json");
        File.WriteAllText(path, "{}");
        var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        _ = Task.Delay(400).ContinueWith(_ => held.Dispose(), TaskScheduler.Default);
        Assert.Equal(2, SafeFile.Read(path, bytes => bytes)?.Length);
    }
}
