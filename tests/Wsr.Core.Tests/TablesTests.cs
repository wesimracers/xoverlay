using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>What holds for every table overlay.</summary>
public sealed class TablesTests
{
    private static readonly string[] Strange = ["Bartholomew Featherstonehaugh-Cholmondeley III", "山田 太郎", "Иванов Пример", "", "Z̶̢̛a̷̧͝l̵̡̕g̸̢͘o̶", "<b>bold</b> &amp; \u202Ereversed", "\ud83c half"];

    /// <summary>Like Verdana: the same digits as ours, but wide capitals and signs.</summary>
    private sealed class WideFonts : IFontSource
    {
        private readonly BuiltInFonts _ours = new();

        public IFontFace? Find(string family, int weight) => family == "Wide" ? new Face(_ours.Find(BuiltInFonts.Family, weight)!) : null;

        private sealed class Face(IFontFace ours) : IFontFace
        {
            private readonly HashSet<int> _wide = [.. "+~-BMWPOSLACRTGINEDFKU".Select(letter => ours.GlyphIndex(letter))];
            public string Family => "Wide";
            public int Weight => ours.Weight;
            public float UnitsPerEm => ours.UnitsPerEm;
            public float Ascent => ours.Ascent;
            public float Descent => ours.Descent;
            public float CapHeight => ours.CapHeight;
            public float XHeight => ours.XHeight;
            public int GlyphIndex(int codepoint) => ours.GlyphIndex(codepoint);
            public float Advance(int glyph) => ours.Advance(glyph) * (_wide.Contains(glyph) ? 1.45f : 1);
            public void Outline(int glyph, IOutlineSink sink) => ours.Outline(glyph, sink);
        }
    }

    private static OverlaySettings AllColumns(Overlay overlay) => new()
    {
        Columns = [.. overlay.Spec.Columns.Select(column => new ColumnSettings { Id = column.Id })], Options = overlay.Spec.Options.OfType<SwitchOption>().ToDictionary(option => option.Id, _ => "on"),
    };

    /// <summary>Real makers have wide letters: BMW was "B..." in the first pictures of a real race.</summary>
    private static readonly string[] Cars = ["BMW M4 GT3 EVO", "McLaren 720S", "Mercedes-AMG GT3", "WWW", "MMMMM"];
    private static readonly OverlayContext Wide = TablesStage.Play(TablesStage.Script, 130, change: info => info with { Drivers = [.. info.Drivers.Select((driver, i) => driver! with { Name = "O", CarName = Cars[i % Cars.Length], CarNumber = i % 2 == 0 ? "888" : "0008", Rating = 12345, Country = "WW" })] });

    [Theory]
    [InlineData("", 15)]
    [InlineData("", 19)]
    [InlineData("Wide", 26)]
    public void Every_maker_country_and_number_can_be_read_to_its_end(string font, int pixels)
    {
        var fonts = new FontSet([new BuiltInFonts(), new WideFonts()], BuiltInFonts.Family);
        foreach (var overlay in TablesStage.Tables)
        {
            var picture = TablesStage.Draw(overlay, Wide, AllColumns(overlay), new LookSettings { Font = font }, pixels, fonts);
            foreach (var text in picture.Texts) Assert.True(text.Font.Measure(text.Text) <= text.Box.Width + 1.01f, $"{overlay.Spec.Id}: \"{text.Text}\" is cut off.");
            NothingCovers(picture);
        }
    }

    [Theory]
    [InlineData(Sim.IRacing, "", 15)]
    [InlineData(Sim.IRacing, "Wide", 19)]
    [InlineData(Sim.IRacing, "", 11)]
    [InlineData(Sim.LeMansUltimate, "", 26)]
    [InlineData(Sim.LeMansUltimate, "Wide", 15)]
    [InlineData(Sim.RFactor2, "", 40)]
    public void No_number_is_cut_off_and_nothing_leaves_the_window(Sim sim, string font, int pixels)
    {
        var fonts = new FontSet([new BuiltInFonts(), new WideFonts()], BuiltInFonts.Family);
        foreach (var overlay in TablesStage.Tables)
        {
            var picture = TablesStage.Draw(overlay, TablesStage.Shared(sim), AllColumns(overlay), new LookSettings { Font = font }, pixels, fonts);
            var window = new Box(0, 0, picture.Width, picture.Height);
            var texts = picture.Texts;
            foreach (var text in texts)
            {
                Assert.True(text.Font.Measure(text.Text) <= text.Box.Width + 1.01f, $"{overlay.Spec.Id}: \"{text.Text}\" is cut off.");
                Assert.True(text.Box.Intersect(window) == text.Box, $"{overlay.Spec.Id}: \"{text.Text}\" leaves the window.");
            }
            NothingCovers(picture);
        }
    }

    private static void NothingCovers(TablePicture picture)
    {
        var texts = picture.Texts;
        foreach (var text in texts)
            foreach (var other in texts) Assert.False(text.Covers(other), $"\"{text.Text}\" and \"{other.Text}\" stand on each other.");
    }

    [Fact]
    public void Names_with_any_letters_and_cars_without_a_name_do_no_harm()
    {
        var context = TablesStage.Play(TablesStage.Script, 130, change: info => info with
        {
            Drivers = [.. info.Drivers.Select((driver, i) => driver! with { Name = Strange[i % Strange.Length], CarName = i % 3 == 0 ? "" : "Ørsted 911", CarNumber = i % 4 == 0 ? "" : "0" + i, ClassName = i < 6 ? "" : driver.ClassName, Licence = i % 5 == 0 ? "" : "A 9.99", Rating = i % 6 == 0 ? 99999 : -1 })],
        });
        foreach (var overlay in TablesStage.Tables)
        {
            var picture = TablesStage.Draw(overlay, context, AllColumns(overlay));
            Assert.Equal(picture.Width, picture.List.Width);
            using var surface = new Surface(picture.Width, picture.Height);
            Painter.PaintAll(surface, picture.List, picture.Fonts);
        }
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Whatever_columns_the_driver_takes_away_does_no_harm(Sim sim)
    {
        var race = TablesStage.Shared(sim).Race;
        foreach (var overlay in TablesStage.Tables)
            foreach (var kept in (string[])["", .. overlay.Spec.Columns.Select(column => column.Id)])
                foreach (var context in (OverlayContext[])[new(race), new(race) { Garage = true }, new(new RaceState(NoKnowledge.Instance)) { Example = true }])
                {
                    var settings = AllColumns(overlay);
                    foreach (var column in settings.Columns) column.On = column.Id == kept;
                    var picture = TablesStage.Draw(overlay, context, settings);
                    if (kept.Length > 0) Assert.All(picture.Texts, text => Assert.InRange(text.Box.Right, 0, picture.Width));
                    // What has no room any more stays away. A piece of it says something else, or nothing.
                    foreach (var text in picture.Texts) Assert.True(text.Font.Measure(text.Text) <= text.Box.Width + 1.01f, $"{overlay.Spec.Id} with only \"{kept}\": \"{text.Text}\" is cut off.");
                    NothingCovers(picture);
                }
    }

    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Drawing_a_table_takes_no_memory(Sim sim)
    {
        foreach (var overlay in TablesStage.Tables)
        {
            var picture = TablesStage.Draw(overlay, TablesStage.Shared(sim), AllColumns(overlay));
            var region = new DirtyRegion();
            var (one, other) = (new DisplayList(), new DisplayList());
            for (var i = 0; i < 3; i++) Compose(one);
            Compose(other);
            // .NET itself takes some memory now and then, while it compiles again what runs often. What a picture takes, it takes every time.
            var least = long.MaxValue;
            for (var round = 0; round < 10; round++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                Compose(one);
                region.Compare(other, one);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            Assert.True(least == 0, $"{overlay.Spec.Id} takes {least} bytes for one picture.");
            Assert.True(region.IsEmpty, $"{overlay.Spec.Id} paints although nothing has changed.");

            void Compose(DisplayList list)
            {
                list.Begin(picture.Width, picture.Height, picture.Style.Background);
                overlay.Compose(TablesStage.Shared(sim), picture.Style, list);
            }
        }
    }

    /// <summary>What is painted again costs the game its smoothness: in half a second on track only the numbers that have really moved.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Half_a_second_later_only_numbers_have_changed(Sim sim)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(TablesStage.Script with { Sim = sim });
        var (frame, context) = (new Frame(), new OverlayContext(race));
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        var pictures = TablesStage.Tables.Select(overlay => (overlay.Spec.Id, Picture: TablesStage.Draw(overlay, context))).ToArray();
        var painted = pictures.ToDictionary(known => known.Id, _ => 0.0);
        const int looks = 60;
        for (var look = 0; look < looks; look++)
        {
            simulator.RunUntil(simulator.Time + 0.5, 0.1, frame, now => race.Update(now, simulator.Info));
            foreach (var (id, picture) in pictures) painted[id] += (double)picture.Again().Area / picture.Width / picture.Height / looks;
        }
        // Share of the window that is painted per look, on average. LMU moves every gap five times a second, iRacing only at the line.
        Assert.InRange(painted["standings"], 0, sim == Sim.IRacing ? 0.05 : 0.16);
        Assert.InRange(painted["relative"], 0, 0.14);
        Assert.InRange(painted["sectors"], 0, 0.05);
        Assert.InRange(painted["fuel"], 0, 0.08);
        Assert.InRange(painted["info"], 0, 0.12);
        Assert.InRange(painted["weather"], 0, 0.01);
        Assert.InRange(painted["tyres"], 0, 0.25);
    }

    [Fact]
    public void With_nothing_known_nobody_sees_a_number()
    {
        var nothing = new OverlayContext(new RaceState(NoKnowledge.Instance));
        foreach (var overlay in TablesStage.Tables)
        {
            var settings = AllColumns(overlay);
            settings.Columns.RemoveAll(column => column.Id is "clock");
            settings.Columns.Add(new ColumnSettings { Id = "clock", On = false });
            var picture = TablesStage.Draw(overlay, nothing, settings);
            foreach (var text in picture.Texts) Assert.False(text.Text.Any(char.IsDigit) && text.Text is not ("S1" or "S2" or "S3"), $"{overlay.Spec.Id} says \"{text.Text}\".");
        }
    }

    /// <summary>In the last hour of a race of 24 hours the numbers are as large as in any other one.</summary>
    [Theory]
    [InlineData(Sim.IRacing, 11)]
    [InlineData(Sim.IRacing, 14)]
    [InlineData(Sim.IRacing, 19)]
    [InlineData(Sim.LeMansUltimate, 26)]
    public void A_race_round_the_clock_fits(Sim sim, int pixels)
    {
        var context = TablesStage.Alone(sim, show: frame => (frame.TimeRemaining, frame.Cars[0].Lap, frame.Cars[0].LapsCompleted) = ((23 * 3600) + 3599, 512, 511));
        var race = context.Race;
        TablesStage.Put(race.Finish, nameof(RaceFinish.LapsTotal), 815);
        TablesStage.Put(race.Finish, nameof(RaceFinish.LapsTotalOther), 816);
        TablesStage.Put(race.Finish, nameof(RaceFinish.LapsTotalSafe), 827);
        foreach (var plan in (ResourcePlan[])[race.Fuel, race.Energy])
            foreach (var (name, value) in new (string, object)[] { (nameof(ResourcePlan.Available), true), (nameof(ResourcePlan.LapsLeft), 38.8f), (nameof(ResourcePlan.Margin), 38.8f - 303.4f), (nameof(ResourcePlan.ToAdd), 118f), (nameof(ResourcePlan.PerLap), 13.44f), (nameof(ResourcePlan.LastLap), 13.51f), (nameof(ResourcePlan.LapsKnown), 5) })
                TablesStage.Put(plan, name, value);
        foreach (var (name, value) in new (string, object)[] { (nameof(IncidentBook.Points), 121), (nameof(IncidentBook.NextPenaltyAt), 125), (nameof(IncidentBook.TrackLimitPoints), 14.25f), (nameof(IncidentBook.TrackLimitAt), 15f), (nameof(IncidentBook.PenaltyChance), 0.9f), (nameof(IncidentBook.GoneAtLap), Reading.Estimated(527)) })
            TablesStage.Put(race.Incidents, name, value);
        var info = TablesStage.Draw(new InfoOverlay(), context, pixels: pixels);
        NothingCovers(info);
        Assert.Equal((info.Style.ValueBold, info.Style.Value), (info.Find("512").Font, info.Find("/815-816").Font));
        Assert.Equal(info.Style.ValueBold, info.Find("23:59:59").Font);
        var fuel = TablesStage.Draw(new FuelOverlay(), context, pixels: pixels);
        Assert.Equal((fuel.Style.Hero, fuel.Style.Key, fuel.Style.Key), (fuel.Texts.First(text => text.Text == "38.8").Font, fuel.Texts.First(text => text.Text == "303.4").Font, fuel.Texts.First(text => text.Text == "118").Font));
        Assert.Equal("STOP BY L550", fuel.Lines[^1]);
        Assert.True(fuel.Find("TO GO +12") is var heading && heading.Font.Measure(heading.Text) <= heading.Box.Width);
        NothingCovers(fuel);
    }

    /// <summary>Columns and options that people know from Overlay Manager, by the names their settings are carried over with.</summary>
    [Theory]
    [InlineData("relative", "pos number car rating interval flag gained best average last incidents penalty tyre since-stop report gap")]
    [InlineData("standings", "pos number car rating gap interval best average last incidents penalty tyre since-stop pit-time")]
    [InlineData("info", "laps time game-clock clock incidents")]
    [InlineData("weather", "rubber air track wet condition rain")]
    [InlineData("fuel", "last average left used add")]
    public void Columns_of_the_old_app_are_all_there(string id, string columns)
    {
        var spec = TablesStage.Tables.Single(overlay => overlay.Spec.Id == id).Spec;
        foreach (var column in columns.Split(' ')) Assert.Contains(spec.Columns, known => known.Id == column);
        if (id is "relative" or "standings") Assert.All(["ahead", "behind", "average-laps"], option => Assert.Contains(spec.Options, known => known.Id == option));
    }

    [Theory]
    [InlineData(Sim.IRacing, "resource")]
    [InlineData(Sim.LeMansUltimate, "rating flag")]
    [InlineData(Sim.RFactor2, "rating flag resource incidents")]
    public void What_a_game_does_not_tell_takes_no_room(Sim sim, string missing)
    {
        foreach (var overlay in TablesStage.Tables)
            foreach (var column in TablesStage.Draw(overlay, TablesStage.Shared(sim), AllColumns(overlay)).Style.Columns)
                Assert.DoesNotContain(column.Spec.Id, missing.Split(' '));
    }

    [Fact]
    public void Colours_for_eyes_that_mix_up_red_and_green_change_no_word_and_no_place()
    {
        foreach (var overlay in TablesStage.Tables)
        {
            var normal = TablesStage.Draw(overlay, TablesStage.Shared());
            var other = TablesStage.Draw(overlay, TablesStage.Shared(), look: new LookSettings { Colors = ColorSet.ColorBlind });
            Assert.Equal(normal.Texts.Select(text => (text.Text, text.Box)), other.Texts.Select(text => (text.Text, text.Box)));
        }
    }
}
