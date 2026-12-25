using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class TablesInfoTests
{
    private sealed class Clock(int hour, int minute) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 24, hour, minute, 30, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static TablePicture Draw(OverlayContext context) => TablesStage.Draw(new InfoOverlay(new Clock(21, 7)), context);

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

    [Fact]
    public void Races_of_more_than_a_hundred_laps_are_written_as_large_as_the_others()
    {
        var context = TablesStage.Alone(show: frame => frame.Cars[0].Lap = 88);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotal), 104);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotalOther), 105);
        var picture = Draw(context);
        Assert.Equal((picture.Style.ValueBold, picture.Style.Value), (picture.Find("88").Font, picture.Find("/104-105").Font));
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
    [InlineData(14, 25, 0.4f, "14 /25")]
    [InlineData(14, 25, 0.7f, "14 /25 ~L80")]
    [InlineData(5, -1, 0.7f, "5")]
    [InlineData(-1, 25, 0.7f, "--")]
    public void Points_stand_beside_their_limit_and_the_lap_on_which_they_are_gone(int points, int next, float chance, string expected) =>
        Assert.EndsWith("21:07 " + expected, Points(points, next, chance, 80.4f).Lines[^1], StringComparison.Ordinal);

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

    /// <summary>In the last hours of a long race both can have three digits. What he has got is certain, the lap is a guess.</summary>
    [Fact]
    public void The_lap_on_which_the_points_are_gone_never_covers_them()
    {
        Assert.EndsWith(" 21/25 ~L127", Points(21, 25, 0.9f, 127).Lines[^1], StringComparison.Ordinal);
        Assert.EndsWith(" 121/125", Points(121, 125, 0.9f, 527).Lines[^1], StringComparison.Ordinal);
        Assert.EndsWith(" 112 /125", Points(112, 125, 0.9f, 527).Lines[^1], StringComparison.Ordinal);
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
        var picture = TablesStage.Draw(new InfoOverlay(new Clock(21, 7)), TablesStage.Alone(show: frame => frame.TimeRemaining = 2831), new() { Columns = [new() { Id = "time", Header = "REST" }] });
        Assert.Equal("LAPS REST SIM PC INC", picture.Lines[0]);
    }
}
