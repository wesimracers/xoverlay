using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>The driver makes his overlays larger: real windows, and the real mouse. "At 200 % it distorts": for a third of a second they were black, with the old picture in their corner.</summary>
[Collection(Alone.Name)]
public sealed partial class OverlayPullTests : IDisposable
{
    private const uint Down = 2, Up = 4;
    private const int All = 32646, Across = 32644, UpAndDown = 32645, FallingCorner = 32642, RisingCorner = 32643;
    /// <summary>Beside each other on the smallest screen that a test may meet.</summary>
    private static readonly (int X, int Y)[] Places = [(40, 40), (540, 40), (540, 190), (540, 260), (900, 330), (780, 330), (540, 330), (540, 500)];
    private readonly RaceState _race = new(NoKnowledge.Instance);
    private readonly RaceSimulator _simulator = new(DemoScript.Busy with { Player = 30 });
    private readonly Frame _frame = new();
    private readonly List<(string Id, Box Place, OverlaySettings Size)> _moved = [];
    private readonly AppSettings _settings = new();
    private readonly Overlay[] _overlays = [new StandingsOverlay(), new RelativeOverlay(), new InfoOverlay(), new WeatherOverlay(), new HeartOverlay(), new WindOverlay(), new FuelOverlay(), new TyresOverlay()];
    private readonly OverlayHost _host;
    private double _clock = 100;

    public OverlayPullTests()
    {
        _host = new OverlayHost(_overlays);
        _host.Attach(_race);
        _host.Moved += (id, place, _, size) => _moved.Add((id, place, (OverlaySettings)size));
        _simulator.RunUntil(300, 0.5, _frame, now => _race.Update(now, _simulator.Info));
        for (var i = 0; i < _overlays.Length; i++)
        {
            var one = _settings.EditOverlay(_overlays[i].Spec);
            (one.On, one.ShowInGarage, one.Placed, one.X, one.Y) = (true, true, true, Places[i].X, Places[i].Y);
        }
        _host.Apply(_settings);
    }

    public void Dispose()
    {
        Mouse(Up, 0, 0, 0, 0);
        _host.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_overlay_that_grows_shows_its_old_picture_until_it_has_the_new_one(bool drives)
    {
        Steps(20, drives);
        var before = _overlays.Select(overlay => Shown(overlay)).ToArray();
        // Through the round ones he sees the road.
        Assert.All(before, (shown, i) => Assert.True(shown.Unpainted == 0 || _overlays[i].Spec.SeeThrough));
        var larger = _settings.Copy();
        larger.MakeLarger(1.6f);
        _host.Apply(larger);
        var steps = 0;
        for (var grown = 0; grown < _overlays.Length; steps++)
        {
            grown = 0;
            for (var i = 0; i < _overlays.Length; i++)
            {
                var (size, unpainted) = Shown(_overlays[i]);
                Assert.True(unpainted == 0 || _overlays[i].Spec.SeeThrough, $"{_overlays[i].Spec.Title} after {steps} steps: {unpainted} empty pixels in {size}");
                if (size != before[i].Size) grown++;
            }
            Assert.True(steps < 20, $"only {grown} have grown");
            if (grown < _overlays.Length) Steps(1, drives);
        }
        Console.WriteLine($"driving {drives}: all {_overlays.Length} have grown after {steps - 1} steps");
    }

    [Fact]
    public void He_pulls_a_corner_with_the_mouse_and_all_of_it_follows()
    {
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[1];
        var start = Place(overlay);
        Assert.Equal(All, CursorAt(start.X + 60, start.Y + 40));
        Assert.Equal(FallingCorner, CursorAt(start.Right - 3, start.Bottom - 3));
        Mouse(Down, 0, 0, 0, 0);
        Steps(1);
        var widths = new List<int>();
        const int far = 120, down = 40;
        for (var pulled = 6; pulled <= far; pulled += 6)
        {
            Assert.NotEqual(0, SetCursorPos(start.Right - 3 + pulled, start.Bottom - 3 + (pulled * down / far)));
            Steps(1);
            var (size, unpainted) = Shown(overlay);
            Assert.Equal(0, unpainted);
            widths.Add(size.Width);
        }
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
        var to = Place(overlay);
        // It has followed with every step, and stands where he has let go of it.
        Assert.Equal(widths.Order(), widths);
        Assert.True(widths.Distinct().Count() > 12, string.Join(", ", widths));
        var (width, height) = Placement.Pull(start, Edges.Right | Edges.Bottom, far, down, new Box(0, 0, 4000, 4000), []);
        Assert.Equal((start.X, start.Y, width), (to.X, to.Y, to.Width));
        Assert.InRange(height - to.Height, -1, 12);
        var (id, place, saved) = Assert.Single(_moved);
        Assert.Equal((overlay.Spec.Id, to), (id, place));
        Assert.True(saved.TextSize > 1.2f * overlay.Spec.HundredPercent, $"{saved.TextSize}");
        // What is saved looks the same when he starts the app again.
        _settings.Change(overlay.Spec, Sim.None, known => known.SetSize(saved));
        _host.Apply(_settings);
        Steps(2);
        Assert.Equal((to.Width, to.Height), Shown(overlay).Size);
    }

    [Fact]
    public void The_edge_that_he_does_not_pull_stays_where_it_is_and_a_double_click_brings_the_start_size_back()
    {
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[6];
        var start = Place(overlay);
        foreach (var (x, y, cursor) in new[] { (start.X + 3, start.Y + (start.Height / 2), Across), (start.X + (start.Width / 2), start.Y + 2, UpAndDown), (start.Right - 3, start.Y + 2, RisingCorner) })
            Assert.Equal(cursor, CursorAt(x, y));
        Pull(start.X + 3, start.Y + (start.Height / 2), -57, 0);
        var wider = Place(overlay);
        Assert.Equal((start.Right, start.Y, Placement.Pull(start, Edges.Left, -57, 0, Screen, Others(overlay)).Width, start.Height), (wider.Right, wider.Y, wider.Width, wider.Height));
        Assert.True(wider.Width > start.Width + 40);
        Pull(wider.X + (wider.Width / 2), wider.Y + 2, 0, -40);
        var higher = Place(overlay);
        Assert.Equal((wider.X, wider.Bottom, wider.Width), (higher.X, higher.Bottom, higher.Width));
        var asked = Placement.Pull(wider, Edges.Top, 0, -40, Screen, Others(overlay)).Height;
        Assert.InRange(higher.Height, asked - 10, asked);
        Assert.True(higher.Height > wider.Height + 15);
        Assert.Equal(2, _moved.Count);
        Assert.False(_moved[^1].Size.IsStart(overlay.Spec));

        Steps(20);
        CursorAt(higher.X + (higher.Width / 2), higher.Y + (higher.Height / 2));
        for (var click = 0; click < 2; click++)
        {
            Mouse(Down, 0, 0, 0, 0);
            Mouse(Up, 0, 0, 0, 0);
        }
        Steps(3);
        Assert.Equal((start.Width, start.Height), Shown(overlay).Size);
        Assert.Equal(3, _moved.Count);
        Assert.True(_moved[^1].Size.IsStart(overlay.Spec));
    }

    /// <summary>Its numbers go on changing while he has it in his hand. With each new picture it must not jump back to where he has taken it.</summary>
    [Fact]
    public void What_he_moves_stays_under_the_mouse_while_it_is_painted_and_a_click_alone_moves_nothing()
    {
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[1];
        var start = Place(overlay);
        Pull(start.X + 60, start.Y + 40, 0, 0);
        Assert.Empty(_moved);
        // Not a double click.
        Steps(20);
        CursorAt(start.X + 60, start.Y + 40);
        Mouse(Down, 0, 0, 0, 0);
        Steps(1);
        Assert.NotEqual(0, SetCursorPos(start.X + 60 + 333, start.Y + 40 + 531));
        var there = Placement.Snap(start.Offset(333, 531), Screen, Others(overlay));
        for (var i = 0; i < 30; i++)
        {
            Steps(1);
            Assert.Equal(there, Place(overlay));
        }
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
        Assert.Equal((overlay.Spec.Id, there), (Assert.Single(_moved).Id, _moved[0].Place));
    }

    private void Pull(int x, int y, int dx, int dy)
    {
        CursorAt(x, y);
        Mouse(Down, 0, 0, 0, 0);
        Steps(1);
        Assert.NotEqual(0, SetCursorPos(x + dx, y + dy));
        Steps(2);
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
    }

    /// <summary>What the mouse looks like there. A window of the test before may still lie over the overlay for a moment.</summary>
    private int CursorAt(int x, int y)
    {
        var tries = 0;
        do
        {
            Assert.NotEqual(0, SetCursorPos(x, y));
            Steps(2);
            Assert.True(++tries < 150, $"Something else lies over the overlay at {x}, {y}");
        }
        while (WindowFromPoint((uint)x | ((long)y << 32)) is var under && !_overlays.Any(overlay => WindowOf(overlay) == under));
        var cursor = GetCursor();
        return ((int[])[All, Across, UpAndDown, FallingCorner, RisingCorner]).FirstOrDefault(id => User32.LoadCursor(0, id) == cursor);
    }

    /// <summary>In the time that they take in the app: what the mouse has done comes with the messages.</summary>
    private void Steps(int count, bool drives = false)
    {
        for (var i = 0; i < count; i++)
        {
            var until = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 30);
            _clock += 1 / 30.0;
            _simulator.Step(1 / 30.0, _frame);
            if (!drives) (_frame.Player.Driving, _frame.Player.Speed) = (false, float.NaN);
            _race.Update(_frame, _simulator.Info);
            do
            {
                Pump();
                Thread.Sleep(1);
            }
            while (Stopwatch.GetTimestamp() < until);
            _host.Step(_clock);
        }
    }

    private static void Pump()
    {
        while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
    }

    private static Box Screen => Windows.Screens.Primary(Windows.Screens.All()).Area;

    /// <summary>It snaps to their edges.</summary>
    private Box[] Others(Overlay overlay) => [.. _overlays.Where(other => other != overlay).Select(Place)];

    private static nint WindowOf(Overlay overlay) => User32.FindWindow("wesimracers.overlay", "wesimracers " + overlay.Spec.Title);

    private static Box Place(Overlay overlay)
    {
        Assert.NotEqual(0, User32.GetWindowRect(WindowOf(overlay), out var place));
        return new Box(place.Left, place.Top, place.Width, place.Height);
    }

    /// <summary>What stands on the screen, before and after Windows has asked for the rest of it. Our own black is never as dark as a pixel on which nothing was painted.</summary>
    private static ((int Width, int Height) Size, int Unpainted) Shown(Overlay overlay)
    {
        var unpainted = Look();
        Pump();
        return ((Place(overlay).Width, Place(overlay).Height), Math.Max(unpainted, Look()));

        int Look()
        {
            var (window, place) = (WindowOf(overlay), Place(overlay));
            using var seen = new Dib(place.Width, place.Height);
            var dc = User32.GetDC(window);
            Assert.True(Gdi32.BitBlt(seen.Dc, 0, 0, place.Width, place.Height, dc, 0, 0, Gdi32.SRCCOPY));
            _ = User32.ReleaseDC(window, dc);
            var count = 0;
            for (var y = 0; y < place.Height; y++)
                foreach (var pixel in seen.Surface.Row(y))
                    if ((pixel & 0xFFFFFF) == 0) count++;
            return count;
        }
    }

    [LibraryImport("user32")]
    private static partial nint GetCursor();

    /// <param name="at">X in the lower half and Y in the upper one.</param>
    [LibraryImport("user32")]
    private static partial nint WindowFromPoint(long at);

    [LibraryImport("user32")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32", EntryPoint = "mouse_event")]
    private static partial void Mouse(uint what, int x, int y, uint data, nuint extra);
}
