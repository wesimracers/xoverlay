using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

/// <summary>"Combine RPM and delta on the same input, call it dashboard", and "make weather, info, fuel part of a header or footer of standings or relative".</summary>
[Collection(nameof(Undisturbed))]
public sealed class GuestOverlayTests
{
    private static readonly Lazy<OverlayContext> Race = new(() => SampleRace.Make());

    private static OverlayStyle Dress(Overlay overlay, OverlaySettings settings, Func<OverlaySpec, OverlaySettings>? others = null) =>
        new(overlay.Spec, settings, new LookSettings(), Race.Value.Race.Info, CockpitStage.Fonts, 15, others);

    private static DisplayList Draw(Overlay overlay, OverlayStyle style) => CockpitStage.Draw(Race.Value, overlay, style, new DisplayList());

    // ---- Dashboard ----

    [Theory]
    [InlineData("above", "below")]
    [InlineData("below", "above")]
    [InlineData("above", "above")]
    [InlineData("off", "below")]
    [InlineData("above", "off")]
    [InlineData("off", "off")]
    public void The_dashboard_has_all_three_where_he_wants_them(string rpm, string delta)
    {
        var overlay = new DashboardOverlay();
        foreach (var (width, height) in ((int, int)[])[(0, 0), (850, 150), (1200, 90), (300, 200)])
        {
            var settings = new OverlaySettings { Width = width, Height = height, Options = { ["rpm"] = rpm, ["delta"] = delta } };
            var style = Dress(overlay, settings);
            var list = Draw(overlay, style);
            Assert.Equal(style.Size, (list.Width, list.Height));
            Assert.Equal([.. new[] { "inputs" }.Append(rpm == "off" ? "" : "rpm").Append(delta == "off" ? "" : "delta").Where(static id => id.Length > 0)], overlay.Holds(settings));
            var whole = new Box(0, 0, list.Width, list.Height);
            var graph = Lowest(list, DrawKind.Trace);
            foreach (ref readonly var command in list.Commands) Assert.Equal(command.Clip, command.Clip.Intersect(whole));
            // The number of the delta, and the first block of the lights.
            var number = Find(list, "+", "-", "0");
            Assert.Equal(delta == "off", number.IsEmpty);
            if (delta != "off") Assert.True(delta == "above" ? number.Bottom <= graph.Y : number.Y >= graph.Bottom, $"{number} {graph}");
            var blocks = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Box.Width < list.Width / 20 && command.Box.Width > list.Width / 40 && command.Box.Height < list.Height / 6).Select(static command => command.Box).ToList();
            Assert.Equal(rpm == "off" ? 0 : 24, blocks.Count(block => rpm == "above" ? block.Bottom <= graph.Y : block.Y >= graph.Bottom));
        }

        static Box Lowest(DisplayList list, DrawKind kind)
        {
            var all = default(Box);
            foreach (ref readonly var command in list.Commands) if (command.Kind == kind) all = all.IsEmpty ? command.Box : all.Union(command.Box);
            return all;
        }

        static Box Find(DisplayList list, params string[] begins)
        {
            foreach (ref readonly var command in list.Commands)
                if (command.Kind == DrawKind.Text && list.TextOf(command).Contains('.') && begins.Any(list.TextOf(command).ToString().StartsWith)) return command.Box;
            return default;
        }
    }

    /// <summary>"Thickness of the RPM and delta matters, I prefer very small ones, others may prefer thick": each of them for itself, and the pedals get what is left.</summary>
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(3, 2, true)]
    [InlineData(2, 3, false)]
    [InlineData(30, 40, true)]
    [InlineData(60, 60, false)]
    public void The_bars_of_the_dashboard_are_as_thick_as_he_wants_them(int rpm, int delta, bool number)
    {
        const int height = 150;
        var overlay = new DashboardOverlay();
        var usual = Draw(overlay, Dress(overlay, new OverlaySettings { Width = 850, Height = height }));
        var list = Draw(overlay, Dress(overlay, new OverlaySettings { Width = 850, Height = height, Options = { ["rpm-bar"] = $"{rpm}", ["delta-bar"] = $"{delta}" } },
            spec => new OverlaySettings { Options = { ["number"] = spec.Id == "delta" && !number ? "off" : "on" } }));
        var most = height * 3 / 10;
        var (lights, graph) = (Blocks(list), Graph(list));
        Assert.Equal(24, lights.Length);
        // A thick one keeps a line of air, a thin one is as thick as he has said.
        Assert.InRange(lights[0].Height, Math.Min(rpm, most) * 5 / 7, Math.Min(rpm, most));
        Assert.True(lights[0].Bottom <= graph.Y);
        var sides = list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Box.Y >= graph.Bottom && command.Box.Width > list.Width / 4).Select(static command => command.Box).ToArray();
        Assert.Equal(2, sides.Length);
        Assert.All(sides, side => Assert.Equal(Math.Min(delta, most), side.Height));
        Assert.Equal(number, CockpitStage.TextsOf(list).Contains('.'));
        if (rpm < 5 && delta < 5) Assert.True(graph.Height > Graph(usual).Height, $"{graph} {Graph(usual)}");
        Assert.True(sides[0].Bottom < height);

        static Box Graph(DisplayList list) => list.Commands.ToArray().Where(static command => command.Kind == DrawKind.Trace).Select(static command => command.Box).Aggregate(static (all, box) => all.Union(box));
    }

    private static Box[] Blocks(DisplayList list) =>
        [.. list.Commands.ToArray().Where(command => command.Kind == DrawKind.Fill && command.Box.Width < list.Width / 20 && command.Box.Width > list.Width / 40 && command.Box.Height < list.Height * 0.35f && command.Box.Y < list.Height / 3).Select(static command => command.Box)
            // The plate of the gear is as wide as one of them.
            .GroupBy(static box => box.Y).MinBy(static row => row.Key) ?? Enumerable.Empty<Box>()];

    /// <summary>In their own windows too. The window stays large enough to be taken with the mouse, and only the bar is seen of it.</summary>
    [Fact]
    public void A_thin_bar_stands_in_the_middle_of_its_window()
    {
        var overlay = new RpmOverlay();
        var list = Draw(overlay, Dress(overlay, new OverlaySettings { Options = { ["bar"] = "2" } }));
        Assert.True(list.Height >= 8);
        var lights = list.Commands.ToArray().Where(static command => command.Kind == DrawKind.Fill).Select(static command => command.Box).ToArray();
        Assert.Equal(25, lights.Length);
        Assert.All(lights[1..], light => Assert.Equal(((list.Height - 2) / 2, 2), (light.Y, light.Height)));
        Assert.Equal(4, lights[0].Height);
        // As it comes nothing is different from before.
        list = Draw(overlay, Dress(overlay, new OverlaySettings()));
        Assert.Equal(new Box(0, 0, list.Width, list.Height), list.Commands[0].Box);

        var delta = new DeltaOverlay();
        list = Draw(delta, Dress(delta, new OverlaySettings { Options = { ["bar"] = "3", ["number"] = "off" } }));
        Assert.All(list.Commands.ToArray()[1..], command => Assert.Equal((DrawKind.Fill, 3), (command.Kind, command.Box.Height)));
        Assert.Equal(5, list.Commands[0].Box.Height);
        list = Draw(delta, Dress(delta, new OverlaySettings { Options = { ["bar"] = "3" } }));
        Assert.Contains(".", CockpitStage.TextsOf(list), StringComparison.Ordinal);
        Assert.Equal(list.Height, list.Commands[0].Box.Height);
    }

    /// <summary>What he has chosen for Inputs, RPM and Delta counts here too.</summary>
    [Fact]
    public void The_dashboard_shows_them_as_he_has_set_them()
    {
        var overlay = new DashboardOverlay();
        var with = Draw(overlay, Dress(overlay, new OverlaySettings()));
        var without = Draw(overlay, Dress(overlay, new OverlaySettings(), spec => spec.Id == "inputs" ? new OverlaySettings { TextSize = 3, Wide = 2, Options = { ["gear"] = "off", ["speed"] = "off", ["wheel"] = "off", ["lines"] = "brake" } }
            : new OverlaySettings { Options = { ["lap"] = "on", ["last-race"] = "on" } }));
        Assert.Contains("km/h", CockpitStage.TextsOf(with), StringComparison.Ordinal);
        Assert.Equal((with.Width, with.Height), (without.Width, without.Height));
        Assert.True(Widest(without) > Widest(with));
        // The two lines of text below the bar of Delta have no room in it.
        Assert.DoesNotContain("LAP", CockpitStage.TextsOf(without), StringComparison.Ordinal);

        static int Widest(DisplayList list) => list.Commands.ToArray().Where(static command => command.Kind == DrawKind.Trace).Max(static command => command.Box.Right);
    }

    /// <summary>Sixty pictures a second: the ground of the graph is kept, and what moves is painted as if all of it were new.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Painting_only_what_moves_gives_the_same_picture(bool isClear)
    {
        var overlay = new DashboardOverlay();
        var (race, frame, simulator) = (new Core.Race.RaceState(Core.Knowledge.NoKnowledge.Instance), new Frame(), new RaceSimulator(DemoScript.Busy));
        var context = new OverlayContext(race);
        simulator.RunUntil(60, 0.05, frame, now => race.Update(now, simulator.Info));
        var style = new OverlayStyle(overlay.Spec, new OverlaySettings { Width = 850, Height = 140, SeeThrough = isClear ? true : null }, new LookSettings(), simulator.Info, CockpitStage.Fonts, 15);
        overlay.Measure(context, style);
        var (now, before, dirty, moved) = (new DisplayList(), new DisplayList(), new DirtyRegion(), 0);
        using var backdrop = new Backdrop();
        using var surface = new Surface(850, 140);
        using var fresh = new Surface(850, 140);
        for (var i = 0; i < 400; i++)
        {
            simulator.Step(1 / 60.0, frame);
            race.Update(frame, simulator.Info);
            (now, before) = (before, now);
            now.Begin(850, 140, style.Background);
            overlay.Compose(context, style, now);
            Assert.True(now.Still > 0);
            dirty.Compare(before, now);
            if (i > 0 && now.StandsOnSame(before))
            {
                Painter.PaintMoving(surface, before, now, CockpitStage.Fonts, backdrop);
                moved++;
            }
            else Painter.Paint(surface, now, CockpitStage.Fonts, i == 0 ? [surface.Bounds] : dirty.Boxes, backdrop);
            if (i % 10 != 0) continue;
            Painter.PaintAll(fresh, now, CockpitStage.Fonts);
            for (var y = 0; y < 140; y++) Assert.True(surface.Row(y).SequenceEqual(fresh.Row(y)), $"picture {i}, row {y}");
        }
        Assert.True(moved > 350, $"{moved}");
    }

    // ---- header and footer of the tables ----

    public static TheoryData<string, string, string, string> Tables() => new()
    {
        { "relative", "above", "off", "off" }, { "relative", "below", "above", "below" }, { "relative", "above", "above", "above" },
        { "standings", "off", "off", "below" }, { "standings", "above", "below", "off" }, { "standings", "below", "below", "below" },
    };

    [Theory]
    [MemberData(nameof(Tables))]
    public void A_table_takes_them_in_and_its_rows_stay_as_they_are(string id, string weather, string info, string fuel)
    {
        var overlay = AllOverlays.Create().First(overlay => overlay.Spec.Id == id);
        var plain = Draw(overlay, Dress(overlay, new OverlaySettings { TextSize = 1.1f }));
        foreach (var (wide, high) in ((float, float)[])[(1, 1), (1.5f, 1), (1, 1.3f), (2.2f, 1.7f)])
        {
            var alone = Draw(overlay, Dress(overlay, new OverlaySettings { TextSize = 1.1f, Wide = wide, High = high }));
            foreach (var several in (string[])["beside", "stacked"])
            {
                var settings = new OverlaySettings { TextSize = 1.1f, Wide = wide, High = high, Options = { ["weather"] = weather, ["info"] = info, ["fuel"] = fuel, ["strips"] = several } };
                var style = Dress(overlay, settings);
                var list = Draw(overlay, style);
                // Where header or footer need more room the rows spread over it, and long names get more letters: as if he had pulled the table so wide.
                var spread = style.Rows is null ? alone : Draw(overlay, Dress(overlay, new OverlaySettings { TextSize = 1.1f, Wide = style.Rows.Wide, High = high }));
                Assert.InRange(spread.Width, list.Width - 1, list.Width);
                var (texts, own) = (CockpitStage.TextsOf(list), CockpitStage.TextsOf(spread));
                Assert.Contains(own, texts, StringComparison.Ordinal);
                var at = texts.IndexOf(own, StringComparison.Ordinal);
                foreach (var (part, place, word) in ((string, string, string)[])[("weather", weather, "TRACK"), ("info", info, "LAPS |"), ("fuel", fuel, "LAPS LEFT")])
                {
                    Assert.Equal(place != "off", overlay.Holds(settings).Contains(part));
                    Assert.Equal(place == "above", texts[..at].Contains(word, StringComparison.Ordinal));
                    Assert.Equal(place == "below", texts[(at + own.Length)..].Contains(word, StringComparison.Ordinal));
                }
                Assert.True(list.Height > alone.Height && list.Width >= alone.Width);
                // Together those of one side are as wide as the table.
                var places = new Dictionary<string, string> { ["weather"] = weather, ["info"] = info, ["fuel"] = fuel };
                foreach (var side in style.Guests.GroupBy(guest => places[guest.Key]))
                    if (several == "beside") Assert.Equal(list.Width, side.Sum(static guest => guest.Value.Width) + ((side.Count() - 1) * style.Hair));
                    else Assert.All(side, guest => Assert.Equal(list.Width, guest.Value.Width));
                // Nothing is cut off, and nothing is left over.
                var lowest = 0;
                foreach (ref readonly var command in list.Commands) lowest = Math.Max(lowest, command.Box.Bottom);
                Assert.InRange(lowest, list.Height - (list.Height - (alone.Height > plain.Height ? plain.Height : alone.Height)), list.Height);
            }
        }
    }

    /// <summary>"In my previous setup I kept under relative both FUEL and INFO", and "the INFO is showing too small to me": each has letters of its own.</summary>
    [Fact]
    public void Two_on_one_side_stand_beside_each_other_and_each_has_letters_of_its_own()
    {
        var overlay = new RelativeOverlay();
        var alone = Draw(overlay, Dress(overlay, new OverlaySettings()));
        var one = Draw(overlay, Dress(overlay, new OverlaySettings { Options = { ["fuel"] = "below" } }));
        var both = Draw(overlay, Dress(overlay, new OverlaySettings { Options = { ["fuel"] = "below", ["info"] = "below" } }));
        var stacked = Draw(overlay, Dress(overlay, new OverlaySettings { Options = { ["fuel"] = "below", ["info"] = "below", ["strips"] = "stacked" } }));
        Assert.True(alone.Height < one.Height && one.Height == both.Height && both.Height < stacked.Height, $"{alone.Height} {one.Height} {both.Height} {stacked.Height}");
        var (fuel, info) = (Heading(both, "LAPS LEFT"), Heading(both, "LAPS"));
        Assert.True(info.Box.X > fuel.Box.Right && info.Box.Y == fuel.Box.Y, $"{fuel.Box} {info.Box}");

        var large = Draw(overlay, Dress(overlay, new OverlaySettings { Options = { ["fuel"] = "below", ["info"] = "below", ["info-size"] = "160" } }));
        Assert.True(Heading(large, "LAPS").Font.Size > info.Font.Size * 1.4f);
        Assert.Equal(fuel.Font.Size, Heading(large, "LAPS LEFT").Font.Size);
        Assert.Empty(CockpitStage.CutOff(large));

        static (Box Box, SizedFont Font) Heading(DisplayList list, string text)
        {
            foreach (ref readonly var command in list.Commands)
                if (command.Kind == DrawKind.Text && command.Box.Y > list.Height / 2 && list.TextOf(command).SequenceEqual(text)) return (command.Box, CockpitStage.Fonts.ById(command.Resource));
            throw new InvalidOperationException(text);
        }
    }

    [Fact]
    public void In_a_table_they_have_the_columns_that_he_has_chosen_for_them()
    {
        var overlay = new RelativeOverlay();
        var settings = new OverlaySettings { Options = { ["info"] = "above" } };
        var texts = CockpitStage.TextsOf(Draw(overlay, Dress(overlay, settings, static _ => new OverlaySettings { TextSize = 4, Columns = [new ColumnSettings { Id = "clock", On = false }, new ColumnSettings { Id = "incidents", On = true, Header = "PTS" }] })));
        Assert.StartsWith("LAPS | LEFT | SIM | PTS |", texts, StringComparison.Ordinal);
    }

    [Fact]
    public void Rivals_do_not_see_the_fuel_in_the_table()
    {
        var race = new OverlayContext(Race.Value.Race) { ForViewers = true, HidesPlans = true };
        var overlay = new StandingsOverlay();
        var (plain, style) = (Dress(overlay, new OverlaySettings()), Dress(overlay, new OverlaySettings { Options = { ["fuel"] = "below", ["info"] = "above" } }));
        Assert.True(overlay.Measure(race, style).Height > overlay.Measure(race, plain).Height);
        var texts = CockpitStage.TextsOf(CockpitStage.Draw(race, overlay, style, new DisplayList()));
        Assert.StartsWith("LAPS |", texts, StringComparison.Ordinal);
        Assert.DoesNotContain("LAPS LEFT", texts, StringComparison.Ordinal);
    }

    /// <summary>He reports a row that looks wrong with a click on it: with something above the table it is still the same row.</summary>
    [Fact]
    public void A_click_still_finds_its_row()
    {
        var overlay = new RelativeOverlay();
        List<ColumnSettings> report = [new ColumnSettings { Id = "report", On = true }];
        var (plain, style) = (Dress(overlay, new OverlaySettings { Columns = report }), Dress(overlay, new OverlaySettings { Columns = report, Options = { ["weather"] = "above", ["fuel"] = "above", ["info"] = "below" } }));
        var (height, more) = (overlay.Measure(Race.Value, plain).Height, overlay.Measure(Race.Value, style).Height);
        var above = Math.Max(style.Guests["weather"].Height, style.Guests["fuel"].Height) + style.Hair;
        var (x, wide) = (XOf(plain), XOf(style.Rows ?? style));
        static int XOf(OverlayStyle dressed) => dressed.Columns.ToArray().First(static column => column.Spec.Id == "report").X + 2;
        var found = 0;
        for (var y = 0; y < height; y++)
        {
            Assert.Equal(overlay.Click(Race.Value, plain, x, y), overlay.Click(Race.Value, style, wide, y + above));
            if (overlay.Click(Race.Value, plain, x, y).Kind != CommandKind.None) found++;
        }
        Assert.True(found > height / 2);
        for (var y = 0; y < above; y++) Assert.Equal(default, overlay.Click(Race.Value, style, wide, y));
        for (var y = above + height; y < more; y++) Assert.Equal(default, overlay.Click(Race.Value, style, wide, y));
    }

    [Theory]
    [InlineData("dashboard")]
    [InlineData("relative")]
    [InlineData("standings")]
    public void Drawing_them_costs_no_memory(string id)
    {
        var overlay = AllOverlays.Create().First(overlay => overlay.Spec.Id == id);
        var style = Dress(overlay, new OverlaySettings { Options = { ["weather"] = "above", ["info"] = "above", ["fuel"] = "below" } });
        var list = CockpitStage.Draw(Race.Value, overlay, style, new DisplayList());
        var (width, height) = (list.Width, list.Height);
        Assert.Equal(0, Garbage.OnceTranslated(() =>
        {
            list.Begin(width, height, style.Background);
            overlay.Compose(Race.Value, style, list);
        }));
    }

    // ---- the page ----

    /// <summary>What an overlay takes in is not needed once more beside it. One click brings all of it back.</summary>
    [Fact]
    public void What_is_in_another_one_goes_from_its_own_place()
    {
        var app = new StandInApp();
        app.Settings.General.FirstRunDone = true;
        var specs = AllOverlays.Create().ToDictionary(static overlay => overlay.Spec.Id, static overlay => overlay.Spec);
        foreach (var id in (string[])["rpm", "inputs", "relative", "weather", "info"]) app.Settings.EditOverlay(specs[id]).On = true;
        app.Save();
        var stage = new Stage(app, [new OverlaysPage()], height: 1400).Open("Overlays").Wait();
        stage.Click("Dashboard").ClickIcon("Dashboard on");
        Assert.Equal((true, false, false), (On("dashboard"), On("rpm"), On("inputs")));
        Assert.True(stage.Shows("RPM, Inputs: now in Dashboard, so no more beside it"), stage.Read());
        stage.Click("Undo");
        Assert.Equal((false, true, true), (On("dashboard"), On("rpm"), On("inputs")));

        app.Settings.EditOverlay(specs["relative"]).Options["weather"] = "above";
        app.Settings.EditOverlay(specs["weather"]).On = false;
        app.Save();
        // He has switched the single one on again himself: that is his choice, and another change does not take it away.
        app.Settings.EditOverlay(specs["weather"]).On = true;
        app.Save();
        stage.Click("Relative").ScrollTo("Refresh", 700, 1000).ClickIcon("See-through");
        Assert.True(On("weather") && On("info"));
        stage.Click("Open");
        Assert.True(stage.Shows("What does the track do, and is it time for other tyres?"));

        bool On(string id) => app.Settings.Overlay(specs[id]).On;
    }
}
