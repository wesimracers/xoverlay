using System.Diagnostics;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class DayOneSearch(ITestOutputHelper output)
{
    [Fact]
    public void Evenings()
    {
        var wanted = (Environment.GetEnvironmentVariable("EVENINGS") ?? "1-3").Split('-');
        var (bad, longest) = (new List<(int, string)>(), 0.0);
        var all = Stopwatch.StartNew();
        Parallel.For(int.Parse(wanted[0]), int.Parse(wanted[1]) + 1, new ParallelOptions { MaxDegreeOfParallelism = 4 }, evening =>
        {
            var time = Stopwatch.StartNew();
            using var test = new DayOneEveningTests();
            try
            {
                test.Whatever_happens_on_an_evening_nothing_is_made_up(evening);
            }
            catch (Exception error)
            {
                lock (bad) bad.Add((evening, error.Message.ReplaceLineEndings(" ")));
            }
            lock (bad) longest = Math.Max(longest, time.Elapsed.TotalSeconds);
        });
        output.WriteLine($"{bad.Count} bad, {all.Elapsed.TotalSeconds:F0} s, the longest {longest:F1} s");
        foreach (var (evening, message) in bad.OrderBy(one => one.Item1)) output.WriteLine($"BAD {evening}: {message}");
    }
}
