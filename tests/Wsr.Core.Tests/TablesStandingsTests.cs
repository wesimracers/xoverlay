using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

public sealed class TablesStandingsTests
{
    private static readonly DemoClass
        Lmp3 = new("LMP3", "Demo LMP3", "demolmp3", 4, 0xAE6BFF, 82, 15.0f, 0.0011f, 450, 19, 2.6f, 80), Gt4 = new("GT4", "Demo GT4", "demogt4", 5, 0x53FF77, 70, 12.4f, 0.0003f, 300, 15.5f, 2.4f, 90),
        Tcr = new("TCR", "Demo TCR", "demotcr", 6, 0xFF9B45, 66, 12.0f, 0.0002f, 260, 15f, 2.0f, 80);

    /// <summary>The place numbers of the player's class from top to bottom, "..." where the dotted line is.</summary>
    private static string Places(TablePicture picture)
    {
        var column = picture.Style.Columns[0];
        var rows = picture.Texts.Where(text => text.Box.X == column.X && text.Box.Width == column.Width && int.TryParse(text.Text, out _)).Select(text => (Middle: text.Box.Y + (text.Box.Height / 2), text.Text));
        var dots = picture.Texts.Where(text => text.Text.StartsWith('·')).Select(text => (Middle: text.Box.Y + (text.Box.Height / 2), Text: "..."));
        // Below it the other classes begin with a place one of their own.
        var last = 0;
        return string.Join(' ', rows.Concat(dots).OrderBy(row => row.Middle).Select(row => row.Text).TakeWhile(text => text == "..." || (int.Parse(text) is var place && place > last && (last = place) > 0)));
    }

    /// <summary>As many cars as he can choose, of every class.</summary>
    private static OverlaySettings Everybody(params string[] columns)
    {
        var all = TablesStage.With(("top", "10"), ("ahead", "15"), ("behind", "15"), ("others", "5"));
        if (columns.Length > 0) all.Columns = [.. columns.Select(id => new ColumnSettings { Id = id })];
        return all;
    }

    /// <summary>What stands in a column of the row with this car number. The text is null when nothing does.</summary>
    private static TableText Cell(TablePicture picture, string number, string column)
    {
        var (plates, cells) = (Left("number"), Left(column));
        var y = picture.Texts.First(text => text.Text == number && text.Box.X == plates).Box.Y;
        return picture.Texts.SingleOrDefault(text => text.Box.X == cells && text.Box.Y == y);

        int Left(string id) => picture.Style.Columns.ToArray().Single(known => known.Spec.Id == id).X;
    }

    private static OverlayContext Race(int player) => TablesStage.Play(TablesStage.Script with { Player = player }, 100);

    [Theory]
    [InlineData(11, "1 2 3 4 5 6 7 8 9 10")]
    [InlineData(16, "1 2 3 4 5 6 7 8 9 10")]
    [InlineData(19, "1 2 3 ... 6 7 8 9 10 11 12")]
    [InlineData(24, "1 2 3 ... 8 9 10 11 12 13 14")]
    public void The_top_and_the_cars_around_the_player_with_dots_where_places_are_left_out(int player, string expected)
    {
        var context = Race(player);
        var place = context.Race.Frame.Cars[player].ClassPosition;
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        Assert.Contains(place.ToString(), Places(picture).Split(' '));
        Assert.Equal(expected, Places(picture));
        // However far he is, the window keeps its size.
        Assert.Equal(TablesStage.Draw(new StandingsOverlay(), Race(11)).Height, picture.Height);
    }

    [Fact]
    public void The_driver_chooses_how_many_places()
    {
        var context = Race(19);
        Assert.Equal("1 ... 8 9 10", Places(TablesStage.Draw(new StandingsOverlay(), context, TablesStage.With(("top", "1"), ("ahead", "1"), ("behind", "1")))));
        Assert.Equal("7 8 9 10 11", Places(TablesStage.Draw(new StandingsOverlay(), context, TablesStage.With(("top", "0"), ("ahead", "2"), ("behind", "2")))));
    }

    /// <summary>The window keeps its size while he drives. Who goes out first and gets company on the track had two rows of other classes there, and did not find himself in the table.</summary>
    [Theory]
    [InlineData(14, "1 2 3 ... 6 7 8 9 10 11 12", 2)]
    [InlineData(13, "1 2 3 ... 6 7 8 9 10 11 12", 1)]
    [InlineData(12, "1 2 3 ... 6 7 8 9 10 11 12", 1)]
    [InlineData(11, "1 2 3 ... 6 7 8 9 10 11 12", 0)]
    [InlineData(8, "1 2 3 ... 6 7 8 9 10", 0)]
    [InlineData(5, "1 ... 6 7 8 9", 0)]
    [InlineData(2, "8 9", 0)]
    [InlineData(1, "9", 0)]
    public void Who_joins_while_he_drives_takes_no_row_away_from_him(int rows, string expected, int others)
    {
        var full = TablesStage.Draw(new StandingsOverlay(), Race(19));
        var picture = new TablePicture(new StandingsOverlay(), Race(19), full.Style, full.Fonts, full.Width, full.Height - ((14 - rows) * full.Style.RowHeight));
        Assert.Equal(expected, Places(picture));
        Assert.Equal(others, picture.Texts.Count(text => text.Text is "GTP" or "P2" && text.Box.Y > full.Style.RowHeight));
        // The head and the headings stay free.
        Assert.All(picture.Texts.Where(text => text.Box.Height == full.Style.RowHeight), text => Assert.True(text.Box.Y == 0 || text.Box.Y >= full.Style.RowHeight + full.Style.HeaderHeight, text.Text));
    }

    /// <summary>He keeps only a few columns and pulls the table to every width: the strength of a field stood against the edge there, and at other widths only its word, without the number.</summary>
    [Fact]
    public void The_line_of_a_class_keeps_the_edge_of_the_table_and_says_nothing_by_halves()
    {
        var context = Race(19);
        TablesStage.Put(context.Race.Strategy, "NetPosition", 4);
        var (overlay, seen) = (new StandingsOverlay(), new HashSet<string>());
        for (var wide = 1f; wide < 4.5f; wide += 0.02f)
        {
            var settings = new OverlaySettings { Wide = wide, Columns = [.. overlay.Spec.Columns.Select(column => new ColumnSettings { Id = column.Id, On = column.Id is "pos" or "number" })] };
            var picture = TablesStage.Draw(overlay, context, settings);
            var words = picture.Texts.Select(text => text.Text.Trim()).ToList();
            Assert.Equal(words.Count(text => text == "SOF"), words.Count(text => text.EndsWith('k')));
            Assert.Equal(words.Count(text => text == "NET"), words.Count(text => text == "P4"));
            seen.UnionWith(words.Where(text => text is "SOF" or "NET"));
            foreach (var text in picture.Texts.Where(text => !text.Text.StartsWith('·')))
                Assert.True(text.Left + text.Font.Measure(text.Text) <= picture.Width - (2 * picture.Style.Unit) + 1, $"{text.Text} at {text.Box} of {picture.Width}");
        }
        Assert.Equal(2, seen.Count);
    }

    /// <summary>His word: the classes must stand apart in the car as they do outside of it, and out of the car there are not more cars than he has set.</summary>
    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("3", 3)]
    public void Every_other_class_has_a_heading_and_its_first_cars_in_the_car_and_out_of_it(string others, int rows)
    {
        var race = TablesStage.Shared().Race;
        var (driving, garage) = (Lines(garage: false), Lines(garage: true));
        Assert.Equal(driving, garage);
        foreach (var table in race.Standings.Shown)
        {
            var isMine = table.ClassId == race.Standings.Mine!.ClassId;
            var heading = $"{ClassPlates.For(race.Info.Driver(table.Rows[0].Car)!, PlateStyle.RealPlates, 1).Code} {(isMine ? $"P{table.Rows.ToArray().First(row => row.Car == race.Me).ClassPosition} /14" : $" {table.Count}  CARS")}";
            var at = Array.FindIndex(driving, line => line.StartsWith(heading, StringComparison.Ordinal));
            Assert.Equal(isMine || rows > 0, at >= 0);
            for (var i = 0; !isMine && i < rows; i++) Assert.StartsWith($"{i + 1} {race.Info.Driver(table.Rows[i].Car)!.CarNumber} ", driving[at + 1 + i], StringComparison.Ordinal);
        }

        string[] Lines(bool garage) => TablesStage.Draw(new StandingsOverlay(), new OverlayContext(race) { Garage = garage }, TablesStage.With(("others", others))).Lines;
    }

    /// <summary>Every number stands where it belongs, also in classes the driver does not race in: his old complaint.</summary>
    [Fact]
    public void Gaps_of_every_class_are_those_to_its_own_leader()
    {
        var context = TablesStage.Shared();
        var picture = TablesStage.Draw(new StandingsOverlay(), context, Everybody());
        var race = context.Race;
        var (gap, interval) = (picture.Style.Columns[^2], picture.Style.Columns[^1]);
        Assert.Equal(("gap", "interval"), (gap.Spec.Id, interval.Spec.Id));
        Span<char> buffer = stackalloc char[16];
        foreach (var table in race.Standings.Shown)
            for (var i = 1; i < (table.ClassId == race.Standings.Mine!.ClassId ? table.Count : Math.Min(5, table.Count)); i++)
            {
                var row = table.Rows[i];
                var y = picture.Texts.First(text => text.Text == race.Info.Driver(row.Car)!.CarNumber && text.Box.X == picture.Style.Columns[1].X).Box.Y;
                var written = picture.Texts.Where(text => text.Box.Y == y).ToArray();
                Assert.Equal(row.LapsDown > 0 ? $"{row.LapsDown}L" : Format.Number(buffer, row.GapToLeader, row.GapToLeader >= 99.95f ? 0 : 1).ToString(), Assert.Single(written, text => text.Box.X == gap.X).Text);
                Assert.Equal(row.IntervalLaps > 0 ? $"{row.IntervalLaps}L" : Format.Number(buffer, row.Interval, row.Interval >= 99.95f ? 0 : 1).ToString(), Assert.Single(written, text => text.Box.X == interval.X).Text);
            }
    }

    [Theory]
    [InlineData("MX-5 Cup", "MX5")]
    [InlineData("BMW M2 CS", "BMW")]
    [InlineData("Porsche 911 RSR", "POR")]
    [InlineData("Corvette C8.R", "COR")]
    [InlineData("911 GT3 R", "911")]
    [InlineData("", "")]
    public void Three_letters_say_which_car_it_is(string name, string expected) => Assert.Equal(expected, TableParts.Maker(new char[8], name).ToString());

    /// <summary>"-5.6" under "AVG" is no average.</summary>
    [Fact]
    public void The_heading_of_the_averages_says_that_they_are_differences()
    {
        Assert.Equal("±AVG", CarColumns.Average.Header);
        Assert.All("±AVG", letter => Assert.True(new BuiltInFonts().Find(BuiltInFonts.Family, 400)!.GlyphIndex(letter) > 0));
    }

    [Fact]
    public void A_quicker_class_is_no_loss_in_the_averages()
    {
        var context = TablesStage.Shared();
        var race = context.Race;
        var picture = TablesStage.Draw(new StandingsOverlay(), context, Everybody("average"));
        foreach (var table in race.Standings.Shown)
            foreach (var row in table.ClassId == race.Standings.Mine!.ClassId ? table.Rows : table.Rows[..Math.Min(5, table.Count)])
            {
                if (row.Car == race.Me) continue;
                var cell = Cell(picture, race.Info.Driver(row.Car)!.CarNumber, "average");
                var seconds = double.Parse(cell.Text.Replace('\u2212', '-'));
                Assert.Equal(table.ClassId != race.Standings.Mine.ClassId || Math.Abs(seconds) < 0.05 ? picture.Style.Theme.Text : seconds > 0 ? picture.Style.Theme.Loss : picture.Style.Theme.Gain, cell.Color);
            }
    }

    /// <summary>In five recorded races iRacing had no best lap for up to a fifth of the cars, because every lap of theirs had a point. Their fastest one stood there as if it were one.</summary>
    [Fact]
    public void A_best_lap_that_the_game_does_not_count_is_crossed_out()
    {
        var context = TablesStage.Play(TablesStage.Script with { Player = 11 }, 300);
        var race = context.Race;
        // var picture = TablesStage.Draw(new StandingsOverlay(), context, new() { Columns = [new() { Id = "best" }] });  // 261227-120102 CLA
        var picture = TablesStage.Draw(new StandingsOverlay(), context, new() { Columns = [new() { Id = "best" }], Options = { ["best-counts"] = "valid" } });  // 261227-120102 CLA
        var lines = picture.Count(DrawKind.Fill, picture.Style.Theme.Label);
        var time = Cell(picture, race.Info.Driver(race.Me)!.CarNumber, "best").Text;
        race.Frame.PlayerCar.BestLap = float.NaN;
        picture.Again();
        Assert.Equal((time, lines + 1), (Cell(picture, race.Info.Driver(race.Me)!.CarNumber, "best").Text, picture.Count(DrawKind.Fill, picture.Style.Theme.Label)));
    }

    /// <summary>His words: "I prefer also the invalid laps to consider for best-lap". Then it is simply his best lap, and nothing is crossed out.</summary>
    [Theory]
    [InlineData(typeof(StandingsOverlay))]
    [InlineData(typeof(RelativeOverlay))]
    public void With_invalid_laps_too_the_best_lap_is_the_fastest_one_he_has_driven(Type table)
    {
        var context = TablesStage.Play(TablesStage.Script with { Player = 11 }, 300);
        var (race, overlay) = (context.Race, (Overlay)Activator.CreateInstance(table)!);
        Assert.Contains(overlay.Spec.Options, static option => option.Id == "best-counts");
        var picture = TablesStage.Draw(overlay, context, new() { Columns = [new() { Id = "best" }] });
        var lines = picture.Count(DrawKind.Fill, picture.Style.Theme.Label);
        var valid = Cell(picture, race.Info.Driver(race.Me)!.CarNumber, "best").Text;
        // One second quicker, with a wheel over the line: the game does not take it.
        race.Laps[race.Me].BestOfAll = race.Laps.BestOf(race.Me) - 1;
        picture.Again();
        var all = Cell(picture, race.Info.Driver(race.Me)!.CarNumber, "best").Text;
        Assert.NotEqual(valid, all);
        Assert.Equal(lines, picture.Count(DrawKind.Fill, picture.Style.Theme.Label));
        race.Frame.PlayerCar.BestLap = float.NaN;
        picture.Again();
        Assert.Equal((all, lines), (Cell(picture, race.Info.Driver(race.Me)!.CarNumber, "best").Text, picture.Count(DrawKind.Fill, picture.Style.Theme.Label)));
    }

    [Fact]
    public void After_the_flag_the_winner_of_every_class_shows_the_laps_he_has_done()
    {
        var context = TablesStage.Play(new DemoScript { Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Player = 4, RaceSeconds = 500, FuelAtStart = 1 }, 760);
        var race = context.Race;
        var winners = race.Standings.Classes.ToArray().Select(table => table.Rows[0].Car).ToArray();
        // One of them still rolls home, the other one has left.
        race.Frame.Cars[winners[0]].Lap = -1;
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        var gap = picture.Style.Columns[^2];
        Assert.All(winners, car => Assert.True(race.Laps[car].Finished));
        Assert.Equal(winners.Reverse().Select(car => $"L{race.Laps[car].All[^1].Number}"), picture.Texts.Where(text => text.Box.X == gap.X && text.Text.StartsWith('L')).OrderBy(text => text.Box.Y).Select(text => text.Text));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    public void One_to_six_classes_fit(int classes)
    {
        (DemoClass, int)[] field = [(DemoScript.Gt3, 12), (DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (Lmp3, 2), (Gt4, 1), (Tcr, 2)];
        var context = TablesStage.Play(new DemoScript { Field = field[..classes], Player = 6 }, 80);
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        Assert.Equal(picture.Style.RowHeight * (1 + 10 + (2 * (classes - 1))) + picture.Style.HeaderHeight, picture.Height);
        Assert.Equal(10, Places(picture).Split(' ').Count(place => place != "..."));
        foreach (var (type, _) in field[..classes]) Assert.True(picture.Shows(ClassPlates.For(new DriverEntry { ClassName = type.Name }, PlateStyle.RealPlates, 1).Code));
        Assert.Equal(classes - 1 + 11, picture.Texts.Where(text => text.Box.X == picture.Style.Columns[1].X).Select(text => text.Box.Y).Distinct().Count());
    }

    /// <summary>The invented track is one for all tests. Two classes with the same number once took over each other's speed, depending on which test came first.</summary>
    [Fact]
    public void An_invented_class_drives_at_its_own_speed_whatever_its_number()
    {
        var slower = Lmp3 with { TopSpeed = 50 };
        Assert.True(DemoTrack.Default.LapTimeOf(slower) > DemoTrack.Default.LapTimeOf(Lmp3) + 2);
    }

    [Fact]
    public void Nothing_moves_when_a_car_of_the_own_class_disappears()
    {
        var context = TablesStage.Play(TablesStage.Script with { Field = [(DemoScript.Gtp, 4), (DemoScript.Gt3, 6)], Player = 7 }, 100);
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        var before = picture.Find("GTP").Box;
        TablesStage.Put(context.Race.Standings.Shown[1], nameof(ClassTable.Count), 5);
        picture.Again();
        Assert.Equal(before, picture.Find("GTP").Box);
    }

    /// <summary>At the line he sees at once what has changed since the last time.</summary>
    [Fact]
    public void Who_has_won_or_lost_a_place_since_the_last_time_at_the_line_has_an_arrow_for_five_seconds()
    {
        var (picture, moves, before, seen) = ((TablePicture?)null, 0, new Dictionary<int, int>(), 0);
        TablesStage.Play(TablesStage.Script with { Noise = 0.02f }, 600, after: context =>
        {
            var race = context.Race;
            if (race.Standings.Shown.Length == 0 || race.Standings.Mine is not { } mine || !race.Session.Racing) return;
            picture ??= TablesStage.Draw(new StandingsOverlay(), context, Everybody());
            picture.Again();
            var now = race.Standings.Shown.ToArray().First(table => table.ClassId == mine.ClassId).Rows.ToArray().ToDictionary(row => row.Car, row => row.ClassPosition);
            var (won, lost) = (now.Count(car => before.GetValueOrDefault(car.Key) > car.Value), now.Count(car => before.GetValueOrDefault(car.Key, 99) < car.Value));
            if (before.Count > 0 && won + lost > 0)
            {
                Assert.True(picture.Count(DrawKind.Shape, picture.Style.Theme.Gain) >= won && picture.Count(DrawKind.Shape, picture.Style.Theme.Loss) >= lost);
                (moves, seen) = (moves + 1, 0);
            }
            else if (before.Count > 0 && ++seen > 110) Assert.Equal((0, 0), (picture.Count(DrawKind.Shape, picture.Style.Theme.Gain), picture.Count(DrawKind.Shape, picture.Style.Theme.Loss)));
            before = now;
        });
        Assert.True(moves > 0);
    }

    [Fact]
    public void The_place_with_all_stops_counted_is_for_the_driver_only()
    {
        var context = TablesStage.Play(TablesStage.Script, 100);
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.NetPosition), 4);
        Assert.Contains("NET P4", TablesStage.Draw(new StandingsOverlay(), context).Lines[0], StringComparison.Ordinal);
        context.HidesPlans = true;
        Assert.DoesNotContain("NET", TablesStage.Draw(new StandingsOverlay(), context).Lines[0], StringComparison.Ordinal);
        Assert.Equal(Audience.NotRivals, new StandingsOverlay().Spec.Columns.Single(column => column.Id == "stop").Audience);
    }

    [Theory]
    [InlineData(float.NaN, float.NaN, false, false, Trust.Unknown, "--")]
    [InlineData(6.4f, float.NaN, false, false, Trust.Estimated, "~ 6L")]
    [InlineData(6.4f, 5.9f, false, false, Trust.Measured, "5L")]
    [InlineData(6.4f, float.NaN, true, false, Trust.Estimated, "SAVE")]
    [InlineData(6.4f, 5.9f, true, true, Trust.Measured, "DMG")]
    [InlineData(float.NaN, float.NaN, false, false, Trust.Estimated, "NONE")]
    [InlineData(float.NaN, 12.3f, false, false, Trust.Measured, "NONE")]
    [InlineData(float.NaN, 12.3f, false, false, Trust.Unknown, "12L")]
    public void What_a_rival_has_to_do_next(float laps, float energy, bool saves, bool damaged, Trust trust, string expected)
    {
        var picture = TablesStage.Draw(new StandingsOverlay(), TablesStage.Shared());
        picture.List.Begin(100, 30, Rgba.Black);
        StandingsOverlay.Stop(picture.List, picture.Style, new Box(0, 0, 60, 30), RivalPlan.Unknown with { LapsUntilStop = laps, EnergyLaps = energy, SavingFuel = saves, Damaged = damaged, Trust = trust }, isFresh: true);
        Assert.Equal([expected], picture.Lines);
    }

    /// <summary>The virtual energy of everybody, as he has asked for it. Whoever is out of sight keeps the last number, in grey, and a class without it has nothing there.</summary>
    [Fact]
    public void In_LMU_the_energy_of_every_car_stands_there()
    {
        var context = TablesStage.Alone(Sim.LeMansUltimate, show: frame => frame.Cars[0].EnergyFraction = 0.614f);
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        Assert.Equal(("61%", picture.Style.Theme.Key), (Cell(picture, "7", "energy").Text, Cell(picture, "7", "energy").Color));
        context.Race.Frame.SessionTime += 6;
        picture.Again();
        Assert.Equal(("61%", picture.Style.Theme.Off), (Cell(picture, "7", "energy").Text, Cell(picture, "7", "energy").Color));
        Assert.Null(Cell(TablesStage.Draw(new StandingsOverlay(), TablesStage.Alone(Sim.LeMansUltimate)), "7", "energy").Text);
        Assert.All((Overlay[])[new StandingsOverlay(), new RelativeOverlay()], table => Assert.Equal(Audience.NotRivals, table.Spec.Columns.Single(column => column.Id == "energy").Audience));
    }

    [Fact]
    public void His_own_stop_stands_there_too_until_he_can_go_to_the_end()
    {
        var context = TablesStage.Alone();
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.Available), true);
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.LapsKnown), 5);
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.LapsLeft), 9.4f);
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.Margin), -3f);
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        Assert.Equal("9L", Cell(picture, "7", "stop").Text);
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.Margin), 0.2f);
        picture.Again();
        Assert.Equal("NONE", Cell(picture, "7", "stop").Text);
        // The strategist lets him save up to the flag: "9L" beside "to the flag" would be two answers.
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.Margin), -3f);
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Save = 0.1f });
        picture.Again();
        Assert.Equal("NONE", Cell(picture, "7", "stop").Text);
        // Outside of a race nobody has to stop.
        Assert.Null(Cell(TablesStage.Draw(new StandingsOverlay(), TablesStage.Alone(kind: SessionKind.Practice)), "7", "stop").Text);
    }

    /// <summary>"253" says nothing at a glance, "2L" says that he is no danger.</summary>
    [Fact]
    public void Who_is_laps_behind_the_next_one_shows_laps_in_both_columns()
    {
        // The last one stands in the pits for repairs from his third lap on.
        var context = TablesStage.Play(TablesStage.Script with { Field = [(DemoScript.Gt3, 5)], Player = 1, Plants = [new Plant(PlantKind.RepairFlag, 180, 200, 4, Strength: 420)] }, 780);
        var race = context.Race;
        var (row, number) = (race.Standings.Shown[0].Rows[^1], race.Info.Driver(4)!.CarNumber);
        Assert.Equal((4, 3), (row.Car, row.LapsDown));
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        Assert.Equal(("3L", $"{row.IntervalLaps}L"), (Cell(picture, number, "gap").Text, Cell(picture, number, "interval").Text));
        Assert.InRange(row.IntervalLaps, 2, 3);
    }

    [Fact]
    public void In_qualifying_the_leader_shows_his_lap_and_the_others_what_they_are_slower()
    {
        var context = TablesStage.Play(TablesStage.Script, 420, change: info => info with { Sessions = [new SessionItem(0, SessionKind.Qualifying, "QUALIFY", 3600, -1)] }, each: frame => frame.Phase = SessionPhase.Racing);
        var race = context.Race;
        var picture = TablesStage.Draw(new StandingsOverlay(), context);
        var leader = race.Standings.Mine!.Rows[0].Car;
        Span<char> buffer = stackalloc char[16];
        var line = picture.Lines.First(line => line.StartsWith($"1 {race.Info.Driver(leader)!.CarNumber} ", StringComparison.Ordinal));
        Assert.Contains(Format.LapTime(buffer, race.Laps[leader].Best, 2).ToString(), line, StringComparison.Ordinal);
        Assert.Contains(Format.Number(buffer, race.Standings.Mine.Rows[1].GapToLeader, 2).ToString(), picture.Lines.First(line => line.StartsWith("2 ", StringComparison.Ordinal)), StringComparison.Ordinal);
        // Our own book also keeps a quicker lap that was cut. The game ranks by the one that counts, and so do the gaps below.
        race.Laps[leader].Best -= 1;
        picture.Again();
        Assert.Contains(line, picture.Lines);
    }

    [Fact]
    public void The_best_last_lap_of_a_class_has_a_star_and_a_lap_that_does_not_count_is_crossed_out()
    {
        var race = TablesStage.Shared(Sim.LeMansUltimate).Race;
        var fastest = TableParts.FastestLast(race, race.Standings.Mine!);
        Assert.Equal(race.Standings.Mine!.Rows.ToArray().Min(row => race.Laps[row.Car].Last), race.Laps[fastest].Last);
        // The same race again, only that this car cuts a corner on every lap.
        var context = TablesStage.Play(TablesStage.Script with { Sim = Sim.LeMansUltimate }, 420, frame => frame.Cars[fastest].Flags |= CarFlags.LapInvalid);
        Assert.NotEqual(fastest, TableParts.FastestLast(context.Race, context.Race.Standings.Mine!));
        foreach (var (now, struck) in new[] { (race, 0), (context.Race, 1) })
        {
            var picture = TablesStage.Draw(new StandingsOverlay(), new OverlayContext(now), Everybody());
            Assert.Equal((3, struck), (picture.Count(DrawKind.Shape, picture.Style.Theme.Best), picture.Count(DrawKind.Fill, picture.Style.Theme.Label)));
        }
    }
}
