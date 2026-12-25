using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.App.Tests;

/// <summary>What nobody needs costs nothing, and what is heavy does not come all at once.</summary>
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

    /// <summary>On an older Windows the app said "0.00 % processor" with every overlay on, and the driver's limit did nothing.</summary>
    [Fact]
    public void Work_that_is_done_between_two_looks_of_Windows_counts_too()
    {
        var (before, watch, worked) = (Usage.Worked, Stopwatch.StartNew(), 0);
        while (watch.Elapsed.TotalSeconds < 1)
        {
            Thread.Sleep(1);            // wakes with the clock of Windows
            for (var began = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(began).TotalMilliseconds < 2;) Thread.SpinWait(10);
            worked += 2;
        }
        // The threads of the tests work too, but no more than there are cores.
        Assert.InRange((Usage.Worked - before).TotalMilliseconds, worked / 2, watch.ElapsedMilliseconds * Environment.ProcessorCount);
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
}
