using System.Diagnostics;
using System.Security.Principal;
using Wsr.App.Host;

namespace Wsr.App.Tests;

/// <summary>For one trial on the build machine.</summary>
public sealed class Trial
{
    [Fact]
    public void How_long_a_big_folder_takes()
    {
        var folder = Path.Combine(Path.GetTempPath(), "wsr-trial-" + Guid.NewGuid().ToString("N"));
        var me = WindowsIdentity.GetCurrent().User!.Value;
        DataHome.Allow(folder, [me]);
        for (var i = 0; i < 4000; i++)
        {
            var one = Directory.CreateDirectory(Path.Combine(folder, "knowledge", $"track{i % 80}", $"car{i % 40}"));
            File.WriteAllText(Path.Combine(one.FullName, $"{i}.json"), "x");
        }
        var watch = Stopwatch.StartNew();
        DataHome.Allow(folder, [me]);
        File.WriteAllText(Environment.GetEnvironmentVariable("SAID")!, $"4000 files take {watch.ElapsedMilliseconds} ms");
        Directory.Delete(folder, recursive: true);
    }
}
