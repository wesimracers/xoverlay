using System.Globalization;
using System.Text.Json.Nodes;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>One number says how large an overlay is, in every game.</summary>
public sealed class SizesTests : WithFolder
{
    private static readonly OverlaySpec[] Specs = [.. AllOverlays.Create().Select(overlay => overlay.Spec)];

    /// <summary>Pixels of an ordinary value at the usual distance: a screen of 45 inches with 3440 x 1440, one of 27 with 1920 x 1080, 32 with 4K, a laptop, and one that tells Windows nothing.</summary>
    private static readonly float[] Screens = [14.11f, 13.9f, 23.42f, 24.03f, 15, 22.5f];

    /// <summary>As the version before wrote the settings of a driver who had all overlays at 80 percent and some of them larger.</summary>
    private const string Before = """
        {
          "format": 1, "general": { "firstRunDone": true }, "look": { "textSize": 0.8 }, "firstGame": "IRacing",
          "overlays": {
            "relative": { "on": true, "placed": true, "anchor": "BottomLeft", "x": 31, "y": 22, "textSize": 1.36 }, "standings": { "on": true, "placed": true, "textSize": 1.3 }, "fuel": { "on": true, "placed": true, "textSize": 1 },
            "rpm": { "on": true, "placed": true, "width": 700, "height": 20, "textSize": 1 }, "map": { "placed": true, "textSize": 1 }
          },
          "places": { "LeMansUltimate": { "map": { "on": true, "x": 9, "y": 8, "textSize": 2 }, "wind": { "on": true, "textSize": 0.6 }, "relative": { "on": true, "x": 5, "textSize": 1.36 } } },
          "layouts": [ { "name": "Night", "overlays": { "relative": { "on": true, "x": 77, "textSize": 1.1 } }, "places": { "LeMansUltimate": { "relative": { "x": 78, "textSize": 1.2 } } } } ]
        }
        """;

    private string File => Path.Combine(_folder, "settings.json");

    /// <summary>All sizes in a file with the names of their places, multiplied by that of all overlays as earlier versions did it.</summary>
    private static Dictionary<string, float> AsAnEarlierVersionReadsIt(string file)
    {
        var root = JsonNode.Parse(file)!.AsObject();
        var all = (float)root["look"]!["textSize"]!;
        var sizes = new Dictionary<string, float>();
        void Take(string place, JsonNode? overlays)
        {
            foreach (var (id, overlay) in overlays!.AsObject()) sizes[$"{place} {id}"] = all * (float)overlay!["textSize"]!;
        }

        Take("", root["overlays"]);
        foreach (var (game, places) in root["places"]!.AsObject()) Take(game, places);
        foreach (var layout in root["layouts"]!.AsArray())
        {
            Take((string)layout!["name"]!, layout["overlays"]);
            foreach (var (game, places) in layout["places"]!.AsObject()) Take($"{layout["name"]} {game}", places);
        }
        return sizes;
    }

    [Fact]
    public void After_the_update_every_overlay_is_as_large_as_before_and_stands_where_it_stood()
    {
        System.IO.File.WriteAllText(File, Before);
        var now = new SettingsStore(_folder).Current;
        var night = now.Layouts.Single();
        foreach (var (id, game, layout, was) in new (string, Sim, LayoutSettings?, float)[]
        {
            ("relative", Sim.IRacing, null, 1.36f), ("standings", Sim.IRacing, null, 1.3f), ("fuel", Sim.IRacing, null, 1), ("map", Sim.IRacing, null, 1), ("map", Sim.LeMansUltimate, null, 2), ("wind", Sim.LeMansUltimate, null, 0.6f),
            ("relative", Sim.LeMansUltimate, null, 1.36f), ("relative", Sim.IRacing, night, 1.1f), ("relative", Sim.LeMansUltimate, night, 1.2f),
        })
            foreach (var pixels in Screens)
                Assert.Equal(Math.Clamp((int)MathF.Round(pixels * 0.8f * was), 11, 120), OverlayStyle.SizeOf(pixels, now.Overlay(Specs.First(spec => spec.Id == id), layout, game).TextSize));

        var relative = now.Overlays["relative"];
        Assert.Equal((Anchor.BottomLeft, 31, 22, 1f), (relative.Anchor, relative.X, relative.Y, now.Look.TextSize));
        Assert.Equal((700, 20), (now.Overlays["rpm"].Width, now.Overlays["rpm"].Height));
        Assert.Equal((9, 8, 77, 78), (now.Places[Sim.LeMansUltimate]["map"].X, now.Places[Sim.LeMansUltimate]["map"].Y, night.Overlays["relative"].X, night.Places[Sim.LeMansUltimate]["relative"].X));
        // Only the number is another one, and it says how large he sees it beside where it starts.
        Assert.Equal((99, 95, 73), (relative.PercentOf(Specs[0]), now.Overlays["standings"].PercentOf(Specs[1]), now.Overlays["fuel"].PercentOf(Specs[2])));
    }

    /// <summary>
    /// One version kept every table from an earlier one as wide as it had been, although its columns had become narrower, and wrote "wide": 0 for that. The room stood between the columns: "it is very big right now,
    /// I definitely don't like it". Now a table is as wide as its columns need, whatever the file says.
    /// </summary>
    [Theory]
    [InlineData(Sim.IRacing, 1, "")]
    [InlineData(Sim.IRacing, 2, "")]
    [InlineData(Sim.LeMansUltimate, 2, "name best average gap level condition")]
    public void After_the_update_the_columns_of_a_table_stand_as_close_as_designed(Sim game, int format, string columns)
    {
        string[] tables = ["relative", "standings", "fuel", "info", "weather"];
        var overlays = new JsonObject();
        foreach (var id in tables)
            overlays[id] = new JsonObject { ["on"] = true, ["textSize"] = 1.25, ["wide"] = format == 2 ? 0 : 1, ["columns"] = new JsonArray([.. columns.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(column => new JsonObject { ["id"] = column })]) };
        System.IO.File.WriteAllText(File, new JsonObject { ["format"] = format, ["look"] = new JsonObject { ["textSize"] = format == 1 ? 0.8 : 1 }, ["overlays"] = overlays }.ToJsonString());
        var settings = new SettingsStore(_folder).Current;
        var context = SampleRace.Make(DemoScript.Busy with { Sim = game, Player = 45 });
        foreach (var id in tables)
        {
            var overlay = Take(id).Overlay;
            var style = new OverlayStyle(overlay.Spec, settings.Overlays[id], Look, context.Race.Info, CockpitStage.Fonts, 14.11f);
            var places = style.Columns.ToArray();
            Assert.All(places.Zip(places.Skip(1)), pair => Assert.Equal(style.Space, pair.Second.X - pair.First.X - pair.First.Width));
            Assert.Equal((1f, style.Space), (settings.Overlays[id].Wide, style.Between));
        }
    }

    /// <summary>
    /// The builds before 0.1.0 wrote the stretch of these tables down as a width of his as soon as he touched their size: 1.2552 for Info at 105 percent. Then the columns would stay as far apart as he complained about.
    /// One that he has pulled wide himself keeps its width, and from now on every width is his.
    /// </summary>
    [Fact]
    public void A_table_that_was_stretched_by_an_earlier_build_is_as_wide_as_its_columns_need()
    {
        System.IO.File.WriteAllText(File, """
            { "format": 2, "overlays": { "info": { "textSize": 1.155, "wide": 1.2552 }, "weather": { "textSize": 1.155, "wide": 1.0899 }, "fuel": { "textSize": 1, "wide": 2.5 }, "standings": { "textSize": 1, "wide": 0.9 }, "map": { "textSize": 1.6, "wide": 1.3 } },
              "places": { "LeMansUltimate": { "info": { "textSize": 1.155, "wide": 1.2552 } } }, "layouts": [ { "name": "Night", "overlays": { "relative": { "textSize": 1, "wide": 1.04 } } } ] }
            """);
        var store = new SettingsStore(_folder);
        var now = store.Current;
        Assert.Equal((1f, 1f, 2.5f, 0.9f, 1.3f, 1f, 1f),
            (now.Overlays["info"].Wide, now.Overlays["weather"].Wide, now.Overlays["fuel"].Wide, now.Overlays["standings"].Wide, now.Overlays["map"].Wide, now.Places[Sim.LeMansUltimate]["info"].Wide, now.Layouts[0].Overlays["relative"].Wide));
        store.Master.Overlays["weather"].Wide = 1.2f;
        store.Commit();
        store.Flush();
        Assert.Equal(1.2f, new SettingsStore(_folder).Current.Overlays["weather"].Wide);
    }

    /// <summary>He has fitted them into his scene in OBS, which has a look of its own. The phone had his. What he does with the overlays on his screen changes nothing on either.</summary>
    [Fact]
    public void The_overlays_for_viewers_and_on_the_phone_keep_their_size_too()
    {
        System.IO.File.WriteAllText(File, """
            {
              "format": 1, "look": { "textSize": 0.8 }, "overlays": { "info": { "on": true }, "weather": { "on": true, "wide": 1.4 } },
              "stream": { "page": { "on": true, "look": { "textSize": 1.5 }, "overlays": { "info": { "on": true, "textSize": 1.2 } } }, "phone": { "on": true, "overlays": { "info": { "on": true } } } }
            }
            """);
        var settings = new SettingsStore(_folder).Current;
        settings.MakeLarger(3);
        var (viewers, phone) = (settings.Stream.Page.Overlays["info"], settings.Stream.Phone.Overlays["info"]);
        Assert.Equal(1.8f, viewers.TextSize, 0.0001f);
        Assert.Equal(0.8f, phone.TextSize, 0.0001f);
        Assert.Equal(2.4f, settings.Overlays["info"].TextSize, 0.0001f);
        Assert.Equal(1, settings.Stream.Page.Look.TextSize);
        // Pulled with a version that had not translated everything yet.
        Assert.Equal((1f, 1.4f), (settings.Overlays["info"].Wide, settings.Overlays["weather"].Wide));
        Assert.Equal((WidthOf(new() { TextSize = 1.8f }), WidthOf(new() { TextSize = 0.8f })), (WidthOf(viewers), WidthOf(phone)));

        static int WidthOf(OverlaySettings one)
        {
            var overlay = new InfoOverlay();
            return overlay.Measure(Race.Value, new OverlayStyle(overlay.Spec, one, Look, Race.Value.Race.Info, CockpitStage.Fonts, 20)).Width;
        }
    }

    /// <summary>He goes back, or another Windows user of the same folder has not updated yet.</summary>
    [Fact]
    public void An_earlier_version_that_reads_the_file_afterwards_shows_the_same_and_nothing_grows_with_every_start()
    {
        System.IO.File.WriteAllText(File, Before);
        for (var start = 0; start < 3; start++)
        {
            var store = new SettingsStore(_folder);
            store.Master.Race.FuelLaps = 3 + start;
            store.Commit();
            store.Flush(last: true);
        }
        var (was, now) = (AsAnEarlierVersionReadsIt(Before), AsAnEarlierVersionReadsIt(System.IO.File.ReadAllText(File)));
        Assert.Equal(was.Keys.Order(), now.Keys.Order());
        Assert.All(was, size => Assert.Equal(size.Value, now[size.Key], 0.0001f));
        // And what that one writes, with its own number for all of them, comes back as it looked there.
        var older = JsonNode.Parse(System.IO.File.ReadAllText(File))!;
        older["look"]!["textSize"] = 1.5f;
        System.IO.File.WriteAllText(File, older.ToJsonString());
        Assert.Equal(1.36f * 0.8f * 1.5f, new SettingsStore(_folder).Current.Overlays["relative"].TextSize, 0.0001f);
    }

    /// <summary>
    /// He goes back for a day, or another Windows user of the same folder has not updated yet. That version leaves out what it does not know, and keeps the number of the format: his tables lost their empty
    /// place at one side, and with it the edge at which he had lined them up.
    /// </summary>
    [Fact]
    public void What_an_earlier_version_has_written_again_looks_here_as_it_looked_there()
    {
        System.IO.File.WriteAllText(File, Before);
        var store = new SettingsStore(_folder);
        var first = Shapes(store.Current);
        store.Master.Overlays["fuel"].Wide = 1.5f;
        store.Commit();
        store.Flush(last: true);
        Assert.Equal(1.5f, new SettingsStore(_folder).Current.Overlays["fuel"].Wide);

        var older = JsonNode.Parse(System.IO.File.ReadAllText(File))!;
        Forget(older);
        System.IO.File.WriteAllText(File, older.ToJsonString());
        Assert.Equal(first, Shapes(new SettingsStore(_folder).Current));

        static void Forget(JsonNode? node)
        {
            if (node is JsonArray list)
                foreach (var one in list) Forget(one);
            if (node is not JsonObject all) return;
            all.Remove("wide");
            all.Remove("high");
            foreach (var (_, one) in all) Forget(one);
        }

        static List<string> Shapes(AppSettings settings) => [.. from game in new[] { Sim.IRacing, Sim.LeMansUltimate } from layout in new[] { null, settings.Layouts[0] } from spec in Specs where settings.Overlays.ContainsKey(spec.Id)
            let one = settings.Overlay(spec, layout, game) select $"{game} {layout?.Name} {spec.Id}: {one.TextSize:F4}, {one.Wide} x {one.High}, {one.Width} x {one.Height}"];
    }

    [Fact]
    public void Whoever_starts_anew_has_every_overlay_at_100_percent()
    {
        var settings = new AppSettings();
        Assert.All(Specs, spec => Assert.True(settings.EditOverlay(spec).IsStart(spec), spec.Id));
        settings.Meet(Sim.IRacing);
        settings.Meet(Sim.LeMansUltimate);
        Assert.All(Specs, spec => Assert.Equal(100, settings.Overlay(spec, null, Sim.LeMansUltimate).PercentOf(spec)));
    }

    /// <summary>"All larger" is no number of its own: it goes into the size of every overlay, and each one keeps what it has beside the others.</summary>
    [Fact]
    public void All_overlays_together_get_larger_by_their_own_sizes_and_one_click_brings_the_start_sizes_back()
    {
        var app = new StandInApp();
        foreach (var overlay in app.Overlays) app.Settings.EditOverlay(overlay.Spec).Placed = true;
        app.Settings.General.FirstRunDone = true;
        app.Settings.Meet(Sim.IRacing);
        app.Settings.Meet(Sim.LeMansUltimate);
        app.Settings.Change(Specs[0], Sim.LeMansUltimate, now => now.TextSize *= 1.5f);
        app.Save();
        int Percent(int overlay, Sim game) => app.Settings.Overlay(Specs[overlay], null, game).PercentOf(Specs[overlay]);

        var stage = new Stage(app, [new LookPage(), new OverlaysPage()]).Open("Look").Wait();
        var name = stage.Find("Size of all overlays")!.Value;
        stage.Click(name.X + 5, name.Y + 5).Key(UiKey.Tab);
        // Every bar and its box are a stop of their own.
        for (var i = 0; i < 6 && Percent(0, Sim.IRacing) == 100; i++) stage.Key(UiKey.Tab).Key(UiKey.PageUp);
        Assert.Equal((110, 165, 110, 1f), (Percent(0, Sim.IRacing), Percent(0, Sim.LeMansUltimate), Percent(1, Sim.IRacing), app.Settings.Look.TextSize));
        Assert.True(stage.Shows("110 %"));
        stage.Click("Every overlay at 100 %");
        Assert.All(Specs, spec => Assert.True(app.Settings.Overlay(spec).IsStart(spec) && app.Settings.Overlay(spec, null, Sim.LeMansUltimate).IsStart(spec)));
        Assert.False(stage.Shows("Every overlay at 100 %"));
        stage.Click("Undo");
        Assert.Equal(165, Percent(0, Sim.LeMansUltimate));
    }

    // ---- the room that he gives them ----

    private static readonly Lazy<OverlayContext> Race = new(() => SampleRace.Make(DemoScript.Busy with { Player = 45 }));
    private static readonly LookSettings Look = new();

    public static TheoryData<string> Overlays() => [.. Specs.Select(spec => spec.Id)];

    private static (Overlay Overlay, OverlayContext Context) Take(string id) => (AllOverlays.Create().Single(overlay => overlay.Spec.Id == id), Race.Value);

    private static Sizing Of(Overlay overlay, OverlaySettings settings, float pixels = 15) => new(overlay, Race.Value, settings, Look, CockpitStage.Fonts, pixels);

    private static OverlaySettings Start(Overlay overlay) => new() { TextSize = overlay.Spec.HundredPercent };

    /// <summary>Narrow and wide, low and high, by every edge and by a corner: he gets what he has pulled to, and everything in it can be read to its end.</summary>
    [Theory]
    [MemberData(nameof(Overlays))]
    public void Every_overlay_fills_the_room_that_he_gives_it(string id)
    {
        var (overlay, context) = Take(id);
        foreach (var pixels in (float[])[14.11f, 23.42f])
            foreach (var (wide, high, held) in ((float, float, Edges)[])[(0.75f, 1, Edges.Right), (1.4f, 1, Edges.Left), (2.2f, 1, Edges.Right), (1, 0.8f, Edges.Top), (1, 1.3f, Edges.Bottom), (1, 2.5f, Edges.Bottom), (0.8f, 0.8f, Edges.Right | Edges.Bottom), (2.7f, 2.7f, Edges.Left | Edges.Top)])
            {
                var sizing = Of(overlay, Start(overlay), pixels);
                var (width, height) = ((int)(sizing.Now.Width * wide), (int)(sizing.Now.Height * high));
                var settings = sizing.To(width, height, held, out var got);
                var where = $"{id} at {pixels}, {sizing.Now} pulled to {(width, height)} by {held}: {got}, text {settings.TextSize * pixels:F1}, {settings.Wide:F3} x {settings.High:F3}";
                var style = CockpitStage.Dress(overlay, context.Race.Info, pixels, settings);
                Assert.True(got == overlay.Measure(context, style), where);
                Assert.True(style.Value.Size >= 11, where);
                if (!sizing.KeepsShape)
                {
                    Assert.True(Math.Abs(got.Width - Math.Max(width, sizing.Least.Width)) <= 1, where);
                    Assert.True(Math.Abs(got.Height - Math.Max(height, sizing.Least.Height)) <= 1, where);
                }
                var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
                var window = new Box(0, 0, list.Width, list.Height);
                foreach (var command in list.Commands.ToArray())
                    if (command.Kind == DrawKind.Text && !CockpitStage.InkOf(list, command).IsEmpty) Assert.True(window.Intersect(CockpitStage.InkOf(list, command)) == CockpitStage.InkOf(list, command), $"{where}: \"{list.TextOf(command)}\" leaves it");
                // What friends write in the chat is as long as it is.
                if (id != "chat") Assert.True(CockpitStage.CutOff(list) is [], $"{where}: {string.Join(", ", CockpitStage.CutOff(list))}");
            }
    }

    /// <summary>
    /// "Space at the edges", from the least to the most: the line over a gap was so thick that it covered the number, the triangle of a hot tyre lay on its temperature, "min" was cut off, and the sign of a
    /// driver whom he has marked ended in dots.
    /// </summary>
    [Fact]
    public void However_much_space_he_wants_around_things_no_sign_covers_a_number_and_no_word_is_cut()
    {
        var race = SampleRace.Make(DemoScript.Busy with { Player = 45 }).Race;
        race.Weather.Take([new RainPoint(race.Frame.SessionTime + 720, race.Frame.SessionTime + 2000, 0.8f, 0.3f, FromDriver: true)]);
        var context = new OverlayContext(race) { Example = true, MarkedCars = Enumerable.Range(0, race.Frame.CarCount).ToHashSet() };
        var seen = new HashSet<string>();
        foreach (var padding in (float[])[0.5f, 1.3f, 2])
            foreach (var pixels in (float[])[9, 14.11f, 23.42f, 40])
                foreach (var id in (string[])["relative", "standings", "fuel", "info", "weather", "sectors", "tyres", "strategy", "alerts", "delta"])
                {
                    var overlay = AllOverlays.Create().Single(one => one.Spec.Id == id);
                    var list = CockpitStage.Draw(context, overlay, CockpitStage.Dress(overlay, race.Info, pixels, Start(overlay), new LookSettings { Padding = padding }), new DisplayList());
                    Assert.True(CockpitStage.CutOff(list).Where(text => !text.StartsWith('·')).ToList() is [], $"{id}, {padding} at {pixels}: {string.Join(", ", CockpitStage.CutOff(list))}");
                    Assert.True(CockpitStage.Covered(list).Where(text => !text.StartsWith('·')).ToList() is [], $"{id}, {padding} at {pixels}: something lies on {string.Join(", ", CockpitStage.Covered(list))}");
                    seen.UnionWith(ViewsStage.Texts(list).Where(text => text is "min" or "!"));
                }
        Assert.Equal(2, seen.Count);
    }

    /// <summary>The map as a strip: at 300 % its cars and numbers had hardly grown, and more than half of the window was empty.</summary>
    [Fact]
    public void A_strip_of_cars_fills_the_height_of_its_window_too()
    {
        var (map, context) = Take("map");
        var settings = Start(map);
        settings.Options["shape"] = "strip";
        var start = Of(map, settings, 14.11f);
        foreach (var (wide, high, held) in ((float, float, Edges)[])[(1, 1, Edges.Right), (2, 2, Edges.Right | Edges.Bottom), (3, 3, Edges.Right | Edges.Bottom), (2, 1, Edges.Right), (0.6f, 1, Edges.Left), (1, 2, Edges.Bottom), (1, 3, Edges.Top)])
        {
            var list = CockpitStage.Draw(context, map, CockpitStage.Dress(map, context.Race.Info, 14.11f, start.To((int)(start.Now.Width * wide), (int)(start.Now.Height * high), held, out _)), new DisplayList());
            var inks = list.Commands.ToArray().Select(command => CockpitStage.InkOf(list, command)).ToList();
            var (above, below) = (inks.Min(ink => ink.Y), list.Height - inks.Max(ink => ink.Bottom));
            Assert.True(above >= 0 && below >= 0 && above + below < list.Height * 0.3f, $"{list.Width} x {list.Height}: {above} empty above and {below} below");
        }
    }

    /// <summary>What a table has at its edges in every width: no empty place, neither at the right nor at the left.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData("standings")]
    [InlineData("fuel")]
    [InlineData("info")]
    [InlineData("weather")]
    [InlineData("sectors")]
    [InlineData("tyres")]
    public void In_every_width_a_table_has_the_same_edges(string id)
    {
        var (overlay, context) = Take(id);
        foreach (var wide in (float[])[0.8f, 1, 1.07f, 1.5f, 3])
        {
            var sizing = Of(overlay, Start(overlay));
            var style = CockpitStage.Dress(overlay, context.Race.Info, 15, sizing.To((int)(sizing.Now.Width * wide), sizing.Now.Height, Edges.Right, out _));
            var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
            var inks = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Text).Select(command => CockpitStage.InkOf(list, command)).ToList();
            var (left, right) = (inks.Min(ink => ink.X), list.Width - inks.Max(ink => ink.Right));
            Assert.InRange(right, style.Unit, style.Value.Size);
            Assert.InRange(left, style.Unit, style.Value.Size);
        }
    }

    /// <summary>He pulls too far and goes back, today or tomorrow: the room alone says what a table looks like.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData("standings")]
    [InlineData("weather")]
    [InlineData("strategy")]
    [InlineData("now")]
    public void Whoever_pulls_a_table_back_finds_it_as_it_was(string id)
    {
        var (overlay, _) = Take(id);
        var start = Of(overlay, Start(overlay));
        var small = Of(overlay, start.To(start.Now.Width * 7 / 10, start.Now.Height, Edges.Right, out _));
        Assert.True(small.Now.Width < start.Now.Width);
        var back = small.To(start.Now.Width, start.Now.Height, Edges.Right, out var got);
        Assert.Equal((start.Now, OverlayStyle.SizeOf(15, overlay.Spec.HundredPercent)), (got, OverlayStyle.SizeOf(15, back.TextSize)));
        Assert.Equal((1f, 1f), (back.Wide, back.High));
    }

    /// <summary>
    /// He pulls a little, looks, and pulls again. Rows that are all equally high do not fill a room to its last pixel: the standings lost up to fourteen pixels of their height with every pull at their side,
    /// and after some of them they were flat. And he could not bring their lower edge in line with the overlay beside them.
    /// </summary>
    [Theory]
    [MemberData(nameof(Overlays))]
    public void However_often_he_pulls_he_gets_every_pixel_and_what_he_does_not_hold_stays(string id)
    {
        var (overlay, _) = Take(id);
        foreach (var pixels in (float[])[14.11f, 23.42f])
        {
            var settings = Start(overlay);
            var (first, keepsShape) = (Of(overlay, settings, pixels).Now, Of(overlay, settings, pixels).KeepsShape);
            if (keepsShape) return;
            var (width, height) = first;
            foreach (var (way, side, end) in ((int, Edges, Edges)[])[(1, Edges.Right, Edges.Bottom), (-1, Edges.Left, Edges.Top)])
                for (var pull = 0; pull < 12; pull++)
                {
                    settings = Of(overlay, settings, pixels).To(width += 7 * way, height, side, out var got);
                    Assert.Equal((width, height), got);
                    settings = Of(overlay, settings, pixels).To(width, height += 5 * way, end, out got);
                    Assert.Equal((width, height), got);
                }
            Assert.Equal((first, OverlayStyle.SizeOf(pixels, overlay.Spec.HundredPercent)), ((width, height), OverlayStyle.SizeOf(pixels, settings.TextSize)));
        }
    }

    /// <summary>In a table the text grows into the room that is there. A graph gets longer, a chat has more lines, and their text stays until there is really no room for it.</summary>
    [Fact]
    public void An_edge_gives_room_and_a_corner_makes_everything_larger()
    {
        foreach (var id in (string[])["chat", "inputs", "map", "engineer", "delta"])
        {
            var sizing = Of(Take(id).Overlay, Start(Take(id).Overlay));
            Assert.Equal(sizing.To(sizing.Now.Width * 2, sizing.Now.Height, Edges.Right, out _).TextSize, sizing.To(sizing.Now.Width, sizing.Now.Height * 2, Edges.Bottom, out _).TextSize);
            var larger = sizing.To(sizing.Now.Width * 2, sizing.Now.Height * 2, Edges.Right | Edges.Bottom, out var got);
            Assert.Equal(2, larger.TextSize / Specs.Single(spec => spec.Id == id).HundredPercent, 0.1f);
            Assert.Equal((sizing.Now.Width * 2, sizing.Now.Height * 2), got);
        }
        var (table, _) = Take("relative");
        var wide = Of(table, Start(table));
        var wider = Of(table, wide.To(wide.Now.Width * 2, wide.Now.Height, Edges.Right, out _));
        Assert.Equal((wide.Now.Width * 2, wide.Now.Height), wider.Now);
        Assert.Equal(2 * table.Spec.HundredPercent, wider.To(wider.Now.Width, wider.Now.Height * 2, Edges.Bottom, out _).TextSize, 0.15f);
    }

    [Theory]
    [MemberData(nameof(Overlays))]
    public void A_corner_keeps_the_shape(string id)
    {
        var (overlay, _) = Take(id);
        var sizing = Of(overlay, Start(overlay), 23.42f);
        var shape = (float)sizing.Now.Width / sizing.Now.Height;
        foreach (var times in (float[])[0.7f, 1.3f, 2, 3])
        {
            sizing.To((int)(sizing.Now.Width * times) + 9, (int)(sizing.Now.Height * times) - 5, Edges.Right | Edges.Bottom, out var got);
            Assert.InRange(got.Width / (float)got.Height / shape, 0.9f, 1.1f);
        }
    }

    /// <summary>He has made the rev lights as long as his wheel in an earlier version, or in Overlay Manager: in pixels.</summary>
    [Fact]
    public void Pixels_from_before_are_kept_until_he_changes_the_size_and_grow_from_there()
    {
        var (rpm, _) = Take("rpm");
        var settings = new OverlaySettings { TextSize = 0.8f, Width = 700, Height = 20 };
        var sizing = Of(rpm, settings);
        Assert.Equal((700, 20), sizing.Now);
        var larger = Of(rpm, sizing.Drawn(1.6f));
        Assert.Equal((1400, 40), larger.Now);
        var wider = Of(rpm, sizing.To(900, 20, Edges.Right, out _));
        Assert.Equal(((900, 20), 0.8f), (wider.Now, sizing.To(900, 20, Edges.Right, out _).TextSize));
    }

    [Fact]
    public void Names_get_the_room_first_and_numbers_and_plates_keep_their_shape()
    {
        var overlay = Take("standings").Overlay;
        var settings = new OverlaySettings { Columns = [new() { Id = "name" }] };
        var normal = CockpitStage.Dress(overlay, Race.Value.Race.Info, 15, settings).Columns.ToArray();
        settings.Wide = 1.2f;
        var wide = CockpitStage.Dress(overlay, Race.Value.Race.Info, 15, settings).Columns.ToArray();
        foreach (var (before, after) in normal.Zip(wide))
            Assert.True(before.Spec.Id == "name" ? after.Width > before.Width * 1.5f : after.Width == before.Width, $"{before.Spec.Id}: {before.Width} and then {after.Width}");
        settings.Wide = 3;
        wide = CockpitStage.Dress(overlay, Race.Value.Race.Info, 15, settings).Columns.ToArray();
        Assert.Equal(2 * normal.Single(column => column.Spec.Id == "name").Width, wide.Single(column => column.Spec.Id == "name").Width);
        // The rest stands evenly between the columns.
        var gaps = wide.Zip(wide.Skip(1)).Select(pair => pair.Second.X - pair.First.X - pair.First.Width).ToList();
        Assert.InRange(gaps.Max() - gaps.Min(), 0, 1);
    }

    /// <summary>"Each widget allow user to select the column spacing": some like air, he does not. In every table and every size nothing is cut off and nothing lies on something else, also with one pixel.</summary>
    [Theory]
    [InlineData("relative")]
    [InlineData("standings")]
    [InlineData("fuel")]
    [InlineData("info")]
    [InlineData("weather")]
    [InlineData("sectors")]
    public void He_chooses_how_far_the_columns_of_a_table_stand_apart(string id)
    {
        var (overlay, context) = Take(id);
        foreach (var pixels in (float[])[11, 14.11f, 23.42f, 40])
        {
            var start = Of(overlay, Start(overlay), pixels);
            var last = 0;
            foreach (var space in (int[])[1, 2, start.Between, start.Between + 9, 30])
            {
                var settings = start.Spaced(space);
                var style = CockpitStage.Dress(overlay, context.Race.Info, pixels, settings);
                var places = style.Columns.ToArray();
                var where = $"{id} at {pixels} with {space} pixels";
                Assert.All(places.Zip(places.Skip(1)), pair => Assert.True(pair.Second.X - pair.First.X - pair.First.Width == space, where));
                Assert.Equal((space, start.Now.Height, settings.TextSize), (Of(overlay, settings, pixels).Between, overlay.Measure(context, style).Height, Start(overlay).TextSize));
                var width = overlay.Measure(context, style).Width;
                Assert.True(space == start.Between ? width == start.Now.Width : last == 0 || width > last, $"{where}: {width} after {last}");
                last = width;
                var list = CockpitStage.Draw(context, overlay, style, new DisplayList());
                Assert.True(CockpitStage.CutOff(list) is [], $"{where}: {string.Join(", ", CockpitStage.CutOff(list))}");
                Assert.True(CockpitStage.Covered(list) is [], $"{where}: something lies on {string.Join(", ", CockpitStage.Covered(list))}");
            }
        }
    }

    /// <summary>He has pulled it wider and wants its columns closer again: the air goes, and long names keep the room they have got. When he pulls it afterwards, that comes on top.</summary>
    [Fact]
    public void Closer_columns_take_the_air_away_and_leave_the_names_their_room()
    {
        var overlay = Take("standings").Overlay;
        var start = new OverlaySettings { Columns = [new() { Id = "name" }] };
        var pulled = Of(overlay, start).To(Of(overlay, start).Now.Width * 3, 200, Edges.Right, out _);
        var before = CockpitStage.Dress(overlay, Race.Value.Race.Info, 15, pulled);
        Assert.True(before.Between > 3 * before.Space && before.LongerNames > 0);
        var close = Of(overlay, pulled).Spaced(3);
        var after = CockpitStage.Dress(overlay, Race.Value.Race.Info, 15, close);
        Assert.Equal((3, before.Value.Size), (after.Space, after.Value.Size));
        Assert.InRange(after.Between, 3, 4);
        Assert.InRange(NameOf(after), NameOf(before) - 2, NameOf(before) + 2);
        var again = Of(overlay, close).To(Of(overlay, close).Now.Width + 200, Of(overlay, close).Now.Height, Edges.Right, out var got);
        Assert.InRange(got.Width, Of(overlay, close).Now.Width + 199, Of(overlay, close).Now.Width + 201);
        Assert.True(Of(overlay, again).Between > 8);

        static int NameOf(OverlayStyle style) => style.Columns.ToArray().Single(static column => column.Spec.Id == "name").Width;
    }

    /// <summary>On its page, in pixels, for this widget alone and in all games. "Reset" brings back what was designed.</summary>
    [Fact]
    public void The_space_between_columns_is_a_setting_of_every_table_and_of_nothing_else()
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        app.Settings.Meet(Sim.IRacing);
        app.Settings.Meet(Sim.LeMansUltimate);
        var hands = new Hands([new OverlaysPage()], app);
        // Assert.Equal(["Fuel", "Info", "Relative", "Sectors", "Standings", "Weather"], hands.All().Where(static one => one.Id.EndsWith("/ Space between columns", StringComparison.Ordinal)).Select(static one => one.Id.Split(" / ")[1]).Order());  // 270101-164026 CLA
        Assert.Equal(["Compare", "Fuel", "Info", "Relative", "Standings", "Weather"], hands.All().Where(static one => one.Id.EndsWith("/ Space between columns", StringComparison.Ordinal)).Select(static one => one.Id.Split(" / ")[1]).Order());  // 270101-164026 CLA
        var usual = Value("Relative", "Space between columns");
        var wide = int.Parse(Value("Relative", "Width").Split(' ')[0], CultureInfo.InvariantCulture);
        hands.Set("Overlays / Relative / Space between columns", "1");
        Assert.Equal(("1 px", usual), (Value("Relative", "Space between columns"), Value("Standings", "Space between columns")));
        Assert.InRange(int.Parse(Value("Relative", "Width").Split(' ')[0], CultureInfo.InvariantCulture), wide / 2, wide - 20);
        var relative = Specs.Single(static spec => spec.Id == "relative");
        Assert.True(app.Settings.Overlay(relative).ColumnSpace < 0.4f && app.Settings.Overlay(relative, null, Sim.LeMansUltimate).ColumnSpace < 0.4f);
        new Stage(app, [new OverlaysPage()]).Open("Overlays").Wait().Click("Relative").Click("Reset");
        Assert.Equal(usual, Value("Relative", "Space between columns"));

        string Value(string overlay, string setting) => hands.All().Single(one => one.Id == $"Overlays / {overlay} / {setting}").Value;
    }

    /// <summary>The same as pulling it on the screen, in numbers. An AI does it this way when he asks for it.</summary>
    [Fact]
    public void The_page_gives_an_overlay_its_size_its_width_and_its_height_and_has_a_way_back()
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        var (weather, _) = Take("weather");
        app.Settings.EditOverlay(weather.Spec).On = true;
        var (hands, pixels) = (new Hands([new OverlaysPage()], app), app.Screens[0].ValuePixels(app.Settings.Look));
        var start = Now();
        Assert.Equal(("100 %", $"{start.Width} px", $"{start.Height} px"), (Value("Size"), Value("Width"), Value("Height")));

        // More width is air between the columns, more height with it makes everything larger.
        hands.Set("Overlays / Weather / Width", "500");
        Assert.Equal(((500, start.Height), "100 %"), (Now(), Value("Size")));
        hands.Set("Overlays / Weather / Height", $"{start.Height * 2}");
        Assert.Equal(500, Now().Width);
        Assert.Equal(start.Height * 2, Now().Height);
        Assert.InRange(int.Parse(Value("Size").Split(' ')[0], CultureInfo.InvariantCulture), 180, 210);
        // All of it smaller again, in the shape that he has given it.
        var shape = (float)Now().Width / Now().Height;
        hands.Set("Overlays / Weather / Size", "120");
        Assert.InRange((float)Now().Width / Now().Height / shape, 0.93f, 1.07f);

        var stage = new Stage(app, [new OverlaysPage()]).Open("Overlays").Wait().Click("Weather").Click("Back to the start size");
        Assert.True(app.Settings.Overlay(weather.Spec).IsStart(weather.Spec));
        Assert.Equal(start, Now());
        Assert.False(stage.Shows("Back to the start size"));

        string Value(string setting) => hands.All().Single(one => one.Id == $"Overlays / Weather / {setting}").Value;
        (int Width, int Height) Now() => new Sizing(weather, Race.Value, app.Settings.Overlay(weather.Spec), app.Settings.Look, CockpitStage.Fonts, pixels).Now;
    }

    /// <summary>"It is impossible to be precise": beside every bar stands the number in a box, one click chooses it, and what he types is what he gets.</summary>
    [Fact]
    public void He_types_the_exact_number_beside_the_bar()
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        app.Settings.EditOverlay(Take("weather").Overlay.Spec).On = true;
        var hands = new Hands([new OverlaysPage()], app);
        var stage = new Stage(app, [new OverlaysPage(), new EngineerPage()]).Open("Overlays").Wait().Click("Weather");
        var (least, most) = (Of("Width").Allowed.Split(' ')[0], Of("Width").Allowed.Split(' ')[2]);
        foreach (var (typed, now) in ((string, string)[])[("503", "503 px"), ("417 px", "417 px"), (" 1.000 ", $"{most} px"), ("421,4", "421 px"), ("wide", "421 px"), ("5", $"{least} px"), ("512", "512 px")])
        {
            stage.Click(Of("Width").Value).Type(typed).Key(UiKey.Enter);
            Assert.Equal((now, true), (Of("Width").Value, stage.Shows(now)));
        }
        // Escape forgets what he has typed, and whoever goes on to the next box has meant it.
        stage.Click("512 px").Type("600").Key(UiKey.Escape);
        Assert.Equal("512 px", Of("Width").Value);
        stage.Click("512 px").Type("601").Key(UiKey.Tab);
        Assert.Equal("601 px", Of("Width").Value);
        stage.Click(Of("Space between columns").Value).Type("3").Key(UiKey.Enter);
        Assert.Equal("3 px", Of("Space between columns").Value);
        // One digit more, without typing all of it again: the second click puts the cursor where he points.
        var box = stage.Find(Of("Size").Value)!.Value;
        stage.Click(box.X + 60, box.Y + (box.Height / 2)).Click(box.X + 60, box.Y + (box.Height / 2)).Key(UiKey.End).Key(UiKey.Backspace).Type("3").Key(UiKey.Enter);
        Assert.EndsWith("3 %", Of("Size").Value, StringComparison.Ordinal);

        app.Settings.Engineer.On = true;
        app.Settings.Engineer.SpeakPlace = SpeakPlace.AfterCorner;
        stage.Open("Engineer").Wait();
        stage.ScrollTo("Wait after the corner", 500, 400).Click($"{app.Settings.Engineer.SpeakDelay:F1} s").Type("0,7").Key(UiKey.Enter);
        Assert.Equal(0.7f, app.Settings.Engineer.SpeakDelay, 0.001f);

        PageSetting Of(string setting) => hands.All().Single(one => one.Id == $"Overlays / Weather / {setting}");
    }

    /// <summary>
    /// He clicks into a number, types nothing and goes on to a bar. The box wrote its old number back then, although the bar had just made another one of it: the overlay jumped to a size that he had never chosen.
    /// The same when he pulls the overlay on the screen while the box is open.
    /// </summary>
    [Fact]
    public void A_box_that_he_has_only_looked_into_writes_nothing()
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        var spec = Take("weather").Overlay.Spec;
        app.Settings.EditOverlay(spec).On = true;
        var hands = new Hands([new OverlaysPage()], app);
        var stage = new Stage(app, [new OverlaysPage()], height: 1400).Open("Overlays").Wait().Click("Weather");
        var width = Of("Width");
        stage.Click(width);
        var bar = stage.Find("Space between columns")!.Value;
        var box = stage.Find(Of("Space between columns"))!.Value;
        stage.Click(box.X - 100, box.Y + (box.Height / 2));
        Assert.Equal("100 %", Of("Size"));
        Assert.NotEqual(width, Of("Width"));
        Assert.True(bar.Y > 0);

        // Pulled on the screen meanwhile, and then he leaves the box.
        stage.Click(Of("Width"));
        app.Settings.EditOverlay(spec).Wide = 2;
        app.Save();
        var pulled = Of("Width");
        stage.Key(UiKey.Escape);
        Assert.Equal(pulled, Of("Width"));
        stage.Click(pulled);
        app.Settings.EditOverlay(spec).Wide = 1.5f;
        app.Save();
        pulled = Of("Width");
        stage.Click(20, 700);
        Assert.Equal(pulled, Of("Width"));

        string Of(string setting) => hands.All().Single(one => one.Id == $"Overlays / Weather / {setting}").Value;
    }

    /// <summary>The bar ends where the value is when that is beyond the usual end. As long as he holds the ball that end stays, or it runs away from his hand.</summary>
    [Fact]
    public void A_bar_stays_as_it_is_while_he_holds_its_ball()
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        var spec = Take("weather").Overlay.Spec;
        app.Settings.EditOverlay(spec).On = true;
        app.Settings.EditOverlay(spec).Wide = 3;
        var hands = new Hands([new OverlaysPage()], app);
        var stage = new Stage(app, [new OverlaysPage()], height: 1400).Open("Overlays").Wait().Click("Weather");
        var most = Of("Space between columns");
        Assert.InRange(most, 100, 200);
        // From its right end a tenth of the way back, in small steps as a hand does it.
        stage.Ui.Nodes = [];
        var bar = stage.Send(default).Ui.Nodes!.Single(static node => node is { Name: "Space between columns", Role: UiRole.Slider }).Box;
        var (left, right, y) = (bar.X, bar.Right - 20, bar.Y + (bar.Height / 2));
        stage.Move(right, y).Press();
        for (var x = right; x >= left + ((right - left) * 9 / 10); x -= 2) stage.Move(x, y);
        stage.Release();
        Assert.InRange(Of("Space between columns"), most * 0.82f, most * 0.95f);

        int Of(string setting) => int.Parse(hands.All().Single(one => one.Id == $"Overlays / Weather / {setting}").Value.Split(' ')[0], CultureInfo.InvariantCulture);
    }

    /// <summary>What he types is what he gets, also between two steps of the bar: half a dollar is no "never".</summary>
    [Theory]
    [InlineData("0.75", 0.75f, "0.75 s")]
    [InlineData("1,25", 1.25f, "1.25 s")]
    [InlineData("1.5", 1.5f, "1.5 s")]
    [InlineData("2", 2, "2.0 s")]
    [InlineData("1.234", 1.23f, "1.23 s")]
    public void A_number_between_two_steps_stays_as_he_has_typed_it(string typed, float now, string shown)
    {
        var page = new Numbers();
        var stage = new Stage(new StandInApp { Settings = { General = { FirstRunDone = true } } }, [page]).Open("Numbers");
        stage.Click("1.0 s").Type(typed).Key(UiKey.Enter);
        Assert.Equal((now, true), (page.Seconds, stage.Shows(shown)));
    }

    [Theory]
    [InlineData("0.5", 0.5f)]
    [InlineData("0,50", 0.5f)]
    [InlineData("$3", 3)]
    [InlineData("3$", 3)]
    [InlineData("2.5 $", 2.5f)]
    public void Half_a_dollar_is_half_a_dollar(string typed, float now)
    {
        var page = new Numbers();
        new Stage(new StandInApp { Settings = { General = { FirstRunDone = true } } }, [page]).Open("Numbers").Click("5 $").Type(typed).Key(UiKey.Enter);
        Assert.Equal(now, page.Dollars);
    }

    private sealed class Numbers : Page
    {
        public float Seconds = 1, Dollars = 5;
        public override string Title => "Numbers";
        public override int Icon => Shapes.Check;

        public override void Draw(Core.Ui.Ui ui, IAppModel app)
        {
            ui.Slider("Full bar at", ref Seconds, 0.25f, 5, 0.25f, "s");
            ui.Slider("Ask me after", ref Dollars, 0, 20, 1, "$");
        }
    }

    /// <summary>A monitor on which 100 % is hardly larger than what can be read: below that nothing would get smaller, so the page does not offer it.</summary>
    [Fact]
    public void The_smallest_size_on_the_page_is_the_smallest_that_can_be_read()
    {
        var app = new StandInApp();
        app.Settings.EditOverlay(Specs[0]).TextSize = 0.6f;
        var hands = new Hands([new OverlaysPage()], app);
        var size = hands.All().Single(one => one.Id == $"Overlays / {Specs[0].Title} / Size");
        var least = int.Parse(size.Value.Split(' ')[0], CultureInfo.InvariantCulture);
        Assert.InRange(least, 60, 75);
        Assert.Equal((11, 11), (OverlayStyle.SizeOf(app.Screens[0].ValuePixels(app.Settings.Look), least / 100f * Specs[0].HundredPercent), OverlayStyle.SizeOf(app.Screens[0].ValuePixels(app.Settings.Look), 0.6f)));
    }

    // ---- the mouse ----

    [Fact]
    public void Near_an_edge_he_pulls_near_a_corner_both_and_in_the_middle_he_moves_it()
    {
        var table = new Box(100, 200, 300, 120);
        foreach (var (x, y, held) in new[]
        {
            (250, 260, Edges.None), (103, 260, Edges.Left), (396, 260, Edges.Right), (250, 203, Edges.Top), (250, 316, Edges.Bottom), (103, 203, Edges.Left | Edges.Top), (112, 203, Edges.Left | Edges.Top),
            (397, 306, Edges.Right | Edges.Bottom), (390, 310, Edges.None), (99 + 300, 199 + 120, Edges.Right | Edges.Bottom),
        }) Assert.Equal((x, y, held), (x, y, Placement.EdgesAt(table, x, y, 8)));
        // The bar of the rev lights is thirteen pixels high: he can still move it.
        var bar = new Box(0, 0, 462, 13);
        Assert.Equal((Edges.Top, Edges.None, Edges.Bottom), (Placement.EdgesAt(bar, 200, 2, 8), Placement.EdgesAt(bar, 200, 6, 8), Placement.EdgesAt(bar, 200, 11, 8)));
    }

    [Fact]
    public void What_he_does_not_hold_stays_where_it_is_and_an_edge_snaps_to_that_of_another_overlay()
    {
        var (screen, table) = (new Box(0, 0, 1920, 1080), new Box(1000, 500, 300, 100));
        Assert.Equal((340, 100), Placement.Pull(table, Edges.Left, -40, 77, screen, []));
        Assert.Equal((300, 130), Placement.Pull(table, Edges.Bottom, 12, 30, screen, []));
        Assert.Equal(new Box(960, 500, 340, 100), Placement.Resized(table, Edges.Left, 340, 100, screen));
        Assert.Equal(new Box(960, 470, 340, 130), Placement.Resized(table, Edges.Left | Edges.Top, 340, 130, screen));
        Assert.Equal(new Box(1000, 500, 340, 130), Placement.Resized(table, Edges.Right | Edges.Bottom, 340, 130, screen));
        // A round one in the lower right corner gets wider when he pulls it higher.
        Assert.Equal(new Box(1780, 940, 140, 140), Placement.Resized(new Box(1820, 980, 100, 100), Edges.Top, 140, 140, screen));
        // As wide as the one above it, up to the one beside it, and no farther than the screen goes.
        Assert.Equal(350, Placement.Pull(table, Edges.Right, 44, 0, screen, [new Box(1000, 300, 350, 90)]).Width);
        Assert.Equal(346, Placement.Pull(table, Edges.Right, 52, 0, screen, [new Box(1350, 300, 90, 90)]).Width);
        Assert.Equal(920, Placement.Pull(table, Edges.Right, 5000, 0, screen, []).Width);
        Assert.Equal(908, Placement.Pull(table, Edges.Right, 610, 0, screen, []).Width);
    }

    [Theory]
    [InlineData(30, 10, 330, 110)]
    [InlineData(40, 30, 345, 115)]
    [InlineData(-150, 0, 165, 55)]
    [InlineData(5000, 5000, 920, 307)]
    [InlineData(0, 5000, 444, 148)]
    public void A_corner_goes_along_the_diagonal_and_not_beyond_the_screen(int dx, int dy, int width, int height) =>
        Assert.Equal((width, height), Placement.Pull(new Box(1000, 500, 300, 100), Edges.Right | Edges.Bottom, dx, dy, new Box(0, 0, 1920, 1080), [new Box(1332, 300, 90, 90)]));
}
