using Wsr.Core.Manuals;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What the app knows about a car, the driver's own file about it, and the manuals.</summary>
public sealed class SmallCarPanelTests : IDisposable
{
    private const string Porsche = "porsche992rgt3";
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-car").FullName;
    private readonly FakeWeb _web = new();
    private PdfOutcome _pdf = PdfOutcome.Good;

    /// <summary>The shelf may still be writing its list in the background.</summary>
    public void Dispose()
    {
        for (var tries = 0; Directory.Exists(_folder); tries++)
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException) when (tries < 100)
            {
                Thread.Sleep(20);
            }
    }

    private string OwnFile => Path.Combine(_folder, "my-cars.json");

    private string Manuals => Directory.CreateDirectory(Path.Combine(_folder, "manuals")).FullName;

    private Stage Open(string path = Porsche, string name = "Porsche 911 GT3 R (992)")
    {
        var app = new StandInApp { Status = new AppStatus { Sim = Sim.IRacing, Game = "iRacing", Connected = true, CarPath = path, Car = name } };
        var cars = new CarLibrary(OwnFile);
        app.Extras.InsertRange(0, [cars, WholeApp.Tested(cars, path, name), new ManualShelf(Manuals, cars, _web, () => true, (_, _) => Task.FromResult(_pdf))]);
        var stage = new Stage(app, [new SetupPage()], height: 1800).Open("Setup");
        return path.Length > 0 ? stage.Click("Car") : stage;
    }

    private static Stage Wait(Stage stage, string text)
    {
        for (var tries = 0; !stage.Shows(text); tries++)
        {
            Assert.True(tries < 500, $"\"{text}\" does not come:\n{stage.Read()}");
            Thread.Sleep(10);
            stage.Send(default);
        }
        return stage;
    }

    [Fact]
    public void What_the_app_knows_comes_with_how_sure_it_is()
    {
        var stage = Open();
        Assert.True(stage.Shows("settings are checked, take the others as probable."));
        Assert.True(stage.Shows("On the dash the brake bias counts from 50: 4.00 means 54 percent."));
        stage.Click("All ");
        Assert.True(stage.Shows("softer"));         // the dampers of this car count backwards
        Assert.True(stage.Shows("more toe-in"));
        Assert.True(stage.Shows("checked"));
        const string about = "3 is linear, 1 starts gently, 2 is in between.";
        Assert.False(stage.Shows(about));
        stage.Click("Throttle shape");
        var (row, below) = (stage.Find("Throttle shape")!.Value, stage.Find(about)!.Value);
        Assert.True(below.Y >= row.Bottom && below.Bottom < row.Bottom + 40, $"{row} {below}");
        stage.Click("Throttle shape");
        Assert.False(stage.Shows(about));
    }

    [Fact]
    public void Many_choices_are_told_below_their_line()
    {
        var stage = Open("acuraarx06gtp", "Acura ARX-06 GTP");
        stage.Click("All ");
        Assert.True(stage.Shows("Disconnected to Stiff"));
        stage.Click("Front anti-roll bar size");
        Assert.True(stage.Shows("To choose from: Disconnected, Soft, Medium, Stiff."));
        Assert.True(stage.Shows("more friction") && stage.Shows("a larger one"));
    }

    [Fact]
    public void Two_kinds_of_brake_pads_are_not_more_or_less()
    {
        var pads = new CarLibrary().Find("bmwm4gt4")!.Settings.Single(setting => setting.Id == "brake-pads");
        Assert.Equal((Direction.Unknown, "Sprint, Endurance"), (pads.Amount, string.Join(", ", pads.Choices)));
    }

    [Fact]
    public void The_way_back_with_the_wing_is_told_only_where_it_is_another_one()
    {
        var stage = Open("dallarap217", "Dallara P217");
        Assert.True(stage.Shows("front 3 mm lower or rear 3.5 mm higher"));
        Assert.True(stage.Shows("Keeps the balance in fast corners. Above 17 more wing only costs speed."));
        Assert.True(stage.Shows("front 2 mm higher or rear 5 mm lower"));
        stage = Open("ferrari296gt3", "Ferrari 296 GT3");
        Assert.True(stage.Shows("Rear wing up by 1"));
        Assert.True(stage.Shows("Keeps the balance in fast corners, probably."));
        Assert.False(stage.Shows("Rear wing down by 1"));
    }

    [Fact]
    public void Of_a_ride_height_that_is_known_at_one_end_only_that_end_is_shown()
    {
        var stage = Open("bmwlmdh", "BMW M Hybrid V8");
        Assert.True(stage.Shows("50 mm rear"));
        Assert.True(stage.Shows("Run the front as low as it goes without touching the ground."));
    }

    [Fact]
    public void After_the_game_was_closed_the_last_car_stays()
    {
        var stage = Open();
        stage.App.Status = new AppStatus();
        Assert.True(stage.Send(default).Shows("Porsche 911 GT3 R (992)"));
    }

    [Fact]
    public void A_car_that_nobody_knows_is_no_empty_page()
    {
        var stage = Open("brandnewcar", "Brand New GT3");
        Assert.True(stage.Shows("Brand New GT3"));
        Assert.True(stage.Shows("Nothing is known about this car yet."));
        Assert.True(stage.Shows("Open my car file"));
    }

    [Fact]
    public void Before_the_first_car_only_the_file_and_the_manuals_are_there()
    {
        var stage = Open("", "");
        Assert.True(stage.Shows("Get into a car once"));
        Assert.True(stage.Shows("Open my car file"));
        Assert.True(stage.Shows("Look for new manuals once a week"));
        Assert.False(stage.Shows("Add a PDF"));     // for which car?
    }

    [Fact]
    public void The_drivers_own_facts_count_as_soon_as_he_is_back_from_the_editor()
    {
        var stage = Open();
        stage.Click("Open my car file");
        Assert.Equal([OwnFile], stage.Links);
        Assert.Contains("Your own facts about cars", File.ReadAllText(OwnFile), StringComparison.Ordinal);
        Change("""{ "Porsche 911 GT3 R (992)": { "notes": ["Loses the rear when the tank is nearly empty."] } }""", 1);
        Wait(stage, "Loses the rear when the tank is nearly empty.");
        Change("""{ "Porsche 911 GT3 R (992)": { "notes": ["Now without the last bracket"] }""", 2);
        Wait(stage, "my-cars.json has a mistake near line 1");
        Assert.False(stage.Shows("Now without the last bracket"));
        Change("""{ "Porsche 911 GT3 R (992)": { "notes": ["Now with it."] } }""", 3);
        Assert.False(Wait(stage, "Now with it.").Shows("my-cars.json has a mistake"));

        void Change(string text, int minutes)
        {
            File.WriteAllText(OwnFile, text);
            File.SetLastWriteTimeUtc(OwnFile, DateTime.UtcNow.AddMinutes(minutes));
        }
    }

    [Fact]
    public void A_file_that_the_editor_holds_at_that_moment_is_tried_again()
    {
        var stage = Open();
        File.WriteAllText(OwnFile, """{ "Porsche 911 GT3 R (992)": { "notes": ["Good on old tyres."] } }""");
        using (new FileStream(OwnFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Wait(stage, "my-cars.json cannot be opened right now.");
        Wait(stage, "Good on old tyres.");
        Assert.False(stage.Shows("cannot be opened"));
    }

    [Fact]
    public void A_PDF_is_added_for_the_car_he_drives_and_opens_with_a_click()
    {
        var stage = Open();
        Assert.True(stage.Shows("None for this car yet."));
        stage.Click("Add a PDF");                   // and closes the list of files again
        stage.File = Path.Combine(_folder, "My guide.pdf");
        File.WriteAllText(stage.File, "a guide");
        stage.Click("Add a PDF");
        Wait(stage, "My guide.pdf");
        Assert.True(stage.Shows("Added by you"));
        stage.Click("Open");
        Assert.Equal([Path.Combine(Manuals, "My guide.pdf")], stage.Links);
    }

    [Fact]
    public void A_PDF_without_text_says_why_it_is_no_help()
    {
        var stage = Open();
        _pdf = PdfOutcome.NoText;
        stage.File = Path.Combine(_folder, "Scan.pdf");
        File.WriteAllText(stage.File, "only pictures");
        stage.Click("Add a PDF");
        Wait(stage, PdfText.ProblemOf(PdfOutcome.NoText));
        Assert.False(stage.Shows("Scan.pdf"));
    }

    [Fact]
    public void A_new_version_of_a_manual_tells_what_has_changed_and_other_cars_stay_folded()
    {
        File.WriteAllText(Path.Combine(Manuals, "manuals.json"), """
            { "Manuals": [
              { "Car": "Porsche 911 GT3 R (992)", "File": "Porsche-V1.pdf", "Address": "https://s100.iracing.com/a.pdf", "Added": "2026-11-01T20:00:00Z" },
              { "Car": "Dallara P217", "File": "Dallara.pdf", "Address": "https://s100.iracing.com/b.pdf", "Added": "2026-11-02T20:00:00Z" },
              { "Car": "Porsche 911 GT3 R (992)", "File": "Porsche-V2.pdf", "Address": "https://s100.iracing.com/c.pdf", "Added": "2026-12-01T20:00:00Z", "Changes": ["Rear wing angle: range changed from 1-10 to 0-12"] }
            ] }
            """);
        foreach (var file in (string[])["Porsche-V1.pdf", "Porsche-V2.pdf", "Dallara.pdf"]) File.WriteAllText(Path.Combine(Manuals, file), "");
        var stage = Open();
        Assert.True(stage.Shows("Rear wing angle: range changed from 1-10 to 0-12"));
        Assert.True(stage.Find("Porsche-V2.pdf")!.Value.Y < stage.Find("Porsche-V1.pdf")!.Value.Y);
        Assert.False(stage.Shows("Dallara.pdf"));
        stage.Click("Of other cars (1)");
        Assert.True(stage.Shows("Dallara P217. From iRacing, 2 November 2026."));
    }

    [Fact]
    public void The_weekly_look_can_be_switched_off_and_is_found_by_the_search()
    {
        var stage = Open();
        stage.Click("Find a setting").Type("manual");
        Assert.True(stage.Shows("Look for new manuals once a week"));
        stage.Click("Look for new manuals once a week");
        Assert.False(stage.App.Settings.SetupLab.CheckManuals);
    }
}
