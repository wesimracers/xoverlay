using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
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
        var best = race.Standings.Mine!.Rows.ToArray().Where(row => TableParts.LastCounts(race, row.Car)).Min(row => race.Laps[row.Car].Last);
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
}
