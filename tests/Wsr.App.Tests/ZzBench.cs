using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.Core.Model;
using Wsr.Core.Review;

namespace Wsr.App.Tests;

public sealed class ZzBench(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Costs()
    {
        var frame = new Frame();
        frame.Clear();
        (frame.Sim, frame.PlayerIndex, frame.CarCount) = (Sim.IRacing, 0, 1);
        (frame.Player.Driving, frame.Player.Speed) = (true, 60);
        frame.Machine = MachineSample.Unknown with { FrameRate = 120, PageFaults = 2, ClockSkew = 0.004f };
        var watch = new HitchWatch();
        for (var round = 0; round < 3; round++)
        {
            var began = Stopwatch.GetTimestamp();
            for (var i = 0; i < 6_000_000; i++)
            {
                (frame.Clock, frame.SessionTime) = (frame.Clock + (1 / 60.0), frame.SessionTime + (1 / 60.0));
                frame.Cars[0].LapFraction = i % 6000 / 6000f;
                watch.Look(frame);
                if (i % 60 == 0) watch.Note(new OwnSecond(frame.Clock, 0.1f, 0.1f, 0, 0, 1));
            }
            output.WriteLine($"Look: {Stopwatch.GetElapsedTime(began).TotalMicroseconds / 6_000_000 * 1000:F1} ns per frame");
        }
        using var worker = new Worker();
        for (var round = 0; round < 3; round++)
        {
            var began = Stopwatch.GetTimestamp();
            for (var i = 0; i < 10_000; i++) _ = worker.Busy + GC.GetTotalPauseDuration() + Environment.CpuUsage.TotalTime;
            output.WriteLine($"three numbers: {Stopwatch.GetElapsedTime(began).TotalMicroseconds / 10_000:F2} us per second of racing");
            began = Stopwatch.GetTimestamp();
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 50; i++) Programs.Times();
            output.WriteLine($"list of programs: {Stopwatch.GetElapsedTime(began).TotalMilliseconds / 50:F2} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 50 / 1024} KB garbage, {Programs.Times().Count} names");
            began = Stopwatch.GetTimestamp();
            for (var i = 0; i < 10_000; i++) Smoothness.MemoryLoad();
            output.WriteLine($"memory: {Stopwatch.GetElapsedTime(began).TotalMicroseconds / 10_000:F2} us");
        }
    }
}
