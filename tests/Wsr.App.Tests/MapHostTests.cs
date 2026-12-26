using System.Runtime.CompilerServices;
using Wsr.App.Host;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>The map in its own window, as it runs beside the game: thirty steps a second, and LMU has news of the cars five times in that second.</summary>
[Collection(Alone.Name)]
public sealed class MapHostTests
{
    /// <summary>The map, and what it has written last.</summary>
    private sealed class Watched : Overlay
    {
        private readonly MapOverlay _map = new();

        public DisplayList Last { get; private set; } = new();
        public override OverlaySpec Spec => _map.Spec;

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => _map.Measure(context, style);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
            _map.Compose(context, style, list);
            Last = list;
        }
    }

    private sealed class Track : IDisposable
    {
        private readonly RaceSimulator _simulator;
        private readonly Frame _frame = new();

        public Track(Sim game, string shape = "map", int width = 384, int height = 272)
        {
            _simulator = new RaceSimulator(DemoScript.Busy with { Sim = game, Player = 45 });
            _simulator.RunUntil(300, 0.25, _frame, now => Race.Update(now, _simulator.Info));
            Host = new OverlayHost([Map]);
            Host.Attach(Race);
            Host.Apply(new AppSettings { Overlays = { ["map"] = new OverlaySettings { On = true, Width = width, Height = height, Placed = true, X = 20, Y = 20, Options = { ["shape"] = shape } } } });
        }

        public RaceState Race { get; } = new(NoKnowledge.Instance);
        public Watched Map { get; } = new();
        public OverlayHost Host { get; }
        /// <summary>Readings of the game in a second.</summary>
        public double Readings { get; init; } = 60;
        public Action<Frame>? Edit { get; set; }

        /// <summary>The race goes on, and the host has its turn sixty times a second.</summary>
        public void Go(double seconds, Action? each = null)
        {
            var (clock, next) = (_frame.Clock, _frame.Clock);
            for (var end = clock + seconds; clock < end; clock += 1 / 60.0)
            {
                if (clock >= next - 0.0001)
                {
                    _simulator.Step(1 / Readings, _frame);
                    _frame.Clock = clock;
                    Edit?.Invoke(_frame);
                    Race.Update(_frame, _simulator.Info);
                    next += 1 / Readings;
                }
                Host.Step(clock);
                each?.Invoke();
            }
        }

        /// <summary>Of the last whole second.</summary>
        public int Pictures => Host.Costs.SingleOrDefault(cost => cost.Id == "map").Pictures;

        public void Dispose() => Host.Dispose();
    }

    [Theory]
    [InlineData(Sim.IRacing, "map", 60)]
    [InlineData(Sim.LeMansUltimate, "map", 60)]
    [InlineData(Sim.LeMansUltimate, "map", 5)]
    [InlineData(Sim.LeMansUltimate, "strip", 5)]
    public void The_cars_glide_in_thirty_pictures_a_second_however_rare_the_news_is(Sim game, string shape, double readings)
    {
        using var track = new Track(game, shape) { Readings = readings };
        track.Go(4);
        Assert.InRange(track.Pictures, 26, 31);
    }

    /// <summary>He sets the overlays to keep calm in corners. The map would stand still for seconds then, and jump.</summary>
    [Fact]
    public void In_a_corner_the_map_goes_on()
    {
        using var track = new Track(Sim.IRacing);
        var (busy, fewest) = (0, int.MaxValue);
        track.Edit = frame => (frame.Player.Brake, frame.Player.Throttle, frame.Player.Steering) = (0.9f, 0, 1.2f);
        track.Go(6, () =>
        {
            if (track.Race.Track.Busy && ++busy > 120) fewest = Math.Min(fewest, track.Pictures);
        });
        Assert.InRange(busy, 200, 400);
        Assert.InRange(fewest, 26, 31);
    }

    [Theory]
    [InlineData("map")]
    [InlineData("strip")]
    public void While_nobody_moves_nothing_is_painted(string shape)
    {
        using var track = new Track(Sim.LeMansUltimate, shape);
        track.Go(1);
        // Everything about the cars stays as it is, only that they were seen again.
        CarSample[] still = [.. track.Race.Frame.Cars];
        track.Edit = frame =>
        {
            for (var car = 0; car < frame.CarCount; car++) frame.Cars[car] = still[car] with { SeenAt = frame.SessionTime, Speed = 0 };
        };
        // Until the last one has got the sign of a car that stands on the road.
        track.Go(8);
        for (var second = 0; second < 3; second++)
        {
            track.Go(1.1);
            Assert.Equal(0, track.Pictures);
        }
    }

    /// <summary>The app has reached the limit that he has set for the processor.</summary>
    [Fact]
    public void Where_the_processor_has_a_limit_the_map_gets_slower()
    {
        using var track = new Track(Sim.IRacing);
        foreach (var (slower, pictures) in new[] { (1, 30), (2, 15), (4, 8), (1, 30) })
        {
            track.Host.Slower = slower;
            track.Go(3);
            Assert.InRange(track.Pictures, pictures - 3, pictures + 1);
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "Open")]
    private static extern ref Dictionary<nint, OverlayWindow> WindowsOf(OverlayWindow? window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_fonts")]
    private static extern ref FontSet FontsOf(OverlayHost host);

    /// <summary>Only the cars are painted anew, over a road that is kept. After minutes the window still shows exactly what a painter would paint who begins with an empty one.</summary>
    [Fact]
    public void After_thousands_of_pictures_the_window_shows_what_one_whole_picture_would()
    {
        using var track = new Track(Sim.LeMansUltimate) { Readings = 5 };
        var before = WindowsOf(null).Keys.ToHashSet();
        track.Go(60);
        var window = WindowsOf(null).Single(open => !before.Contains(open.Key)).Value;
        using var whole = new Surface(window.Surface.Width, window.Surface.Height);
        Painter.PaintAll(whole, track.Map.Last, FontsOf(track.Host));
        for (var y = 0; y < whole.Height; y++) Assert.True(whole.Row(y).SequenceEqual(window.Surface.Row(y)), $"row {y}");
    }
}
