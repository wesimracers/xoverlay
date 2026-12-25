using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>What is off costs nothing, and the driver can see what the rest costs.</summary>
[Collection(WholeRaces.Name)]
public sealed class LightnessTests
{
    [Fact]
    public void When_nobody_needs_the_numbers_the_race_thread_takes_it_easy()
    {
        var overlays = new OverlayHost([new FuelOverlay()]);
        using var loop = new RaceLoop([new DemoReader(DemoScript.Dry, startAt: 100)], NoKnowledge.Instance, RunAtOnce.Instance, overlays);
        Switch(on: false);
        loop.Start();
        Assert.InRange(FramesPerSecond(), 30, 70);      // the recorder may want every one
        loop.IsWatched = false;
        Assert.InRange(FramesPerSecond(), 3, 6);
        Switch(on: true);
        Assert.InRange(FramesPerSecond(), 30, 70);
        Switch(on: false);
        Assert.InRange(FramesPerSecond(), 3, 6);
        loop.Follow(_ => { });                          // the engineer
        Assert.InRange(FramesPerSecond(), 30, 70);

        void Switch(bool on) => loop.Post(() => overlays.Apply(new AppSettings { Overlays = { ["fuel"] = new OverlaySettings { On = on } } }));

        // The second in which it changes does not count.
        double FramesPerSecond()
        {
            for (var (watch, seen) = (Stopwatch.StartNew(), new HashSet<LoopStatus>()); seen.Count < 4 || !loop.Status.Connected || loop.Status.FramesPerSecond > 100; seen.Add(loop.Status))
            {
                Assert.True(watch.Elapsed.TotalSeconds < 60, $"no steady pace: {loop.Status}");
                Thread.Sleep(20);
            }
            return loop.Status.FramesPerSecond;
        }
    }

    [Fact]
    public void Write_everything_down_notes_what_the_app_costs_and_what_is_no_longer_well()
    {
        var lines = new ConcurrentQueue<string>();
        using var worker = new Worker();
        var overlays = new OverlayHost([new FuelOverlay()]);
        using var loop = new RaceLoop([new DemoReader(DemoScript.Dry, startAt: 100)], NoKnowledge.Instance, worker, overlays);
        loop.Post(() => overlays.Apply(new AppSettings { Overlays = { ["fuel"] = new OverlaySettings { On = true } } }));
        loop.Start();
        for (var watch = Stopwatch.StartNew(); !loop.Status.Driving || !overlays.Costs.Any(); Thread.Sleep(50)) Assert.True(watch.Elapsed.TotalSeconds < 60, "the race does not begin");
        var (diary, usage) = (new CostDiary(loop, overlays, worker), new Usage());
        Log.Written += lines.Enqueue;
        try
        {
            for (var second = 0; second < 12; second++)
            {
                usage.Measure(new LimitSettings(), catchesUp: false, drives: true);
                diary.Note(usage, [new PartStatus("Chat", second < 6 ? Health.Good : Health.Attention, "The channel of somebody is not there.")]);
            }
        }
        finally
        {
            Log.Written -= lines.Enqueue;
        }
        var cost = Assert.Single(lines, line => line.Contains("cost: processor", StringComparison.Ordinal));
        Assert.Matches(@"memory [1-9]\d* MB, \d+ frames/s, slowest step \d+\.\d ms, .* overlays in ms/s: fuel \d+\.\d\d$", cost);
        Assert.Equal(["Chat: Good", "Chat: Attention"], lines.Where(line => line.Contains("Chat", StringComparison.Ordinal)).Select(line => line[line.IndexOf("Chat", StringComparison.Ordinal)..]));
        Assert.DoesNotContain(lines, line => line.Contains("somebody", StringComparison.Ordinal));
    }
}
