using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class PagesImportTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 20, 0, 0, TimeSpan.Zero);
    private static readonly OverlaySpec[] Specs = [.. AllOverlays.Create().Select(overlay => overlay.Spec)];
    private static readonly OverlaySpec Relative = Specs.First(spec => spec.Id == "relative");

    /// <summary>As the old app wrote them when it was new.</summary>
    private const string OldColumns = """
        {"id":"pos","label":"POS","width":20,"enabled":false},{"id":"num","label":"#","width":25,"enabled":false},{"id":"brand","label":"BR","width":25,"enabled":true},{"id":"ir","label":"SDr","width":38,"enabled":true},
        {"id":"int","label":"INT","width":35,"enabled":false},{"id":"flag","label":"FLAG","width":35,"enabled":true},{"id":"p","label":"P","width":24,"enabled":true},{"id":"best","label":"BEST","width":45,"enabled":true},
        {"id":"avg","label":"AVG","width":48,"enabled":true},{"id":"last","label":"LAST","width":48,"enabled":true},{"id":"inc","label":"INC","width":24,"enabled":true},{"id":"pen","label":"PEN","width":30,"enabled":true},
        {"id":"tire","label":"T","width":12,"enabled":true},{"id":"lppit","label":"LPIT","width":30,"enabled":true},{"id":"report","label":"RPT","width":20,"enabled":false},{"id":"gap","label":"GAP","width":36,"enabled":false}
        """;

    private static Screen Monitor(int x = 0, int y = 0, int width = 1920, int height = 1080, float scale = 1, bool primary = true, float pitch = 0.311f) =>
        new(1, primary ? "main" : "side", new Box(x, y, width, height), new Box(x, y, width, height), primary, scale, pitch);

    private static (AppSettings Settings, ImportReport Report) Import(string overlay, string blacklist = "", string review = "", params Screen[] screens)
    {
        var settings = new AppSettings();
        for (var i = 0; i < Specs.Length; i++) Placement.PlaceNew(Specs[i].Id, settings.EditOverlay(Specs[i]), new Box(0, 0, 1920, 1080), i);
        var report = OldImport.Apply(new OldFiles(overlay, blacklist, review), settings, Specs, screens.Length > 0 ? screens : [Monitor()], Now);
        return (settings, report);
    }

    private static Box PlaceOf(OverlaySettings settings, Screen screen, int width = 365, int height = 166) => Placement.Resolve(settings, screen.Area, width, height);

    [Fact]
    public void Who_never_changed_anything_gets_the_new_look()
    {
        var (settings, report) = Import($$$"""
            {"ui":{"font_family":"Consolas","font_size":10,"row_height":18,"padding_x":3},"windows":{"relative":{"x":20,"y":180,"width":365,"height":166,"enabled":true}},
             "relative_settings":{"rows_ahead":2,"rows_behind":2,"avg_laps":5,"columns":[{{{OldColumns}}}]}}
            """);
        var fresh = new AppSettings();
        Assert.Equal((fresh.Look.TextSize, fresh.Look.Font, fresh.Look.RowSpacing, fresh.Look.Padding), (settings.Look.TextSize, settings.Look.Font, settings.Look.RowSpacing, settings.Look.Padding));
        Assert.Empty(settings.Overlays["relative"].Columns);
        Assert.Empty(settings.Overlays["relative"].Options);
        Assert.All(Specs, spec => Assert.True(settings.Overlays[spec.Id].IsStart(spec), spec.Id));
        Assert.Equal(["1 overlay: whether it is on"], report.Taken);
    }

    /// <summary>The old chat had an id of the driver's own at Twitch. Without it he would have to register one once more, just to read his own chat.</summary>
    [Fact]
    public void The_channels_of_the_old_chat_come_along_and_the_sign_in_does_not()
    {
        const string on = """{"windows":{"racechat":{"enabled":true}}}""", chat = """{"discord_channels":"123, 456","discord_guild":"9","twitch_client_id":"abc123","twitch_channel":"driver","youtube_video":"","model":"x"}""";
        var (settings, report) = Read(on, chat);
        Assert.Equal((true, "abc123", "driver", true), (settings.Chat.Twitch, settings.Chat.TwitchClient, settings.Chat.TwitchChannel, settings.Chat.Discord));
        Assert.Equal(["123", "456"], settings.Chat.DiscordChannels);
        Assert.Contains("Race chat: your channels at Twitch and Discord", report.Taken);
        Assert.Contains("Race chat: sign in once more, on the page Chat. The old sign-ins work only in the old app.", report.Left);
        // Whoever had not used it, or whose file is broken, gets nothing of it.
        foreach (var (overlay, broken) in new[] { ("{}", chat), (on, "{"), (on, """{"twitch_client_id":7,"discord_channels":"#general"}"""), (on, "") })
        {
            var other = Read(overlay, broken).Settings.Chat;
            Assert.Equal((false, "", false, 0), (other.Twitch, other.TwitchClient, other.Discord, other.DiscordChannels.Count));
        }

        static (AppSettings Settings, ImportReport Report) Read(string overlay, string chat)
        {
            var settings = new AppSettings();
            return (settings, OldImport.Apply(new OldFiles(overlay) { Chat = chat }, settings, Specs, [Monitor()], Now));
        }
    }

    /// <summary>The address shows his pulse to anybody who has it, so it goes to the secret store and not into the settings, which can be shared.</summary>
    [Theory]
    [InlineData("https://pulsoid.net/widget/view/0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d", "0a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d", 1, 0)]
    [InlineData("https://pulsoid.net/", "", 0, 1)]
    [InlineData("", "", 0, 0)]
    public void The_widget_with_his_pulse_comes_along_and_never_stands_in_the_settings(string address, string id, int taken, int left)
    {
        var file = $$$"""{"heart_settings":{"enabled":true,"widget_url":"{{{address}}}"}}""";
        var (settings, report) = Import(file);
        Assert.Equal((id, id), (report.Widget, OldImport.WidgetIn(new OldFiles(file))));
        Assert.Equal((taken, left), (report.Taken.Count(line => line == "Your heart rate from Pulsoid"), report.Left.Count(line => line.StartsWith("Heart rate: ", StringComparison.Ordinal))));
        Assert.DoesNotContain("0a1b2c3d", System.Text.Json.JsonSerializer.Serialize(settings, SettingsJson.Default.AppSettings), StringComparison.Ordinal);
        Assert.Equal("", OldImport.WidgetIn(new OldFiles("not even JSON")));
    }

    /// <summary>What the old app itself wrote at its first start on 1920x1080 at 150%: Relative had grown to the left, and everything was pushed into the screen.</summary>
    [Fact]
    public void What_the_old_app_has_moved_by_itself_was_no_choice_of_the_driver()
    {
        var small = Monitor(scale: 1.5f) with { Work = new Box(0, 0, 1920, 1008) };
        var (settings, report) = Import("""
            {"windows":{"rpm":{"x":20,"y":20,"width":570,"height":10},"input":{"x":620,"y":20,"width":570,"height":135},"standings":{"x":780,"y":20,"width":500,"height":300},"relative":{"x":0,"y":180,"width":402,"height":166},
             "fuel":{"x":620,"y":180,"width":365,"height":20},"info":{"x":915,"y":180,"width":365,"height":20},"weather":{"x":20,"y":340,"width":730,"height":20},"tyres":{"x":620,"y":340,"width":280,"height":160},
             "alert":{"x":1060,"y":340,"width":220,"height":80},"hr":{"x":20,"y":500,"width":120,"height":80},"wind":{"x":1170,"y":500,"width":110,"height":110},"longest_sector":{"x":20,"y":513,"width":328,"height":159}}}
            """, screens: small);
        Assert.Equal(["12 overlays: which are on"], report.Taken);
        Assert.NotEqual(Anchor.TopLeft, settings.Overlays["relative"].Anchor);
    }

    /// <summary>With more columns Standings became wider, always to the left.</summary>
    [Fact]
    public void A_table_that_has_grown_by_itself_was_not_moved_by_the_driver() =>
        Assert.Equal(["1 overlay: whether it is on"], Import("""{"windows":{"standings":{"x":1110,"y":20,"width":610,"height":300}}}""").Report.Taken);

    [Fact]
    public void An_overlay_stays_in_its_corner_whatever_size_it_has_now()
    {
        var (settings, _) = Import("""{"windows":{"relative":{"x":1545,"y":904,"width":365,"height":166}}}""");
        var relative = settings.Overlays["relative"];
        Assert.Equal((Anchor.BottomRight, 10, 10), (relative.Anchor, relative.X, relative.Y));
        Assert.Equal(new Box(1510, 970, 400, 100), PlaceOf(relative, Monitor(), 400, 100));
    }

    [Fact]
    public void With_Windows_at_150_percent_old_places_are_multiplied()
    {
        var screen = Monitor(width: 3840, height: 2160, scale: 1.5f);
        var (settings, _) = Import("""{"windows":{"relative":{"x":100,"y":200,"width":365,"height":166},"rpm":{"x":900,"y":10,"width":800,"height":20}}}""", screens: screen);
        Assert.Equal((150, 300), (PlaceOf(settings.Overlays["relative"], screen).X, PlaceOf(settings.Overlays["relative"], screen).Y));
        Assert.Equal((1200, 30), (settings.Overlays["rpm"].Width, settings.Overlays["rpm"].Height));
    }

    [Fact]
    public void A_monitor_left_of_the_main_one_is_found_again()
    {
        var side = Monitor(x: -2560, y: -200, width: 2560, height: 1440, primary: false);
        var (settings, _) = Import("""{"windows":{"relative":{"x":-2500,"y":-100,"width":365,"height":166}}}""", screens: [Monitor(), side]);
        Assert.Equal("side", settings.Overlays["relative"].Monitor);
        Assert.Equal((-2500, -100), (PlaceOf(settings.Overlays["relative"], side).X, PlaceOf(settings.Overlays["relative"], side).Y));
    }

    [Fact]
    public void A_place_outside_of_all_screens_becomes_the_start_place_and_is_told()
    {
        var (settings, report) = Import("""{"windows":{"relative":{"x":4000,"y":300,"width":365,"height":166,"enabled":true}}}""");
        var expected = new OverlaySettings();
        Placement.PlaceNew("relative", expected, new Box(0, 0, 1920, 1080), 0);
        Assert.Equal((expected.Anchor, expected.X, expected.Y), (settings.Overlays["relative"].Anchor, settings.Overlays["relative"].X, settings.Overlays["relative"].Y));
        Assert.Contains(report.Left, line => line.StartsWith("Relative: the old place is outside", StringComparison.Ordinal));
    }

    /// <summary>1000 pixels were only the most the old table could have. It was short and stood at the top.</summary>
    [Fact]
    public void A_table_at_the_top_stays_at_the_top_although_its_old_window_was_very_high()
    {
        var (settings, _) = Import("""{"windows":{"longest_sector":{"x":40,"y":60,"width":328,"height":1000}}}""");
        Assert.Equal((Anchor.TopLeft, 40, 60), (settings.Overlays["sectors"].Anchor, settings.Overlays["sectors"].X, settings.Overlays["sectors"].Y));
    }

    [Fact]
    public void Order_headings_and_widths_of_columns_come_along()
    {
        var (settings, report) = Import("""
            {"relative_settings":{"rows_ahead":4,"columns":[
              {"id":"last","label":"LAST","width":96,"enabled":true},{"id":"num","label":"Nr","width":25,"enabled":true},{"id":"int","label":"INT","width":35,"enabled":false},{"id":"best","label":"BEST","width":45,"enabled":false},{"id":"unknown","width":9}]},
             "windows":{"relative":{"enabled":true}}}
            """);
        var columns = settings.Overlays["relative"].ColumnsInOrder(Relative).Where(column => settings.Overlays["relative"].Columns.Exists(chosen => chosen.Id == column.Spec.Id)).ToArray();
        Assert.Equal(["last", "number", "interval", "best"], columns.Select(column => column.Spec.Id));
        // They were always shown in capitals.
        Assert.Equal(["LAST", "NR", "INT", "BEST"], columns.Select(column => column.Header));
        Assert.Equal([12f, 4.2f, 5.6f, 6f], columns.Select(column => column.Digits));
        // The seconds on the road never worked there, so "off" was no choice.
        Assert.Equal([true, true, true, false], columns.Select(column => column.On));
        Assert.Equal("4", settings.Overlays["relative"].Options["ahead"]);
        Assert.Contains("Your columns in Relative", report.Taken);
    }

    [Fact]
    public void Of_changed_headings_alone_only_the_headings_come_along()
    {
        var changed = OldColumns.Replace("\"LAST\"", "\"Runde\"", StringComparison.Ordinal).Replace("\"SDr\"", "\"ir\"", StringComparison.Ordinal);
        var (settings, report) = Import($$$"""{"relative_settings":{"columns":[{{{changed}}}]},"windows":{"relative":{} } }""");
        var (now, fresh) = (settings.Overlays["relative"].ColumnsInOrder(Relative), new OverlaySettings().ColumnsInOrder(Relative));
        Assert.Equal(fresh.Select(column => (column.Spec.Id, column.On, column.Digits)), now.Select(column => (column.Spec.Id, column.On, column.Digits)));
        Assert.Equal(["RUNDE"], now.Select(column => column.Header).Except(fresh.Select(column => column.Header)));
        Assert.Contains("Your columns in Relative", report.Taken);
    }

    /// <summary>14 points were 17 pixels. 18.5 are easy to read on this monitor, and all overlays have them now.</summary>
    [Fact]
    public void A_table_with_larger_text_of_its_own_is_as_large_as_it_was_and_not_larger()
    {
        var screen = Monitor(width: 2560, height: 1440, pitch: 0.233f);
        var (settings, _) = Import("""{"ui":{"font_size":10},"windows":{"relative":{"font_size":14},"rpm":{"font_size":8},"fuel":{"font_size":20}}}""", screens: screen);
        Assert.Equal((100, 80), (settings.Overlays["relative"].PercentOf(Relative), settings.Overlays["rpm"].PercentOf(Specs.First(spec => spec.Id == "rpm"))));
        Assert.Equal(20 * 96 / 72f * 0.914f, settings.Overlays["fuel"].TextSize * screen.ValuePixels(settings.Look), 0.2f);
    }

    [Theory]
    [InlineData(10, 1.1f)] // 13 pixels were too small on this monitor: now it is readable.
    [InlineData(24, 1.6f)] // Somebody wanted it large.
    [InlineData(90, 2f)]
    public void Text_never_gets_smaller_than_it_was_nor_than_what_is_easy_to_read(int points, float expected)
    {
        var (settings, _) = Import($$$"""{"ui":{"font_size":{{{points}}}}}""", screens: Monitor(width: 2560, height: 1440, pitch: 0.233f));
        Assert.Equal((expected, 1), (settings.Overlays["relative"].TextSize, settings.Look.TextSize));
    }

    [Theory]
    [InlineData("\"font_size\":14,\"row_height\":18", 0f)] // Only the text was changed: the rows follow by themselves.
    [InlineData("\"font_size\":10,\"row_height\":24", 1.89f)]
    [InlineData("\"font_size\":15,\"row_height\":27", 0f)]
    public void Rows_are_only_closer_or_wider_when_the_driver_had_set_them(string ui, float expected) => Assert.Equal(expected, Import($$$"""{"ui":{{{{ui}}}}}""").Settings.Look.RowSpacing, 0.01f);

    [Fact]
    public void Fuel_alert_and_shift_points_are_the_drivers_own()
    {
        var (settings, report) = Import("""
            {"fuel_settings":{"avg_window_laps":8,"max_lap_fuel":12.5,"reserve_liters":1.5,"extra_consumption_pct":3.0,"consumption_percentile":75},
             "alert_settings":{"rate_threshold":1.1,"gap_max_sec":7,"history_seconds":1.5},
             "rpm_settings":{"max_rpm_by_car":{"path:bmwm4gt3":7100,"id:122":7500,"path:broken":"no"}}}
            """);
        var race = settings.Race;
        Assert.Equal((8, 75, 3f, 1.5f, 12.5f), (race.FuelLaps, race.FuelPercentile, race.FuelMargin, race.FuelReserve, race.MostFuelPerLap));
        Assert.Equal((1.1f, 7f, 1.5f), (race.ClosingRate, race.ClosingGap, race.ClosingTime));
        Assert.Equal(7100, Assert.Single(race.RedlineByCar, entry => entry.Key == "bmwm4gt3").Value);
        Assert.Contains("The shift point of 1 car", report.Taken);
    }

    [Fact]
    public void Marked_drivers_get_their_names_from_remembered_races()
    {
        var (_, report) = Import("", """{"ids":[123456,"789012",0,-5,true,123456]}""", """{"recent":{"key":"sub:1|num:2","participants":[{"id":789012,"car_idx":4,"number":"44","name":"Ada Lovelace"}]}}""");
        Assert.Equal([new DriverMark(Sim.IRacing, 123456, "", "", Now), new DriverMark(Sim.IRacing, 789012, "Ada Lovelace", "", Now)], report.Marks);
        Assert.Equal(["2 marked drivers"], report.Taken);
    }

    [Fact]
    public void Protection_keeps_its_programs_and_a_garage_cover_stays_closed()
    {
        var (settings, report) = Import("""
            {"race_protection":{"enabled":true,"mute_toasts":false,"block_elevation":true,"input_grace_ms":4000,"alert_monitor":"\\\\?\\DISPLAY#X",
              "allowed_apps":[{"label":"Notes","process":"Microsoft.Notes","path":"","target":""},{"label":"Music","process":"","path":"C:\\a\\Music.exe","target":"aumid:Music_1!App"},{"label":"Nothing"},7]},
             "windows":{"garage":{"enabled":true}},"garage_settings":{"bg_color":"#203040","label":"BACK SOON"}}
            """);
        Assert.Equal((true, true, 4f, @"\\?\DISPLAY#X"), (settings.Shield.On, settings.Shield.BlockAll, settings.Shield.OwnActionGrace, settings.Shield.OtherMonitor));
        Assert.Equal([("Notes", "Microsoft.Notes", ""), ("Music", "", @"C:\a\Music.exe")], settings.Shield.AllowedApps.Select(app => (app.Name, app.Process, app.Path)));
        Assert.Equal((true, "#203040", "#F2F4F7", "BACK SOON"), (settings.Stream.GarageCover, settings.Stream.GarageColor, settings.Stream.GarageTextColor, settings.Stream.GarageText));
        Assert.Equal(["The programs that may come to the front while you race", "The garage cover for OBS, at the same address"], report.Taken);
        Assert.Contains(report.Left, line => line.Contains("not held back", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("\"alert_monitor\":\"\"", false, "")]
    [InlineData("\"alert_monitor\":\"auto\",\"redirect_always\":false", true, "")] // That switch only said: also without a game.
    [InlineData("\"alert_monitor\":\"X\",\"redirect_always\":false", true, "X")]
    public void Pop_ups_go_where_they_went(string old, bool moves, string monitor)
    {
        var shield = Import($$$"""{"race_protection":{ {{{old}}} }}""").Settings.Shield;
        Assert.Equal((moves, monitor), (shield.MovePopupsToOtherMonitor, shield.OtherMonitor));
        // Who had made no list had the one of the old app.
        Assert.Contains(shield.AllowedApps, app => app is { Name: "Apple Music", Process: "AppleMusic" });
    }

    [Fact]
    public void The_length_of_the_pedal_trace_comes_along() => Assert.Equal("20", Import("""{"input_settings":{"window_seconds":20}}""").Settings.Overlays["inputs"].Options["seconds"]);

    [Fact]
    public void The_four_old_warnings_keep_the_order_the_driver_gave_them()
    {
        Assert.Equal("red,penalty,hazard,blue,caution,closing,debris,yellow,last-lap,fuel",
            Import("""{"alert_settings":{"priority_alert":2,"priority_yellow":4,"priority_dirty":3,"priority_blue":1}}""").Settings.Overlays["alerts"].Options["order"]);
        var usual = Import("""{"alert_settings":{"priority_alert":1,"priority_yellow":2,"priority_dirty":3,"priority_blue":4}}""").Settings;
        Assert.DoesNotContain("order", usual.Overlay(new AlertsOverlay().Spec).Options.Keys);
    }

    [Fact]
    public void What_starts_anew_is_said_when_the_driver_had_changed_it() => Assert.Equal(["Not taken over: the tyre temperatures."],
        Import("""{"alert_settings":{"priority_alert":3,"flash_hz":9},"tyre_settings":{"cold_temp":60.0,"hot_temp":110},"input_settings":{"window_seconds":12}}""").Report.Left);

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[1,2]")]
    [InlineData("null")]
    public void A_broken_file_changes_nothing(string text)
    {
        var before = Import("").Settings;
        var (settings, report) = Import(text, text);
        Assert.Equal(before.Overlays["relative"].X, settings.Overlays["relative"].X);
        Assert.Empty(report.Taken);
        Assert.Empty(report.Marks);
        if (text == "{") Assert.Equal(2, report.Left.Count);
    }

    /// <summary>People edit the file by hand. Every value in turn becomes something else: nothing may stop the import or leave the allowed range.</summary>
    [Fact]
    public void No_strange_value_stops_the_import()
    {
        const string good = """
            {"ui":{"font_family":"Arial","font_size":12,"row_height":22,"padding_x":5},"windows":{"relative":{"x":40,"y":50,"width":365,"height":166,"enabled":true,"show_in_garage":true,"font_size":14},"rpm":{"x":1,"y":2,"width":600,"height":12}},
             "relative_settings":{"rows_ahead":3,"rows_behind":1,"avg_laps":7,"columns":[{"id":"num","label":"N","width":30,"enabled":true},{"id":"int","label":"I","width":40,"enabled":true}]},
             "fuel_settings":{"avg_window_laps":4,"reserve_liters":2},"alert_settings":{"gap_max_sec":4},"rpm_settings":{"max_rpm_by_car":{"path:x":7000}},
             "race_protection":{"enabled":true,"input_grace_ms":2000,"allowed_apps":[{"label":"a","process":"b"}]},"garage_settings":{"bg_color":"#112233"}}
            """;
        string[] strange = ["null", "true", "\"\"", "\"12\"", "\"nan\"", "-1", "1e300", "[]", "{}", "[{}]", "{\"x\":1}"];
        var starts = Enumerable.Range(0, good.Length).Where(i => good[i] == ':').ToArray();
        foreach (var start in starts)
        {
            var end = start + 1;
            for (var depth = 0; end < good.Length && (depth > 0 || good[end] is not (',' or '}' or ']')); end++)
                if (good[end] is '{' or '[') depth++;
                else if (good[end] is '}' or ']') depth--;
            foreach (var value in strange)
            {
                var (settings, _) = Import(string.Concat(good.AsSpan(0, start + 1), value, good.AsSpan(end)));
                Assert.InRange(settings.Race.FuelReserve, 0, 30);
                Assert.InRange(settings.Overlays["relative"].TextSize, 0.6f, 4);
                var place = PlaceOf(settings.Overlays["relative"], Monitor());
                Assert.True(Monitor().Area.Intersect(place) == place, $"{value} at {start}: {place}");
                Assert.All(settings.Overlays["relative"].ColumnsInOrder(Relative), column => Assert.InRange(column.Digits, 1, 60));
            }
        }
    }
}
