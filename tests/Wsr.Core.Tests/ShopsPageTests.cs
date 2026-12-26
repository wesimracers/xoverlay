using System.Text.Json;
using Wsr.Core.Doctor;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Shops;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>What the driver sees and clicks: the card on Home, the part for shops on the page Setup, names in plain words, and the hint on the grid.</summary>
public sealed class ShopsPageTests : IDisposable
{
    private readonly ShopStage _shops = new();
    private readonly StandInApp _app = new();
    private readonly Stage _stage;

    public ShopsPageTests()
    {
        _app.Settings.General.FirstRunDone = true;
        _app.Status = new AppStatus { Parts = [new("Setup", Health.Waiting, "Say where your new setups belong.", "Setup")] };
        var lab = new SetupLab(new MemoryKnowledge(), new StageCars(), RunAtOnce.Instance);
        _app.Extras.InsertRange(0, [_shops.Desk, lab, new Manuals.ManualShelf(Path.Combine(_shops.Root, "manuals"), new StageCars(), new Net.DotNetWeb(), () => false, (_, _) => Task.FromResult(Manuals.PdfOutcome.Good))]);
        _stage = new Stage(_app, [new HomePage(), new SetupPage()], height: 3000);
    }

    public void Dispose() => _shops.Dispose();

    /// <summary>The app hands over changed settings by itself.</summary>
    private Stage Click(string text)
    {
        _stage.Send(default).Click(text);
        _shops.Desk.Apply(_app.Settings.Shops);
        _shops.Pass(1);
        return _stage.Send(default);
    }

    private Stage Shops() => _stage.Open("Setup").Click("Shops");

    /// <summary>He had opened the page of his shop, was signed in there, and nothing said that the next step is his, and that sorting was still off.</summary>
    [Fact]
    public void The_shops_say_what_comes_next_and_when_nothing_would_happen()
    {
        const string off = "Sorting is off, so what you download stays in your downloads. Switch it on in the card Downloads above.";
        _shops.Set(sort: null);
        Assert.False(Shops().Shows(off));
        _app.Settings.Shops.Mine.Add("vrs");
        _app.Save();
        Assert.Contains(off, _stage.Send(default).Read().ReplaceLineEndings(" "), StringComparison.Ordinal);
        Click("Yes, sort my setups");
        Assert.DoesNotContain("Sorting is off", _stage.Read(), StringComparison.Ordinal);
        Assert.Contains("it waits for your downloads", _stage.Read().ReplaceLineEndings(" "), StringComparison.Ordinal);
    }

    // ---- Home ----

    [Fact]
    public void Home_is_quiet_as_long_as_nothing_has_happened() => Assert.False(_stage.Shows("Setups"));

    [Theory]
    [InlineData("Yes, sort my setups", true)]
    [InlineData("No", false)]
    public void The_first_new_setup_brings_one_question(string answer, bool sorts)
    {
        _shops.Set(sort: null).Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.True(_stage.Open("Home").Shows("1 new setup is in your downloads. Shall wesimracers put a copy where the game looks for it, now and from now on?"), _stage.Read());
        Click(answer);
        _shops.Pass();
        Assert.Equal(sorts ? SortWish.Yes : SortWish.No, _shops.Desk.Wish);
        Assert.Equal(sorts ? 1 : 0, _shops.InPlace.Count);
        Assert.False(_stage.Send(default).Shows("Shall wesimracers"));
    }

    [Fact]
    public void Home_tells_what_was_put_in_place_and_takes_it_back()
    {
        _shops.Download("VRS_296GT3_Monza_R1.sto", ShopStage.Sto(1)).Pass();
        Assert.True(_stage.Open("Home").Shows("A setup for the Ferrari 296 GT3 at Monza is in place (MON)."), _stage.Read());
        Assert.False(Click("Undo").Shows("Ferrari"));
        Assert.Empty(_shops.InPlace);
        // Yesterday's news are none.
        _shops.Download("VRS_296GT3_Spa_R1.sto", ShopStage.Sto(2)).Pass();
        Assert.True(_stage.Send(default).Shows("Spa"));
        _shops.Now = _shops.Now.AddHours(25);
        Assert.False(_stage.Send(default).Shows("Spa"));
    }

    [Theory]
    [InlineData("Answer")]
    [InlineData("Say where your new setups belong")]
    public void From_Home_it_is_one_click_to_the_question(string click)
    {
        _shops.Download("25S1W10-GnG-PCUP-Suzuka-Race.sto", ShopStage.Sto(1)).Pass();
        Click(click);
        Assert.True(_stage.Send(default).Shows("For which car is this file, at Suzuka?"), _stage.Read());
        Click("Porsche 911 Cup (992.2)");
        Assert.Equal(["porsche9922cup/SUZ/25S1W10-GnG-PCUP-Suzuka-Race.sto"], _shops.InPlace);
        Assert.False(_stage.Shows("For which car"));
    }

    [Fact]
    public void A_new_race_week_has_a_button_for_every_shop_he_has_named()
    {
        Assert.False(_stage.Open("Home").Shows("New race week"));
        Shops();
        Click("VRS");
        Click("GO Setups");
        Assert.Equal(["vrs", "go"], _app.Settings.Shops.Mine);
        Assert.True(_stage.Open("Home").Shows("Not this week"), _stage.Read());
        Click("VRS");
        Assert.True(_stage.Shows("Done"));
        Click("GO Setups");
        Assert.Equal(["https://app.vrs.racing/#/DataPacks", "https://gosetups.gg/setups/iracing/"], _stage.Links);
        Assert.False(_stage.Shows("New race week"));
        _shops.Now = _shops.Now.AddDays(5);
        Assert.True(_stage.Send(default).Shows("New race week. Your shops:"));
        Assert.False(Click("Not this week").Shows("New race week"));
    }

    // ---- questions ----

    [Fact]
    public void A_file_that_says_nothing_is_asked_about_with_what_he_drives_first()
    {
        _shops.Download("Q.sto", ShopStage.Sto(1)).Download("R.sto", ShopStage.Sto(2)).Pass();
        Shops();
        Assert.True(_stage.Shows("For which car and track are these files?"));
        Click("Put them there");        // nothing is chosen yet
        Assert.Empty(_shops.InPlace);
        _stage.Click("Car?");
        Assert.True(_stage.Shows("Ferrari 296 GT3"));
        Assert.False(_stage.Shows("BMW M4 G82 GT4 Evo"));       // his folder for it is empty
        _stage.Click("Another car").Click("Car?").Click("BMW M4 G82 GT4 Evo");
        _stage.Click("Track?");
        Assert.True(_stage.Shows("Road America"));
        Assert.False(_stage.Shows("Barber"));
        _stage.Click("Another track").Click("Track?").Click("Barber");
        Click("Put them there");
        Assert.Equal(["bmwm4evogt4/BAR/Q.sto", "bmwm4evogt4/BAR/R.sto"], _shops.InPlace);
        Assert.True(_stage.Shows("Load each of them once in the garage of iRacing, without driving. Then all its values are known here."));
    }

    [Fact]
    public void As_long_as_he_has_not_decided_the_page_asks_and_shows_no_switch_that_is_off()
    {
        _shops.Set(sort: null);
        Assert.True(Shops().Shows("Yes, sort my setups"), _stage.Read());
        Assert.False(_stage.Shows("Sort what I download"));
        Click("No");
        Assert.False(_shops.Desk.Watches);
        Assert.True(_stage.Shows("Sort what I download"));
        Click("Sort what I download");
        Assert.True(_shops.Desk.Watches);
    }

    [Fact]
    public void Many_questions_can_be_left_with_one_click()
    {
        for (var i = 0; i < 8; i++) _shops.Download($"Q{i} of a friend.sto", ShopStage.Sto(i), $"https://{i}.example.com").Pass(200);
        Shops();
        Assert.Equal(8, _shops.View.Waiting.Count);
        Click("Leave all of them");
        Assert.Empty(_shops.View.Waiting);
        Assert.Empty(_shops.InPlace);
    }

    [Fact]
    public void It_is_said_plainly_what_the_app_does_not_do_at_a_shop()
    {
        Shops();
        Click("VRS");
        Assert.True(_stage.Shows("so this app asks for no login"), _stage.Read());
        Click("VRS");
        Click("GO Setups");
        Assert.False(_stage.Shows("forbid"));
        Assert.True(_stage.Shows("GO Setups says that GO Fast, its own program, puts your setups in place."));
    }

    [Fact]
    public void Files_can_be_left_and_a_missing_folder_is_no_question()
    {
        _shops.Download("Q.sto", ShopStage.Sto(1)).Download("GO3 963 LMDh SPA Q01.svm", ShopStage.Svm("Porsche_963"), ShopStage.Go).Pass();
        Assert.True(_stage.Open("Setup").Shows("Shops (1)"), _stage.Read());
        _stage.Click("Shops (1)");
        Assert.True(_stage.Shows("Le Mans Ultimate has no folder for Spa yet. It makes one when you have been there."));
        Click("Leave it");
        Assert.False(Click("Forget it").Shows("Spa"));
        Assert.True(_stage.Shows("Shops"));
        Assert.Empty(_shops.View.Waiting);
    }

    // ---- add-ons ----

    [Fact]
    public void An_add_on_is_shown_for_what_it_is_before_it_may_run()
    {
        _shops.Install("pit-lane", """{ "interface": 1, "name": "Pit Lane Setups", "address": "https://app.vrs.racing/packs", "start": "fetch.ps1", "login": true }""").Pass(5);
        Shops();
        Assert.True(_stage.Shows("This add-on is not part of wesimracers. It can do everything you can do on this PC. Allow it only if you have read it or trust who wrote it."), _stage.Read());
        Assert.True(_stage.Shows("VRS forbids programs that fetch by themselves, unless it has allowed yours in writing. Without that you risk your account there."));
        Assert.True(_stage.Shows("It has 2 files and starts fetch.ps1 with PowerShell. It needs your name and your password for the shop, and gets both."));
        Assert.False(_stage.Shows("Fetch now"));
        Click("Allow it");
        Click("Fetch now");
        Assert.Equal(0, _shops.Starts);         // not without the login
        _stage.Click(_stage.Find("Your name or mail address there")!.Value.X + 700, _stage.Find("Your name or mail address there")!.Value.Y + 15).Type("driver@example.com").Key(UiKey.Enter);
        _stage.Click(_stage.Find("Your password there")!.Value.X + 700, _stage.Find("Your password there")!.Value.Y + 15).Type("secret-1").Key(UiKey.Enter);
        Assert.Equal(("driver@example.com", "secret-1"), (_shops.Secrets["shop:pit-lane:name"], _shops.Secrets["shop:pit-lane:password"]));
        Assert.DoesNotContain("secret-1", _stage.Send(default).Read());
        Assert.DoesNotContain("driver@", _stage.Read());
        Click("Fetch now");
        Assert.Equal(1, _shops.Starts);
        Assert.True(_stage.Shows("It found nothing for this week."));
        Click("Forget it");
        Assert.Empty(_shops.Secrets);
        Click("Do not allow it any more");
        Assert.True(_stage.Shows("Allow it"));
        // Whoever is not trusted any more does not keep a login either.
        _shops.Desk.KeepLogin("pit-lane", "a", "b");
        Click("Allow it");
        Click("Do not allow it any more");
        Assert.Empty(_shops.Secrets);
    }

    [Fact]
    public void What_an_add_on_prints_is_shown_while_it_runs()
    {
        Action<string> say = _ => { };
        _shops.Install("pit-lane", """{ "interface": 1, "name": "Pit Lane Setups", "address": "https://example.com", "start": "fetch.ps1" }""").Program = (_, _, line, stop) =>
        {
            say = line;
            return Task.Delay(Timeout.Infinite, stop).ContinueWith(_ => new AddOnEnd(0), TaskScheduler.Default);
        };
        _shops.Desk.Allow("pit-lane", _shops.View.AddOns[0].AddOn.Print);
        _shops.Pass(5);
        Shops();
        Click("Fetch now");
        say("2 of 9: BMW M4 GT3 EVO at Monza");
        _stage.Clock += 3;
        Assert.True(_stage.Send(default).Send(default).Shows("2 of 9: BMW M4 GT3 EVO at Monza"), _stage.Read());
    }

    [Fact]
    public void Day_and_hour_belong_to_the_driver()
    {
        _shops.Install("pit-lane", """{ "interface": 1, "name": "Pit Lane Setups", "address": "https://example.com", "start": "fetch.ps1", "day": "Friday", "hour": 18 }""").Pass(5);
        _shops.Desk.Allow("pit-lane", _shops.View.AddOns[0].AddOn.Print);
        Shops();
        Assert.True(_stage.Shows("Every Friday") && _stage.Shows("from 18:00"), _stage.Read());
        Click("Every Friday");
        Click("When I ask");
        Assert.False(_stage.Shows("from 18:00"));
        // It is Thursday, and the last Friday has gone by without a fetch.
        Assert.Equal(0, _shops.Pass(1000).Starts);
        Click("When I ask");
        Click("Every Wednesday");
        Assert.Equal(1, _shops.Pass(1000).Starts);
    }

    /// <summary>The text for an AI is the only description of the interface, so it must be complete and true.</summary>
    [Fact]
    public void The_text_for_an_ai_says_exactly_what_an_add_on_gets_and_gives()
    {
        Shops();
        Click("Copy the text");
        var text = _stage.Clipboard;
        Assert.StartsWith("Write an add-on for the Windows app \"wesimracers\"", text);
        Assert.EndsWith("--try-shop \"C:\\path\\to\\the\\folder\"", text.TrimEnd());
        Assert.DoesNotContain("```", text);
        var parts = text.Split(["THE FOLDER", "WHAT THE PROGRAM GETS", "WHAT IT GIVES BACK", "WHILE IT RUNS"], StringSplitOptions.None);
        // The example of shop.json is a good one.
        _shops.Install("example", parts[1][parts[1].IndexOf('{')..(parts[1].LastIndexOf('}') + 1)]);
        var addOn = Assert.Single(_shops.View.AddOns).AddOn;
        Assert.Equal(("", "Name of the shop", "https://www.example.com", true, DayOfWeek.Tuesday, 9, 10), (addOn.Problem, addOn.Name, addOn.Address, addOn.NeedsLogin, addOn.Day, addOn.Hour, addOn.Minutes));
        // The example of the input has the same names in the same places as the real one.
        var input = AddOn.Input(new DateOnly(2026, 12, 22), "x", [("a", "b")], [new SetupTrack("c", "d")], ("e", "f"));
        Assert.Equal(Shape(JsonDocument.Parse(input).RootElement), Shape(JsonDocument.Parse(parts[2][parts[2].IndexOf('{')..(parts[2].LastIndexOf('}') + 1)]).RootElement));
        // What it says about files.json is understood to the last word.
        var work = Directory.CreateDirectory(Path.Combine(_shops.Root, "work")).FullName;
        File.WriteAllText(Path.Combine(work, "files.json"), parts[3][parts[3].IndexOf('[')..(parts[3].LastIndexOf(']') + 1)].Replace("\"wet\": false", "\"wet\": true").Replace("\"safe\": false", "\"safe\": true").Replace("\"fixed\": false", "\"fixed\": true"));
        File.WriteAllBytes(Path.Combine(work, "download1.sto"), ShopStage.Sto(1));
        var parcel = Assert.Single(AddOn.Results(work, "example", addOn.Address, out _));
        Assert.Equal(("Name that the shop gives it.sto", "bmwm4gt3", "MON", new SetupName { Kind = SetupKind.Race, Wet = true, Safe = true, Fixed = true, Weather = new SetupWeather(66, "PARTLY_CLOUD", 56, "S", 7) }), (parcel.Name, parcel.Car, parcel.Track, parcel.Told));
        foreach (var sky in parts[3][(parts[3].IndexOf("sky: ", StringComparison.Ordinal) + 5)..].Split('.')[0].Replace(" or ", ", ").Split(", ")) Assert.NotNull(SetupWeather.Of(60, sky, 50, "N", 5));

        static string Shape(JsonElement json) => json.ValueKind switch
        {
            JsonValueKind.Object => $"{{{string.Join(',', json.EnumerateObject().Select(one => $"{one.Name}:{Shape(one.Value)}"))}}}",
            JsonValueKind.Array => $"[{Shape(json[0])}]",
            var kind => kind.ToString(),
        };
    }

    [Theory]
    [InlineData("vrs", "Shops and add-ons")]
    [InlineData("downloads", "Sort what I download")]
    [InlineData("short names", "Short names")]
    [InlineData("clean", "Without notes")]
    public void The_search_finds_it(string word, string title)
    {
        Assert.True(_stage.Click("Find a setting").Type(word).Shows(title), _stage.Read());
        if (word != "vrs") return;
        Assert.True(_stage.Click("Open").Shows("Your shops"), _stage.Read());
    }

    // ---- names in plain words ----

    /// <summary>The game tells all values of a setup when it is loaded in the garage. So nobody has to drive it first.</summary>
    [Fact]
    public void A_setup_that_was_only_loaded_in_the_garage_is_known_with_its_origin_and_in_plain_words()
    {
        const string name = "E_261215_F66_PARTLY_CLOUD_H56_S7.sto";
        var evening = new SetupEvening(null);
        evening.Load(SetupStage.Gt3(name));
        var window = new SetupWindow(evening).Click("Setups");
        Assert.Contains("E_261215_F66_PARTLY_CLOUD_H56_S7", window.Text);
        Assert.Contains("Endurance, week of 15 December, made for 19 °C, 56 % humidity. On the car now, not driven yet", window.Sentences);
        window.Settings.Look.Celsius = false;
        Assert.Contains("made for 66 °F", window.Wait().Sentences);
    }

    [Fact]
    public void A_setup_from_a_shop_is_a_bought_one_without_a_question_and_no_ai_gets_to_see_it()
    {
        Directory.CreateDirectory(Path.Combine(_shops.Setups, "demogt3"));
        // The name alone would not say where it is from.
        _shops.Install("friend").Program = (work, _, _, _) =>
        {
            File.WriteAllBytes(Path.Combine(work, "R1.sto"), ShopStage.Sto(1));
            File.WriteAllText(Path.Combine(work, "files.json"), """[ { "file": "R1.sto", "car": "demogt3", "track": "MON" } ]""");
            return Task.FromResult(new AddOnEnd(0));
        };
        _shops.Desk.Allow("friend", _shops.View.AddOns[0].AddOn.Print);
        _shops.Pass(1).Desk.Fetch("friend");
        var evening = new SetupEvening(SetupStage.Gt3("R1.sto"), shopOf: _shops.Desk.ShopOf);
        var entry = Assert.Single(evening.View.Setups);
        Assert.Equal((SetupOrigin.Bought, true, "Pit Lane Setups"), (entry.Origin, entry.Restricted, entry.Shop));
        Assert.Contains("Race. On the car now, not driven yet, from Pit Lane Setups, the engineer does not see it", new SetupWindow(evening).Click("Setups").Sentences);
        // One changed click in the garage does not make it his own, but his own word does.
        evening.Load(SetupStage.Gt3("R1.sto", 2, ("Chassis/Rear/RearWingAngle", "8 degrees")));
        Assert.All(evening.View.Setups, setup => Assert.True(setup.Restricted));
        evening.Lab.Tell([evening.View.Setups[0].Setup.Print], SetupOrigin.Own);
        evening.Load(SetupStage.Gt3("R1.sto", 3, ("Chassis/Rear/RearWingAngle", "9 degrees")));
        Assert.Equal((SetupOrigin.Own, SetupOrigin.Own, SetupOrigin.Bought), (evening.View.Setups[0].Origin, evening.View.Setups[1].Origin, evening.View.Setups[^1].Origin));
    }

    // ---- on the grid ----

    [Theory]
    [InlineData("VRS_26S4AB_296GT3_Monza_Q1.sto", 1, "The qualifying setup is on the car")]
    [InlineData("QW.sto", 6, "The qualifying setup is on the car")]
    [InlineData("my qualy setup", 1, "The qualifying setup is on the car")]
    [InlineData("EW_261215.sto", 1, "The setup for a wet track is on the car")]
    [InlineData("VRS_296GT3_Spa_R_Wet.sto", 1, "The setup for a wet track is on the car")]
    [InlineData("VRS_296GT3_Spa_R_Wet.sto", 2, "")]
    [InlineData("VRS_296GT3_Spa_R_Wet.sto", 0, "")]
    [InlineData("E_261215_F66_CLEAR_H56_S7.sto", 5, "The setup for a dry track is on the car")]
    [InlineData("E_261215_F66_CLEAR_H56_S7.sto", 3, "")]
    [InlineData("VRS_296GT3_Spa_R1.sto", 5, "")]                 // it may be made for rain, and not say it
    [InlineData("VRS_Porsche_911_GT3_R_Monza_R.sto", 1, "")]
    [InlineData("quali and race.sto", 1, "")]
    [InlineData("R_261222.sto", 5, "")]                          // our own short name for it says nothing about rain either
    [InlineData("R_261222_dry.sto", 5, "The setup for a dry track is on the car")]
    [InlineData("Spa wet-dry.sto", 1, "")]
    [InlineData("Spa wet-dry.sto", 6, "")]
    [InlineData("Spa_R_no_rain.sto", 1, "")]
    [InlineData("Spa_no_quali.sto", 1, "")]
    [InlineData("quick.sto", 1, "")]
    [InlineData("Quebec.sto", 1, "")]
    [InlineData("", 1, "")]
    public void The_wrong_setup_on_the_grid_is_told_only_when_its_name_is_clear(string name, byte wetness, string expected)
    {
        var found = Checks.SetupOnCar(SetupName.Of(name), WeatherSample.Unknown with { Wetness = wetness });
        Assert.Equal(expected, found?.Title ?? "");
        if (found is not null && name.Length > 4) Assert.DoesNotContain(name, found.Text);
    }

    [Fact]
    public void Rain_that_has_begun_makes_a_wet_setup_right() =>
        Assert.Null(Checks.SetupOnCar(SetupName.Of("RW.sto"), WeatherSample.Unknown with { Wetness = 1, Rain = 0.2f }) ?? Checks.SetupOnCar(SetupName.Of("RW.sto"), WeatherSample.Unknown with { Wetness = 1, DeclaredWet = true }));

    /// <summary>With an update of the game a car can get other tyres or another suspension. What was made for it before is worth little then.</summary>
    [Theory]
    [InlineData("E_261124_F66_CLEAR_H50_N5.sto", "2026.12", true)]
    [InlineData("VRS_26S4AB_992GT3R_Monza_R1_Full.sto", "2026.12", true)]
    [InlineData("GnG_25S1W10_992GT3R_Suzuka_Race.sto", "2026.12", true)]
    // The update came in the course of this month: nobody knows which side of it this one is on.
    [InlineData("E_261201_F66_CLEAR_H50_N5.sto", "2026.12", false)]
    [InlineData("VRS_27S1AB_992GT3R_Monza_R1_Full.sto", "2026.12", false)]
    [InlineData("VRS_26S4AB_296GT3_Monza_R1_Full.sto", "2026.09", false)]
    // Its name says nothing about its age, or nobody knows of a change.
    [InlineData("my best race.sto", "2026.12", false)]
    [InlineData("E_261124_F66_CLEAR_H50_N5.sto", "", false)]
    public void A_setup_from_before_the_last_change_of_the_car_is_told_when_both_dates_are_known(string name, string rebuilt, bool isOlder)
    {
        var found = Checks.SetupOnCar(SetupName.Of(name), WeatherSample.Unknown with { Wetness = 1 }, rebuilt);
        Assert.Equal(isOlder ? "The setup is older than the car" : null, found?.Title);
        if (found is not null) Assert.StartsWith("The game has changed this car in December 2026.", found.Text);
    }

    [Fact]
    public void After_the_green_flag_in_practice_and_with_a_fixed_setup_nobody_is_told()
    {
        Assert.Contains(Findings(new LapsStage(1, at: -0.3)), finding => finding == "The qualifying setup is on the car");
        Assert.Empty(Findings(new LapsStage(1, at: -0.3), isFixed: true));
        // He has changed it in the garage, perhaps filled the tank: then he knows what is on the car.
        Assert.Empty(Findings(new LapsStage(1, at: -0.3), isChanged: true));
        Assert.Empty(Findings(new LapsStage(1, SessionKind.Practice)));
        Assert.Empty(Findings(LapsStage.Started(1)));

        static List<string> Findings(LapsStage stage, bool isFixed = false, bool isChanged = false)
        {
            stage.Info = stage.Info with { Setup = new SetupSheet("gt3", "Q1.sto", 1, new Dictionary<string, string>()), Rules = new() { FixedSetup = isFixed }, PlayerCar = stage.Info.PlayerCar with { SetupModified = isChanged } };
            stage.Run(5);
            return [.. new GridCheck(new MemoryKnowledge()).Look(stage.Race, metric: true).OfType<Finding>().Select(finding => finding.Title)];
        }
    }
}
