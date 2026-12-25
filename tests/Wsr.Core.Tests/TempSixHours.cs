using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Games;
using Wsr.Core.Util;
using Wsr.Tests;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class TempSixHours(ITestOutputHelper output) : WithFolder
{
    [Fact]
    public void Six_hours()
    {
        var clock = new FakeTime();
        var hours = double.Parse(Environment.GetEnvironmentVariable("HOURS") ?? "0.2");
        var most = int.Parse(Environment.GetEnvironmentVariable("MOST") ?? "5000");
        var folder = Path.Combine(_folder, "debug");
        foreach (var on in hours > 1 ? new[] { true } : new[] { false, true })
        {
            var evening = new IRacingEvening(DemoScript.Busy with { RaceSeconds = (float)(hours * 3600) + 600 });
            using var book = new DebugBook(folder, RunAtOnce.Instance, clock);
            if (on) book.Set(true, most);
            var (inBook, start, cpu) = (0L, Stopwatch.GetTimestamp(), Process.GetCurrentProcess().TotalProcessorTime);
            var (longest, texts, memory) = (0.0, 0.0, 0L);
            for (var end = evening.Simulator.Time + (hours * 3600); evening.Simulator.Time < end;)
            {
                var result = evening.Step(1 / 20.0);
                clock.Advance(1 / 20.0);
                if (evening.Simulator.Time > texts)
                {
                    // the results change once a second or so
                    texts = evening.Simulator.Time + 2;
                    evening.Game.WriteText(evening.Text());
                }
                var before = Stopwatch.GetTimestamp();
                book.Look(evening.Reader, result == ReadResult.Fresh);
                book.Follow(evening.Race, static () => []);
                var took = Stopwatch.GetTimestamp() - before;
                inBook += took;
                longest = Math.Max(longest, took * 1000.0 / Stopwatch.Frequency);
            }
            GC.Collect();
            memory = GC.GetTotalMemory(true);
            output.WriteLine($"{(on ? "on" : "off")}: {hours} h, in the book {inBook * 1000.0 / Stopwatch.Frequency / hours / 3600:F3} ms per second, longest call {longest:F1} ms, whole {Stopwatch.GetElapsedTime(start).TotalSeconds:F0} s, managed memory {memory / 1048576.0:F1} MB, state {book.State}");
            if (on) foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.FullName)) output.WriteLine($"  {file.Length,12} {file.FullName[folder.Length..]}");
        }
    }
}
