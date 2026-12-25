using System.Collections.Concurrent;
using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>What is off costs nothing, and the driver can see what the rest costs.</summary>
[Collection(Alone.Name)]
public sealed class LightnessTests
{
    [Fact]
    public void When_nobody_needs_the_numbers_the_race_thread_takes_it_easy()
    {
        var overlays = new OverlayHost([new FuelOverlay()]);
        using var loop = new RaceLoop([new DemoReader(DemoScript.Dry, startAt: 100)], NoKnowledge.Instance, RunAtOnce.Instance, overlays);
        Switch(on: false);
        loop.Start();
        Assert.True(IsQuick());         // the recorder may want every picture
        loop.IsWatched = false;
        Assert.False(IsQuick());
        Switch(on: true);
        Assert.True(IsQuick());
        Switch(on: false);
        Assert.False(IsQuick());
        loop.Follow(_ => { });          // the engineer
        Assert.True(IsQuick());

        // Five per second or sixty, and half of that beside a full processor.
        bool IsQuick() => FramesPerSecond() > 10;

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

    /// <summary>Heavy tables that are all due at once used to hold up the race thread together, on a slow PC for several milliseconds.</summary>
    [Fact]
    public void Heavy_overlays_come_one_after_the_other_and_the_quick_ones_never_wait_for_them()
    {
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(DemoScript.Dry), new Frame());
        var quick = new Busy("quick", 30, milliseconds: 0);
        Busy[] heavy = [new("one", 2, 3), new("two", 2, 3), new("three", 1, 3)];
        using var host = new OverlayHost([heavy[0], quick, heavy[1], heavy[2]]);
        host.Attach(race);
        host.Apply(new AppSettings { Overlays = ((Overlay[])[quick, .. heavy]).ToDictionary(overlay => overlay.Spec.Id, _ => new OverlaySettings { On = true }) });
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        const int steps = 90;
        var most = 0;
        for (var step = 1; step <= steps; step++)
        {
            var before = heavy.Sum(overlay => overlay.Painted);
            host.Step((step + 0.5) / 30);
            most = Math.Max(most, heavy.Sum(overlay => overlay.Painted) - before);
        }
        Assert.Equal(1, most);
        Assert.InRange(quick.Painted, steps - 3, steps);
        Assert.InRange(heavy[0].Painted, 5, 7);
        Assert.InRange(heavy[1].Painted, 5, 7);
        Assert.InRange(heavy[2].Painted, 3, 4);
    }

    /// <summary>An overlay that needs so long for its picture.</summary>
    private sealed class Busy(string id, int rate, double milliseconds) : Overlay
    {
        public int Painted { get; private set; }
        public override OverlaySpec Spec { get; } = new() { Id = id, Title = id, Purpose = "", Rate = rate, OnByDefault = true, HoldsWhenBusy = false, FreeSize = (40, 20) };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (40, 20);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            Painted++;
            for (var watch = Stopwatch.StartNew(); watch.Elapsed.TotalMilliseconds < milliseconds;) Thread.SpinWait(50);
            list.Fill(new Box(Painted % 30, 0, 5, 5), style.Theme.Text);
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
