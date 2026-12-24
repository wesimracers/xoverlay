using System.Globalization;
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
        Assert.True(seen > 0 || float.IsNaN(stage.Race.Delta.PredictedLap));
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
        // Three laps: 63, 60 and 62 seconds, and now the half of one at the pace of 62.
        stage.RunTo(Math.Floor(stage.Cars[0].Distance) - 0.5 + 1);
        Assert.Equal(("+1.00", "1:01.0"), Shown("session"));
        Assert.Equal(("0.00", "1:02.0"), Shown("last"));

        (string Delta, string Lap) Shown(string against)
        {
            var delta = new DeltaOverlay();
            var style = CockpitStage.Dress(delta, stage.Info, 15, new OverlaySettings { Options = { ["lap"] = "on", ["against"] = against } });
            var (list, context) = (new DisplayList(), new OverlayContext(stage.Race));
            var (width, height) = delta.Measure(context, style);
            list.Begin(width, height, style.Background);
            delta.Compose(context, style, list);
            return CockpitStage.TextsOf(list).Split(" | ") is [var first, "LAP", var lap] ? (first, lap) : default;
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

    [Theory]
    [InlineData(10, "HEAD")]
    [InlineData(80, "RIGHT")]
    [InlineData(170, "TAIL")]
    [InlineData(200, "TAIL")]
    [InlineData(280, "LEFT")]
    public void The_word_says_where_the_wind_comes_from(float degrees, string word)
    {
        var stage = Windy(degrees, 6);
        // Until the weather is worked out, only the speed is known.
        if (float.IsNaN(stage.Race.Weather.SideWind)) word = "WIND";
        Assert.Equal($"{word} | 22 | km/h", CockpitStage.TextsOf(stage.Draw(new WindOverlay())));
        Assert.Equal($"{(word is "LEFT" or "RIGHT" ? "FROM " : "")}{word} | 22 km/h", CockpitStage.TextsOf(stage.Draw(new WindOverlay(), 15, new OverlaySettings { Options = { ["look"] = "line" } })));
    }

    private static CockpitStage Windy(float degrees, float speed) =>
        new CockpitStage(seconds: 75) { Game = frame => CockpitStage.Blow(frame, degrees, speed) }.Run(1);

    [Fact]
    public void A_wind_that_wavers_changes_nothing_and_a_game_without_wind_has_no_overlay()
    {
        var (stage, wind, picture) = (Windy(80, 6), new WindOverlay(), "");
        for (var i = 0; i < 20; i++)
        {
            var (degrees, speed) = (80 + (i % 2 * 8f), 6 + (i % 3 * 0.25f));
            stage.Game = frame => CockpitStage.Blow(frame, degrees, speed);
            var now = string.Join(" ", stage.Run(0.5).Draw(wind).Commands.ToArray().Select(command => command.Hash));
            if (i > 0) Assert.Equal(picture, now);
            picture = now;
        }
        stage.Game = frame => frame.Weather.WindSpeed = float.NaN;
        Assert.False(wind.HasData(stage.Run(1).Context));
    }

    // ---- revolutions ----

    private static int Lit(DisplayList list) => list.Commands.ToArray().Count(command => command.Kind == DrawKind.Fill && command.Color != Colors.PanelAlt);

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
        // Over the shift point the whole shape changes, and it stays while the limiter plays with the revs.
        Assert.Equal((1, Colors.LapDown), (At(1.0f), Whole()));
        Assert.Equal((1, Colors.LapDown), (At(0.98f), Whole()));
        Assert.NotEqual(Colors.LapDown, At(0.95f) > 1 ? Colors.Gain : Whole());

        int At(float share)
        {
            revs = share;
            return Lit(stage.Run(0.1).Draw(rpm));
        }

        Rgba Whole() => stage.Draw(rpm).Commands[0].Color;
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
        var (stage, overlay) = (new CockpitStage(seconds: 160), new InputsOverlay());
        var before = Throttle(stage.Draw(overlay));
        var after = Throttle(stage.Run(0.5).Draw(overlay));
        Assert.Contains(before, value => value > 200);
        Assert.Contains(before, value => value < 50);
        // Half a second of twelve: about a twenty-fourth of the width.
        var moved = Enumerable.Range(1, 60).Where(columns => before.AsSpan(columns).SequenceEqual(after.AsSpan(0, after.Length - columns))).ToList();
        Assert.Contains(moved, columns => Math.Abs(columns - (before.Length / 24.0)) <= 1.5);

        static byte[] Throttle(DisplayList list) => list.ValuesOf(list.Commands.ToArray().Last(command => command.Kind == DrawKind.Trace)).ToArray();
    }

    [Fact]
    public void Braking_and_working_abs_have_shapes_of_their_own()
    {
        var stage = new CockpitStage(seconds: 90);
        stage.Game = frame => (frame.Player.Throttle, frame.Player.Brake, frame.Player.AbsActive) = frame.SessionTime is > 95 and < 97 ? (0, 0.8f, true) : (1, 0, false);
        var list = stage.Run(10).Draw(new InputsOverlay());
        var field = list.Commands.ToArray();
        var abs = Assert.Single(field, command => command.Kind == DrawKind.Fill && command.Color == Colors.Caution);
        var brakes = field.Where(command => command.Kind == DrawKind.Trace && command.Box.Width < list.Width / 2).ToList();
        // Two seconds of twelve.
        Assert.InRange(abs.Box.Width / (double)list.Width, 0.15, 0.18);
        Assert.All(brakes, brake => Assert.Equal((abs.Box.X, abs.Box.Width), (brake.Box.X, brake.Box.Width)));
        Assert.True(abs.Box.Bottom <= brakes[0].Box.Y);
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
