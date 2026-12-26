using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>
/// How overlays look while the driver moves them, and at their edges in every size. In the first version a name lay over the
/// first heading of Fuel, and half of Alerts was empty.
/// </summary>
public sealed class MovingTests
{
    private static readonly Box Screen = new(0, 0, 3440, 1440);
    /// <summary>Those of values and of headings at his text size.</summary>
    private static readonly SizedFont Font = CockpitStage.Font(11), Small = CockpitStage.Font(9);
    private static readonly Lazy<OverlayContext> Race = new(() => SampleRace.Make());

    // ---- frame and name ----

    [Theory]
    [InlineData(500, 500, 498, 498)]
    [InlineData(500, 0, 498, 48)]
    [InlineData(500, 1394, 498, 1392)]
    [InlineData(0, 0, 0, 48)]
    public void The_name_stands_above_and_at_the_upper_edge_of_the_screen_below(int x, int y, int left, int edge)
    {
        var overlay = new Box(x, y, 200, 46);
        var sign = MoveSign.Around(overlay, "Fuel", [Font], Screen, [overlay]);
        Assert.Equal((left, edge), (sign.Name.X, y == 0 ? sign.Name.Y : sign.Name.Bottom));
        Assert.False(sign.Name.IsEmpty || sign.Name.Overlaps(overlay));
        Assert.Equal(sign.Window, sign.Window.Intersect(Screen));
    }

    /// <summary>His own places: tables close above and beside each other, some of them at the very edge.</summary>
    [Fact]
    public void No_name_lies_on_any_overlay_or_on_another_name()
    {
        (string Name, Box Place)[] overlays =
        [
            ("Weather", new Box(0, 0, 280, 28)), ("Info", new Box(284, 0, 310, 28)), ("Standings", new Box(0, 43, 336, 340)), ("Fuel", new Box(421, 44, 205, 44)), ("Relative", new Box(340, 92, 434, 92)),
            ("Alerts", new Box(630, 44, 240, 44)), ("Tyres", new Box(0, 387, 160, 88)), ("Wind", new Box(164, 387, 74, 72)), ("Heart rate", new Box(242, 387, 58, 22)), ("Side bars", new Box(1650, 1000, 139, 63)),
        ];
        var taken = overlays.Select(overlay => overlay.Place).ToList();
        foreach (var (name, place) in overlays)
        {
            var sign = MoveSign.Around(place, name, [Font, Small], Screen, taken);
            Assert.False(sign.Name.IsEmpty, name);
            Assert.DoesNotContain(taken, other => other.Overlaps(sign.Name));
            Assert.Equal(sign.Name, sign.Name.Intersect(Screen));
            taken.Add(sign.Name);
        }
        // Closed in on all sides it has none: better no name than one over somebody's numbers.
        var small = new Box(500, 500, 40, 20);
        Assert.True(MoveSign.Around(small, "Heart rate", [Font, Small], Screen, [small, new Box(400, 400, 400, 98), new Box(400, 522, 400, 98), new Box(300, 400, 198, 300), new Box(542, 400, 300, 300)]).Name.IsEmpty);
    }

    [Fact]
    public void Nothing_of_the_overlay_is_covered()
    {
        var overlay = new Box(500, 500, 200, 46);
        var sign = MoveSign.Around(overlay, "Fuel", [Font], Screen, [overlay]);
        var list = new DisplayList();
        sign.Compose(list, "Fuel", Theme.Standard);
        using var surface = new Surface(list.Width, list.Height);
        Painter.PaintAll(surface, list, CockpitStage.Fonts);
        var inside = overlay.Offset(-sign.Window.X, -sign.Window.Y);
        var (covered, framed) = (0, 0);
        for (var y = 0; y < list.Height; y++)
            for (var x = 0; x < list.Width; x++)
                if (surface.Row(y)[x] != 0) (covered, framed) = inside.Contains(x, y) ? (covered + 1, framed) : (covered, framed + 1);
        Assert.Equal(0, covered);
        Assert.True(framed > 2 * (200 + 46) * 2);
        // It only moves along as long as the name stays on its side.
        var moved = overlay.Offset(7, 9);
        Assert.True(MoveSign.Around(moved, "Fuel", [Font], Screen, [moved]).LooksLike(sign));
        moved = overlay with { Y = 0 };
        Assert.False(MoveSign.Around(moved, "Fuel", [Font], Screen, [moved]).LooksLike(sign));
    }

    // ---- what stands in them ----

    /// <summary>All sizes that can be chosen, with little and with normal padding: no text touches an edge, neither while driving nor while he moves them.</summary>
    [Theory]
    [InlineData(0.6f, 1, 0.5f)]
    [InlineData(0.6f, 1.4f, 0.5f)]
    [InlineData(0.8f, 1, 0.5f)]
    [InlineData(0.8f, 1.4f, 0.5f)]
    [InlineData(0.8f, 1.4f, 1)]
    [InlineData(1, 1, 1)]
    [InlineData(1, 1.4f, 0.5f)]
    [InlineData(1.5f, 1, 0.5f)]
    [InlineData(1.5f, 1.4f, 1)]
    public void No_text_touches_the_edge_of_its_overlay(float text, float rows, float padding)
    {
        var (look, settings) = (new LookSettings { RowSpacing = rows, Padding = padding }, new OverlaySettings { TextSize = text });
        foreach (var moving in (bool[])[false, true])
        {
            Race.Value.Example = moving;
            foreach (var overlay in AllOverlays.Create())
            {
                // The chat shows as many lines as fit, and the upper one may be cut.
                if (overlay is ChatOverlay) continue;
                var list = CockpitStage.Draw(Race.Value, overlay, CockpitStage.Dress(overlay, Race.Value.Race.Info, 15, settings, look), new DisplayList());
                var inner = new Box(0, 0, list.Width, list.Height).Inset(2);
                foreach (ref readonly var command in list.Commands)
                    if (command.Kind == DrawKind.Text && CockpitStage.InkOf(list, command) is { IsEmpty: false } ink && ink.Intersect(inner) != ink) Assert.Fail($"{overlay.Spec.Title}, moving {moving}: \"{list.TextOf(command)}\" at {ink} in {list.Width} x {list.Height}");
            }
        }
    }

    [Fact]
    public void Alerts_shows_both_of_its_places_while_it_is_moved_and_nothing_while_nothing_is_wrong()
    {
        var stage = new CockpitStage();
        stage.Context.Example = true;
        var list = stage.Draw(new AlertsOverlay());
        Assert.Equal("CLOSING FAST | 0.9 s | BLUE FLAG", CockpitStage.TextsOf(list));
        // The two fills reach from the top to the bottom, but for a narrow gap.
        var filled = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Box.Width == list.Width).Sum(command => command.Box.Height);
        Assert.InRange(filled, list.Height - 4, list.Height);
        stage.Context.Example = false;
        Assert.Equal(0, stage.Draw(new AlertsOverlay()).Commands.Length);
    }

    /// <summary>With little padding and small letters the coloured part of a side bar had no width at all.</summary>
    [Fact]
    public void A_side_bar_has_its_colour_in_every_size()
    {
        foreach (var size in (float[])[0.6f, 0.8f, 1, 1.5f])
        {
            Race.Value.Example = true;
            var list = CockpitStage.Draw(Race.Value, new RadarOverlay(), CockpitStage.Dress(new RadarOverlay(), Race.Value.Race.Info, 15, new OverlaySettings { TextSize = size }, new LookSettings { Padding = 0.5f }), new DisplayList());
            Assert.Contains(list.Commands.ToArray(), command => command.Kind == DrawKind.Fill && command.Color == Theme.Standard.Caution && command.Box.Width >= 3);
        }
    }

    [Fact]
    public void The_tread_of_a_tyre_stands_in_the_middle_below_its_temperatures()
    {
        Race.Value.Example = true;
        var list = CockpitStage.Draw(Race.Value, new TyresOverlay(), CockpitStage.Dress(new TyresOverlay(), Race.Value.Race.Info), new DisplayList());
        var texts = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => (Text: list.TextOf(command).ToString(), Ink: CockpitStage.InkOf(list, command))).ToList();
        foreach (var (tread, middle) in (ReadOnlySpan<(string, string)>)[("74%", "91"), ("81%", "86"), ("88%", "85"), ("90%", "82")])
        {
            var (below, above) = (texts.Single(text => text.Text == tread).Ink, texts.First(text => text.Text == middle).Ink);
            Assert.InRange(Middle(below) - Middle(above), -6, 6);
            Assert.True(below.Y > above.Bottom);
        }

        static int Middle(Box box) => box.X + (box.Width / 2);
    }
}
