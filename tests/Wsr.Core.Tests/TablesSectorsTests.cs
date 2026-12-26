using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class TablesSectorsTests
{
    private static string[] Rows(TablePicture picture)
    {
        var from = picture.Style.HeaderHeight + (2 * picture.Style.RowHeight);
        return [.. picture.Texts.Where(text => text.Box.Y >= from).GroupBy(text => text.Box.Y).OrderBy(row => row.Key).Select(row => string.Join(' ', row.OrderBy(text => text.Left).Select(text => text.Text)))];
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void The_quickest_last_laps_of_the_class_stand_in_order_with_sectors_that_add_up(Sim sim)
    {
        var context = TablesStage.Shared(sim);
        var race = context.Race;
        var rows = Rows(TablesStage.Draw(new SectorsOverlay(), context));
        Assert.Equal(6, rows.Length);
        var laps = rows.Select(row => row.Split(' ')).ToArray();
        Assert.Equal(["1", "2", "3", "4", "5", "6"], laps.Select(row => row[0]));
        var times = laps.Select(row => Seconds(row[5])).ToArray();
        Assert.Equal(times.Order(), times);
        Assert.All(laps, row => Assert.Equal(Seconds(row[5]), Seconds(row[2]) + Seconds(row[3]) + Seconds(row[4]), 0.003));
        var best = race.Standings.Mine!.Rows.ToArray().Where(row => race.Laps[row.Car].LastCounts).Min(row => race.Laps[row.Car].Last);
        Assert.Equal(best, times[0], 0.001);
    }

    private static double Seconds(string text) => text.Split(':') is [var minutes, var rest] ? (60 * double.Parse(minutes)) + double.Parse(rest) : double.Parse(text);

    [Fact]
    public void The_loss_of_the_driver_stands_below_his_time_and_only_the_worst_sector_is_filled()
    {
        var context = TablesStage.Shared();
        var race = context.Race;
        var picture = TablesStage.Draw(new SectorsOverlay(), context);
        var first = Rows(picture)[0].Split(' ');
        var difference = picture.Lines.Single(line => line.StartsWith("TO #", StringComparison.Ordinal)).Split(' ');
        Assert.Equal("#" + first[1], difference[1]);
        var (mine, me) = (picture.Lines[1].Split(' '), race.Info.Driver(race.Me)!.CarNumber);
        Assert.Contains(me, mine);
        var at = Array.IndexOf(mine, me);
        for (var i = 0; i < 4; i++) Assert.Equal(Seconds(mine[at + 1 + i]) - Seconds(first[2 + i]), double.Parse(difference[2 + i].Replace('\u2212', '-')), 0.0015);
        Assert.InRange(picture.Count(DrawKind.Fill, picture.Style.Theme.Loss), 0, 1);
    }

    /// <summary>LMU says so while the lap is still running. A first sector of the driver that is five seconds too short would be the best of the day.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Who_cuts_a_corner_gets_no_star_for_it_and_the_lap_is_crossed_out(bool isCut, int stars)
    {
        const int me = 19;
        var signs = new List<int>();
        var overlay = new SectorsOverlay();
        TablePicture? running = null, finished = null;
        TablesStage.Play(TablesStage.Script with { Sim = Sim.LeMansUltimate }, 600, Cut, after: context =>
        {
            var race = context.Race;
            if (race.Frame.Cars[me].LapsCompleted == 3 && race.Sectors.Running(me, 0) > 0) running ??= TablesStage.Draw(overlay, context);
            if (race.Laps[me].All is [.., { Number: 4 }]) finished ??= TablesStage.Draw(overlay, context);
        });
        foreach (var picture in new[] { running!, finished! })
        {
            var cell = picture.Style.Columns.ToArray().Single(column => column.Spec.Id == "s1");
            var count = 0;
            foreach (ref readonly var command in picture.List.Commands)
                if (command.Kind == DrawKind.Shape && command.Box.X == cell.X && command.Box.Bottom < picture.Style.HeaderHeight + picture.Style.RowHeight) count++;
            signs.Add(count);
        }
        Assert.Equal([stars, stars], signs);
        Assert.Equal((0, isCut ? 1 : 0), (running!.Count(DrawKind.Fill, running.Style.Theme.Label), finished!.Count(DrawKind.Fill, finished.Style.Theme.Label)));

        void Cut(Frame frame)
        {
            ref var car = ref frame.Cars[me];
            if (car.LapsCompleted != 3) return;
            car.RunningSectors = car.RunningSectors with { One = car.RunningSectors.One - 5 };
            if (isCut) car.Flags |= CarFlags.LapInvalid;
        }
    }

    [Fact]
    public void The_driver_sees_his_place_also_when_he_is_not_among_the_best()
    {
        var context = TablesStage.Play(TablesStage.Script with { Player = 23 }, 420);
        var race = context.Race;
        var quicker = race.Standings.Mine!.Rows.ToArray().Count(row => race.Laps[row.Car].LastCounts && race.Laps[row.Car].Last < race.Laps[race.Me].Last);
        Assert.True(quicker > 5, $"Only {quicker} cars are quicker.");
        var picture = TablesStage.Draw(new SectorsOverlay(), context);
        Assert.StartsWith($"{quicker + 1} {race.Info.Driver(race.Me)!.CarNumber} ", picture.Lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain(Rows(picture), row => row.Contains($" {race.Info.Driver(race.Me)!.CarNumber} ", StringComparison.Ordinal));
    }

    /// <summary>iRacing tells the lap time seconds after the line. That is when the driver looks.</summary>
    [Fact]
    public void Right_after_the_line_the_sectors_are_those_of_the_lap_that_has_just_ended()
    {
        const int me = 19;
        string[]? waiting = null, known = null;
        var overlay = new SectorsOverlay();
        TablesStage.Play(TablesStage.Script, 420, after: context =>
        {
            if (known is not null || context.Race.Laps[me].All.Length < 2) return;
            if (context.Race.Sectors.Waits(me)) waiting = Mine();
            else if (waiting is not null) known = Mine();

            string[] Mine() => TablesStage.Draw(overlay, context).Lines[1].Split(' ')[^5..];
        });
        Assert.Equal("--", waiting![3]);
        Assert.Equal(waiting[..3], known![..3]);
        Assert.Equal(Seconds(known[3]), Seconds(known[0]) + Seconds(known[1]) + Seconds(known[2]), 0.02);
    }

    [Fact]
    public void Three_on_dry_and_three_on_wet_tyres_when_there_are_both()
    {
        // Every second car of the class takes slicks early on the drying track.
        var script = TablesStage.Script with { Weather = [new(0, 4, 0)], Plants = [.. Enumerable.Range(11, 14).Where(car => car % 2 == 0).Select(car => new Plant(PlantKind.ChangesTyres, 70, 5000, car, Strength: 0))] };
        var context = TablesStage.Play(script, 1000);
        var race = context.Race;
        var picture = TablesStage.Draw(new SectorsOverlay(), context);
        var rows = Rows(picture);
        var kinds = race.Standings.Mine!.Rows.ToArray().Where(row => race.Sectors.Last(row.Car, 0) > 0).GroupBy(row => race.Tyres.Kind(row.Car) == TyreKind.Wet).ToDictionary(group => group.Key, group => group.Count());
        Assert.True(kinds.GetValueOrDefault(true) >= 3 && kinds.GetValueOrDefault(false) >= 3, "The invented race has no cars on both kinds.");
        Assert.Equal(["1", "2", "3", "1", "2", "3"], rows.Select(row => row.Split(' ')[0]));
        Assert.Equal(["D", "D", "D", "W", "W", "W"], rows.Select(row => row.Split(' ')[^1]));
    }

    [Fact]
    public void Before_anybody_has_driven_a_lap_it_says_so()
    {
        var picture = TablesStage.Draw(new SectorsOverlay(), TablesStage.Play(TablesStage.Script, 75));
        Assert.True(picture.Shows("After the first complete lap"));
        Assert.DoesNotContain(picture.Lines, line => line.StartsWith("TO ", StringComparison.Ordinal));
    }

    [Fact]
    public void Who_is_alone_on_the_track_is_compared_with_his_own_best_lap()
    {
        var context = TablesStage.Play(new DemoScript { Field = [(DemoScript.Gt3, 1)], Player = 0 }, 500);
        var picture = TablesStage.Draw(new SectorsOverlay(), context);
        Assert.Contains(picture.Lines, line => line.StartsWith("TO MY BEST ", StringComparison.Ordinal));
        Span<char> buffer = stackalloc char[16];
        var race = context.Race;
        Assert.Contains(Format.Signed(buffer, race.Laps[0].Last - race.Laps[0].Best, 3).ToString(), picture.Lines.Single(line => line.StartsWith("TO ", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    [Fact]
    public void Headings_say_which_sectors_are_shown_when_the_track_has_more_than_three()
    {
        var context = TablesStage.Play(TablesStage.Script, 420, change: info => info with { Track = info.Track with { SectorStarts = [0, 0.1f, 0.35f, 0.45f, 0.7f, 0.8f] } });
        var picture = TablesStage.Draw(new SectorsOverlay(), context);
        var headings = picture.Lines[0].Split(' ')[2..5];
        Assert.All(headings, heading => Assert.Matches("^S[1-6]$", heading));
        Assert.Equal(headings.Order(), headings);
        Assert.Equal(context.Race.Sectors.Shown.ToArray().Select(sector => $"S{sector + 1}"), headings);
        Assert.NotEqual(["S1", "S2", "S3"], headings);
    }

    /// <summary>On the oval of Charlotte the third column stood there empty all evening.</summary>
    [Fact]
    public void A_track_with_two_sectors_has_two_columns()
    {
        var context = TablesStage.Play(TablesStage.Script, 420, change: info => info with { Track = info.Track with { SectorStarts = [0, 0.5f] } });
        var (picture, three) = (TablesStage.Draw(new SectorsOverlay(), context), TablesStage.Draw(new SectorsOverlay(), TablesStage.Shared()));
        Assert.Contains("S1 S2 LAP", picture.Lines[0], StringComparison.Ordinal);
        Assert.Contains("S1 S2 S3 LAP", three.Lines[0], StringComparison.Ordinal);
        Assert.True(picture.Style.TableWidth < three.Style.TableWidth);
    }
}
