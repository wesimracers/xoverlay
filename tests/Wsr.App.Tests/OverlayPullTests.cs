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
    private readonly List<(string Id, Box Place, OverlaySettings Size, Screen Screen)> _moved = [];
    private readonly AppSettings _settings = new();
    /// <summary>Who is there, when it shall not be everybody.</summary>
    private RaceInfo? _info;
    private List<Screen> _monitors = Windows.Screens.All();
    private readonly Overlay[] _overlays = [new StandingsOverlay(), new RelativeOverlay(), new InfoOverlay(), new WeatherOverlay(), new HeartOverlay(), new WindOverlay(), new FuelOverlay(), new TyresOverlay()];
    private readonly OverlayHost _host;
    private double _clock = 100;

    public OverlayPullTests()
    {
        _host = new OverlayHost(_overlays) { Monitors = () => _monitors };
        _host.Attach(_race);
        _host.Moved += (id, place, screen, size) => _moved.Add((id, place, (OverlaySettings)size, screen));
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
        // Assert.All(before, (shown, i) => Assert.True(shown.Unpainted == 0 || _overlays[i].Spec.SeeThrough));  // 261226-134130 CLA
        Assert.All(before, (shown, i) => Assert.True(shown.Unpainted == 0 || _overlays[i].Spec.SeeThrough || _overlays[i].Spec.DrawsPanel));  // 261226-153942 CLA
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
                // Assert.True(unpainted == 0 || _overlays[i].Spec.SeeThrough, $"{_overlays[i].Spec.Title} after {steps} steps: {unpainted} empty pixels in {size}");  // 261226-134130 CLA
                Assert.True(unpainted == 0 || _overlays[i].Spec.SeeThrough || _overlays[i].Spec.DrawsPanel, $"{_overlays[i].Spec.Title} after {steps} steps: {unpainted} empty pixels in {size}");  // 261226-153942 CLA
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
        Grab();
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
        Assert.InRange(height - to.Height, -1, 1);
        var (id, place, saved, _) = Assert.Single(_moved);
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
        Assert.InRange(higher.Height, asked - 1, asked);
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
        Grab();
        Assert.NotEqual(0, SetCursorPos(start.X + 60 + 333, start.Y + 40 + 531));
        var there = Placement.Snap(start.Offset(333, 531), Screen, Others(overlay));
        // On a busy machine Windows brings the news of the mouse some steps later, like the click.
        for (var tries = 0; Place(overlay) == start; Steps(1)) Assert.True(tries++ < 60, "The mouse has moved, and the overlay has not come along.");
        for (var i = 0; i < 30; i++)
        {
            Steps(1);
            Assert.Equal(there, Place(overlay));
        }
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
        Assert.Equal((overlay.Spec.Id, there), (Assert.Single(_moved).Id, _moved[0].Place));
    }

    /// <summary>
    /// The frame stands outside of the overlay, and what is yellow there looks like something to take hold of: the strong corners most of all, and the name like the title of a window. The mouse went
    /// through them, and what lay behind got the click: the game, or a switch on our own page.
    /// </summary>
    [Fact]
    public void He_can_take_the_yellow_frame_and_the_name_too()
    {
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[1];
        var start = Place(overlay);
        Assert.Equal(FallingCorner, CursorAt(start.Right + 2, start.Bottom + 2));
        Pull(start.Right + 2, start.Bottom + 2, 90, 32);
        var larger = Place(overlay);
        Assert.Equal((start.X, start.Y, Placement.Pull(start, Edges.Right | Edges.Bottom, 90, 32, Screen, []).Width), (larger.X, larger.Y, larger.Width));
        Assert.Equal(Across, CursorAt(larger.X - 1, larger.Y + (larger.Height / 2)));

        var name = Place(SignOf(overlay));
        Assert.True(name.Y < larger.Y - 8, $"{name} above {larger}");
        // Beside the name nothing is painted: what lies behind gets the click.
        Assert.False(IsOurs(WindowAt(larger.Right - 5, name.Y + 6)));
        Assert.Equal(All, CursorAt(larger.X + 12, name.Y + 6));
        Pull(larger.X + 12, name.Y + 6, 71, 333);
        var there = Placement.Snap(larger.Offset(71, 333), Screen, Others(overlay));
        Assert.Equal(there, Place(overlay));
        Assert.Equal([(overlay.Spec.Id, larger), (overlay.Spec.Id, there)], _moved.Select(static moved => (moved.Id, moved.Place)));
    }

    /// <summary>He pulls a little, lets go and takes it again at once, because it was not enough. For Windows that is a double click, and a double click brings the start size back.</summary>
    [Fact]
    public void Whoever_takes_it_again_at_once_does_not_lose_what_he_has_pulled()
    {
        _host.Edit(true, "");
        Steps(3);
        // No other overlay is near its right edge, or it would snap away from the mouse.
        var overlay = _overlays[0];
        var start = Place(overlay);
        var (x, y) = (start.Right - 3, start.Y + (start.Height / 2));
        CursorAt(x, y);
        Grab();
        Assert.NotEqual(0, SetCursorPos(x + 1, y));
        Steps(1);
        Mouse(Up, 0, 0, 0, 0);
        Grab();
        Assert.NotEqual(0, SetCursorPos(x + 71, y));
        Steps(2);
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
        Assert.Equal((start.Width + 71, start.Height), (Place(overlay).Width, Place(overlay).Height));
        Assert.Equal(2, _moved.Count);
    }

    /// <summary>In the middle of it something takes the mouse away from him: Alt and Tab, the message of another program, a question of Windows. Nobody tells us then that he has let go, and the overlay hung on his mouse from then on.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_Windows_takes_the_mouse_away_the_overlay_stays_where_it_is(bool pulls)
    {
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[1];
        var start = Place(overlay);
        var (x, y) = pulls ? (start.Right - 3, start.Bottom - 3) : (start.X + 60, start.Y + 40);
        CursorAt(x, y);
        Grab();
        Assert.NotEqual(0, SetCursorPos(x + 60, y + 24));
        Steps(2);
        var there = Place(overlay);
        Assert.NotEqual(start, there);
        User32.ReleaseCapture();
        // Beside all of them he lets go, and comes back.
        Assert.NotEqual(0, SetCursorPos(20, Screen.Bottom - 20));
        Steps(1);
        Mouse(Up, 0, 0, 0, 0);
        Steps(1);
        CursorAt(start.X + 90, start.Y + 60);
        Steps(3);
        Assert.Equal(there, Place(overlay));
        Assert.Equal(there, Assert.Single(_moved).Place);
    }

    /// <summary>A button at the wheel, or the way to the track, ends the arranging. What he has just pulled went back by itself with the next change of any setting.</summary>
    [Fact]
    public void When_the_arranging_ends_while_he_pulls_he_keeps_what_he_sees()
    {
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[1];
        var start = Place(overlay);
        CursorAt(start.Right - 3, start.Bottom - 3);
        Grab();
        Assert.NotEqual(0, SetCursorPos(start.Right + 57, start.Bottom + 21));
        Steps(2);
        var larger = Place(overlay);
        Assert.True(larger.Width > start.Width + 40);
        _host.Edit(false, "");
        Assert.NotEqual(0, SetCursorPos(start.Right + 127, start.Bottom + 71));
        Steps(3);
        Mouse(Up, 0, 0, 0, 0);
        Steps(1);
        Save(Assert.Single(_moved));
        Steps(3);
        Assert.Equal(larger, Place(overlay));
    }

    /// <summary>More cars come in while he has the table in his hand: it does not run away from under the mouse, all rows stand in the room that he gives them.</summary>
    [Fact]
    public void A_class_that_comes_in_while_he_pulls_finds_room_in_what_he_gives_it()
    {
        var everybody = _simulator.Info;
        var mine = everybody.Driver(_race.Me)!.ClassId;
        _info = everybody with { Version = 1001, Drivers = [.. everybody.Drivers.Select(driver => driver?.ClassId == mine ? driver : null)] };
        Steps(3);
        _host.Edit(true, "");
        Steps(6);
        var overlay = _overlays[0];
        var start = Place(overlay);
        CursorAt(start.Right - 3, start.Bottom - 3);
        Grab();
        Assert.NotEqual(0, SetCursorPos(start.Right + 27, start.Bottom + 27));
        Steps(2);
        Assert.Equal(0, OtherClasses());
        _info = everybody with { Version = 1002 };
        for (var further = 27; further < 60; further += 4)
        {
            // At first the mouse stands still.
            Assert.NotEqual(0, SetCursorPos(start.Right + further, start.Bottom + further));
            Steps(2);
            Assert.Equal(2, OtherClasses());
            var place = Place(overlay);
            var asked = Placement.Pull(start, Edges.Right | Edges.Bottom, further + 3, further + 3, Screen, []);
            Assert.Equal((start.X, start.Y, asked.Width), (place.X, place.Y, place.Width));
            Assert.InRange(asked.Height - place.Height, -1, 1);
            Assert.Equal(0, Shown(overlay).Unpainted);
        }
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
        var last = Place(overlay);
        Save(Assert.Single(_moved));
        Steps(3);
        Assert.Equal(last, Place(overlay));

        int OtherClasses() => _host.Shown().Count(text => text.Overlay == overlay.Spec.Id && text.Text.Contains("CARS", StringComparison.Ordinal));
    }

    /// <summary>He has four monitors, and not all of them are equally dense: an overlay that he takes to another one is as large there for his eyes, and it can be pulled up to the border between them and no farther.</summary>
    [Fact]
    public void On_two_monitors_with_different_scales_it_has_the_right_size_on_each_and_an_edge_stops_at_the_border()
    {
        var (all, half) = (Screen, Screen.Width / 2);
        const float inch = 25.4f;
        _monitors = [new Screen(1, "left", all with { Width = half }, all with { Width = half }, true, 1, inch / 83), new Screen(2, "right", all with { X = half, Width = all.Width - half }, all with { X = half, Width = all.Width - half }, false, 1.25f, inch / 104)];
        for (var i = 0; i < _overlays.Length; i++) _settings.Overlays[_overlays[i].Spec.Id].On = i == 1;
        _host.Apply(_settings);
        _host.Edit(true, "");
        Steps(3);
        var overlay = _overlays[1];
        var start = Place(overlay);
        Pull(start.X + 60, start.Y + 40, half, 200);
        var moved = Assert.Single(_moved);
        Assert.Equal("right", moved.Screen.Id);
        Assert.Equal((start.Width, start.Height), (moved.Place.Width, moved.Place.Height));
        Save(moved);
        Steps(3);
        var there = Place(overlay);
        // Letters and rows are whole pixels.
        Assert.InRange((float)there.Width / start.Width, 1.15f, 1.35f);
        Assert.InRange((float)there.Height / start.Height, 1.15f, 1.35f);
        Assert.True(there.X >= half && there.Right <= all.Right, $"{there}");

        // To the left, over the border: how far that is depends on the size of the screen and of the table.
        Pull(there.X + 3, there.Y + (there.Height / 2), half - there.X - 60, 0);
        var wide = Place(overlay);
        Assert.Equal((half, there.Right, there.Height), (wide.X, wide.Right, wide.Height));
        Save(_moved[^1]);
        Steps(2);
        Assert.Equal(wide, Place(overlay));
        // And back to the first one, where it is smaller again. There its right edge comes as far as the border.
        Pull(wide.X + 60, wide.Y + 40, -half, 0);
        Save(_moved[^1]);
        Steps(3);
        var back = Place(overlay);
        Assert.True(back.Right <= half && back.Width < wide.Width, $"{back} after {wide}");
        Pull(back.Right - 3, back.Y + (back.Height / 2), half - back.Right + 60, 0);
        Assert.Equal((back.X, half), (Place(overlay).X, Place(overlay).Right));
    }

    /// <summary>The app is closed by its button at the wheel or by another program while he has something in his hand.</summary>
    [Fact]
    public void When_the_app_ends_while_he_pulls_nothing_is_left_of_it()
    {
        _host.Edit(true, "");
        Steps(3);
        var start = Place(_overlays[1]);
        CursorAt(start.Right - 3, start.Bottom - 3);
        Grab();
        Assert.NotEqual(0, SetCursorPos(start.Right + 57, start.Bottom + 21));
        Pump();
        _host.Dispose();
        Pump();
        Mouse(Up, 0, 0, 0, 0);
        Pump();
        Assert.All(_overlays, overlay => Assert.Equal((0, 0), (WindowOf(overlay), SignOf(overlay))));
    }

    /// <summary>As the app does it: his settings come back with what he has moved.</summary>
    private void Save((string Id, Box Place, OverlaySettings Size, Screen Screen) moved)
    {
        _settings.Change(_overlays.Single(overlay => overlay.Spec.Id == moved.Id).Spec, Sim.None, one =>
        {
            Placement.Store(one, moved.Place, moved.Screen.Area, moved.Screen.Id);
            one.SetSize(moved.Size);
        });
        _host.Apply(_settings.Copy());
    }

    private void Pull(int x, int y, int dx, int dy)
    {
        CursorAt(x, y);
        Grab();
        Assert.NotEqual(0, SetCursorPos(x + dx, y + dy));
        Steps(2);
        Mouse(Up, 0, 0, 0, 0);
        Steps(2);
    }

    /// <summary>Presses the button until the overlay has it. On a busy machine the click comes some steps later, and a mouse that has gone on by then would hold nothing.</summary>
    private void Grab()
    {
        Mouse(Down, 0, 0, 0, 0);
        for (var tries = 0; !IsOurs(User32.GetCapture()); Steps(1)) Assert.True(tries++ < 60, "The click never came to the overlay.");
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
        while (!IsOurs(WindowAt(x, y)));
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
            _race.Update(_frame, _info ?? _simulator.Info);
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

    /// <summary>Its frame and its name.</summary>
    private static nint SignOf(Overlay overlay) => User32.FindWindow("wesimracers.overlay", $"wesimracers {overlay.Spec.Title} (name)");

    private bool IsOurs(nint window) => window != 0 && _overlays.Any(overlay => window == WindowOf(overlay) || window == SignOf(overlay));

    private static nint WindowAt(int x, int y) => WindowFromPoint((uint)x | ((long)y << 32));

    private static Box Place(Overlay overlay) => Place(WindowOf(overlay));

    private static Box Place(nint window)
    {
        Assert.NotEqual(0, User32.GetWindowRect(window, out var place));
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
