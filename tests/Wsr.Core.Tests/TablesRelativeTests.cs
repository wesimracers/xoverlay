using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class TablesRelativeTests
{
    /// <summary>The player, two cars right ahead of him on the road (41, 42) and two behind (43, 44), each as many laps away in the race as a test wants. Class 3 is his own.</summary>
    private static OverlayContext Around(params (int Laps, int Class)[] others) => TablesStage.Alone(show: frame =>
    {
        frame.CarCount = others.Length + 1;
        for (var i = 0; i < others.Length; i++)
            frame.Cars[i + 1] = frame.Cars[0] with { LapFraction = 0.4f + ((i < 2 ? 1 : -1) * 0.004f * ((i % 2) + 1)), LapsCompleted = 17 + others[i].Laps, Lap = 18 + others[i].Laps };
        for (var car = 0; car < frame.CarCount; car++)
            frame.Cars[car].ClassPosition = frame.Cars[car].Position = 1 + Enumerable.Range(0, frame.CarCount).Count(other => (other == 0 ? 3 : others[other - 1].Class) == (car == 0 ? 3 : others[car - 1].Class) && frame.Cars[other].RaceDistance > frame.Cars[car].RaceDistance);
    }, drivers: [.. others.Select((other, i) => new DriverEntry { CarIndex = i + 1, EntryId = i + 2, CarNumber = $"{i + 41}", ClassId = other.Class, ClassName = other.Class == 3 ? "GT3" : "GTP", ClassSpeed = other.Class == 3 ? 50 : 100, ReferenceLap = 100 })]);

    private static ColumnPlace Column(TablePicture picture, string id) => picture.Style.Columns.ToArray().Single(column => column.Spec.Id == id);

    /// <summary>What stands in this column in the row of this car.</summary>
    private static TableText Cell(TablePicture picture, string number, string column) => picture.Texts.Last(text => text.Box.Y == picture.Find(number).Box.Y && text.Box.X == Column(picture, column).X);

    [Fact]
    public void Only_places_of_cars_he_races_are_bright_and_bold()
    {
        var picture = TablesStage.Draw(new RelativeOverlay(), Around((0, 3), (1, 3), (0, 1), (-1, 3)));
        var theme = picture.Style.Theme;
        // The same class on the same lap, and he himself.
        Assert.All(["7", "41"], number => Assert.Equal((theme.Key, picture.Style.ValueBold), (Cell(picture, number, "pos").Color, Cell(picture, number, "pos").Font)));
        // A lap ahead, another class, a lap behind.
        Assert.All(["42", "43", "44"], number => Assert.Equal((theme.Label, picture.Style.Value), (Cell(picture, number, "pos").Color, Cell(picture, number, "pos").Font)));
    }

    [Fact]
    public void Cars_on_another_lap_have_a_line_over_or_under_their_number()
    {
        var picture = TablesStage.Draw(new RelativeOverlay(), Around((0, 3), (1, 3), (0, 3), (-1, 3)));
        var theme = picture.Style.Theme;
        Assert.Equal((1, 1), (picture.Count(DrawKind.Fill, theme.LapUp), picture.Count(DrawKind.Fill, theme.LapDown)));
    }

    [Fact]
    public void The_gap_in_the_race_counts_laps_also_for_other_classes()
    {
        var context = Around((0, 3), (2, 1), (0, 3), (-1, 3));
        var picture = TablesStage.Draw(new RelativeOverlay(), context, new() { Columns = [new() { Id = "pos" }, new() { Id = "number" }, new() { Id = "gap" }, new() { Id = "last", On = false }, new() { Id = "car", On = false }] });
        Assert.Equal("+2L", Cell(picture, "42", "gap").Text);
        Assert.Matches(@"^\+0\.[1-9]$", Cell(picture, "41", "gap").Text);
        Assert.Matches("^\u22120\\.[1-9]$", Cell(picture, "43", "gap").Text);
        Assert.Equal("\u22121L", Cell(picture, "44", "gap").Text);
    }

    /// <summary>The leader is right behind me on the road, nearly a lap ahead of me and a little more than one ahead of the car behind him. That one is still a second behind me, and no lap.</summary>
    [Fact]
    public void Between_two_cars_on_the_same_lap_there_is_no_lap_even_when_the_leader_has_lapped_only_one_of_them()
    {
        var context = Around((0, 3), (0, 3), (1, 3), (0, 3));
        var standings = context.Race.Standings;
        Assert.True(standings.TryRow(0, out var mine) && standings.TryRow(4, out var his) && (mine.LapsDown, his.LapsDown) == (0, 1));
        var picture = TablesStage.Draw(new RelativeOverlay(), context, new() { Columns = [new() { Id = "number" }, new() { Id = "gap" }] });
        Assert.Matches("^\u22120\\.[1-9]$", Cell(picture, "44", "gap").Text);
        Assert.Equal("+1L", Cell(picture, "43", "gap").Text);
    }

    [Fact]
    public void The_car_the_engineer_talks_about_has_a_frame_until_he_has_finished()
    {
        var context = Around((0, 3), (0, 3), (0, 3), (0, 3));
        var picture = TablesStage.Draw(new RelativeOverlay(), context);
        Assert.Equal(0, picture.Count(DrawKind.Stroke, picture.Style.Theme.Key));
        context.Pointed = new PointedCar(3, context.Race.Now + 3);
        var changed = picture.Again();
        Assert.Equal(1, picture.Count(DrawKind.Stroke, picture.Style.Theme.Key));
        Assert.Equal(new Box(0, picture.Find("43").Box.Y, picture.Width, picture.Style.RowHeight), Assert.Single(changed.Boxes.ToArray()));
        context.Race.Frame.Clock += 3.1;
        picture.Again();
        Assert.Equal(0, picture.Count(DrawKind.Stroke, picture.Style.Theme.Key));
    }

    [Fact]
    public void A_car_that_was_not_heard_from_for_a_second_is_grey()
    {
        var context = Around((0, 3), (0, 3), (0, 3), (0, 3));
        var frame = context.Race.Frame;
        frame.Cars[1].SeenAt = frame.SessionTime - 1.5;
        var picture = TablesStage.Draw(new RelativeOverlay(), context);
        Assert.Equal(picture.Style.Theme.Off, Cell(picture, "41", "interval").Color);
        Assert.Equal(picture.Style.Theme.Key, Cell(picture, "42", "interval").Color);
    }

    [Fact]
    public void An_estimate_has_a_quiet_sign_and_the_number_keeps_its_place()
    {
        var picture = TablesStage.Draw(new RelativeOverlay(), Around((0, 3)));
        void Write(Trust trust)
        {
            picture.List.Begin(100, 30, Rgba.Black);
            TableParts.Value(picture.List, picture.Style, new Box(0, 0, 90, 30), "+0.9", trust, picture.Style.Theme.Key, picture.Style.Key);
        }
        Write(Trust.Measured);
        var measured = picture.Texts.Single();
        Write(Trust.Estimated);
        Assert.Equal(["~", "+0.9"], picture.Texts.Select(text => text.Text));
        Assert.Equal(measured, picture.Texts[1]);
        Assert.Equal(picture.Style.Theme.Label, picture.Texts[0].Color);
        Assert.True(picture.Texts[0].Box.Right <= measured.Left + 1);
        Write(Trust.Old);
        Assert.Equal(("+0.9", picture.Style.Theme.Off), (picture.Texts.Single().Text, picture.Texts.Single().Color));
        Write(Trust.Unknown);
        Assert.Equal("--", picture.Texts.Single().Text);
    }

    [Fact]
    public void A_click_on_a_row_reports_that_car()
    {
        var context = Around((0, 3), (0, 3), (0, 3), (0, 3));
        var overlay = new RelativeOverlay();
        var picture = TablesStage.Draw(overlay, context, new() { Columns = [new() { Id = "report" }] });
        var column = Column(picture, "report");
        Assert.True(overlay.WantsClicks(picture.Style));
        Assert.Equal("relative:3", overlay.Click(context, picture.Style, column.X + 3, picture.Find("43").Box.Y + 3).Argument);
        Assert.Equal(CommandKind.None, overlay.Click(context, picture.Style, column.X + column.Width + 30, picture.Find("43").Box.Y + 3).Kind);
    }
}
