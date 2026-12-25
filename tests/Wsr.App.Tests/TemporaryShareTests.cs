using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>What the first start does with the folder that stands in InputForge's file.</summary>
public sealed class TemporaryShareTests
{
    [Fact]
    public void The_first_start_looks_into_the_folder()
    {
        var lines = new List<string>();
        var watch = Stopwatch.StartNew();
        foreach (var folder in new OldApps(_ => default, _ => { }).Folders)
        {
            watch.Restart();
            var found = OldFiles.Read(folder);
            lines.Add($"{(folder.StartsWith(@"\\", StringComparison.Ordinal) ? folder : "~" + Path.GetFileName(folder))}: {(found is null ? "nothing" : "read " + found.Overlay.Length + " letters")} after {watch.Elapsed.TotalSeconds:F1} s");
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("REPORT")!, lines);
    }
}
