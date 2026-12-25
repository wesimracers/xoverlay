using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class TablesInfoTests
{
    private static readonly StandingClock SevenPastNine = new(new(2026, 12, 24, 21, 7, 30, TimeSpan.Zero));

    private static TablePicture Draw(OverlayContext context) => TablesStage.Draw(new InfoOverlay(SevenPastNine), context);

    /// <summary>The old app showed the laps of the winner of another class. This is the number the driver has really done when the flag falls.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(7)]
    public void The_lap_total_is_what_the_player_has_done_at_the_flag(int player)
    {
        var script = new DemoScript { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 3), (DemoScript.Gt3, 3)], Player = player, RaceSeconds = 1100, FuelAtStart = 1 };
        var said = new List<(int Lap, string Text)>();
        TablePicture? picture = null;
        var last = 0;
        var context = TablesStage.Play(script, 1400, after: now =>
        {
            ref readonly var car = ref now.Race.Frame.PlayerCar;
            if (car.LapsCompleted < 3 || car.Lap == last) return;
            last = car.Lap;
            picture ??= Draw(now);
            picture.Again();
            said.Add((car.Lap, picture.Texts.First(text => text.Text.StartsWith('/')).Text));
        });
        picture!.Again();
        var done = context.Race.Laps[player].All[^1].Number;
        Assert.True(context.Race.Laps[player].Finished);
        Assert.Equal(["/" + done], picture.Texts.Where(text => text.Text.StartsWith('/') && text.Text.Length <= 3).Take(1).Select(text => text.Text));
        Assert.Equal(done.ToString(), picture.Texts.First(text => text.Box.Y == picture.Style.HeaderHeight).Text);
        // He gets out, and the game forgets his car.
        context.Race.Frame.Cars[player].Lap = -1;
        picture.Again();
        Assert.Equal(done.ToString(), picture.Texts.First(text => text.Box.Y == picture.Style.HeaderHeight).Text);
        // From the start on the right number is among the one or two that are shown, and in the last three laps it stands alone.
        Assert.All(said, lap => Assert.Contains(done.ToString(), lap.Text[1..].Split('-')));
        Assert.All(said.Where(lap => lap.Lap > done - 3), lap => Assert.Equal("/" + done, lap.Text));
    }

    [Theory]
    [InlineData(33, 33, "18 /33")]
    [InlineData(33, 34, "18 /33-34")]
    [InlineData(34, 33, "18 /33-34")]
    [InlineData(-1, -1, "18 /--")]
    public void Two_numbers_while_it_is_open(int total, int other, string expected)
    {
        var context = TablesStage.Alone();
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotal), total);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotalOther), other);
        Assert.StartsWith(expected, Draw(context).Lines[^1], StringComparison.Ordinal);
    }

    /// <summary>"Some widgets keep a chunk of space on the right." Whoever drives an hour gets no place for the last lap of 24 hours, and in a race of more than a hundred laps nothing is written smaller.</summary>
    [Fact]
    public void Only_a_long_race_has_room_for_laps_of_three_digits()
    {
        var hour = Draw(TablesStage.Alone());
        var (byLaps, byClock) = (Long(3600, 105), Long(24 * 3600, -1));
        Assert.Equal(byLaps.Width, Draw(byLaps.Context).Width);
        Assert.True(hour.Width < byLaps.Width && byLaps.Width < byClock.Width, $"{hour.Width}, {byLaps.Width} and {byClock.Width}");
        foreach (var (context, _) in new[] { byLaps, byClock })
        {
            context.Race.Frame.Cars[0].Lap = 88;
            TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotal), 104);
            TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotalOther), 105);
            var picture = Draw(context);
            Assert.Equal((picture.Style.ValueBold, picture.Style.Value), (picture.Find("88").Font, picture.Find("/104-105").Font));
        }

        static (OverlayContext Context, int Width) Long(double seconds, int laps)
        {
            var context = TablesStage.Alone();
            context.Race.Update(context.Race.Frame, context.Race.Info with { Version = 2, Sessions = [new SessionItem(0, SessionKind.Race, "", seconds, laps)] });
            return (context, Draw(context).Width);
        }
    }

    /// <summary>Right beside each other: nothing is free at the right, and both edges are the same, whatever stands there.</summary>
    [Theory]
    [InlineData(5, 25, 0.4f)]
    [InlineData(14, 25, 0.7f)]
    [InlineData(24, 25, 0.7f)]
    [InlineData(-1, 25, 0)]
    public void The_last_number_stands_at_the_right_edge(int points, int next, float chance)
    {
        var picture = Points(points, next, chance, 80.4f);
        var edge = 2 * picture.Style.Unit;
        Assert.InRange(picture.Width - picture.Texts.Max(text => text.Left + (int)text.Font.Measure(text.Text)), edge - 1, edge + 1);
        Assert.Equal(edge, picture.Texts.Min(text => text.Left));
    }

    [Fact]
    public void A_race_with_a_clock_counts_down_and_practice_counts_up()
    {
        var race = Draw(TablesStage.Alone(show: frame => frame.TimeRemaining = 2831));
        Assert.Contains("LEFT", race.Lines[0], StringComparison.Ordinal);
        Assert.True(race.Shows("47:11"));
        var laps = Draw(TablesStage.Alone(show: frame => (frame.TimeRemaining, frame.LapLimit) = (2831, 30)));
        Assert.Contains("TIME", laps.Lines[0], StringComparison.Ordinal);
        var practice = Draw(TablesStage.Alone(kind: SessionKind.Practice, show: frame => frame.TimeRemaining = 2831));
        Assert.Contains("TIME", practice.Lines[0], StringComparison.Ordinal);
        Assert.True(practice.Shows("12:49"));
        Assert.Equal("18", practice.Texts.First(text => text.Box.Y == practice.Style.HeaderHeight).Text);
        Assert.DoesNotContain(practice.Texts, text => text.Text.StartsWith('/'));
    }

    [Fact]
    public void Before_the_start_the_whole_race_is_left()
    {
        var grid = Draw(TablesStage.Alone(show: frame => (frame.Phase, frame.TimeRemaining) = (SessionPhase.Formation, double.NaN)));
        Assert.Contains("LEFT", grid.Lines[0], StringComparison.Ordinal);
        Assert.True(grid.Shows("1:00:00"));
        var laps = Draw(TablesStage.Alone(show: frame => (frame.Phase, frame.LapLimit) = (SessionPhase.Formation, 30)));
        Assert.Contains("TIME", laps.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Both_clocks_show_hours_and_minutes()
    {
        var picture = Draw(TablesStage.Alone(show: frame => frame.TimeOfDay = (9 * 3600) + 299));
        Assert.True(picture.Shows("09:04"));
        Assert.True(picture.Shows("21:07"));
    }

    private static TablePicture Points(int points, int next, float chance = float.NaN, float lap = float.NaN)
    {
        var context = TablesStage.Alone();
        TablesStage.Put(context.Race.Incidents, nameof(IncidentBook.Points), points);
        TablesStage.Put(context.Race.Incidents, nameof(IncidentBook.NextPenaltyAt), next);
        TablesStage.Put(context.Race.Incidents, nameof(IncidentBook.PenaltyChance), chance);
        TablesStage.Put(context.Race.Incidents, nameof(IncidentBook.GoneAtLap), Reading.Estimated(lap));
        return Draw(context);
    }

    [Theory]
    [InlineData(14, 25, 0.4f, "14 /25", "INC")]
    [InlineData(14, 25, 0.7f, "14 /25", "FULL ~L80")]
    [InlineData(121, 125, 0.9f, "121/125", "FULL ~L80")]
    [InlineData(5, -1, 0.4f, "5", "INC")]
    [InlineData(-1, 25, 0, "--", "INC")]
    public void Points_stand_beside_their_limit_and_above_them_the_lap_on_which_they_will_be_full(int points, int next, float chance, string expected, string heading)
    {
        var picture = Points(points, next, chance, 80.4f);
        Assert.EndsWith("21:07 " + expected, picture.Lines[^1], StringComparison.Ordinal);
        Assert.EndsWith("PC " + heading, picture.Lines[0], StringComparison.Ordinal);
    }

    /// <summary>"FULL ~L..." stood there at both sizes that the driver has on his own screen: small letters do not shrink as much as their columns.</summary>
    [Theory]
    [InlineData(3600, 27.4f, "FULL ~L27")]
    [InlineData(24 * 3600, 127.4f, "FULL ~L127")]
    public void The_lap_on_which_his_points_are_full_can_be_read_in_every_size(double seconds, float lap, string heading)
    {
        var context = TablesStage.Alone();
        context.Race.Update(context.Race.Frame, context.Race.Info with { Version = 2, Sessions = [new SessionItem(0, SessionKind.Race, "", seconds, -1)] });
        foreach (var (name, value) in new (string, object)[] { (nameof(IncidentBook.Points), 18), (nameof(IncidentBook.NextPenaltyAt), 25), (nameof(IncidentBook.PenaltyChance), 0.7f), (nameof(IncidentBook.GoneAtLap), Reading.Estimated(lap)) })
            TablesStage.Put(context.Race.Incidents, name, value);
        for (var pixels = 11; pixels < 60; pixels++)
        {
            var picture = TablesStage.Draw(new InfoOverlay(SevenPastNine), context, pixels: pixels);
            var full = picture.Find(heading);
            Assert.True(full.Font.Measure(heading) <= full.Box.Width, $"at {pixels}: needs {full.Font.Measure(heading)} and has {full.Box.Width}");
            Assert.True(picture.Texts.TrueForAll(text => !text.Covers(full)) && full.Box.Right <= picture.Width, $"at {pixels}");
            // The bar below the points leaves them a pixel of air, and one below itself.
            var bar = picture.List.Commands.ToArray().First(command => command.Kind == DrawKind.Fill && command.Color == picture.Style.Theme.Line).Box;
            var points = picture.Find("18");
            Assert.True(bar.Y > points.Box.Y + ((points.Box.Height + points.Font.CapHeight) / 2) && bar.Bottom < picture.Height, $"at {pixels}: {bar} below {points.Box}");
        }
    }

    [Fact]
    public void Amber_from_seventy_percent_on_and_filled_when_one_contact_is_a_penalty()
    {
        var theme = Theme.Standard;
        Assert.Equal(theme.Key, Points(17, 25).Find("17").Color);
        Assert.Equal(theme.Caution, Points(19, 25).Find("19").Color);
        Assert.Equal(0, Points(20, 25).Count(DrawKind.Fill, theme.Critical));
        var last = Points(21, 25);
        Assert.True(last.Shows("21/25"));
        Assert.Equal((1, 0), (last.Count(DrawKind.Fill, theme.Critical), last.Count(DrawKind.Fill, theme.Line)));     // the plate says it all, without a bar
        // After the drive-through at 25 the next one comes at 35.
        Assert.Equal(theme.Caution, Points(27, 35).Find("27").Color);
    }

    [Theory]
    [InlineData(3.25f, 5f, "3.25 /5")]
    [InlineData(1.5f, 3f, "1.5 /3")]
    [InlineData(0f, 3f, "0 /3")]
    [InlineData(4.25f, 5f, "4.25/5")]
    public void In_LMU_track_limits_stand_in_the_same_place(float points, float limit, string expected)
    {
        var context = TablesStage.Alone(Sim.LeMansUltimate);
        TablesStage.Put(context.Race.Incidents, nameof(IncidentBook.TrackLimitPoints), points);
        TablesStage.Put(context.Race.Incidents, nameof(IncidentBook.TrackLimitAt), limit);
        var picture = Draw(context);
        Assert.EndsWith("LIMITS", picture.Lines[0], StringComparison.Ordinal);
        Assert.EndsWith("21:07 " + expected, picture.Lines[^1], StringComparison.Ordinal);
    }

    /// <summary>The first drive-through is served. A plate that stays red until the flag warns of nothing any more.</summary>
    [Fact]
    public void After_a_penalty_for_track_limits_the_next_one_counts()
    {
        var points = 4.75f;
        var context = TablesStage.Alone(Sim.LeMansUltimate, show: frame => frame.Cars[0].TrackLimitPoints = points);
        context.Race.Update(context.Race.Frame, context.Race.Info with { Version = 2, Rules = new EventRules { TrackLimitAt = 5 } });
        var picture = Draw(context);
        Assert.True(picture.Shows("4.75/5"));
        context.Race.Frame.Cars[0].TrackLimitPoints = points = 5.25f;
        context.Race.Update(context.Race.Frame, context.Race.Info);
        picture.Again();
        Assert.EndsWith(" 5.25 /10", picture.Lines[^1], StringComparison.Ordinal);
        Assert.Equal(0, picture.Count(DrawKind.Fill, picture.Style.Theme.Critical));
    }

    [Fact]
    public void A_heading_that_the_driver_has_written_himself_stays()
    {
        var picture = TablesStage.Draw(new InfoOverlay(SevenPastNine), TablesStage.Alone(show: frame => frame.TimeRemaining = 2831), new() { Columns = [new() { Id = "time", Header = "REST" }] });
        Assert.Equal("LAPS REST SIM PC INC", picture.Lines[0]);
    }
}
