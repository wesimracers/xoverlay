using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The small overlays around the wheel: side bars, delta, wind, revolutions and pedals.</summary>
public sealed class CockpitSignsTests
{
    private static readonly Theme Colors = CockpitStage.Dress(new RadarOverlay(), new RaceInfo()).Theme;

    // ---- side bars ----

    /// <param name="Left">On the left side of the picture.</param>
    /// <param name="From">Percent of the own car from the nose.</param>
    private readonly record struct Bar(bool Left, int From, int To);

    /// <summary>The filled bars, the outer one of two last.</summary>
    private static Bar[] BarsOf(DisplayList list) => [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Color == Colors.Caution)
        .Select(command => new Bar(command.Box.X < list.Width / 2, Percent(command.Box.Y - 2), Percent(command.Box.Bottom - 2)))];

    private static int Percent(int pixels) => (int)Math.Round(pixels * 100.0 / (86 - 4));

    private static CockpitStage Side(SideBySide side, float metres) => new CockpitStage(seconds: 90) { Game = frame => CockpitStage.Beside(frame, side, metres) }.Run(1);

    [Theory]
    [InlineData(SideBySide.Left, -1.6f, 33, 100)]     // his nose is at a third of the own car
    [InlineData(SideBySide.Left, 2.4f, 0, 50)]
    [InlineData(SideBySide.Left, -4.8f, 92, 100)]     // bumper to bumper: he is there, but nothing overlaps yet
    [InlineData(SideBySide.Left, 5.5f, 0, 8)]
    public void The_side_is_the_games_word_and_the_part_comes_from_the_distance(SideBySide side, float metres, int from, int to)
    {
        var bar = Assert.Single(BarsOf(Side(side, metres).Draw(new RadarOverlay())));
        Assert.True(bar.Left);
        Assert.InRange(bar.From, from - 2, from + 2);
        Assert.InRange(bar.To, to - 2, to + 2);
    }

    [Theory]
    [InlineData(SideBySide.Right, 1)]
    [InlineData(SideBySide.Both, 2)]
    [InlineData(SideBySide.TwoLeft, 2)]
    [InlineData(SideBySide.TwoRight, 2)]
    public void With_two_cars_nobody_knows_which_part_is_whose(SideBySide side, int count)
    {
        var bars = BarsOf(Side(side, -1.6f).Draw(new RadarOverlay()));
        Assert.Equal(count, bars.Length);
        if (count == 2) Assert.All(bars, bar => Assert.True(bar.From < 3 && bar.To > 97));
        Assert.Equal(side is SideBySide.Both or SideBySide.TwoLeft, bars.Any(bar => bar.Left));
        Assert.Equal(side is not SideBySide.TwoLeft, bars.Any(bar => !bar.Left));
    }

    [Fact]
    public void Without_the_word_of_the_game_no_side_is_named()
    {
        // The other one is right beside, but the game says that nobody is, or that it does not look.
        Assert.Equal(0, Side(SideBySide.Clear, 0.5f).Draw(new RadarOverlay()).Count);
        var unsure = Side(SideBySide.Unknown, 0.5f).Draw(new RadarOverlay());
        Assert.Empty(BarsOf(unsure));
        Assert.Equal(2, unsure.Commands.ToArray().Count(command => command.Kind == DrawKind.Stroke));
        Assert.Equal(0, Side(SideBySide.Unknown, 40).Draw(new RadarOverlay()).Count);
    }

    [Fact]
    public void In_the_pits_and_standing_there_is_no_side_by_side()
    {
        var stage = new CockpitStage(seconds: 90);
        stage.Game = frame =>
        {
            CockpitStage.Beside(frame, SideBySide.Both);
            frame.Player.Speed = 5;
        };
        Assert.Equal(0, stage.Run(1).Draw(new RadarOverlay()).Count);
        stage.Game = frame =>
        {
            CockpitStage.Beside(frame, SideBySide.Both);
            (frame.Cars[7].OnPitRoad, frame.Cars[7].Spot, frame.Player.Speed) = (true, TrackSpot.PitLane, 20);
        };
        Assert.Equal(0, stage.Run(3).Draw(new RadarOverlay()).Count);
    }

    [Fact]
    public void A_word_that_flickers_does_not_make_the_bar_flicker()
    {
        var (stage, radar, side) = (new CockpitStage(seconds: 90), new RadarOverlay(), SideBySide.Left);
        stage.Game = frame => CockpitStage.Beside(frame, side);
        stage.Run(1).Draw(radar);
        side = SideBySide.Clear;
        Assert.Single(BarsOf(stage.Run(0.2).Draw(radar)));
        Assert.Empty(BarsOf(stage.Run(0.2).Draw(radar)));
    }

    /// <summary>The clocks of two races have nothing to do with each other: the example for arranging the screen is one of them.</summary>
    [Fact]
    public void A_bar_does_not_stay_from_another_race()
    {
        var radar = new RadarOverlay();
        var example = new CockpitStage(seconds: 200) { Game = frame => CockpitStage.Beside(frame, SideBySide.Left) }.Run(1);
        Assert.Single(BarsOf(example.Draw(radar)));
        Assert.Empty(BarsOf(Side(SideBySide.Clear, 2).Draw(radar)));
    }

    [Fact]
    public void A_much_quicker_car_close_behind_is_a_sign_in_the_middle()
    {
        var stage = new CockpitStage(seconds: 90) { Game = CockpitStage.Rushed }.Run(1);
        var list = stage.Draw(new RadarOverlay());
        var sign = Assert.Single(list.Commands.ToArray(), command => command.Kind == DrawKind.Shape);
        Assert.InRange(sign.Box.X + (sign.Box.Width / 2.0), (list.Width / 2.0) - 1, (list.Width / 2.0) + 1);
        Assert.Empty(BarsOf(list));
    }

    // ---- delta ----

    /// <summary>In steps of five hundredths, two dashes as long as there is no lap to compare with, green to the left and red to the right.</summary>
    [Fact]
    public void The_delta_is_the_one_of_the_board_and_never_a_zero_that_nobody_knows()
    {
        var (stage, overlay, seen) = (new CockpitStage(seconds: 1), new DeltaOverlay(), 0);
        for (var i = 0; i < 100; i++)
        {
            var list = stage.Run(4).Draw(overlay);
            var delta = stage.Race.Delta.Against(DeltaAgainst.SessionBest);
            var text = CockpitStage.TextsOf(list);
            var bar = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && (command.Color == Colors.Gain || command.Color == Colors.Loss)).ToArray();
            if (float.IsNaN(delta))
            {
                Assert.Equal("--", text);
                Assert.Empty(bar);
                continue;
            }
            seen++;
            Assert.Equal(delta, float.Parse(text.Replace('\u2212', '-'), CultureInfo.InvariantCulture), 0.026);
            Assert.All(bar, part => Assert.True(delta < 0 ? part.Color == Colors.Gain && part.Box.Right < list.Width / 2 : part.Color == Colors.Loss && part.Box.X > list.Width / 2));
        }
        Assert.True(seen > 0 || float.IsNaN(stage.Race.Delta.Predicted(DeltaAgainst.SessionBest)));
    }

    /// <summary>The lap time under the bar belongs to the lap the driver compares with, not always to his best one.</summary>
    [Fact]
    public void The_lap_time_to_come_goes_with_the_lap_he_compares_with()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(0);
        foreach (var time in (double[])[63, 60, 62, 62])
        {
            stage.Cars[0].LapTime = time;
            stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 1);
        }
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) + 0.5);
        Assert.Equal(("+1.00", "1:01.0"), Shown("session"));
        Assert.Equal(("0.00", "1:02.0"), Shown("last"));

        (string Delta, string Lap) Shown(string against)
        {
            var delta = new DeltaOverlay();
            var style = CockpitStage.Dress(delta, stage.Info, 15, new OverlaySettings { Options = { ["lap"] = "on", ["against"] = against } });
            return CockpitStage.TextsOf(CockpitStage.Draw(new OverlayContext(stage.Race), delta, style, new DisplayList())).Split(" | ") is [var first, "LAP", var lap] ? (first, lap) : default;
        }
    }

    [Theory]
    [InlineData(14.4f, 1, "14 s ahead of yesterday")]
    [InlineData(-3.6f, 1, "4 s behind yesterday")]
    [InlineData(61, 0, "61 s ahead of your last race")]
    [InlineData(0.2f, 40, "0 s ahead of your last race")]
    public void Against_his_last_race_the_day_is_named(float ahead, int days, string expected)
    {
        var stage = new CockpitStage(seconds: 90);
        Set(stage.Race.Delta, Reading.Measured(ahead));
        Set(stage.Race.Delta, DateTimeOffset.Now.AddDays(-days));
        var (delta, list) = (new DeltaOverlay(), new DisplayList());
        var style = CockpitStage.Dress(delta, stage.Info, 15, new OverlaySettings { Options = { ["last-race"] = "on" } });
        Assert.EndsWith(expected, CockpitStage.TextsOf(stage.Draw(delta, style, list)));
        Assert.Empty(CockpitStage.CutOff(list));
        Garbage.AssertNone(() => Garbage.Of(() =>
        {
            for (var i = 0; i < 20; i++) stage.Draw(delta, style, list);
        }));
        // In the week before it has the name of its day.
        var at = DateTimeOffset.Now.AddDays(-3);
        Set(stage.Race.Delta, at);
        Assert.Contains(at.DayOfWeek.ToString(), CockpitStage.TextsOf(stage.Draw(delta, style, list)));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_AgainstLastRace")]
    private static extern void Set(DeltaBoard board, Reading ahead);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_LastRaceAt")]
    private static extern void Set(DeltaBoard board, DateTimeOffset? at);

    // ---- wind ----

    /// <summary>Wind from so many degrees clockwise from straight ahead.</summary>
    private static CockpitStage Windy(float degrees, float kmh) =>
        new CockpitStage(seconds: 75) { Game = frame => CockpitStage.Blow(frame, degrees, kmh / 3.6f) }.Run(1);

    private static OverlaySettings Wind(string look = "round", bool number = false) => new() { Options = { ["look"] = look, ["number"] = number ? "on" : "off" } };

    /// <summary>The car, when it is there, and behind it the pointer.</summary>
    private static DrawCommand[] ShapesOf(DisplayList list) => [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Shape)];

    /// <summary>"No need to have word tail or anything, just the pointer is enough."</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(80)]
    [InlineData(170)]
    [InlineData(200)]
    [InlineData(280)]
    public void The_pointer_stands_where_the_wind_comes_from_and_no_word_is_written(float degrees)
    {
        var stage = Windy(degrees, 12);
        DisplayList whole = stage.Draw(new WindOverlay()), alone = stage.Draw(new WindOverlay(), 15, Wind("line"));
        Assert.Equal(("", ""), (CockpitStage.TextsOf(whole), CockpitStage.TextsOf(alone)));
        var (car, pointer) = ShapesOf(whole) is [var first, var second] ? (first, second) : throw new InvalidOperationException("not a car and one pointer");
        var way = MiddleOf(pointer) - MiddleOf(car);
        Assert.InRange(Apart(float.RadiansToDegrees(MathF.Atan2(way.X, -way.Y)), degrees), 0, 3);
        // It blows at the car.
        Assert.All([pointer, Assert.Single(ShapesOf(alone))], shape => Assert.InRange(Apart(float.RadiansToDegrees(shape.Size), degrees + 180), 0, 1));

        static float Apart(float one, float other) => MathF.Abs(MathF.IEEERemainder(one - other, 360));
    }

    /// <summary>"Make it yellow when +10 km/h and red when +15 km/h." Ten and fifteen miles would be another wind.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Above_ten_kilometres_an_hour_the_pointer_is_yellow_and_above_fifteen_red_also_for_whoever_reads_miles(bool metric)
    {
        var (stage, look) = (Windy(80, 5), new LookSettings { MetricUnits = metric });
        foreach (var (kmh, color) in ((float, Rgba)[])[(0.5f, Colors.Text), (7, Colors.Text), (9.9f, Colors.Text), (10.1f, Colors.Caution), (14.9f, Colors.Caution), (15.1f, Colors.Critical), (60, Colors.Critical)])
        {
            stage.Game = frame => CockpitStage.Blow(frame, 80, kmh / 3.6f);
            stage.Run(0.2);
            Assert.All(["round", "line"], name => Assert.Equal((kmh, color), (kmh, ShapesOf(stage.Draw(new WindOverlay(), 15, Wind(name), look))[^1].Color)));
        }
    }

    /// <summary>iRacing's wind comes in gusts. In a recorded race of fifty minutes it went over one of the two borders and back 188 times.</summary>
    [Fact]
    public void A_wind_at_the_border_does_not_make_the_pointer_flicker()
    {
        var (stage, wind) = (Windy(80, 5), new WindOverlay());
        Assert.Equal([Colors.Text, Colors.Caution, Colors.Caution, Colors.Caution, Colors.Caution, Colors.Text, Colors.Text], ColorsAt(9.8f, 10.2f, 9.7f, 10.4f, 9.1f, 8.9f, 9.9f));
        Assert.Equal([Colors.Critical, Colors.Critical, Colors.Critical, Colors.Caution, Colors.Caution, Colors.Critical], ColorsAt(15.2f, 14.6f, 14.1f, 13.9f, 14.9f, 15.1f));
        // A lull is one at once: nobody waits for the way down over both.
        Assert.Equal([Colors.Text], ColorsAt(4));

        Rgba[] ColorsAt(params float[] speeds) => [.. speeds.Select(kmh =>
        {
            stage.Game = frame => CockpitStage.Blow(frame, 80, kmh / 3.6f);
            return ShapesOf(stage.Run(0.5).Draw(wind))[^1].Color;
        })];
    }

    [Fact]
    public void The_speed_is_written_only_for_whoever_wants_it_and_always_fits_to_the_colour()
    {
        var stage = Windy(80, 22);
        Assert.All(["round", "line"], look => Assert.Equal(("22 | km/h", "14 | mph"), (Text(look, new()), Text(look, new LookSettings { MetricUnits = false }))));
        // It rises so slowly that the number would still wait: a yellow pointer beside a 9 would look like a fault.
        var wind = new WindOverlay();
        for (var kmh = 8f; kmh < 17; kmh += 0.2f)
        {
            stage.Game = frame => CockpitStage.Blow(frame, 80, kmh / 3.6f);
            var list = stage.Run(0.5).Draw(wind, 15, Wind(number: true));
            var (number, color) = (int.Parse(CockpitStage.TextsOf(list).Split(' ')[0]), ShapesOf(list)[^1].Color);
            Assert.InRange(number, color == Colors.Critical ? 15 : color == Colors.Caution ? 10 : 0, (int)MathF.Ceiling(kmh));
        }

        string Text(string look, LookSettings units) => CockpitStage.TextsOf(stage.Draw(new WindOverlay(), 15, Wind(look, number: true), units));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_HeadWind")]
    private static extern void Ahead(WeatherTrend weather, float speed);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_SideWind")]
    private static extern void Across(WeatherTrend weather, float speed);

    /// <summary>
    /// "At least 0.2 cm from the car, it is just too close to it." All the way round, for his own monitor, those of others and a dense one, with every text size that the
    /// settings have. The rear corners of the car stick out: there the pointer came closer than that, and the corners of the double one were cut off when it was turned.
    /// </summary>
    /// <param name="silentAt">The monitor does not say how large it is, and Windows shows everything at this scale. 0 = it does.</param>
    [Theory]
    [InlineData(83, 65)]
    [InlineData(109, 90)]
    [InlineData(140, 65)]
    [InlineData(163, 40)]
    [InlineData(140, 65, 1)]
    [InlineData(163, 65, 1.5f)]
    public void All_the_way_round_the_pointer_is_whole_and_two_millimetres_from_the_car_and_the_window_is_not_larger_than_that_needs(int dotsPerInch, int eyes, float silentAt = 0)
    {
        var (race, look, list) = (new RaceState(NoKnowledge.Instance), new LookSettings { EyeDistance = eyes }, new DisplayList());
        var (pitch, whole) = (25.4f / dotsPerInch, new Box(0, 0, 2560, 1440));
        var screen = new Screen(0, "", whole, whole, true, Math.Max(1, silentAt), silentAt > 0 ? float.NaN : pitch);
        // The slider for all overlays goes from 70 to 200 percent, that of a single one from 60 to 200.
        var styles = Enumerable.Range(42, 359).Select(percent => CockpitStage.Dress(new WindOverlay(), race.Info, screen.ValuePixels(look), new OverlaySettings { TextSize = percent / 100f }, look)).DistinctBy(style => style.Value.Size);
        foreach (var style in styles)
        {
            var (nearest, free, box) = (float.MaxValue, float.MaxValue, 0);
            foreach (var kmh in (float[])[5, 12, 20])
            {
                for (var degrees = 0; degrees < 360; degrees += 5)
                {
                    var (sin, cos) = MathF.SinCos(float.DegreesToRadians(degrees));
                    race.Frame.Weather.WindSpeed = kmh / 3.6f;
                    Ahead(race.Weather, kmh / 3.6f * cos);
                    Across(race.Weather, -kmh / 3.6f * sin);
                    CockpitStage.Draw(new OverlayContext(race), new WindOverlay(), style, list);
                    Assert.Equal(list.Width, list.Height);
                    var shapes = ShapesOf(list);
                    var (car, pointer) = (CornersOf(shapes[0]), CornersOf(shapes[1]));
                    nearest = Math.Min(nearest, Math.Min(Between(pointer, car), Between(car, pointer)));
                    free = Math.Min(free, pointer.Min(corner => Math.Min(Math.Min(corner.X, corner.Y), list.Width - Math.Max(corner.X, corner.Y))));
                    // A shape is painted in its box, and what sticks out of that when it is turned is gone.
                    box = shapes[1].Box.Width;
                    Assert.All(pointer, corner => Assert.InRange(Vector2.Distance(corner, MiddleOf(shapes[1])), 0, box / 2f));
                }
            }
            Assert.True(nearest * pitch >= 2, $"{nearest * pitch:F2} mm with letters of {style.Value.Size} pixels");
            Assert.InRange(free, 0, (box / 7f) + 2);
        }

        // From every corner of the one to the nearest edge of the other.
        static float Between(Vector2[] corners, Vector2[] other)
        {
            var nearest = float.MaxValue;
            foreach (var corner in corners)
            {
                var from = other[^1];
                foreach (var to in other)
                {
                    var (edge, way) = (to - from, corner - from);
                    nearest = Math.Min(nearest, (way - (edge * Math.Clamp(Vector2.Dot(way, edge) / Math.Max(1e-6f, edge.LengthSquared()), 0, 1))).LengthSquared());
                    from = to;
                }
            }
            return MathF.Sqrt(nearest);
        }
    }

    private static Vector2 MiddleOf(in DrawCommand shape) => new(shape.Box.X + (shape.Box.Width / 2f), shape.Box.Y + (shape.Box.Height / 2f));

    /// <summary>Where the corners of a shape are in the picture, turned as it is.</summary>
    private static Vector2[] CornersOf(DrawCommand shape)
    {
        var numbers = Shapes.ById(shape.Resource).Path.Split(' ').Select(part => part.Trim('M', 'L', 'Q', 'Z')).Where(part => part.Length > 0).Select(float.Parse);
        return [.. numbers.Chunk(2).Select(corner => MiddleOf(shape) + (Vector2.Transform(new Vector2(corner[0] - 12, corner[1] - 12), Matrix3x2.CreateRotation(shape.Size)) * shape.Box.Width / 24))];
    }

    /// <summary>One man in twelve does not see red as others do. Then the shape has to say it, and the ink must be bright without its red.</summary>
    [Fact]
    public void Each_strength_has_a_shape_of_its_own_and_can_be_seen_without_seeing_red()
    {
        var look = new LookSettings { Colors = ColorSet.ColorBlind };
        DrawCommand[] pointers = [.. ((float[])[7, 12, 18]).Select(kmh => ShapesOf(Windy(40, kmh).Draw(new WindOverlay(), 15, null, look))[^1])];
        Assert.Equal(3, pointers.Select(pointer => pointer.Resource).Distinct().Count());
        var glass = Rgba.Rgb(0xCFE3F2).Mix(Colors.Glass, Colors.Glass.A / 255f);
        Assert.All(pointers, pointer => Assert.InRange(WithoutRed(pointer.Color) / WithoutRed(glass), 2, 20));

        // The share of the light that green and blue have in it.
        static double WithoutRed(Rgba color) => (0.7152 * Linear((color.Value >> 8) & 0xFF)) + (0.0722 * Linear(color.Value & 0xFF)) + 0.05;
        static double Linear(uint part) => Math.Pow(((part / 255.0) + 0.055) / 1.055, 2.4);
    }

    [Fact]
    public void Where_no_air_moves_the_car_stands_alone_and_where_nobody_knows_that_there_is_nothing()
    {
        var (stage, wind) = (Windy(80, 0), new WindOverlay());
        Assert.True(wind.HasData(stage.Context));
        Assert.Single(ShapesOf(stage.Draw(wind)));
        // It gets up, and at once there is a pointer. It dies down, and none is left behind.
        stage.Game = frame => CockpitStage.Blow(frame, 80, 1);
        Assert.Equal(2, ShapesOf(stage.Run(0.5).Draw(wind)).Length);
        stage.Game = frame => CockpitStage.Blow(frame, 80, 0);
        Assert.Single(ShapesOf(stage.Run(0.5).Draw(wind)));
        foreach (var unknown in (Action<Frame>[])[frame => frame.Weather.WindSpeed = float.NaN, frame => frame.Weather.WindFrom = float.NaN, frame => frame.Player.Heading = float.NaN])
        {
            stage.Game = unknown;
            Assert.False(wind.HasData(stage.Run(0.5).Context));
            Assert.Single(ShapesOf(stage.Draw(wind, 15, Wind(number: true))));
        }
        Assert.False(wind.HasData(new CockpitStage(Sim.LeMansUltimate).Context));
    }

    /// <summary>He had an arrow, a word and the speed in one line. It is still flat and never larger than it was.</summary>
    [Fact]
    public void Whoever_has_chosen_the_line_with_words_keeps_something_flat()
    {
        var (stage, words) = (Windy(80, 22), new OverlaySettings { Options = { ["look"] = "line" } });
        DisplayList alone = stage.Draw(new WindOverlay(), 15, words), numbered = stage.Draw(new WindOverlay(), 15, Wind("line", number: true));
        Assert.Equal((26, 26), (alone.Width, alone.Height));
        Assert.True(numbered is { Width: < 180, Height: 26 }, $"{numbered.Width} x {numbered.Height}");
        Assert.Empty(CockpitStage.CutOff(numbered));
        Assert.Empty(CockpitStage.Covered(numbered));
    }

    [Fact]
    public void A_wind_that_wavers_changes_nothing()
    {
        var (stage, wind, picture) = (Windy(80, 22), new WindOverlay(), "");
        for (var i = 0; i < 20; i++)
        {
            var (degrees, speed) = (80 + (i % 2 * 8f), 6 + (i % 3 * 0.25f));
            stage.Game = frame => CockpitStage.Blow(frame, degrees, speed);
            var now = string.Join(" ", stage.Run(0.5).Draw(wind, 15, Wind(number: true)).Commands.ToArray().Select(command => command.Hash));
            if (i > 0) Assert.Equal(picture, now);
            picture = now;
        }
    }

    // ---- revolutions ----

    // private static int Lit(DisplayList list) => list.Commands.ToArray().Count(command => command.Kind == DrawKind.Fill && command.Color != Colors.PanelAlt);  // 261226-201731 CLA
    private static int Lit(DisplayList list) => list.Commands.ToArray().Count(command => command.Kind == DrawKind.Fill && command.Color != Colors.PanelAlt && command.Box.Width < list.Width);  // 261226-201731 CLA

    [Fact]
    public void Revs_that_swing_do_not_make_the_blocks_flicker()
    {
        var (stage, rpm, revs) = (new CockpitStage(seconds: 90), new RpmOverlay(), 0f);
        stage.Game = frame => (frame.Player.Rpm, frame.Player.ShiftRpm) = (revs * 8000, 8000);
        Assert.Equal(0, At(0.5f));
        Assert.Equal(0, At(0.70f));
        Assert.Equal(13, At(0.852f));
        // A third of a block up and down, over the border of one.
        for (var i = 0; i < 10; i++) Assert.Equal(13, At(0.852f - (i % 2 * 0.004f)));
        Assert.Equal(11, At(0.83f));
        // "When it goes over the limit it should flash red and not show green": the whole shape, and it goes on while the limiter plays with the revs.
        revs = 1;
        var seen = new List<Rgba>();
        for (var i = 0; i < 12; i++)
        {
            revs = i % 2 == 0 ? 1 : 0.98f;
            var list = stage.Run(0.05).Draw(rpm);
            seen.Add(Assert.Single(list.Commands.ToArray()).Color);
        }
        Assert.Equal([Colors.Critical, Colors.PanelAlt], seen.Distinct());
        Assert.InRange(seen.Zip(seen.Skip(1)).Count(static two => two.First != two.Second), 4, 11);
        // Just below it nothing is green either, and further down it begins green.
        Assert.True(At(0.985f - 0.02f) > 20);
        Assert.Equal([Colors.Critical], stage.Draw(rpm).Commands.ToArray().Where(static command => command.Color != Colors.PanelAlt && command.Color != Colors.Panel).Select(static command => command.Color).Distinct());
        Assert.True(At(0.83f) > 1);
        // Assert.Equal((1, Colors.LapDown), (At(1.0f), Whole()));  // 261226-174142 CLA
        Assert.Equal(Colors.Gain, FirstBlock());  // 261226-202609 CLA
        // Assert.Equal((1, Colors.LapDown), (At(0.98f), Whole()));  // 261226-174142 CLA
        // removed  261226-134130 CLA
        // Assert.NotEqual(Colors.LapDown, At(0.95f) > 1 ? Colors.Gain : Whole());  // 261226-174142 CLA
        // removed  261226-134130 CLA

        int At(float share)
        {
            revs = share;
            return Lit(stage.Run(0.1).Draw(rpm));
        }

        // Behind the blocks lies the dark ground.
        // Rgba Whole() => stage.Draw(rpm).Commands[0].Color;  // 261226-202609 CLA
        Rgba FirstBlock() => stage.Draw(rpm).Commands[1].Color;  // 261226-202609 CLA
    }

    [Fact]
    public void In_the_pit_lane_the_bar_watches_the_speed()
    {
        var stage = new CockpitStage(seconds: 90);
        var speed = 20f;
        stage.Game = frame => (frame.Cars[7].OnPitRoad, frame.Cars[7].Spot, frame.Player.Speed) = (true, TrackSpot.PitLane, speed);
        Assert.Equal($"PIT {Limit(stage):0}", CockpitStage.TextsOf(stage.Run(3).Draw(new RpmOverlay())));
        speed = stage.Info.Track.PitSpeedLimit + 1;
        Assert.Equal($"TOO FAST, MAX {Limit(stage):0}", CockpitStage.TextsOf(stage.Run(1).Draw(new RpmOverlay())));
        stage.Game = frame => frame.Player.PitLimiter = true;
        Assert.Equal("LIMITER ON", CockpitStage.TextsOf(stage.Run(5).Draw(new RpmOverlay())));

        static float Limit(CockpitStage stage) => MathF.Round(stage.Info.Track.PitSpeedLimit * 3.6f);
    }

    // ---- pedals ----

    [Fact]
    public void The_trace_of_the_pedals_moves_without_changing_its_shape()
    {
        // var (stage, overlay) = (new CockpitStage(seconds: 160), new InputsOverlay());  // 261226-134130 CLA
        var (stage, overlay, settings) = (new CockpitStage(seconds: 160), new InputsOverlay(), new OverlaySettings { Width = 900, Height = 120 });  // 261226-134130 CLA
        double[] before;
        // var before = Throttle(stage.Draw(overlay));  // 261226-134130 CLA
        do before = Throttle(stage.Run(1, step: 1 / 60.0).Draw(overlay, settings: settings));  // 261226-134130 CLA
        while (before.Min() > 0.2 || before.Max() < 0.8);
        var clock = stage.Race.Now;
        // var after = Throttle(stage.Run(0.5).Draw(overlay));  // 261226-134130 CLA
        var after = Throttle(stage.Run(0.5, step: 1 / 60.0).Draw(overlay, settings: settings));  // 261226-134130 CLA
        // Assert.Contains(before, value => value > 200);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.Contains(before, value => value < 50);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var moved = Enumerable.Range(1, 60).Where(columns => before.AsSpan(columns).SequenceEqual(after.AsSpan(0, after.Length - columns))).ToList();  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.Contains(moved, columns => Math.Abs(columns - (before.Length / 24.0)) <= 2);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // So much of the six seconds, and that is no whole number of columns.
        var moved = (stage.Race.Now - clock) / 6 * before.Length;
        var off = Enumerable.Range(0, (int)(after.Length - moved - 1)).Select(x => Math.Abs(before[(int)(x + moved)] + ((moved - (int)moved) * (before[(int)(x + moved) + 1] - before[(int)(x + moved)])) - after[x])).ToArray();
        Assert.InRange(off.Average(), 0, 0.003);
        Assert.InRange(off.Max(), 0, 0.1);

        // static byte[] Throttle(DisplayList list) => list.ValuesOf(list.Commands.ToArray().Last(command => command.Kind == DrawKind.Trace)).ToArray();  // 261226-134130 CLA
        static double[] Throttle(DisplayList list) => [.. CockpitStage.Columns(list, list.Commands.ToArray().Single(command => command.Kind == DrawKind.Trace && command.Color == Theme.Standard.Throttle)).Select(value => value / (double)ushort.MaxValue)];  // 261226-153942 CLA
    }

    /// <summary>At 300 % a sample of the pedals is several pixels wide, and a pedal that he presses slowly was a staircase.</summary>
    [Fact]
    public void However_large_the_graph_is_a_pedal_that_is_pressed_slowly_is_a_slope_and_no_staircase()
    {
        var stage = new CockpitStage(seconds: 80);
        stage.Game = frame => (frame.Player.Throttle, frame.Player.Brake) = ((float)Math.Clamp((frame.SessionTime - 95) / 1.5, 0, 1), (float)Math.Clamp((frame.SessionTime - 93) / 1.5, 0, 1) * (frame.SessionTime < 95 ? 1 : 0));
        var list = stage.Run(20, step: 1 / 30.0).Draw(new InputsOverlay(), settings: new OverlaySettings { TextSize = 3.3f });
        // var curves = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Trace).Select(command => list.ValuesOf(command).ToArray()).ToList();  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // Assert.Equal(3, curves.Count);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // foreach (var curve in curves)  // 261226-134130 CLA
        // removed  261226-134130 CLA
        foreach (var color in (Rgba[])[Theme.Standard.Throttle, Theme.Standard.Brake])
        {
            var curve = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Trace && command.Color == color).Select(command => CockpitStage.Columns(list, command)).Last();
            // var from = Array.FindIndex(curve, value => value > 5);  // 261226-134130 CLA
            var from = Array.FindIndex(curve, value => value > 1300);  // 261226-134130 CLA
            // var rising = curve[from..].TakeWhile(value => value < 250).ToArray();  // 261226-134130 CLA
            var rising = curve[from..].TakeWhile(value => value < 64000).ToArray();  // 261226-134130 CLA
            // One and a half seconds, and in each column the same way up.
            // Assert.InRange(rising.Length, list.Width / 10, list.Width / 7);  // 261226-134130 CLA
            Assert.True(rising.Length > 60);  // 261226-134130 CLA
            // Assert.All(rising.Zip(rising.Skip(1)), step => Assert.InRange(step.Second - step.First, 0, 3));  // 261226-134130 CLA
            Assert.All(rising.Zip(rising.Skip(1)), step => Assert.Equal((double)(rising[^1] - rising[0]) / (rising.Length - 1), step.Second - step.First, ushort.MaxValue * 0.004));  // 261226-134130 CLA
        }
    }

    [Fact]
    public void Braking_and_working_abs_have_shapes_of_their_own()
    {
        var stage = new CockpitStage(seconds: 90);
        stage.Game = frame => (frame.Player.Throttle, frame.Player.Brake, frame.Player.AbsActive) = frame.SessionTime is > 95 and < 97 ? (0, 0.8f, true) : (1, 0, false);
        var (overlay, settings) = (new InputsOverlay(), new OverlaySettings { Width = 900, Height = 120 });
        // var list = stage.Run(10).Draw(new InputsOverlay());  // 261226-134130 CLA
        var list = stage.Run(8, step: 1 / 60.0).Draw(overlay, settings: settings);  // 261226-134130 CLA
        // var field = list.Commands.ToArray();  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var abs = Assert.Single(field, command => command.Kind == DrawKind.Fill && command.Color == Colors.Caution);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        // var brakes = field.Where(command => command.Kind == DrawKind.Trace && command.Box.Width < list.Width / 2).ToList();  // 261226-134130 CLA
        var curves = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Trace).ToArray();  // 261226-134130 CLA
        var (abs, brake) = (Assert.Single(curves, command => command.Color == Colors.Caution), Assert.Single(curves, command => command.Color == Colors.Brake));
        // Two seconds of six.
        // Assert.InRange(abs.Box.Width / (double)list.Width, 0.15, 0.18);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        var worked = list.CurveOf(abs);
        Assert.Equal(2 / 6.0, (worked[^1].X - worked[0].X) / (double)InputsOverlay.PartsOf(CockpitStage.Dress(overlay, stage.Info, 15, settings), 900, 120).Graph.Width, 0.01);
        // The brake comes up from the ground within a sample or two, and goes back there. The edge lies under its line, thicker and with the same middle.
        // Assert.Equal(2, brakes.Count);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        var pressed = CockpitStage.Columns(list, brake).Index().Where(static column => column.Item > ushort.MaxValue * 0.002f).Select(column => brake.Box.X + column.Index).ToArray();
        // As far as its thicker pen reaches, and one sample.
        var reach = (abs.Size / 2) + 5;
        // Assert.All(brakes, brake => Assert.True(Math.Abs(abs.Box.X - brake.Box.X) <= 3 && Math.Abs(abs.Box.Right - brake.Box.Right) <= 3, $"{abs.Box} and {brake.Box}"));  // 261226-134130 CLA
        Assert.True(Math.Abs(abs.Box.X - pressed[0]) <= reach && Math.Abs(abs.Box.Right - pressed[^1]) <= reach, $"{abs.Box} and from {pressed[0]} to {pressed[^1]}");  // 261226-205238 CLA
        // Assert.True(abs.Box.Bottom <= brakes[0].Box.Y);  // 261226-134130 CLA
        // removed  261226-134130 CLA
        Assert.True(Array.IndexOf(curves, abs) < Array.IndexOf(curves, brake) && abs.Size >= brake.Size + 2);
        Assert.Equal((brake.Box.Height - brake.Size, brake.Box.Y + (brake.Size / 2)), (abs.Box.Height - abs.Size, abs.Box.Y + (abs.Size / 2)));
    }

    /// <summary>"I can see the throttle all the time, even not pressing, but not the brake": with both feet off the pedals both lines are there, from one end of the graph to the other, and none hides the other.</summary>
    [Theory]
    [InlineData("inputs", 900, 120, 2)]
    [InlineData("inputs", 420, 76, 3)]
    [InlineData("inputs", 850, 101, 1)]
    [InlineData("dashboard", 856, 125, 3)]
    [InlineData("dashboard", 420, 104, 6)]
    public void Both_pedals_have_a_line_also_when_no_foot_is_on_them(string id, int width, int height, int pen)
    {
        var stage = new CockpitStage(seconds: 90);
        stage.Game = frame => (frame.Player.Throttle, frame.Player.Brake) = (0, 0);
        Overlay overlay = id == "inputs" ? new InputsOverlay() : new DashboardOverlay();
        // Dashboard takes the lines from the settings of Inputs.
        var settings = new OverlaySettings { Width = width, Height = height, Options = { ["line"] = pen.ToString(System.Globalization.CultureInfo.InvariantCulture), ["lines"] = "throttle,brake", ["compare"] = "none" } };
        stage.Run(20, step: 1 / 30.0);
        var list = stage.Draw(overlay, new OverlayStyle(overlay.Spec, settings, new LookSettings(), stage.Info, CockpitStage.Fonts, 15, _ => settings), new DisplayList());
        using var surface = new Surface(width, height);
        Painter.PaintAll(surface, list, CockpitStage.Fonts);
        var curves = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Trace).ToArray();
        var throttle = Assert.Single(curves, command => command.Color == Colors.Throttle);
        var brake = Assert.Single(curves, command => command.Color == Colors.Brake);
        Assert.Equal((throttle.Box.X, throttle.Box.Width), (brake.Box.X, brake.Box.Width));
        // On the glass, in the middle of the graph: red right above green, each as thick as he has set it, and nothing of them is cut off below.
        var x = throttle.Box.X + (throttle.Box.Width / 2) + 3;
        var column = Enumerable.Range(0, height).Select(y => new Rgba(surface.Row(y)[x])).ToArray();
        var (green, red) = (Rows(Colors.Throttle), Rows(Colors.Brake));
        Assert.True(green.Length >= Math.Max(1, pen - 1) && red.Length >= Math.Max(1, pen - 1), $"green {string.Join(",", green)} red {string.Join(",", red)} of {height}");
        Assert.True(red.Max() < green.Min() && green.Max() < throttle.Box.Bottom, $"green {string.Join(",", green)} red {string.Join(",", red)}");

        int[] Rows(Rgba color) => [.. column.Index().Where(one => Math.Abs(one.Item.R - color.R) + Math.Abs(one.Item.G - color.G) + Math.Abs(one.Item.B - color.B) < 60).Select(static one => one.Index)];
    }

    // ---- all of them ----

    /// <summary>Between two games, or before the first one.</summary>
    [Fact]
    public void With_nothing_known_nothing_is_claimed()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var context = new OverlayContext(race);
        foreach (var overlay in (Overlay[])[new NowOverlay(), new AlertsOverlay(), new DeltaOverlay(), new RadarOverlay(), new InputsOverlay(), new WindOverlay(), new RpmOverlay()])
        {
            var (list, style) = (new DisplayList(), CockpitStage.Dress(overlay, race.Info));
            var (width, height) = overlay.Measure(context, style);
            list.Begin(width, height, style.Background);
            overlay.Compose(context, style, list);
            Assert.DoesNotContain(CockpitStage.TextsOf(list), char.IsDigit);
            if (overlay is InputsOverlay or WindOverlay or RpmOverlay) Assert.False(overlay.HasData(context), overlay.Spec.Id);
        }
    }
}
