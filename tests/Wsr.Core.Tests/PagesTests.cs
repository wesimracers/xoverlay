using System.Text.Json;
using Wsr.Core.Buttons;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>The settings pages, used like a person uses them.</summary>
public sealed class PagesTests
{
    private const string ClaudeKey = "sk-ant-api03-this-is-no-real-key-0123456789";

    // A few laps of a small field are enough here and ready at once.
    static PagesTests() => Preview.Scene = (DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Player = 1 }, 100);

    // private static Page[] Pages() => [new FirstRunPage(), new HomePage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new QuietPage(), new GeneralPage(), new UpdatesPage()];  // 261226-201731 CLA
    private static Page[] Pages() => [new FirstRunPage(), new HomePage(), new OverlaysPage(), new LookPage(), new RacePage(), new EngineerPage(), new AiPage(), new QuietPage(), new GeneralPage(), new UpdatesPage()];  // 261226-201731 CLA

    private static StandInApp App(Action<StandInApp>? prepare = null)
    {
        var app = new StandInApp();
        for (var i = 0; i < app.Overlays.Count; i++) Placement.PlaceNew(app.Overlays[i].Spec.Id, app.Settings.EditOverlay(app.Overlays[i].Spec), app.Screens[0].Area, i);
        app.Settings.General.FirstRunDone = true;
        prepare?.Invoke(app);
        app.Save();
        return app;
    }

    private static Stage Open(string page, StandInApp? app = null, int width = 1180, int height = 820) => new Stage(app ?? App(), Pages(), width, height).Open(page).Wait();

    private static OverlaySettings Relative(StandInApp app) => app.Settings.Overlays["relative"];

    private static string[] ColumnOrder(OverlaySettings settings, StandInApp app) => [.. settings.ColumnsInOrder(app.Overlays[0].Spec).Where(column => column.On).Select(column => column.Spec.Id)];

    // ---- all pages ----

    [Theory]
    [InlineData("Home")]
    [InlineData("Overlays")]
    [InlineData("Look")]
    [InlineData("Race")]
    [InlineData("Engineer")]
    [InlineData("Quiet")]
    [InlineData("General")]
    [InlineData("First start")]
    public void A_screen_reader_hears_every_control_that_the_keyboard_can_reach(string page)
    {
        var stage = Open(page, App(app => app.Settings.General.FirstRunDone = page != "First start"));
        Hear(stage.Ui, () => stage.Key(UiKey.Tab));
    }

    /// <summary>Goes through a page with the Tab key and listens.</summary>
    internal static void Hear(Ui.Ui ui, Action tab)
    {
        ui.Nodes = [];
        var reached = new HashSet<int>();
        var silent = 0;
        for (tab(); reached.Add(ui.Focused); tab())
            if (ui.Nodes.Find(node => node.Id == ui.Focused) is not { Name.Length: > 0 }) silent++;
        Assert.True(silent == 0, $"{silent} of {reached.Count} controls are silent");
    }

    public static TheoryData<string, int, int, float> AllPages()
    {
        var data = new TheoryData<string, int, int, float>();
        foreach (var page in new[] { "Home", "Overlays", "Look", "Race", "Engineer", "Quiet", "General", "First start" })
            foreach (var (width, height, scale) in new[] { (1180, 820, 1f), (860, 560, 1f), (860, 560, 1.5f), (2000, 1200, 2f) }) data.Add(page, width, height, scale);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllPages))]
    public void Every_page_comes_to_rest_and_no_word_is_cut_off(string page, int width, int height, float scale)
    {
        var app = App(app =>
        {
            app.Settings.General.FirstRunDone = page != "First start";
            app.OtherUsers = [new("1", "Maria"), new("2", "Tom")];
            app.Status = new AppStatus { Game = "Le Mans Ultimate", Connected = true, Car = "Porsche 963", CarPath = "porsche963", ShiftRpm = 8000, Parts = [new("Buttons", Health.Good, "14 mappings, profile Racing.")] };
        });
        var stage = new Stage(app, Pages(), width, height, scale).Open(page).Wait();
        var seen = "";
        while (seen != stage.Read())
        {
            seen = stage.Read();
            Assert.True(stage.Send(default).Passes == 1, "The page asks to be drawn again and again.");
            // Names of columns may be longer than their place: the full text stands below the picture.
            foreach (var cut in stage.CutOff()) Assert.True(app.Overlays.Any(overlay => overlay.Spec.Columns.Any(column => cut.StartsWith(column.Title, StringComparison.Ordinal))), $"\"{cut}\" is cut off.");
            stage.Move((int)((width - 200) * scale), (int)((height - 60) * scale)).Send(new UiEvent(UiEventKind.Wheel, (int)((width - 200) * scale), (int)((height - 60) * scale), Wheel: -480));
        }
    }

    private sealed class Broken(string title, bool covers) : Page
    {
        public override string Title => title;
        public override int Icon => covers ? -1 : Shapes.Flag;
        public override bool Covers(IAppModel app) => covers;

        public override void Draw(Ui.Ui ui, IAppModel app)
        {
            using (ui.Card("Half")) throw new InvalidOperationException("on purpose");
        }
    }

    [Fact]
    public void A_page_with_a_fault_does_not_take_the_others_with_it()
    {
        var stage = new Stage(App(), [new Broken("Welcome", covers: true), new HomePage(), new Broken("Odd", covers: false), new RacePage()], forgiving: true);
        Assert.True(stage.Send(default).Shows("Ready when you are"));
        Assert.True(stage.Click("Odd").Shows("The page Odd has a fault. Everything else still works."));
        Assert.True(stage.Click("Find a setting").Type("fuel").Shows("Left over at the finish"));
        Assert.True(stage.Click("Race").Shows("Shift light"));
    }

    /// <summary>He uses other windows in Le Mans Ultimate than in iRacing.</summary>
    [Fact]
    public void The_overlays_page_shows_the_places_of_the_game_that_runs_and_can_show_those_of_the_other()
    {
        var app = App(app =>
        {
            app.Settings.Meet(Sim.IRacing);
            app.Settings.Meet(Sim.LeMansUltimate);
            app.Status = app.Status with { Sim = Sim.LeMansUltimate };
        });
        var spec = app.Overlays.Single(overlay => overlay.Spec.Id == "rpm").Spec;
        var stage = Open("Overlays", app);
        Assert.True(stage.Shows("Places in Le Mans Ultimate"));
        var name = stage.Find("RPM")!.Value;
        stage.Click(name.Right + 30, name.Y + 10);
        Assert.Equal((true, false), (app.Settings.Overlay(spec, null, Sim.IRacing).On, app.Settings.Overlay(spec, null, Sim.LeMansUltimate).On));
        stage.Click("Move overlays on screen");
        Assert.Equal(new AppCommand(CommandKind.EditLayout, AppCommand.PlacesOf(Sim.LeMansUltimate)), app.Commands[^1]);

        stage.Click("Places in Le Mans Ultimate").Click("Places in iRacing");
        stage.Click("Move overlays on screen");
        Assert.Equal(new AppCommand(CommandKind.EditLayout, AppCommand.PlacesOf(Sim.IRacing)), app.Commands[^1]);

        stage.Click("Places in iRacing").Click("Same places in all games");
        Assert.True(app.Settings.SamePlaces && app.Settings.Overlay(spec, null, Sim.LeMansUltimate).On);
        stage.Click("Same places in all games").Click("Own places in every game");
        Assert.False(app.Settings.SamePlaces || app.Settings.Overlay(spec, null, Sim.LeMansUltimate).On);
    }

    /// <summary>He has played iRacing only, and wants his other windows for Le Mans Ultimate before he starts it.</summary>
    [Fact]
    public void The_places_of_a_game_can_be_prepared_before_it_was_ever_played()
    {
        var app = App(app => app.Settings.Meet(Sim.IRacing));
        var spec = app.Overlays.Single(overlay => overlay.Spec.Id == "rpm").Spec;
        var stage = Open("Overlays", app).Click("Places in iRacing").Click("Places in Le Mans Ultimate");
        var name = stage.Find("RPM")!.Value;
        stage.Click(name.Right + 30, name.Y + 10).Click("Move overlays on screen");
        Assert.Equal(new AppCommand(CommandKind.EditLayout, AppCommand.PlacesOf(Sim.LeMansUltimate)), app.Commands[^1]);
        Assert.Equal((true, false), (app.Settings.Overlay(spec, null, Sim.IRacing).On, app.Settings.Overlay(spec, null, Sim.LeMansUltimate).On));
        Assert.False(app.Settings.Meet(Sim.LeMansUltimate));
        // There the tank has a second row beside it, and the picture is made for the game whose places he looks at.
        Assert.True(stage.Click("Fuel").Wait().Shows("NRG"));
        Assert.False(stage.Click("Places in Le Mans Ultimate").Click("Places in iRacing").Wait().Shows("NRG"));
        Assert.False(Open("Overlays").Shows("Places in"));
    }

    /// <summary>Nothing else may happen for a while: then the old picture would stay.</summary>
    [Fact]
    public void A_column_that_was_moved_stands_in_its_new_place_at_once()
    {
        var stage = Open("Overlays", App()).Wait().Click("CAR");
        int Place(string header) => stage.Find(header)!.Value.X;
        var (car, rating) = (Place("CAR"), Place("iR"));
        Assert.True(car < rating);
        stage.Key(UiKey.Right, alt: true);
        Assert.True(Place("CAR") > Place("iR"), "after a key");
        stage.Key(UiKey.Left, alt: true);
        // The same keys lead to the page before, but not while they move something here.
        Assert.Equal((car, rating), (Place("CAR"), Place("iR")));
        var header = stage.Find("CAR")!.Value;
        stage.Move(header.X + 5, header.Y + 5).Press().Move(stage.Find("LAST")!.Value.X - 5, header.Y + 5).Release();
        Assert.True(Place("CAR") > Place("iR"), "after the mouse");
    }

    /// <summary>The shape is the same in every game, so no game may keep the size of the other shape.</summary>
    [Fact]
    public void Another_shape_begins_with_its_own_size_in_every_game()
    {
        var app = App(app => app.Settings.Meet(Sim.IRacing));
        var spec = app.Overlays.Single(overlay => overlay.Spec.Id == "map").Spec;
        app.Settings.Change(spec, Sim.IRacing, now => (now.Width, now.Height, now.TextSize) = (500, 400, 1.2f));
        app.Settings.Meet(Sim.LeMansUltimate);
        app.Status = app.Status with { Sim = Sim.LeMansUltimate };
        Open("Overlays", app).Click("Map").Click("Strip");
        foreach (var game in (Sim[])[Sim.IRacing, Sim.LeMansUltimate])
        {
            var now = app.Settings.Overlay(spec, null, game);
            Assert.Equal(("strip", 0, 0, 1.2f), (now.Options["shape"], now.Width, now.Height, now.TextSize));
        }
    }

    [Fact]
    public void The_standings_can_change_all_the_time()
    {
        var app = App();
        Open("Race", app).ScrollTo("All the time", 600, 400).Click("All the time");
        Assert.True(app.Settings.Race.LiveGaps);
    }

    [Fact]
    public void A_wheel_button_for_a_deleted_layout_does_not_switch_off_the_automatic_choice()
    {
        var app = App(app => app.Settings.Layouts.Add(new LayoutSettings { Name = "Night", When = { Game = Sim.IRacing } }));
        app.Settings.FixedLayout = "Gone";
        Assert.Equal("Night", app.Settings.LayoutFor(Sim.IRacing, SessionKind.Race, "", "")?.Name);
        Assert.False(Open("Overlays", app).Shows("was switched on by hand"));
        app.Settings.FixedLayout = "Night";
        Assert.Equal("Night", app.Settings.LayoutFor(Sim.RFactor2, SessionKind.Race, "", "")?.Name);
        Assert.True(Open("Overlays", app).Shows("Night was switched on by hand"));
    }

    [Fact]
    public void Settings_that_cannot_be_saved_are_told_and_saved_as_soon_as_it_works()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-store").FullName;
        try
        {
            var data = Path.Combine(folder, "data");
            File.WriteAllText(data, "A file where the folder should be.");
            var store = new SettingsStore(data);
            store.Master.Race.FuelLaps = 7;
            store.Commit();
            store.Flush();
            Assert.StartsWith("Windows does not let this app save your settings", store.Problem, StringComparison.Ordinal);
            File.Delete(data);
            store.Flush(last: true);
            Assert.Equal("", store.Problem);
            Assert.Equal(7, new SettingsStore(data).Master.Race.FuelLaps);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Escape_in_the_search_box_brings_the_page_back()
    {
        var stage = Open("Home").Click("Find a setting").Type("calm");
        Assert.True(stage.Shows("Results"));
        Assert.True(stage.Key(UiKey.Escape).Shows("Ready when you are"));
    }

    /// <summary>A child at the mouse, a cat on the keyboard: every page keeps working and every setting stays one that the app understands.</summary>
    [Theory]
    [InlineData(1, 1180, 820, 1f)]
    [InlineData(2, 860, 560, 1f)]
    [InlineData(3, 860, 560, 1.75f)]
    public void Wild_clicking_and_typing_breaks_nothing(int seed, int width, int height, float scale)
    {
        var random = new Random(seed);
        var app = App(app =>
        {
            app.OtherUsers = [new("1", "Maria")];
            app.Overlays = [.. app.Overlays, new AllKinds()];
            app.Status = new AppStatus { Connected = true, Car = "Porsche 963", CarPath = "porsche963", ShiftRpm = 8000 };
        });
        var stage = new Stage(app, Pages(), width, height, scale).Wait();
        var keys = Enum.GetValues<UiKey>();
        for (var i = 0; i < 400; i++)
        {
            switch (random.Next(13))
            {
                case 0: stage.Send(new UiEvent(UiEventKind.Wheel, stage.Width * 2 / 3, stage.Height / 2, Wheel: random.Next(-3, 4) * 120)); break;
                case 1: stage.Key(keys[random.Next(keys.Length)], random.Next(4) == 0, random.Next(3) == 0, random.Next(4) == 0); break;
                case 2: stage.Type(random.Next(3) == 0 ? "#12abEF" : ((char)random.Next(32, 126)).ToString()); break;
                case 3: stage.Move(random.Next(stage.Width), random.Next(stage.Height)).Press().Move(random.Next(stage.Width), random.Next(stage.Height)).Release(); break;
                case 4: stage.Send(new UiEvent(UiEventKind.Leave)); break;
                case 5 when random.Next(8) == 0: app.Undo(); break;
                case 6 when random.Next(8) == 0: stage.Clock += 10; break;
                case 7: DoubleClick(stage, random.Next(stage.Width), random.Next(stage.Height)); break;
                default: stage.Click(random.Next(stage.Width), random.Next(stage.Height)); break;
            }
            Assert.True(stage.Passes < 5, $"The page never comes to rest after event {i}.");
        }
        var kept = JsonSerializer.Serialize(app.Settings, SettingsJson.Default.AppSettings);
        Assert.Equal(kept, JsonSerializer.Serialize(app.Settings.Copy(), SettingsJson.Default.AppSettings));
        foreach (var overlay in app.Overlays)
            foreach (var layout in (LayoutSettings?[])[null, .. app.Settings.Layouts])
            {
                var settings = app.Settings.Overlay(overlay.Spec, layout);
                Assert.InRange(settings.TextSize, 0.1f, 10);
                Assert.All(settings.ColumnsInOrder(overlay.Spec), column => Assert.InRange(column.Digits, 1, 60));
            }
    }

    private static Stage DoubleClick(Stage stage, int x, int y) => stage.Click(x, y).Send(new UiEvent(UiEventKind.DoubleClick, x, y)).Release();

    [Fact]
    public void The_search_finds_a_setting_and_its_control_works_there()
    {
        var app = App();
        var stage = Open("Home", app).Key(UiKey.K, ctrl: true).Type("calm");
        Assert.True(stage.Shows("Look > Calm"));
        stage.Click("Keep still while I am busy");
        Assert.False(app.Settings.Look.CalmWhenBusy);
        app.Overlays = [new AllKinds()];
        stage.Key(UiKey.F, ctrl: true).Key(UiKey.A, ctrl: true).Type("order").Click("Yellow flag");
        Assert.Equal("closing,-yellow", app.Settings.Overlays["kinds"].Options["order"]);
        stage.Key(UiKey.F, ctrl: true).Key(UiKey.A, ctrl: true).Type("no such thing");
        Assert.True(stage.Shows("Nothing found."));
    }

    // ---- quiet ----

    /// <summary>The import brings "Hide temporarily" along, so he must be able to change his mind.</summary>
    [Fact]
    public void With_more_monitors_the_driver_says_where_pop_ups_go()
    {
        Screen Side(string id, int x, int width) => new(2, id, new Box(x, 0, width, 1080), new Box(x, 0, width, 1080), false, 1, 0.3f);
        var app = App(app => app.Settings.Shield.MovePopupsToOtherMonitor = false);
        // Assert.True(Open("Quiet", app).Shows("Hides them until you stop."));  // 261226-174142 CLA
        Assert.True(Open("Quiet", app).Shows("Windows, dialogs and notifications that come by themselves are hidden until you stop."));  // 261226-174142 CLA
        app.Screens = [app.Screens[0], Side("left", -1280, 1280), Side("right", 1920, 1920)];
        // On every monitor there is nowhere to go to.
        Assert.False(Open("Quiet", app).Shows("Where they go"));
        // var stage = Open("Quiet", app).Click("Hidden until you stop").Click("To the right one, 1920 x 1080");  // 261226-174142 CLA
        var stage = Open("Quiet", app).Click("On every monitor").Click("Hidden until you stop").Click("To the right one, 1920 x 1080");  // 261226-174142 CLA
        Assert.Equal((true, "right"), (app.Settings.Shield.MovePopupsToOtherMonitor, app.Settings.Shield.OtherMonitor));
        app.Screens = [app.Screens[0], app.Screens[1]];
        Assert.True(stage.Send(default).Shows("To another monitor"));
    }

    // ---- home ----

    [Fact]
    public void Home_says_what_is_wrong_and_what_went_wrong_before()
    {
        var app = App(app => app.Status = new AppStatus { Problem = "Switch on plugins in the game.", Parts = [new("Buttons", Health.Broken, "The wheel is gone.", "Race")] });
        var stage = Open("Home", app);
        Assert.True(stage.Shows("One thing needs you") && stage.Shows("Switch on plugins in the game."));
        app.Status = new AppStatus { Connected = true, Game = "iRacing", PastProblem = "The wheel was gone (21:14)." };
        stage.Send(default);
        Assert.True(stage.Shows("iRacing is connected") && stage.Shows("Earlier: The wheel was gone (21:14)."));
        Assert.True(stage.Click("Overlays").Shows("Who is near you on the road: fight or let go?"));
    }

    [Fact]
    public void Home_says_so_when_a_button_has_hidden_everything()
    {
        var app = App(app => app.Status = new AppStatus { Connected = true, Game = "iRacing", Hidden = true });
        var stage = Open("Home", app);
        Assert.True(stage.Shows("All overlays are hidden"));
        stage.Click("Show all overlays");
        Assert.Equal(CommandKind.ToggleAllOverlays, Assert.Single(app.Commands).Kind);
    }

    // ---- overlays ----

    [Fact]
    public void An_overlay_is_switched_in_the_list()
    {
        var app = App();
        var stage = Open("Overlays", app);
        var name = stage.Find("RPM")!.Value;
        stage.Click(name.Right + 30, name.Y + 10);
        Assert.False(app.Settings.Overlays["rpm"].On);
        Assert.True(Relative(app).On);
    }

    [Fact]
    public void A_column_lands_where_it_is_dropped_in_the_picture()
    {
        var app = App();
        var stage = Open("Overlays", app);
        Assert.Equal(["pos", "number", "car", "rating", "last", "tyre", "status", "interval"], ColumnOrder(Relative(app), app));
        var (from, to) = (stage.Find("INT")!.Value, stage.Find("CAR")!.Value);
        stage.Move(from.Right - 10, from.Y + 5).Press().Move(from.X, from.Y + 5).Move(to.X + 4, to.Y + 5).Release();
        Assert.Equal(["pos", "number", "interval", "car", "rating", "last", "tyre", "status"], ColumnOrder(Relative(app), app));
        app.Undo();
        Assert.Empty(Relative(app).Columns);
    }

    [Fact]
    public void A_click_on_a_column_moves_nothing()
    {
        var app = App();
        var stage = Open("Overlays", app).Click("LAST");
        Assert.Empty(Relative(app).Columns);
        Assert.True(stage.Shows("Last lap") && stage.Shows("Heading"));
    }

    /// <summary>A wide table is shown as a smaller copy, and it gets smaller with every pull. The column ran away from the pointer then, and was at its widest when he came back.</summary>
    [Theory]
    [InlineData(2.4f, 1180, 820)]
    [InlineData(1.6f, 860, 560)]
    public void A_column_that_is_pulled_in_a_smaller_picture_goes_with_the_pointer_and_comes_back_with_it(float wide, int width, int height)
    {
        var app = App(app => app.Settings.Overlays["relative"].Wide = wide);
        var stage = new Stage(app, [new OverlaysPage()], width, height).Open("Overlays").Wait();
        var last = stage.Find("LAST")!.Value;
        var x = last.Right - 6;
        while (stage.Move(x, last.Y + 30).Ui.Cursor != UiCursor.SizeColumn) x++;
        float Digits() => Relative(app).Columns.Find(column => column.Id == "last")?.Digits ?? 6;
        stage.Move(x, last.Y + 30).Press();
        for (var way = 3; way <= 30; way += 3) stage.Move(x + way, last.Y + 30);
        var pulled = Digits();
        for (var i = 0; i < 5; i++) stage.Move(x + 30, last.Y + 30 + (i % 2));
        Assert.Equal(pulled, Digits());
        for (var way = 27; way >= 0; way -= 3) stage.Move(x + way, last.Y + 30);
        stage.Release();
        Assert.InRange(pulled, 7, 20);
        Assert.Equal(6, Digits());
    }

    /// <summary>"Columns on standings and relative, also any other widget, should allow the order, so I can move left-right": two arrows beside each of them, that nobody has to look for.</summary>
    [Theory]
    [InlineData("Relative")]
    [InlineData("Standings")]
    [InlineData("Fuel")]
    [InlineData("Info")]
    [InlineData("Weather")]
    [InlineData("Compare")]
    public void Every_column_that_is_shown_has_two_arrows_that_move_it(string title)
    {
        var app = App();
        var stage = new Stage(app, [new OverlaysPage()], 1180, 1600).Open("Overlays").Wait().Click(title).Wait();
        var overlay = app.Overlays.Single(overlay => overlay.Spec.Title == title).Spec;
        List<string> Order() => [.. app.Settings.Overlay(overlay).ColumnsInOrder(overlay).Where(static column => column.On && column.Spec.IsIn(Sim.IRacing)).Select(static column => column.Spec.Title)];
        var before = Order();
        var (first, second) = (before[0], before[1]);
        stage.ClickIcon($"Move {first} to the right");
        Assert.Equal([second, first, .. before.Skip(2)], Order());
        stage.ClickIcon($"Move {first} to the left");
        Assert.Equal(before, Order());
        // To the very end, one place with every click, and there it stays.
        for (var i = 0; i < before.Count + 2; i++) if (Order()[^1] != first) stage.ClickIcon($"Move {first} to the right");
        Assert.Equal([.. before.Skip(1), first], Order());
        // What is not shown has none.
        var hidden = overlay.Columns.FirstOrDefault(column => !before.Contains(column.Title));
        if (hidden is not null) Assert.DoesNotContain($"Move {hidden.Title} to the right", stage.Read(), StringComparison.Ordinal);
    }

    /// <summary>In the smallest window a row has no room for three ticks beside its name. They stood outside of their card.</summary>
    [Fact]
    public void In_the_smallest_window_all_ticks_of_a_row_stand_in_their_card()
    {
        var stage = new Stage(App(), [new OverlaysPage()], 860, 560).Open("Overlays").Wait();
        var list = stage.Find("Relative")!.Value;
        stage.ScrollTo("Inputs", list.X + 5, list.Y + 100).Click("Inputs");
        var place = stage.Find("Your pedals")!.Value;
        stage.ScrollTo("Compare with", place.X + 20, 520);
        var ticks = stage.List.Commands.ToArray().Where(command => command.Kind == DrawKind.Text && stage.List.TextOf(command) is "Throttle" or "Brake" or "Steering").Select(command => command.Box).ToArray();
        Assert.True(ticks.Length >= 3);
        // Where the card has its last column.
        Assert.All(ticks, tick => Assert.InRange(tick.Right, place.X, stage.Width - 18));
    }

    [Fact]
    public void A_column_gets_wider_at_its_edge_and_one_undo_takes_it_back()
    {
        var app = App();
        var stage = Open("Overlays", app);
        var last = stage.Find("LAST")!.Value;
        stage.Move(last.Right, last.Y + 30).Press();
        for (var x = 0; x <= 30; x += 3) stage.Move(last.Right + x, last.Y + 30);
        stage.Release();
        Assert.InRange(Relative(app).Columns.Find(column => column.Id == "last")!.Digits, 9, 13);
        app.Undo();
        Assert.Empty(Relative(app).Columns);
    }

    /// <summary>Into the box beside its name.</summary>
    private static Stage TypeInto(Stage stage, string title, string text, int beside)
    {
        var name = stage.Find(title)!.Value;
        return stage.Click(name.Right + beside, name.Y + (name.Height / 2)).Key(UiKey.A, ctrl: true).Type(text);
    }

    [Fact]
    public void A_heading_appears_in_the_picture_while_it_is_typed_and_is_one_step_back()
    {
        var app = App();
        var stage = TypeInto(Open("Overlays", app).Click("LAST"), "Heading", "RUNDE", 20);
        Assert.Equal("RUNDE", Relative(app).Columns.Find(column => column.Id == "last")!.Header);
        Assert.False(stage.Shows("LAST"));
        // At once on to the next one, without Enter.
        TypeInto(stage.Click("CAR"), "Heading", "AUTO", 20).Click("POS").Key(UiKey.Z, ctrl: true);
        Assert.Equal(["RUNDE"], Relative(app).Columns.Select(column => column.Header).Where(header => header.Length > 0));
        stage.Key(UiKey.Z, ctrl: true);
        Assert.Empty(Relative(app).Columns);
    }

    [Fact]
    public void An_emptied_heading_is_the_normal_one()
    {
        var app = App();
        var stage = TypeInto(Open("Overlays", app).Click("LAST"), "Heading", "RUNDE", 20).Key(UiKey.A, ctrl: true).Key(UiKey.Delete);
        Assert.Equal(1, stage.Send(default).Passes);
        Assert.Equal("", Relative(app).Columns.Find(column => column.Id == "last")!.Header);
    }

    [Fact]
    public void Reset_brings_back_the_start_values_but_leaves_the_overlay_where_it_is()
    {
        var app = App();
        var stage = Open("Overlays", app);
        Assert.False(stage.Shows("Reset"));
        (Relative(app).TextSize, Relative(app).X, Relative(app).ShowInGarage) = (1.4f, 321, true);
        app.Save();
        stage.Send(default).Click("Reset");
        Assert.Equal((100, 321, false, true), (Relative(app).PercentOf(app.Overlays[0].Spec), Relative(app).X, Relative(app).ShowInGarage, Relative(app).On));
        Assert.False(stage.Shows("Reset"));
    }

    [Fact]
    public void A_change_in_a_layout_leaves_the_normal_layout_alone()
    {
        var app = App();
        // var stage = Open("Overlays", app).Click("Own layout for a car or session").Click("Race");  // 261231-193552 CLA
        var stage = Open("Overlays", app).ScrollTo("Own layout for a car or session", 300, 400).Click("Own layout for a car or session").Click("Race");  // 261231-193552 CLA
        // "Race" is also a page in the menu: the tick box is the one further to the right.
        if (app.Settings.Layouts[0].When.Sessions.Count == 0) stage.Open("Overlays").Click(stage.Find("Qualifying")!.Value.Right + 60, stage.Find("Qualifying")!.Value.Y + 10);
        stage.Click("Relative");
        stage.Click("Best lap");
        var layout = Assert.Single(app.Settings.Layouts);
        Assert.Contains("best", ColumnOrder(layout.Overlays["relative"], app));
        Assert.DoesNotContain("best", ColumnOrder(Relative(app), app));
        Assert.DoesNotContain("rpm", layout.Overlays.Keys);
        stage.Click("Same as in the normal layout");
        Assert.Empty(layout.Overlays);
    }

    /// <summary>A layout for the night, by a wheel button, in both games: what is changed in it must not carry the places of one game into the other.</summary>
    [Fact]
    public void A_layout_for_every_game_keeps_the_places_of_each_one()
    {
        var app = App(app =>
        {
            app.Settings.Meet(Sim.IRacing);
            app.Settings.Meet(Sim.LeMansUltimate);
            app.Settings.Layouts.Add(new LayoutSettings { Name = "Night" });
            app.Status = new AppStatus { Sim = Sim.IRacing };
        });
        var (spec, night) = (app.Overlays.Single(overlay => overlay.Spec.Id == "relative").Spec, app.Settings.Layouts[0]);
        app.Settings.Change(spec, Sim.LeMansUltimate, now => (now.X, now.Y) = (700, 40));
        var stage = Open("Overlays", app).Click("Normal layout").Click("Night").Click("Relative").Click("Best lap");
        var there = app.Settings.Overlay(spec, night, Sim.LeMansUltimate);
        Assert.Contains("best", ColumnOrder(there, app));
        Assert.Equal((700, 40), (there.X, there.Y));

        stage.Click("Places in iRacing").Click("Places in Le Mans Ultimate").Click("Move overlays on screen");
        Assert.Equal(new AppCommand(CommandKind.EditLayout, AppCommand.PlacesOf(Sim.LeMansUltimate, "Night")), app.Commands[^1]);
        // Whoever has a layout for one game has nothing to choose.
        night.When.Game = Sim.IRacing;
        Assert.False(stage.Send(default).Shows("Places in Le Mans Ultimate"));
        stage.Click("Move overlays on screen");
        Assert.Equal(new AppCommand(CommandKind.EditLayout, AppCommand.PlacesOf(Sim.IRacing, "Night")), app.Commands[^1]);
    }

    [Fact]
    public void A_wheel_button_follows_when_its_layout_gets_another_name()
    {
        var app = App(app =>
        {
            app.Settings.Layouts.Add(new LayoutSettings { Name = "Layout 1" });
            app.Settings.Buttons.Profiles[0].Mappings.Add(new() { Input = "Joy:rim:Button 3", Action = new() { Kind = ActionKind.App, Command = new AppCommand(CommandKind.SwitchLayout, "Layout 1").ToString() } });
            app.Settings.FixedLayout = "Layout 1";
        });
        CallItNightRace(app);
        Assert.Equal(("Night race", "Night race", "switch-layout:Night race"), (app.Settings.Layouts[0].Name, app.Settings.FixedLayout, app.Settings.Buttons.Profiles[0].Mappings[0].Action.Command));
    }

    private static void CallItNightRace(StandInApp app)
    {
        var stage = Open("Overlays", app).Click("Normal layout").Click("Layout 1");
        var chosen = stage.Find("Layout 1")!.Value;
        TypeInto(stage.Click(chosen.Right + 50, chosen.Y + 10), "Name", "Night race", 40).Key(UiKey.Enter); // The gear beside the list.
    }

    [Fact]
    public void Nothing_lands_in_the_normal_layout_when_a_layout_gets_its_name_while_moving()
    {
        var app = App(app =>
        {
            app.Settings.Layouts.Add(new LayoutSettings { Name = "Layout 1" });
            app.Status = new AppStatus { Arranging = true };
        });
        CallItNightRace(app);
        Assert.Equal(new AppCommand(CommandKind.EditLayout), Assert.Single(app.Commands));
    }

    /// <summary>The link stands at the end of the list, and the choice between the layouts above it.</summary>
    [Fact]
    public void A_new_layout_is_in_sight_at_once()
    {
        var stage = new Stage(App(), Pages(), 860, 560).Open("Overlays").ScrollTo("Own layout for a car or session", 300, 400).Click("Own layout for a car or session");
        Assert.NotNull(stage.Find("Layout 1"));
        Assert.NotNull(stage.Find("Relative"));
    }

    [Fact]
    public void The_button_moves_the_layout_that_is_shown()
    {
        var app = App();
        // Open("Overlays", app).Click("Own layout for a car or session").Click("Move overlays on screen");  // 261231-193552 CLA
        Open("Overlays", app).ScrollTo("Own layout for a car or session", 300, 400).Click("Own layout for a car or session").Click("Move overlays on screen");  // 261231-193552 CLA
        Assert.Equal(new AppCommand(CommandKind.EditLayout, AppCommand.PlacesOf(Sim.None, "Layout 1")), Assert.Single(app.Commands));
    }

    [Fact]
    public void Every_kind_of_option_gets_a_control_that_stores_what_the_overlay_understands()
    {
        var app = App(app => app.Overlays = [new AllKinds()]);
        var stage = Open("Overlays", app).Click("Lights").Click("Slow");
        var options = app.Settings.Overlays["kinds"].Options;
        Assert.Equal(("off", "slow"), (options["lights"], options["speed"]));
        stage.Click("Yellow flag");
        Assert.Equal("closing,-yellow", options["order"]);
        stage.Click("Lights");
        Assert.False(options.ContainsKey("lights"));
        stage.Click("Lights");
        var style = new OverlayStyle(app.Overlays[0].Spec, app.Settings.Overlays["kinds"], new LookSettings(), RaceInfo.Empty, stage.Fonts, 15);
        Assert.Equal((false, "slow"), (style.Switch("lights"), style.Choice("speed")));
        Assert.Equal(["closing"], style.Order("order"));
    }

    private sealed class AllKinds : Overlay
    {
        public override OverlaySpec Spec { get; } = new()
        {
            Id = "kinds", Title = "Kinds", Purpose = "Has one option of every kind.", Rate = 5, OnByDefault = true,
            Options =
            [
                new SwitchOption("lights", "Lights", "", true), new NumberOption("rows", "Rows", "", 2, 1, 9, 1), new ChoiceOption("speed", "Speed", "", "fast", [("fast", "Fast"), ("slow", "Slow")]),
                new OrderOption("order", "Order", "", [("closing", "Closing fast"), ("yellow", "Yellow flag")]),
                new TicksOption("lines", "Lines", "", [("gas", "Gas"), ("clutch", "Clutch")]) { MeansNothingWhile = ("speed", "slow") },
            ],
        };

        public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (100, 40);

        public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
        {
        }
    }

    /// <summary>Which lines of a graph he wants: a tick for each in one row. What changes nothing at the moment is not there.</summary>
    [Fact]
    public void Lines_of_a_graph_are_chosen_with_ticks_in_one_row()
    {
        var app = App();
        app.Overlays = [new AllKinds()];
        var spec = app.Overlays[0].Spec;
        bool Wants(string line) => new OverlayStyle(spec, app.Settings.Overlay(spec), app.Settings.Look, RaceInfo.Empty, new FontSet([new BuiltInFonts()], BuiltInFonts.Family), 15).Ticked("lines", line);
        var stage = Open("Overlays", app);
        Assert.Equal((true, true, stage.Find("Gas")!.Value.Y), (Wants("gas"), Wants("clutch"), stage.Find("Clutch")!.Value.Y));
        stage.Click("Gas");
        Assert.Equal((false, true, "clutch"), (Wants("gas"), Wants("clutch"), app.Settings.Overlay(spec).Options["lines"]));
        stage.Click("Clutch");
        Assert.Equal((false, false, ""), (Wants("gas"), Wants("clutch"), app.Settings.Overlay(spec).Options["lines"]));
        // As it was designed again: then nothing has to stand in the file.
        stage.Click("Clutch").Click("Gas");
        Assert.True(Wants("gas") && Wants("clutch") && !app.Settings.Overlay(spec).Options.ContainsKey("lines"));
        Assert.False(stage.Click("Slow").Shows("Clutch"));
        Assert.True(stage.Click("Fast").Shows("Clutch"));
    }

    /// <summary>"Inside overlay on input shows out of the place": letters do not get smaller than eleven pixels, so the picture did not get smaller either and stuck out of its frame on both sides.</summary>
    [Fact]
    public void However_large_an_overlay_is_its_picture_on_the_page_stays_in_its_frame()
    {
        var (race, ui, look) = (SampleRace.Make(Preview.Scene.Script, Preview.Scene.Seconds), Open("Look").Ui, new LookSettings());
        foreach (var overlay in AllOverlays.Create())
            foreach (var (size, wide, high) in new[] { (0.8f, 2.4f, 2.1f), (0.8f, 1, 1), (1.1f, 1, 1), (3.3f, 1.5f, 1), (2, 1, 3) })
                foreach (var (width, height) in new[] { (622, 118), (1100, 300), (260, 80), (90, 40) })
                {
                    var settings = new OverlaySettings { TextSize = size, Wide = wide, High = high };
                    var (real, picture) = (Preview.Compose(ui, race, overlay, settings, look, 13.7f), Preview.ComposeToFit(ui, race, overlay, settings, look, 13.7f, width, height));
                    var about = $"{overlay.Spec.Id}, size {size} x {wide} x {high}, in {width} x {height}: {picture.List.Width} x {picture.List.Height}";
                    Assert.True(picture.List.Width <= width && picture.List.Height <= height, about);
                    Assert.True(picture.Scale == (float)picture.List.Width / real.List.Width, about);
                    // It uses the room that it has, and looks like the real one.
                    if (real.List.Width <= width && real.List.Height <= height) Assert.Equal((1, 1), (picture.Scale, picture.Shrunk));
                    else Assert.True(Math.Max(picture.List.Width / (float)width, picture.List.Height / (float)height) > 0.9f, about);
                    Assert.True(Math.Abs((picture.List.Width / (float)picture.List.Height * real.List.Height / real.List.Width) - 1) < 0.2f || Math.Min(picture.List.Width, picture.List.Height) < 12, about);
                }
    }

    // ---- look and race ----

    [Fact]
    public void Eyes_that_mix_up_red_and_green_get_blue_and_orange()
    {
        var app = App();
        var stage = Open("Look", app).Click("Not sure? Take the five-second check");
        var question = stage.Find("Which of these pairs look the same to you?")!.Value;
        stage.Click(question.X + 160, question.Y + 60).Click("Done");
        Assert.Equal(ColorSet.Standard, app.Settings.Look.Colors);
        app.Settings.Look.Colors = ColorSet.Standard;
        stage = Open("Look", app).Click("Not sure? Take the five-second check").Click(question.X + 300, question.Y + 60).Click("Done");
        Assert.Equal(ColorSet.ColorBlind, app.Settings.Look.Colors);
        Assert.True(stage.Shows("Blue and orange are easier for your eyes"));
    }

    [Fact]
    public void No_wrong_number_in_the_file_makes_an_overlay_larger_than_the_screen()
    {
        var app = App();
        foreach (var (look, size) in ((LookSettings, float)[])[(new() { ScreenInches = 1 }, 1), (new() { EyeDistance = 100000 }, 1), (new(), 500), (new() { ScreenInches = 1e-30f }, 1), (new(), float.NaN), (new(), float.PositiveInfinity), (new(), -3)])
        {
            var style = new OverlayStyle(app.Overlays[0].Spec, new OverlaySettings { TextSize = size }, look, RaceInfo.Empty, new FontSet([new BuiltInFonts()], BuiltInFonts.Family), app.Screens[0].ValuePixels(look));
            Assert.InRange(style.TableWidth, 1, 3840);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Wide")]
    public void Nothing_in_the_Relative_is_cut_off_whatever_the_font(string font)
    {
        var fonts = new FontSet([new BuiltInFonts(), new WideFonts("+~-BMWPOSLACR", 1.6f)], BuiltInFonts.Family);
        var race = SampleRace.Make(Preview.Scene.Script, Preview.Scene.Seconds);
        var relative = AllOverlays.Create()[0];
        var style = new OverlayStyle(relative.Spec, new OverlaySettings(), new LookSettings { Font = font }, race.Race.Info, fonts, 16);
        var list = new DisplayList();
        list.Begin(style.TableWidth, relative.Measure(race, style).Height, style.Background);
        relative.Compose(race, style, list);
        // An estimate of more than ten seconds is the longest number there can be.
        TableParts.Value(list, style, new Box(0, 0, style.DigitsToPixels(relative.Spec.Columns[^1].Digits), style.RowHeight), "+12.3", Trust.Estimated, style.Theme.Key, style.Key);
        foreach (ref readonly var command in list.Commands)
            if (command.Kind == DrawKind.Text) Assert.True(fonts.ById(command.Resource).Measure(list.TextOf(command)) <= command.Box.Width + 1, $"\"{list.TextOf(command)}\" is cut off.");
    }

    [Fact]
    public void Fuel_is_stored_in_litres_also_for_drivers_who_think_in_gallons()
    {
        var app = App(app => (app.Settings.Look.MetricUnits, app.Settings.Race.FuelReserve) = (false, 3.7854f));
        var stage = Open("Race", app);
        Assert.True(stage.Shows("1.0 gal"));
        var row = stage.Find("1.0 gal")!.Value;
        stage.Click(row.X - 30, row.Y + 5);
        Assert.InRange(app.Settings.Race.FuelReserve, 5f, 12f);
    }

    [Fact]
    public void The_shift_point_of_this_car_starts_with_what_the_game_says()
    {
        var app = App(app => app.Status = new AppStatus { Connected = true, Car = "Porsche 963", CarPath = "porsche963", ShiftRpm = 8000 });
        Open("Race", app).Click("Own shift point for the Porsche 963");
        Assert.Equal(8000, app.Settings.Race.RedlineByCar["porsche963"]);
    }

    // ---- engineer ----

    [Fact]
    public void A_pasted_key_finds_its_company_and_is_never_seen_again()
    {
        var app = App();
        var stage = Open("Engineer", app);
        stage.Clipboard = $" {ClaudeKey}\r\n";
        stage.Click("Paste a key here.").Key(UiKey.V, ctrl: true);
        Assert.DoesNotContain("sk-ant", stage.Read(), StringComparison.Ordinal);
        stage.Key(UiKey.Enter);
        Assert.Equal(ClaudeKey, app.Secrets["anthropic"]);
        Assert.Equal(["anthropic"], app.Tried);
        Assert.True(stage.Shows("Claude") && stage.Shows("Key saved. He thinks with it, but it cannot hear you"));
        Assert.DoesNotContain("sk-ant", stage.Read() + JsonSerializer.Serialize(app.Settings, SettingsJson.Default.AppSettings), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("sk-proj-0123456789abcdefgh", "openai")]
    [InlineData("AIzaSy0123456789abcdefgh", "google")]
    [InlineData("AQ.Ab80123456789abcdefgh", "google")] // New keys of Google since May 2026.
    [InlineData("xai-0123456789abcdefgh", "xai")]
    public void One_box_knows_the_keys_of_all_companies(string key, string service)
    {
        var app = App();
        Open("Engineer", app).Click("Paste a key here.").Type(key).Key(UiKey.Enter);
        Assert.Equal((service, key), Assert.Single(app.Secrets.Select(secret => (secret.Key, secret.Value))));
    }

    [Theory]
    [InlineData("sk-")]
    [InlineData("sk-0123 456789 abcdefgh")]
    public void A_piece_of_a_key_does_not_take_the_place_of_a_good_one(string piece)
    {
        var app = App(app => app.Secrets["openai"] = "good");
        var stage = Open("Engineer", app).Click("Add another key").Click("Paste a key here.").Type(piece).Key(UiKey.Enter);
        Assert.Equal("good", app.Secrets["openai"]);
        Assert.True(stage.Shows("That does not look like a key."));
    }

    [Fact]
    public void A_key_that_could_be_anybodys_is_not_guessed()
    {
        var app = App();
        var stage = Open("Engineer", app).Click("Paste a key here.").Type("0123456789abcdefghijklmnopqrstuvwxyz").Key(UiKey.Enter);
        Assert.Empty(app.Secrets);
        Assert.True(stage.Shows("Whose key is this?"));
        stage.Click("Gemini");
        Assert.True(app.Secrets.ContainsKey("google"));
        Assert.False(stage.Shows("Whose key is this?"));
    }

    /// <summary>He asked for "the model, effort, speed, thinking": each of them stands there with every model, also when there is nothing to choose.</summary>
    [Theory]
    [InlineData("claude-sonnet-5-6", "Sonnet 5.6 always thinks. Little: it answers sooner, and overlooks more.", "Only Opus 5.5 can run faster, for more money.")]
    [InlineData("claude-opus-5-5", "Opus 5.5 always thinks. Little: it answers sooner, and overlooks more.", "Fast: the same answers sooner, for 2 times the price.")]
    [InlineData("claude-haiku-5-5", "Automatic", "Only Opus 5.5 can run faster, for more money.")]
    public void Model_effort_thinking_and_speed_are_always_there(string model, string thinking, string speed)
    {
        var app = App(app => (app.Secrets["anthropic"], app.Crew) = ("x", app.Crew with { Brain = new BrainNow("anthropic", model) }));
        app.Settings.Engineer.DeepBrain = new BrainChoice { Provider = "anthropic", Model = model };
        var stage = Open("Engineer", app).ScrollTo("Another AI while I drive", 700, 500);
        Assert.All(["Model", "Effort", "Thinking", thinking, "Speed", speed], text => Assert.True(stage.Shows(text), $"{text}: {stage.Read()}"));
    }

    /// <summary>Whoever wants another AI in the car wants his answer at once. And what an old file says is shown as it is meant.</summary>
    [Fact]
    public void Another_AI_for_the_car_begins_as_a_quick_one_and_goes_again()
    {
        var app = App(app => (app.Secrets["anthropic"], app.Crew) = ("x", app.Crew with { Brain = new BrainNow("anthropic", "claude-sonnet-5-6") }));
        app.Settings.Engineer.QuickBrain = new BrainChoice { Provider = "anthropic" };
        var stage = Open("Engineer", app).ScrollTo("Another AI while I drive", 700, 500);
        Assert.False(stage.Shows("Who answers while you drive"));
        stage.Click("Another AI while I drive");
        var car = app.Settings.Engineer.QuickBrain;
        Assert.Equal(("anthropic", "claude-haiku-5-5", Effort.Low, true), (car.Provider, car.Model, car.Effort, car.Still));
        Assert.True(stage.Shows("Who answers while you drive"));
        stage.Click("Another AI while I drive");
        Assert.Equal("", app.Settings.Engineer.QuickBrain.Provider);
    }

    [Fact]
    public void A_key_goes_only_with_a_second_click()
    {
        var app = App(app => app.Secrets["xai"] = "x");
        var stage = Open("Engineer", app);
        var row = stage.Find("Grok")!.Value;
        DoubleClick(stage, 1130, row.Y + 20);
        Assert.True(app.Secrets.ContainsKey("xai"));
        stage.Click("Remove");
        Assert.Empty(app.Secrets);
        app.Secrets["xai"] = "x";
        Assert.False(stage.Send(default).Shows("Remove"));
    }

    [Fact]
    public void A_full_drive_is_told_and_the_key_works_until_the_app_ends()
    {
        var app = New(app => app.DiskFault = new IOException("There is not enough space on the disk."));
        var stage = new Stage(app, Pages()).Click("Next").Click("Paste a key here.").Type(ClaudeKey).Key(UiKey.Enter);
        Assert.True(stage.Shows("Windows could not save this.") && stage.Shows("Key of Claude"));
        Assert.Equal(["anthropic"], app.Tried);
    }

    [Fact]
    public void Another_voice_does_not_get_the_model_and_the_name_of_the_last_one()
    {
        var app = App(app => (app.Settings.Engineer.Voice.Provider, app.Settings.Engineer.Voice.Model, app.Settings.Engineer.VoiceName) = ("openai", "gpt-live-1.1", "bossa"));
        Open("Engineer", app).ScrollTo("ChatGPT (needs a key)", 700, 500).Click("ChatGPT (needs a key)").Click("Gemini (needs a key)");
        Assert.Equal(("google", "", ""), (app.Settings.Engineer.Voice.Provider, app.Settings.Engineer.Voice.Model, app.Settings.Engineer.VoiceName));
    }

    [Fact]
    public void The_warning_is_shown_until_it_is_accepted_once()
    {
        var app = App();
        var stage = Open("Engineer", app).Click("I understand");
        Assert.Equal(EngineerPage.WarningVersion, app.Settings.Engineer.WarningAccepted);
        Assert.False(stage.Shows("Before you race with it"));
    }

    [Fact]
    public void What_was_switched_off_while_driving_can_talk_again()
    {
        var app = App(app => app.Settings.Engineer.SilentKinds = ["GapBehind"]);
        var stage = Open("Engineer", app).ScrollTo("Talk again", 700, 500);
        Assert.True(stage.Shows("Silent about gap behind"));
        stage.Click("Talk again");
        Assert.Empty(app.Settings.Engineer.SilentKinds);
    }

    [Fact]
    public void An_engineer_that_is_off_asks_nothing()
    {
        var stage = Open("Engineer", App(app => app.Settings.Engineer.On = false));
        Assert.True(stage.Shows("Off: no microphone, no connection, no cost."));
        Assert.False(stage.Shows("Language") || stage.Shows("Paste a key here."));
    }

    // ---- first start ----

    private static StandInApp New(Action<StandInApp>? prepare = null) => App(app =>
    {
        app.Settings.General.FirstRunDone = false;
        prepare?.Invoke(app);
    });

    /// <summary>His settings file was broken, and so the app asks him like somebody new.</summary>
    [Fact]
    public void Whoever_has_lost_his_settings_reads_why_before_he_is_asked_again()
    {
        var stage = new Stage(New(app => app.Status = AppStatus.Empty with { Problem = "Your settings could not be read." }), Pages()).Wait();
        Assert.True(stage.Shows("Pick your overlays") && stage.Shows("Your settings could not be read."));
        Assert.False(stage.Click("Next").Shows("Your settings could not be read."));
    }

    [Fact]
    public void Alone_on_a_new_PC_there_are_two_questions()
    {
        var app = New();
        var stage = new Stage(app, Pages()).Wait();
        Assert.True(stage.Shows("Pick your overlays"));
        stage.Click("Next").Click("I understand, start");
        Assert.True(app.Settings.General.FirstRunDone);
        Assert.Equal(EngineerPage.WarningVersion, app.Settings.Engineer.WarningAccepted);
        // He wants to talk with him, so he sees what is missing for that. It is over: one step back does not ask everything again.
        Assert.True(stage.Key(UiKey.Z, ctrl: true).Shows("Step 1 of 3") && stage.Shows("There is nothing to undo"));
    }

    [Fact]
    public void Whoever_does_without_the_engineer_begins_on_Home()
    {
        var app = New();
        var stage = new Stage(app, Pages()).Wait();
        stage.Click("Next").Click("Not now").Click("Start");
        Assert.True(stage.Shows("Ready when you are") && !app.Settings.Engineer.On, stage.Read());
    }

    [Fact]
    public void A_double_click_answers_only_the_question_on_the_screen()
    {
        var app = New();
        var stage = new Stage(app, Pages()).Wait();
        var next = stage.Find("Next")!.Value;
        DoubleClick(stage, next.X + 5, next.Y + 10);
        Assert.True(stage.Shows("Do you want an engineer who talks to you?"));
        Assert.Equal((false, 0), (app.Settings.General.FirstRunDone, app.Settings.Engineer.WarningAccepted));
    }

    [Fact]
    public void A_key_that_nobody_knows_is_not_lost_with_the_last_step()
    {
        var app = New();
        var stage = new Stage(app, Pages()).Click("Next").Click("Paste a key here.").Type("0123456789abcdefghijklmnopqrstuvwxyz").Click("I understand, start");
        Assert.True(stage.Shows("Whose key is this?"));
        stage.Click("Grok").Click("I understand, start");
        Assert.True(app.Settings.General.FirstRunDone && app.Secrets.ContainsKey("xai"));
    }

    [Fact]
    public void With_a_key_the_driver_is_told_about_names_at_once()
    {
        var app = New(app => app.Secrets["xai"] = "x");
        new Stage(app, Pages()).Click("Next").Click("Tell him the names of drivers");
        Assert.False(app.Settings.Engineer.SendNames);
    }

    [Fact]
    public void An_overlay_on_another_monitor_is_not_drawn_on_this_one()
    {
        var app = New(app =>
        {
            app.Screens = [app.Screens[0], app.Screens[0] with { Handle = 2, Id = "side", Area = new Box(1920, 0, 1920, 1080), Primary = false }];
            Relative(app).Monitor = "side";
        });
        Assert.True(new Stage(app, Pages()).Wait().Shows("On another monitor: Relative"));
    }

    [Fact]
    public void In_the_picture_of_the_first_start_an_overlay_says_its_name_and_goes_with_a_click()
    {
        var app = New();
        var stage = new Stage(app, Pages()).Wait();
        var tick = stage.Find("Relative")!.Value;
        // The Relative starts in the lower left corner, so its name stands above it.
        var name = stage.Move(tick.X + 5, tick.Y + 5).Find("Relative")!.Value;
        Assert.True(name.Bottom < tick.Y);
        stage.Click(name.X + 5, name.Bottom + 20);
        Assert.False(Relative(app).On);
        stage.Click(tick.X + 5, tick.Y + 5);
        Assert.True(Relative(app).On);
    }

    [Fact]
    public void Whoever_skips_has_a_working_app_and_has_agreed_to_nothing()
    {
        var app = New();
        var on = app.Overlays.Where(overlay => app.Settings.Overlay(overlay.Spec).On).Select(overlay => overlay.Spec.Id).ToArray();
        new Stage(app, Pages()).Click("Skip the rest");
        Assert.True(app.Settings.General.FirstRunDone);
        Assert.Equal(on, app.Overlays.Where(overlay => app.Settings.Overlay(overlay.Spec).On).Select(overlay => overlay.Spec.Id));
        Assert.Equal(0, app.Settings.Engineer.WarningAccepted);
    }

    [Fact]
    public void Not_now_switches_the_engineer_off()
    {
        var app = New();
        new Stage(app, Pages()).Click("Next").Click("Not now").Click("Start");
        Assert.False(app.Settings.Engineer.On);
    }

    [Fact]
    public void Sharing_is_only_asked_and_only_done_when_there_is_somebody()
    {
        var app = New(app => app.OtherUsers = [new("S-1", "Maria")]);
        var stage = new Stage(app, Pages());
        Assert.True(stage.Shows("Maria has a Windows account on this PC too."));
        stage.Click("Shared");
        Assert.Empty(app.Now.With);
        stage.Click("Skip the rest");
        Assert.Equal(["S-1"], app.Now.With);
        // Later, from the page General: going through it again changes nothing.
        app.Settings.General.FirstRunDone = false;
        stage.Send(default).Click("Next");
        Assert.Equal(["S-1"], app.Now.With);
    }

    /// <summary>He chose it so: only the Windows users he has picked, and his keys behind a box of their own that is off at first.</summary>
    [Fact]
    public void Who_shares_and_whether_the_keys_go_along_is_chosen_at_the_first_start()
    {
        var app = New(app => app.OtherUsers = [new("S-1", "Maria"), new("S-2", "Tom")]);
        var stage = new Stage(app, Pages());
        Assert.False(stage.Shows("Share with Tom") || stage.Shows("Share your keys too"));
        stage.Click("Shared").Switch("Share with Tom").Click("Next");
        Assert.Equal(("S-1", false), (Assert.Single(app.Now.With), app.Now.Logins));
        // Back again: the answers are those that count now.
        stage.Click("Back").Switch("Share with Maria").Switch("Share with Tom").Click("Share your keys too");
        app.Code = "7KQF2-9M2XA";
        stage.Click("Next");
        Assert.Equal(("S-2", true), (Assert.Single(app.Now.With), app.Now.Logins));
        stage.Click("Back").Switch("Share with Tom").Click("Next");
        Assert.Equal((0, false), (app.Now.With.Count, app.Now.Logins));
    }

    /// <summary>He wanted the voice of ChatGPT. With his key the app went on with the one of Windows and said nothing about it.</summary>
    [Fact]
    public void Whoever_pastes_a_key_hears_at_once_of_the_better_voice_and_what_it_costs()
    {
        var app = New();
        var stage = new Stage(app, Pages()).Click("Next");
        Assert.False(stage.Shows("With your key"));
        stage.Click("Paste a key here.").Type("sk-proj-0123456789abcdef0123456789abcdef").Key(UiKey.Enter);
        Assert.True(stage.Shows("Key of ChatGPT"), string.Join(" | ", stage.Texts));
        Assert.Contains("With your key you can also choose ChatGPT. The most natural voice. About 30 cents for a 45-minute race with 15 talks.", string.Join(' ', stage.Texts), StringComparison.Ordinal);
        stage.Click("Windows voice").Click("ChatGPT");
        Assert.Equal("openai", app.Settings.Engineer.Voice.Provider);
        Assert.False(stage.Shows("With your key"));
    }

    [Fact]
    public void Old_settings_come_along_and_their_files_stay_as_they_are()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-old").FullName;
        try
        {
            var files = new Dictionary<string, string> { ["overlay.json"] = """{"windows":{"rpm":{"enabled":false}},"fuel_settings":{"reserve_liters":2},"heart_settings":{"widget_url":"https://pulsoid.net/widget/view/his-pulse"}}""", ["blacklist.json"] = """{"ids":[7]}""", ["config.json"] = "{}" };
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(folder, name), text);
            var chat = new StandInChat(new ChatView());
            var app = New(app => app.Folders = [Path.Combine(folder, "nowhere"), folder]);
            app.Extras.Add(chat);
            var stage = new Stage(app, Pages()).Click("Bring them along");
            Assert.True(stage.Shows("Your old settings are here") && stage.Shows("1 marked driver") && stage.Shows("2 buttons in 1 profile") && stage.Shows("The mouse wheel needs a new assignment."));
            Assert.Equal((2f, false, "Racing"), (app.Settings.Race.FuelReserve, app.Settings.Overlays["rpm"].On, app.Settings.Buttons.ActiveProfile));
            Assert.Equal(files, Directory.GetFiles(folder).ToDictionary(path => Path.GetFileName(path), File.ReadAllText));
            stage.Click("Undo");
            Assert.Equal((0.5f, true, "Default"), (app.Settings.Race.FuelReserve, app.Settings.Overlays["rpm"].On, app.Settings.Buttons.ActiveProfile));
            Assert.Empty(app.Marks);
            Assert.Empty(chat.Kept);
            stage.Click("Bring them along").Click("Next");
            Assert.Equal(7, Assert.Single(app.Marks).DriverId);
            Assert.Equal([("pulsoid-widget", "his-pulse")], chat.Kept);
            Assert.True(stage.Wait().Shows("Pick your overlays"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Without_a_find_the_driver_shows_the_folder_himself()
    {
        var folder = Directory.CreateTempSubdirectory("wsr-old").FullName;
        try
        {
            var stage = new Stage(New(), Pages()) { Folder = folder }.Click("I used Overlay Manager or InputForge");
            Assert.True(stage.Shows("There is no overlay.json and no config.json in this folder."));
            File.WriteAllText(Path.Combine(folder, "overlay.json"), "{}");
            Assert.True(stage.Click("I used Overlay Manager or InputForge").Shows("Bring your old settings along"));
            Assert.True(stage.Click("Bring them along").Shows("Nothing could be brought along"));
            // The found one was an old one. His real settings lie beside the program.
            stage.Folder = Directory.CreateDirectory(Path.Combine(folder, "program")).FullName;
            File.WriteAllText(Path.Combine(stage.Folder, "overlay.json"), """{"fuel_settings":{"reserve_liters":2}}""");
            stage.Click("Undo").Click("Mine are in another folder").Click("Bring them along");
            Assert.Equal(2, stage.App.Settings.Race.FuelReserve);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
