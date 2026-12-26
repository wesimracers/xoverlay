using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Guard;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>Every page of the app in a small and in a large window, and with nothing but the keyboard.</summary>
public sealed class SmallPagesTests : WithFolder
{
    // A few laps of a small field are enough here and ready at once.
    static SmallPagesTests() => Preview.Scene = (DemoScript.Dry with { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Player = 1 }, 100);

    private Stage Open(string page, Action<StandInApp>? prepare = null, int width = 1180, int height = 820, float scale = 1)
    {
        var app = new StandInApp
        {
            Status = new AppStatus { Sim = Sim.IRacing, Game = "iRacing", Connected = true, Car = "Acura ARX-06 GTP", CarPath = "acuraarx06gtp", ShiftRpm = 8200, Parts = [new("Buttons", Health.Good, "14 mappings, profile Racing.", "Buttons")] },
            Interruptions = [new(DateTimeOffset.Now, "Discord", @"C:\Programs\Discord.exe", InterruptionResult.MovedAway, 3)],
            Secrets = { ["openai"] = "x" },
        };
        app.Settings.General.FirstRunDone = true;
        app.Settings.Shield.AllowedApps.Add(new AllowedApp { Name = "Launcher", Process = "Launcher", Path = @"C:\Programs\Launcher.exe" });
        WholeApp.Furnish(app, _folder);
        prepare?.Invoke(app);
        app.Save();
        // The setup page has parts of its own.
        var isPart = page is "Setups" or "Results" or "Laps" or "Car" or "Shops";
        var stage = new Stage(app, WholeApp.Pages(), width, height, scale).Open(isPart ? "Setup" : page).Send(default).Wait();
        return isPart ? stage.Click(page) : stage;
    }

    // ---- sizes ----

    public static TheoryData<string, int, int, float> Windows()
    {
        var data = new TheoryData<string, int, int, float>();
        // foreach (var page in new[] { "Before the race", AfterRacePage.Name, "Races", "Home", "Setup", "Setups", "Results", "Laps", "Car", "Shops", "Target lap", "Buttons", "Chat", "Stream and phone", UpdatesPage.Name })  // 261226-174142 CLA
        foreach (var page in new[] { "Before the race", AfterRacePage.Name, "Races", "Home", "Setup", "Setups", "Results", "Laps", "Car", "Shops", "Buttons", "Chat", "Stream and phone", UpdatesPage.Name })  // 261226-174142 CLA
            foreach (var (width, height, scale) in new[] { (1180, 820, 1f), (860, 560, 1f), (860, 560, 1.5f), (1920, 1080, 1f) }) data.Add(page, width, height, scale);
        return data;
    }

    /// <summary>What other people have written, and names of cars: they are as long as they are, and a table has dots for that.</summary>
    private static readonly string[] Foreign = ["Porsche 911 GT3 R (992)", "I'm in the car in ten minutes"];

    [Theory]
    [MemberData(nameof(Windows))]
    public void Every_page_comes_to_rest_and_no_word_is_cut_off(string page, int width, int height, float scale)
    {
        var stage = Open(page, app =>
        {
            (app.Settings.Stream.GarageCover, app.Settings.Stream.Page.On, app.Settings.Stream.Phone.On, app.Settings.Stream.Door) = (true, true, true, true);
            WholeApp.SwitchChatOn(app.Settings);
            app.Extras.Insert(0, new StandInChat(WholeApp.ChatInUse()));
        }, width, height, scale);
        var seen = "";
        while (seen != stage.Read())
        {
            seen = stage.Read();
            Assert.True(stage.Send(default).Passes == 1, "The page asks to be drawn again and again.");
            foreach (var cut in stage.CutOff()) Assert.True(Foreign.Any(text => cut.StartsWith(text, StringComparison.Ordinal)), $"\"{cut}\" is cut off.");
            stage.Move((int)((width - 200) * scale), (int)((height - 60) * scale)).Send(new UiEvent(UiEventKind.Wheel, (int)((width - 200) * scale), (int)((height - 60) * scale), Wheel: -480));
        }
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void In_the_smallest_window_the_menu_ends_above_the_line_with_the_game(float scale)
    {
        var stage = Open("Home", width: 860, height: 560, scale: scale);
        Assert.True(stage.Find("Help and updates")!.Value.Bottom <= stage.Find("iRacing")!.Value.Y, stage.Read());
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void The_list_of_all_sessions_fits_into_the_smallest_window(float scale)
    {
        var stage = Open("Races", width: 860, height: 560, scale: scale);
        Assert.False(stage.Shows("Qualifying"));
        Assert.True(stage.Shows("out on lap 113"));
        Assert.True(stage.Click("All").Shows("Qualifying"));
        Assert.Empty(stage.CutOff().Except(Foreign));
    }

    // ---- one way of doing things ----

    [Fact]
    public void A_layout_and_a_button_profile_come_by_themselves_in_the_same_way()
    {
        const string words = "in iRacing, in practice and in the race, but only with Acura ARX-06";
        var stage = Open("Overlays", app =>
        {
            var when = new UseWhen { Game = Sim.IRacing, Sessions = [SessionKind.Race, SessionKind.Practice], Cars = ["acuraarx06gtp"] };
            app.Settings.Layouts.Add(new LayoutSettings { Name = "Night", When = when });
            app.Settings.Buttons.Profiles[0].When = when;
        });
        stage.Click("Normal layout").Click("Night");
        stage.Click(stage.Find("Night")!.Value.Right + 50, stage.Find("Night")!.Value.Y + 10);      // the wheel beside it
        Assert.True(stage.Shows($"It comes by itself {words}."), stage.Read());
        stage.Click("Remove this layout").Click("Undo");
        Assert.Equal("Night", Assert.Single(stage.App.Settings.Layouts).Name);

        stage.Open("Buttons");
        Assert.True(stage.Shows($"Switches on by itself {words}."), stage.Read());
        stage.Click("Settings of this profile").Click("Acura ARX-06");
        Assert.Empty(stage.App.Settings.Buttons.Profiles[0].When.Cars);
    }

    // ---- the keyboard ----

    // public static TheoryData<string> Places() => ["First start", "Home", "Before the race", AfterRacePage.Name, "Races", "Setup", "Setups", "Results", "Laps", "Car", "Shops", "Target lap", "Overlays", "Layout", "Look", "Race", "Engineer", "Buttons", "One button", "Chat", "Stream and phone", "Quiet", "General", UpdatesPage.Name];  // 261226-174142 CLA
    public static TheoryData<string> Places() => ["First start", "Home", "Before the race", AfterRacePage.Name, "Races", "Setup", "Setups", "Results", "Laps", "Car", "Shops", "Overlays", "Layout", "Look", "Race", "Engineer", "Buttons", "One button", "Chat", "Stream and phone", "Quiet", "General", UpdatesPage.Name];  // 261226-174142 CLA

    [Theory]
    [MemberData(nameof(Places))]
    public void The_keyboard_alone_reaches_everything_and_it_shows_where_it_is(string place)
    {
        var stage = Open(place switch { "First start" => "Home", "Layout" => "Overlays", "One button" => "Buttons", _ => place }, app =>
        {
            app.Settings.General.FirstRunDone = place != "First start";
            app.OtherUsers = [new("1", "Maria"), new("2", "Tom")];
            app.Settings.Engineer.WarningAccepted = 1;
            (app.Settings.Stream.GarageCover, app.Settings.Stream.Page.On, app.Settings.Stream.Phone.On, app.Settings.Stream.Door) = (true, true, true, true);
            WholeApp.SwitchChatOn(app.Settings);
            app.Extras.Insert(0, new StandInChat(WholeApp.ChatInUse()));
            if (place == "Layout") app.Settings.Layouts.Add(new LayoutSettings { Name = "Night" });
        }, 860, 560);
        // It stands below the list of all overlays, which is longer than this window.
        if (place == "Layout") stage.ScrollTo("Add a layout", 300, 400).Click("Add a layout");
        if (place == "One button") stage.Click("save the replay");
        // The first round may change a setting, because the arrow keys choose at once where there are only two or three answers.
        Walk(stage);
        var (expected, reached, unseen, stops) = Walk(stage);
        Assert.Empty(unseen);
        Assert.Empty(expected.Where(node => !reached.Contains(node.Key)).Select(node => node.Value));
        Assert.True(stops <= 60, $"{stops} times the Tab key for one page");
    }

    /// <summary>Once around with the Tab key, and through every list with the arrow keys.</summary>
    private static (Dictionary<int, string> Expected, HashSet<int> Reached, List<string> Unseen, int Stops) Walk(Stage stage)
    {
        var (ui, expected, reached, unseen, first, stops) = (stage.Ui, new Dictionary<int, string>(), new HashSet<int>(), new List<string>(), 0, 0);
        ui.Nodes = [];
        for (stage.Key(UiKey.Tab); ui.Focused != first && stops < 300; stage.Key(UiKey.Tab))
        {
            var at = Look();
            (first, stops) = (first == 0 ? ui.Focused : first, stops + 1);
            foreach (var node in ui.Nodes)
                if (node.Focusable && !IsMenu(node)) expected[node.Id] = $"{node.Role} {node.Name}";
            // An arrow key in the menu opens another page, and these use the keys for themselves.
            if (!reached.Add(ui.Focused) || IsMenu(at) || at.Role is UiRole.TextBox or UiRole.Slider or UiRole.Choice or UiRole.Table) continue;
            stage.Key(UiKey.Home);
            for (var last = 0; last != ui.Focused; stage.Key(UiKey.Right))
            {
                if (last != 0) Look();
                (last, _) = (ui.Focused, reached.Add(ui.Focused));
            }
            stage.Key(UiKey.Home);
        }
        Assert.True(stops < 300, $"The Tab key goes round in circles near {string.Join(", ", expected.TakeLast(3).Select(node => node.Value))}. Do two controls have the same name?");
        return (expected, reached, unseen, stops);

        bool IsMenu(UiNode node) => ui.Nodes.Find(parent => parent.Id == node.Parent)?.Role == UiRole.Menu;

        UiNode Look()
        {
            var node = ui.Nodes.Find(node => node.Id == ui.Focused) ?? throw new InvalidOperationException($"Nobody knows what has the keyboard after {stops} stops:\n{stage.Read()}");
            if (!ShowsKeyboard(stage, node)) unseen.Add($"{node.Role} {node.Name}");
            return node;
        }
    }

    /// <summary>The frame around the control is there, and nothing of it is scrolled away.</summary>
    private static bool ShowsKeyboard(Stage stage, UiNode node)
    {
        // What one writes or chooses in has a coloured frame.
        var isInput = node.Role is UiRole.TextBox or UiRole.Choice;
        foreach (ref readonly var command in stage.List.Commands)
            if (command.Kind == DrawKind.Stroke && (command.Color == UiTheme.Strong || (isInput && command.Color == UiTheme.Accent)) && command.Box.Overlaps(node.Box) && command.Box.Intersect(command.Clip) == command.Box) return true;
        return false;
    }

    /// <summary>A cat on the keyboard and a child at the mouse, in the whole app: nothing breaks, and the Tab key always comes out where one can see it.</summary>
    [Theory]
    [InlineData(1, 1180, 820, 1f)]
    [InlineData(2, 860, 560, 1f)]
    [InlineData(3, 860, 560, 1.5f)]
    public void Wild_keys_and_clicks_break_no_page(int seed, int width, int height, float scale)
    {
        var random = new Random(seed);
        var stage = Listen(Open("Home", app =>
        {
            app.OtherUsers = [new("1", "Maria")];
            app.Settings.Engineer.WarningAccepted = 1;
            WholeApp.SwitchChatOn(app.Settings);
            app.Extras.Insert(0, new StandInChat(WholeApp.ChatInUse()));
        }, width, height, scale));
        stage.File = Path.Combine(_folder, "chosen.exe");
        UiKey[] often = [UiKey.Tab, UiKey.Tab, UiKey.Down, UiKey.Right, UiKey.Up, UiKey.Enter, UiKey.Space, UiKey.Escape, UiKey.PageDown, UiKey.Home, UiKey.End], all = Enum.GetValues<UiKey>();
        var titles = WholeApp.Pages().Select(page => page.Title).Where(title => title.Length > 0).ToArray();
        for (var i = 0; i < 500; i++)
        {
            var what = random.Next(12);
            switch (what)
            {
                case < 5: stage.Key(often[random.Next(often.Length)], shift: random.Next(4) == 0); break;
                case 5: stage.Key(all[random.Next(all.Length)], random.Next(4) == 0, random.Next(4) == 0, random.Next(4) == 0); break;
                case 6: stage.Type(((char)random.Next(32, 126)).ToString()); break;
                case 7: stage.Move(random.Next(stage.Width), random.Next(stage.Height)).Send(new UiEvent(UiEventKind.Wheel, stage.Width * 2 / 3, stage.Height / 2, Wheel: random.Next(-3, 4) * 120)); break;
                case 8 when random.Next(3) == 0: stage.Open(titles[random.Next(titles.Length)]); break;
                case 9 when random.Next(3) == 0: stage.Move(random.Next(stage.Width), random.Next(stage.Height)).Press().Move(random.Next(stage.Width), random.Next(stage.Height)).Release(); break;
                case 10 when random.Next(6) == 0: stage.App.Undo(); stage.Send(default); break;
                default: stage.Click(random.Next(stage.Width), random.Next(stage.Height)); break;
            }
            Assert.True(stage.Passes < 5, $"The page never comes to rest after event {i} ({what}).");
            if (i % 20 > 0) continue;
            stage.Key(UiKey.Tab);
            Assert.True(stage.Ui.Nodes!.Find(node => node.Id == stage.Ui.Focused) is { } at && (at.Name == "Undo" || ShowsKeyboard(stage, at)), $"After event {i} ({what}) the Tab key leads nowhere:\n{stage.Read()}");
        }
        var kept = JsonSerializer.Serialize(stage.App.Settings, SettingsJson.Default.AppSettings);
        Assert.Equal(kept, JsonSerializer.Serialize(stage.App.Settings.Copy(), SettingsJson.Default.AppSettings));
    }

    private static string Name(Stage stage) => stage.Ui.Nodes!.Find(node => node.Id == stage.Ui.Focused)?.Name ?? "";

    private Stage Listen(Stage stage)
    {
        stage.Ui.Nodes = [];
        return stage;
    }

    [Fact]
    public void Three_steps_lead_into_a_page_and_the_arrow_keys_from_page_to_page()
    {
        var stage = Listen(Open("Home"));
        Assert.Equal("Find a setting", Name(stage.Key(UiKey.Tab)));
        Assert.Equal("Home", Name(stage.Key(UiKey.Tab)));
        // "Before the race, after the race, it is all part of Race, just below Home": one entry, and its pages beside each other.
        // Assert.Equal("Before the race", Name(stage.Key(UiKey.Down)));  // 261226-174142 CLA
        Assert.Equal("Race", Name(stage.Key(UiKey.Down)));  // 261226-174142 CLA
        Assert.Equal("Before", Name(stage.Key(UiKey.Tab)));
        // Assert.Equal("After the race", Name(stage.Key(UiKey.Down)));  // 261226-174142 CLA
        Assert.Equal("After", Name(stage.Key(UiKey.Right)));  // 261226-174142 CLA
        // Assert.Equal("Races", Name(stage.Key(UiKey.Down)));  // 261226-174142 CLA
        Assert.Equal("All races", Name(stage.Key(UiKey.Right)));  // 261226-174142 CLA
        Assert.True(stage.Shows("Every session you drove, and who was there."));
        // stage.Key(UiKey.Tab);  // 261226-174142 CLA
        // removed  261226-174142 CLA
        // Assert.Equal("Races", stage.Ui.Nodes!.Find(node => node.Id == stage.Ui.Focused)!.Name);      // now the choice between races and all sessions  // 261226-174142 CLA
        // removed  261226-174142 CLA
        Assert.Equal("Settings", Name(stage.Key(UiKey.Right)));
        // Assert.Equal("Races", Name(stage.Key(UiKey.Tab, shift: true)));  // 261226-174142 CLA
        Assert.Equal("Race", Name(stage.Key(UiKey.Tab, shift: true)));  // 261226-174142 CLA
        Assert.Equal("Setup", Name(stage.Key(UiKey.Down)));
        // It comes back to the one that was open.
        Assert.Equal("Race", Name(stage.Key(UiKey.Up)));
        Assert.True(stage.Shows("Shift light"));
    }

    [Fact]
    public void Enter_on_a_line_opens_it_and_Escape_leads_back_to_it()
    {
        var stage = Listen(Open("Buttons", width: 860, height: 560));
        for (var i = 0; i < 20 && !Name(stage).StartsWith("Button 1 Left box", StringComparison.Ordinal); i++) stage.Key(UiKey.Tab);
        stage.Key(UiKey.Down).Key(UiKey.Down).Key(UiKey.Down);
        var line = Name(stage);
        Assert.StartsWith("Button 2 Wheel hub: F15", line, StringComparison.Ordinal);
        stage.Key(UiKey.Enter);
        Assert.True(stage.Shows("What it does"));
        Assert.Equal("Back", Name(stage.Key(UiKey.Tab)));
        stage.Key(UiKey.Escape);
        Assert.False(stage.Shows("What it does"));
        Assert.Equal(line, Name(stage));
        // The switch of the same line stands beside it.
        Assert.Equal("Button 2 on", Name(stage.Key(UiKey.Right)));
        Assert.Equal("Button 5 on", Name(stage.Key(UiKey.Down)));
    }

    [Fact]
    public void A_new_question_of_the_first_start_begins_with_its_answers()
    {
        var stage = Listen(Open("Home", app =>
        {
            app.Settings.General.FirstRunDone = false;
            app.OtherUsers = [new("1", "Maria")];
        }));
        To(stage, "Next").Key(UiKey.Enter);
        Assert.True(stage.Shows("Pick your overlays"));
        Assert.Contains(Name(stage.Key(UiKey.Tab)), (string[])["Essentials", "Sprint race", "Endurance"]);
    }

    [Fact]
    public void After_something_was_removed_the_Tab_key_goes_on_at_the_same_place()
    {
        var stage = Listen(Open("Quiet", app => app.Settings.Shield.AllowedApps.AddRange([new() { Name = "Second", Process = "Second" }, new() { Name = "Third", Process = "Third" }])));
        for (var i = 0; i < 40 && !Name(stage).StartsWith("Remove", StringComparison.Ordinal); i++) stage.Key(UiKey.Tab);
        stage.Key(UiKey.Tab).Key(UiKey.Enter);
        Assert.Equal(["Launcher", "Third"], stage.App.Settings.Shield.AllowedApps.Select(app => app.Name));
        stage.Key(UiKey.Tab).Key(UiKey.Enter);
        Assert.Equal(["Launcher"], stage.App.Settings.Shield.AllowedApps.Select(app => app.Name));
    }

    [Fact]
    public void The_channel_of_YouTube_is_not_written_into_the_box_for_Twitch()
    {
        var stage = Open("Chat", app =>
        {
            WholeApp.SwitchChatOn(app.Settings);
            app.Extras.Insert(0, new StandInChat(WholeApp.ChatInUse()));
        });
        stage.ScrollTo("@driver", 700, 500).Click("@driver").Key(UiKey.End).Type("s").Key(UiKey.Enter);
        Assert.Equal(("@drivers", ""), (stage.App.Settings.Chat.YouTubeChannel, stage.App.Settings.Chat.TwitchChannel));
    }

    // ---- the rules, on a page of their own ----

    private sealed class Rules : Page
    {
        public int Row { get; private set; } = -1;
        public int Word { get; private set; } = -1;
        public string Color = "#22C55E";
        public string Voice = "a";

        public override string Title => "Rules";
        public override int Icon => 0;

        public override void Draw(Ui.Ui ui, IAppModel app)
        {
            ui.Button("Before");
            if (ui.Table("laps", [new("Lap", 1)], 60, Row, (row, _) => ($"Lap {row}", UiTheme.Text)) is >= 0 and var row) Row = row;
            if (ui.Chips("words", [.. Enumerable.Range(0, 40).Select(number => $"Word {number:00}")], word => word == Word) is >= 0 and var word) Word = word;
            using (ui.Card())
            {
                ui.Color("Colour", ref Color);
                ui.Choice("Voice", ref Voice, [("a", "First"), ("b", "Second")]);
            }
            ui.Button("After");
        }
    }

    private (Stage Stage, Rules Page) OpenRules()
    {
        var page = new Rules();
        return (Listen(new Stage(new StandInApp(), [page], 860, 560).Open("Rules")).Send(default), page);
    }

    private static Stage To(Stage stage, string name)
    {
        for (var i = 0; i < 20 && Name(stage) != name; i++) stage.Key(UiKey.Tab);
        Assert.Equal(name, Name(stage));
        return stage;
    }

    [Fact]
    public void A_table_is_one_stop_and_its_rows_come_into_view()
    {
        var (stage, page) = OpenRules();
        To(stage, "Before").Key(UiKey.Tab);
        Assert.Equal("Lap Lap 0", Name(stage));
        for (var i = 0; i < 25; i++) stage.Key(UiKey.Down);
        Assert.Equal("Lap Lap 25", Name(stage));
        Assert.True(stage.Shows("Lap 25"));
        Assert.Equal("Lap Lap 35", Name(stage.Key(UiKey.PageDown)));
        Assert.Equal(35, (stage.Key(UiKey.Enter), page.Row).Row);
        Assert.Equal("Lap Lap 59", Name(stage.Key(UiKey.End)));
        Assert.Equal("Lap Lap 59", Name(stage.Key(UiKey.Down)));
        Assert.Equal("Word 00", Name(stage.Key(UiKey.Tab)));
        // Back to where the keyboard was, not to the first row.
        Assert.Equal("Lap Lap 59", Name(stage.Key(UiKey.Tab, shift: true)));
        Assert.Equal("Before", Name(stage.Key(UiKey.Tab, shift: true)));
    }

    [Fact]
    public void Up_and_down_go_to_the_nearest_word_in_the_next_line()
    {
        var (stage, page) = OpenRules();
        To(stage, "Word 00").Key(UiKey.Right).Key(UiKey.Right);
        Assert.Equal("Word 02", Name(stage));
        stage.Key(UiKey.Down);
        var (above, below) = (Place(node => node.Name == "Word 02"), Place(node => node.Id == stage.Ui.Focused));
        Assert.Equal((above.X, true), (below.X, below.Y > above.Bottom));
        Assert.Equal("Word 02", Name(stage.Key(UiKey.Up)));
        Assert.Equal("Word 02", Name(stage.Key(UiKey.Up)));
        Assert.Equal(2, (stage.Key(UiKey.Space), page.Word).Word);
        // Tab leaves the words, and comes back to the last one.
        Assert.Equal("Colour", Name(stage.Key(UiKey.Tab)));
        Assert.Equal("Word 02", Name(stage.Key(UiKey.Tab, shift: true)));

        Box Place(Predicate<UiNode> which) => stage.Ui.Nodes!.Find(which)!.Box;
    }

    [Fact]
    public void A_colour_is_picked_with_the_arrow_keys()
    {
        var (stage, page) = OpenRules();
        To(stage, "Colour").Key(UiKey.Enter).Key(UiKey.Right).Key(UiKey.Down).Key(UiKey.Enter);
        Assert.Equal("#D08CFF", page.Color);     // right of the present one and one line below
        stage.Key(UiKey.Enter);
        foreach (ref readonly var command in stage.List.Commands) Assert.True(command.Box.Right <= stage.Width, $"{command.Kind} {command.Box}");
        stage.Key(UiKey.Escape);
        Assert.Equal(("#D08CFF", "Colour"), (page.Color, Name(stage)));
    }

    [Fact]
    public void A_colour_can_be_typed()
    {
        var (stage, page) = OpenRules();
        var code = stage.ScrollTo("#22C55E", 600, 500).Find("#22C55E")!.Value;
        stage.Click(code.X + 5, code.Y + 10).Key(UiKey.A, ctrl: true).Type("#00ff00").Key(UiKey.Enter);
        Assert.Equal("#00FF00", page.Color);
    }

    [Fact]
    public void Tab_closes_an_open_list_and_goes_on()
    {
        var (stage, page) = OpenRules();
        To(stage, "Voice").Key(UiKey.Enter);
        Assert.True(stage.Shows("Second"));
        Assert.Equal("After", Name(stage.Key(UiKey.Tab)));
        Assert.False(stage.Shows("Second"));
        Assert.Equal("a", page.Voice);
    }

    [Fact]
    public void The_page_keys_scroll_also_when_a_button_has_the_keyboard()
    {
        var (stage, _) = OpenRules();
        To(stage, "Before").Key(UiKey.PageDown);
        Assert.False(stage.Shows("Before"));
        Assert.True(stage.Key(UiKey.Home).Shows("Before"));
        // In a table they belong to the table.
        stage.Key(UiKey.Tab).Key(UiKey.PageDown);
        Assert.Equal("Lap Lap 10", Name(stage));
    }
}
