using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Setup;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The laps out of the telemetry files, on the page Setup.</summary>
public sealed class LapPanelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-laps").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Nobody has been in a car since the app was started: that is the moment to look back.</summary>
    private Stage Open(ITelemetryFiles files, Action<StandInApp>? prepare = null)
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        WholeApp.Furnish(app, _folder);
        app.Extras.InsertRange(0, [files, new SetupLab(NoKnowledge.Instance, app.Service<ICarLibrary>(), RunAtOnce.Instance)]);
        prepare?.Invoke(app);
        return new Stage(app, WholeApp.Pages(), 1180, 1400).Open("Setup").Wait().Click("Laps");
    }

    private static Stage LookAgain(Stage stage)
    {
        stage.Ui.Nodes = [];
        var button = stage.Send(default).Ui.Nodes!.Find(node => node.Name == "Look again")!.Box;
        return stage.Click(button.X + 5, button.Y + 5);
    }

    [Fact]
    public void The_newest_drive_is_there_with_its_ride_heights_beside_what_is_best_for_the_car()
    {
        var stage = Open(StandInTelemetry.Evening());
        var text = stage.Read();
        Assert.Contains("Watkins Glen International, Boot, Acura ARX-06, Practice", text);
        Assert.Contains("1:20.418\n", text);
        Assert.Contains("Lap 3. One of 4 clean ones.", text);
        Assert.Contains("27.4 mm\n", text);
        Assert.Contains("Best for this car: 25 mm, so you are 2.4 mm above it.", text);
        Assert.Contains("Best for this car: 45 mm, so you are right there.", text);
        Assert.Contains("7 times", text);
        Assert.Contains("1:32.418 out", text);
        Assert.Contains("1:37.600 in", text);
        Assert.Contains("not finished", text);
    }

    [Fact]
    public void The_table_shows_the_lowest_the_average_or_the_highest()
    {
        var stage = Open(StandInTelemetry.Evening());
        Assert.True(stage.Shows("27.0") && stage.Shows("45.1") && !stage.Shows("13.0"));
        Assert.True(stage.Click("Lowest").Shows("13.0") && !stage.Shows("27.0"));
        Assert.True(stage.Click("Highest").Shows("46.0"));
    }

    [Fact]
    public void Another_drive_can_be_chosen_and_one_without_ride_heights_shows_its_times()
    {
        var files = StandInTelemetry.Evening();
        var stage = Open(files).Click("Watkins Glen").Click("Road Atlanta");
        Assert.Equal("laps a.ibt", files.Asked[^1]);
        Assert.True(stage.Shows("1:15.100"));
        Assert.False(stage.Shows("Splitter") || stage.Shows("Front L") || stage.Shows("ride height,") || stage.Shows("Lowest"), stage.Read());
    }

    [Fact]
    public void Nothing_is_read_while_he_drives()
    {
        var files = StandInTelemetry.Evening();
        var stage = Open(files, app => app.Status = AppStatus.Empty with { Moving = true });
        Assert.True(stage.Shows("This is read as soon as you stand."));
        Assert.Empty(files.Asked);
        stage.App.Status = AppStatus.Empty;
        Assert.True(stage.Send(default).Send(default).Shows("1:20.418"));
        Assert.Equal(["drives", "laps b1.ibt"], files.Asked);
        // Once is enough: a page is drawn many times.
        stage.Move(10, 10).Move(20, 20);
        Assert.Equal(2, files.Asked.Count);
    }

    [Fact]
    public void Who_drives_off_while_a_file_is_read_stops_the_reading_and_gets_it_later()
    {
        var files = StandInTelemetry.Evening();
        var slow = new TaskCompletionSource();
        files.Disk = slow.Task;
        var stage = Open(files);
        Assert.True(stage.Shows("Reading. A long drive takes some seconds."));
        stage.App.Status = AppStatus.Empty with { Moving = true };
        stage.Send(default);
        slow.SetResult();
        Assert.False(stage.Send(default).Shows("1:20.418"));
        stage.App.Status = AppStatus.Empty;
        Assert.True(stage.Send(default).Send(default).Shows("1:20.418"));
    }

    [Fact]
    public void A_new_stint_is_there_when_he_comes_back_to_the_page()
    {
        var files = StandInTelemetry.Evening();
        var stage = Open(files);
        files.Drives[0] = (files.Drives[0].Drive, [.. files.Drives[0].Laps, StandInTelemetry.Lap(3, 9, 79.9f)]);
        stage.Clock += 60;
        Assert.True(stage.Send(default).Send(default).Shows("1:19.900"));
        files.Drives[0] = (files.Drives[0].Drive, [.. files.Drives[0].Laps, StandInTelemetry.Lap(3, 10, 79.8f)]);
        Assert.False(stage.Send(default).Shows("1:19.800"));
        Assert.True(LookAgain(stage).Shows("1:19.800"));
    }

    [Fact]
    public void Without_files_it_says_where_they_come_from()
    {
        var empty = Open(new StandInTelemetry());
        Assert.True(empty.Shows("There are no files yet. When iRacing writes them, you choose below.") && empty.Shows("In testing and practice"), empty.Read());
        var stage = Open(new StandInTelemetry { Disk = Task.FromException(new IOException("no")) });
        Assert.True(stage.Shows("There are no files yet."), stage.Read());
    }

    [Fact]
    public void The_search_knows_the_page() => Assert.True(Open(StandInTelemetry.Evening()).Click("Find a setting").Type("ride height").Shows("Laps and ride heights"));
}
