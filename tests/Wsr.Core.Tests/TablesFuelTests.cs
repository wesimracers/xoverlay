using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class TablesFuelTests
{
    /// <summary>On lap 18 with so many laps in the tank and so many to go.</summary>
    private static OverlayContext Tank(float left, float toGo, float target = float.NaN, float add = 24, Sim sim = Sim.IRacing, string type = "GT3", int known = 5)
    {
        var context = TablesStage.Alone(sim, className: type);
        Fill(context.Race.Fuel, left, toGo, target, add, known);
        return context;
    }

    private static void Fill(ResourcePlan plan, float left, float toGo, float target = float.NaN, float add = 24, int known = 5)
    {
        TablesStage.Put(plan, nameof(ResourcePlan.Available), true);
        TablesStage.Put(plan, nameof(ResourcePlan.Level), 40f);
        TablesStage.Put(plan, nameof(ResourcePlan.Capacity), 100f);
        TablesStage.Put(plan, nameof(ResourcePlan.LastLap), 2.91f);
        TablesStage.Put(plan, nameof(ResourcePlan.PerLap), 2.87f);
        TablesStage.Put(plan, nameof(ResourcePlan.LapsKnown), known);
        TablesStage.Put(plan, nameof(ResourcePlan.LapsLeft), left);
        TablesStage.Put(plan, nameof(ResourcePlan.Margin), left - toGo);
        TablesStage.Put(plan, nameof(ResourcePlan.SaveTarget), target);
        TablesStage.Put(plan, nameof(ResourcePlan.ToAdd), add);
        TablesStage.Put(plan, nameof(ResourcePlan.ToSet), add);
    }

    /// <summary>With the line below the numbers, for whoever has switched it on.</summary>
    private static TablePicture Draw(OverlayContext context, LookSettings? look = null) => TablesStage.Draw(new FuelOverlay(), context, new OverlaySettings { Options = { ["outlook"] = "on" } }, look: look);

    /// <summary>A driver found "STOP BY L28" annoying: it made the window taller, and he watches the laps in the tank himself. What follows from them the engineer says when he is asked.</summary>
    [Fact]
    public void There_is_no_sentence_below_the_numbers_until_somebody_wants_it()
    {
        var context = Tank(11.4f, 40);
        var plain = TablesStage.Draw(new FuelOverlay(), context);
        Assert.Equal(["LAPS LEFT TO GO ADD LAST AVG", "11.4 40.0 24 L 2.91 2.87"], plain.Lines);
        Assert.Equal("STOP BY L28", Draw(context).Lines[^1]);
    }

    /// <summary>"The fuel is odd, using different font sizes for each information."</summary>
    [Fact]
    // public void The_laps_in_the_tank_are_the_largest_number()  // 261227-120102 CLA
    // removed  261227-120102 CLA
    public void All_numbers_have_one_size()
    {
        var picture = Draw(Tank(11.4f, 24));
        Assert.Equal("11.4 24.0 24 L 2.91 2.87", picture.Lines[1]);
        // Assert.Equal(picture.Style.Hero, picture.Find("11.4").Font);  // 261227-120102 CLA
        // removed  261227-120102 CLA
        foreach (var number in (string[])["11.4", "24.0", "24", "2.91", "2.87"]) Assert.Equal(picture.Style.Key, picture.Find(number).Font);
        Assert.Equal("LAPS LEFT TO GO ADD LAST AVG", picture.Lines[0]);
    }

    [Theory]
    [InlineData(11.4f, 9.7f, float.NaN, "1.7 LAPS TO SPARE")]
    [InlineData(11.4f, 11f, float.NaN, "TIGHT 0.4 LAPS TO SPARE")]
    [InlineData(11.4f, 12.3f, 2.66f, "SHORT 2.6 L TARGET 2.66")]
    [InlineData(11.4f, 40f, float.NaN, "STOP BY L28")]
    [InlineData(0.5f, 40f, float.NaN, "STOP THIS LAP")]
    [InlineData(0.7f, 40f, float.NaN, "STOP THIS LAP")]
    [InlineData(1.7f, 40f, float.NaN, "STOP BY L19")]
    public void One_sentence_says_what_follows(float left, float toGo, float target, string expected) => Assert.Equal(expected, Draw(Tank(left, toGo, target)).Lines[^1]);

    [Fact]
    public void The_last_lap_for_a_stop_can_really_be_driven_to_its_end()
    {
        // 17.4 laps are done. With 11.4 more he gets to 28.8: lap 28 ends at the line, lap 29 on the grass.
        Assert.Equal("STOP BY L28", Draw(Tank(11.4f, 40)).Lines[^1]);
        Assert.Equal("STOP BY L29", Draw(Tank(11.7f, 40)).Lines[^1]);
    }

    [Fact]
    public void Short_only_for_the_lap_that_is_planned_for_safety_is_no_alarm()
    {
        var context = Tank(11.4f, 12.3f, 2.66f);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotal), 29);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotalSafe), 30);
        var picture = Draw(context);
        Assert.Equal("SHORT 2.6 L FOR ONE MORE LAP", picture.Lines[^1]);
        Assert.Equal((0, 1), (picture.Count(DrawKind.Fill, picture.Style.Theme.Critical), picture.Count(DrawKind.Fill, picture.Style.Theme.Caution)));
    }

    /// <summary>
    /// Seen in five recorded races: the strategist had him save to the flag, the panel and the engineer said how much, and the fuel overlay said another
    /// amount, or "STOP BY L20" for ten minutes and "STOP THIS LAP" in red on the last lap of the race. He came home each time.
    /// </summary>
    [Theory]
    [InlineData(2.66f, 0.1f, 11, 12, "SHORT 1.1 L TARGET 2.77")]        // the lap more would need more, but he is to save for the likely race
    [InlineData(float.NaN, 0.1f, 11, 12, "SHORT 1.1 L TARGET 2.77")]
    [InlineData(float.NaN, 0, 11, 12, "SHORT 2.6 L FOR ONE MORE LAP")]
    [InlineData(2.66f, 0, 12, 12, "TIGHT 0.0 LAPS TO SPARE")]           // only the reserve is missing, and near the flag it is there to be used
    [InlineData(float.NaN, 0.004f, 12, 12, "TIGHT 0.0 LAPS TO SPARE")]  // less than 0.05 litres would be "SHORT 0.0 L"
    public void With_no_stop_left_he_reads_what_the_strategist_wants_saved_and_never_a_stop(float target, float save, int likely, int longest, string expected)
    {
        var context = Tank(11.4f, 12.3f, target);
        var race = context.Race;
        TablesStage.Put(race.Finish, nameof(RaceFinish.LapsTotal), 18 + likely);
        TablesStage.Put(race.Finish, nameof(RaceFinish.LapsTotalSafe), 18 + longest);
        TablesStage.Put(race.Finish, nameof(RaceFinish.LapsToGo), (float)likely);
        TablesStage.Put(race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Save = save });
        Assert.Equal(expected, Draw(context).Lines[^1]);
    }

    /// <summary>He may drive on the last drops, but the pits are no nearer than the flag.</summary>
    [Fact]
    public void On_the_last_lap_nobody_is_called_in()
    {
        var context = Tank(0.3f, 0.6f);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsToGo), 0.6f);
        Assert.Equal("SHORT 0.9 L", Draw(context).Lines[^1]);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsToGo), 1.6f);
        Assert.Equal("STOP THIS LAP", Draw(context).Lines[^1]);
    }

    /// <summary>For the same stop the strategy overlay said "BOX L29, 71 L" and this one "STOP BY L28" and "FILL UP 100 L".</summary>
    [Fact]
    public void Lap_and_litres_of_the_next_stop_are_those_of_the_plan()
    {
        var context = Tank(11.4f, 60, add: 100);
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.ToAddIsFullTank), true);
        Assert.Equal(("LAPS LEFT TO GO FILL UP LAST AVG", "STOP BY L28"), (Draw(context).Lines[0], Draw(context).Lines[^1]));
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [new(29, 70.7f, float.NaN, 'D'), new(54, 73.3f, float.NaN, 'D')] });
        var picture = Draw(context);
        Assert.Equal(("LAPS LEFT TO GO ADD LAST AVG", "11.4 60.0 71 L 2.91 2.87", "STOP BY L29"), (picture.Lines[0], picture.Lines[1], picture.Lines[^1]));
        // An earlier one is no reason to say that the tank is empty sooner.
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [new(24, 40, float.NaN, 'D')] });
        Assert.Equal("STOP BY L28", Draw(context).Lines[^1]);
    }

    /// <summary>With few columns there is less room for the sentence. "2.6 L" alone could be what is left.</summary>
    [Fact]
    public void A_sentence_that_is_cut_never_says_the_opposite()
    {
        var context = Tank(11.4f, 12.3f, 2.66f);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotal), 29);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotalSafe), 30);
        var settings = new OverlaySettings { Options = { ["outlook"] = "on" }, Columns = [.. new FuelOverlay().Spec.Columns.Where(column => column.Id is not ("left" or "to-go")).Select(column => new ColumnSettings { Id = column.Id, On = false })] };
        Assert.Equal("SHORT 2.6 L", TablesStage.Draw(new FuelOverlay(), context, settings).Lines[^1]);
    }

    /// <summary>4.44 laps in the tank and 3.26 to go are 1.18, but the driver reads 4.4 and 3.3.</summary>
    [Fact]
    public void What_is_to_spare_is_the_difference_of_the_two_numbers_above_it()
    {
        var picture = Draw(Tank(4.44f, 3.26f));
        Assert.StartsWith("4.4 3.3 ", picture.Lines[1], StringComparison.Ordinal);
        Assert.Equal("1.1 LAPS TO SPARE", picture.Lines[^1]);
    }

    /// <summary>Fuel burns unevenly round the lap, so the numbers waver a little. The words and the bright number must not.</summary>
    [Fact]
    public void Nothing_jumps_to_and_fro_when_two_things_are_nearly_equal()
    {
        var context = Tank(11.4f, 40, sim: Sim.LeMansUltimate);
        Fill(context.Race.Energy, 11.3f, 40);
        var picture = Draw(context);
        // Assert.Equal((picture.Style.Hero, "STOP BY L28"), (picture.Find("11.3").Font, picture.Lines[^1]));  // 261227-120102 CLA
        Assert.Equal((picture.Style.Theme.Key, "STOP BY L28"), (picture.Find("11.3").Color, picture.Lines[^1]));  // 261227-120102 CLA
        foreach (var energy in new[] { 11.45f, 11.35f, 11.45f, 11.35f })
        {
            Fill(context.Race.Energy, energy, 40);
            context.Race.Frame.Clock += 1;
            picture.Again();
            // Assert.Equal(picture.Style.Hero, picture.Texts.Last(text => text.Box.X == picture.Style.Columns[1].X).Font);  // 261227-120102 CLA
            Assert.Equal(picture.Style.Theme.Key, picture.Texts.Last(text => text.Box.X == picture.Style.Columns[1].X).Color);  // 261227-120102 CLA
        }
        // Half a lap more is no wavering.
        Fill(context.Race.Energy, 12, 40);
        picture.Again();
        // Assert.Equal(picture.Style.Hero, picture.Find("11.4").Font);  // 261227-120102 CLA
        Assert.Equal(picture.Style.Theme.Key, picture.Find("11.4").Color);  // 261227-120102 CLA
        // At 17.4 laps done 11.62 more reach lap 29 by a hair: not yet. 11.8 do. Less counts at once.
        foreach (var (left, expected) in new[] { (11.62f, "STOP BY L28"), (11.8f, "STOP BY L29"), (11.58f, "STOP BY L28") })
        {
            Fill(context.Race.Fuel, left, 40);
            Fill(context.Race.Energy, left + 1, 40);
            picture.Again();
            Assert.Equal(expected, picture.Lines[^1]);
        }
    }

    [Fact]
    public void Another_sentence_must_be_right_for_three_seconds()
    {
        var context = Tank(11.4f, 10.3f);
        var picture = Draw(context);
        Assert.Equal("1.1 LAPS TO SPARE", picture.Lines[^1]);
        Fill(context.Race.Fuel, 11.4f, 10.5f);
        picture.Again();
        Assert.Equal("0.9 LAPS TO SPARE", picture.Lines[^1]);
        context.Race.Frame.Clock += 3.1;
        picture.Again();
        Assert.Equal("TIGHT 0.9 LAPS TO SPARE", picture.Lines[^1]);
        // Only the last call for a stop does not wait, and as soon as there is no car any more there is nothing to say.
        Fill(context.Race.Fuel, 0.4f, 10.5f);
        picture.Again();
        Assert.Equal("STOP THIS LAP", picture.Lines[^1]);
        Fill(context.Race.Fuel, float.NaN, float.NaN);
        picture.Again();
        Assert.DoesNotContain("STOP", picture.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Colours_come_with_a_word()
    {
        var theme = Theme.Standard;
        Assert.Equal(1, Draw(Tank(11.4f, 12.3f, 2.66f)).Count(DrawKind.Fill, theme.Critical));
        Assert.Equal(1, Draw(Tank(11.4f, 11)).Count(DrawKind.Fill, theme.Caution));
        var quiet = Draw(Tank(11.4f, 40));
        Assert.Equal((0, 0), (quiet.Count(DrawKind.Fill, theme.Critical), quiet.Count(DrawKind.Fill, theme.Caution)));
    }

    [Fact]
    public void Numbers_from_an_earlier_evening_are_estimates()
    {
        var picture = Draw(Tank(11.4f, 24, known: 0));
        Assert.Equal("~ 11.4 24.0 ~ 24 L 2.91 ~ 2.87", picture.Lines[1]);
        Assert.Equal("STOP BY ~ L28", picture.Lines[^1]);
        Assert.Equal("SHORT ~2.6 L TARGET ~ 2.66", Draw(Tank(11.4f, 12.3f, 2.66f, known: 0)).Lines[^1]);
        // After every stop on other tyres it is one again: the number must not become smaller for that.
        picture = Draw(Tank(38.8f, 60, known: 0));
        // Assert.Equal(picture.Style.Hero, picture.Find("38.8").Font);  // 261227-120102 CLA
        Assert.Equal(picture.Style.Key, picture.Find("38.8").Font);  // 261227-120102 CLA
    }

    [Fact]
    public void One_lap_more_for_safety_and_a_tank_that_is_too_small_are_said_in_the_headings()
    {
        var context = Tank(11.4f, 24);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotal), 40);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.LapsTotalSafe), 41);
        TablesStage.Put(context.Race.Fuel, nameof(ResourcePlan.ToAddIsFullTank), true);
        Assert.Equal("LAPS LEFT TO GO +1 FILL UP LAST AVG", Draw(context).Lines[0]);
    }

    [Fact]
    public void Saving_shows_its_price_beside_the_price_of_a_stop()
    {
        var context = Tank(11.4f, 24);
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Saving), new SavingBill(0.9f, 41, 35, 12, 40, [1, 7], Trust.Measured));
        var picture = Draw(context);
        Assert.Equal("SAVING +41 s STOP 35 s", picture.Lines[^1]);
        Assert.Equal(picture.Style.Theme.Loss, picture.Find("+41 s").Color);
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Saving), new SavingBill(0.9f, 12, 35, 12, 40, [1, 7], Trust.Estimated));
        picture = Draw(context);
        Assert.Equal("SAVING ~ +12 s STOP ~ 35 s", picture.Lines[^1]);
        Assert.Equal(picture.Style.Theme.Key, picture.Find("+12 s").Color);
        // The plan asks for saving, and he has not begun: how much is missing is what he needs then.
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Saving), new SavingBill(float.NaN, float.NaN, 35, 0, 40, [1, 7], Trust.Unknown));
        Assert.Equal("STOP BY L28", Draw(context).Lines[^1]);
    }

    [Fact]
    public void Tyres_that_cost_no_time_have_a_small_sign()
    {
        var context = Tank(11.4f, 24);
        Assert.Equal(0, Draw(context).Count(DrawKind.Shape, Theme.Standard.Text));
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.FreeTyres), 4);
        var picture = Draw(context);
        Assert.Equal("STOP BY L28 4 FREE", picture.Lines[^1]);
        Assert.Equal(1, picture.Count(DrawKind.Shape, Theme.Standard.Text));
    }

    [Fact]
    public void Tyres_that_are_gone_before_the_tank_is_empty_have_the_arrow()
    {
        var context = Tank(11.4f, 24);
        TablesStage.Put(context.Race.Tyres, nameof(TyreBook.LapsLeft), Reading.Estimated(6.2f));
        var picture = Draw(context);
        Assert.Equal("STOP BY L28 TYRES ~ L23", picture.Lines[^1]);
        Assert.Equal(1, picture.Count(DrawKind.Shape, picture.Style.Theme.Key));
        // The arrow stands between the word and its number, as in front of the energy in LMU.
        foreach (ref readonly var command in picture.List.Commands)
            if (command.Kind == DrawKind.Shape) Assert.InRange(command.Box.X, picture.Find("TYRES").Box.Right - 2, picture.Find("L23").Left - command.Box.Width);
        TablesStage.Put(context.Race.Tyres, nameof(TyreBook.LapsLeft), Reading.Estimated(12));
        Assert.Equal("STOP BY L28", Draw(context).Lines[^1]);
    }

    [Fact]
    // public void In_LMU_what_ends_first_is_large_and_has_the_arrow()  // 261227-120102 CLA
    public void In_LMU_what_ends_first_is_bright_and_has_the_arrow()  // 261227-120102 CLA
    {
        var context = Tank(11.4f, 24, sim: Sim.LeMansUltimate);
        Fill(context.Race.Energy, 9.8f, 24, add: 38);
        var picture = Draw(context);
        Assert.Equal("FUEL 11.4 24.0 1.00 2.91 2.87", picture.Lines[1]);
        Assert.Equal("NRG 9.8 24.0 38 % 2.91 2.87", picture.Lines[2]);
        Assert.Equal("STOP BY L27", picture.Lines[^1]);
        // Assert.Equal((picture.Style.Hero, picture.Style.Key), (picture.Find("9.8").Font, picture.Find("11.4").Font));  // 261227-120102 CLA
        Assert.Equal((picture.Style.Theme.Key, picture.Style.Theme.Label), (picture.Find("9.8").Color, picture.Find("11.4").Color));  // 261227-120102 CLA
        Assert.Equal(1, picture.Count(DrawKind.Shape, picture.Style.Theme.Key));
        Fill(context.Race.Energy, 12.8f, 24, add: 38);
        picture.Again();
        // Assert.Equal((picture.Style.Key, picture.Style.Hero), (picture.Find("12.8").Font, picture.Find("11.4").Font));  // 261227-120102 CLA
        Assert.Equal((picture.Style.Theme.Label, picture.Style.Theme.Key), (picture.Find("12.8").Color, picture.Find("11.4").Color));  // 261227-120102 CLA
        // As long as one of them is unknown nobody can say which one that is.
        Fill(context.Race.Energy, float.NaN, float.NaN);
        picture.Again();
        Assert.Equal(0, picture.Count(DrawKind.Shape, picture.Style.Theme.Key));
    }

    /// <summary>
    /// Its pit menu asks what shall be in the car after the stop. The overlay said "ADD 7 %" to a driver with 41 % left: he set 7 %, got nothing and had to come in twice more.
    /// Of a car with virtual energy the menu takes no litres, but a fuel ratio.
    /// </summary>
    [Fact]
    public void In_LMU_it_says_what_has_to_be_set_in_the_pit_menu()
    {
        var stop = new PlannedStop(26, 9, 7, 'M') { FuelAfter = 46, EnergyAfter = 47 };
        var context = Tank(11.4f, 24, sim: Sim.LeMansUltimate);
        Fill(context.Race.Energy, 9.8f, 24, add: 38);
        TablesStage.Put(context.Race.Energy, nameof(ResourcePlan.PerLap), 2.95f);
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [stop] });
        var picture = Draw(context);
        Assert.Equal(("LAPS LEFT TO GO SET TO LAST AVG", "FUEL 11.4 24.0 0.98 2.91 2.87", "NRG 9.8 24.0 47 % 2.91 2.95"), (picture.Lines[0], picture.Lines[1], picture.Lines[2]));
        // A prototype of LMP2 has only fuel, and rFactor 2 fills in what is asked for.
        context = Tank(11.4f, 24, sim: Sim.LeMansUltimate, type: "LMP2");
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [stop with { Energy = float.NaN }] });
        Assert.Equal("11.4 24.0 46 L 2.91 2.87", Draw(context).Lines[1][^24..]);
        context = Tank(11.4f, 24, sim: Sim.RFactor2);
        TablesStage.Put(context.Race.Strategy, nameof(StrategyDesk.Plan), new StopOption { Stops = [stop with { Energy = float.NaN }] });
        Assert.Equal(("LAPS LEFT TO GO ADD LAST AVG", "11.4 24.0 9 L 2.91 2.87"), (Draw(context).Lines[0], Draw(context).Lines[1]));
    }

    [Theory]
    [InlineData(Sim.IRacing, "GT3", 1)]
    [InlineData(Sim.RFactor2, "GT3", 1)]
    [InlineData(Sim.LeMansUltimate, "LMGT3", 2)]
    [InlineData(Sim.LeMansUltimate, "Hypercar", 2)]
    [InlineData(Sim.LeMansUltimate, "LMP2", 1)]
    [InlineData(Sim.LeMansUltimate, "GTE", 1)]
    public void Only_cars_with_virtual_energy_have_a_line_for_it_and_that_is_there_before_its_first_value(Sim sim, string type, int lines)
    {
        var picture = Draw(TablesStage.Alone(sim, className: type));
        Assert.Equal(lines == 2, picture.Shows("NRG"));
        // Assert.Equal(lines, (picture.Height - picture.Style.HeaderHeight - picture.Style.RowHeight) / ((picture.Style.Hero.CapHeight + (3 * picture.Style.Unit)) / 2 * 2));  // 261227-120102 CLA
        Assert.Equal(lines, (picture.Height - picture.Style.HeaderHeight - picture.Style.RowHeight) / picture.Style.ValueHeight);  // 261227-120102 CLA
    }

    [Fact]
    public void Gallons_are_rounded_up_so_that_the_last_drop_is_there()
    {
        // 24 litres are 6.34 gallons.
        var picture = Draw(Tank(11.4f, 12.3f, 2.66f), new LookSettings { MetricUnits = false });
        Assert.Equal("11.4 12.3 6.4 gal 0.769 0.758", picture.Lines[1]);
        Assert.Equal("SHORT 0.7 gal TARGET 0.703", picture.Lines[^1]);
    }

    [Fact]
    public void In_practice_a_full_tank_is_the_plan()
    {
        var context = TablesStage.Alone(kind: SessionKind.Practice);
        Fill(context.Race.Fuel, 11.4f, float.NaN, add: float.NaN);
        var picture = Draw(context);
        Assert.Equal("11.4 -- -- 2.91 2.87", picture.Lines[1]);
        Assert.Equal("FULL TANK 34 LAPS", picture.Lines[^1]);
    }

    [Fact]
    public void After_the_flag_nobody_is_told_to_stop()
    {
        var context = Tank(0.4f, 0);
        TablesStage.Put(context.Race.Finish, nameof(RaceFinish.Finished), true);
        Assert.Equal(2, Draw(context).Lines.Length);
    }

    /// <summary>For a second after the exit the plan still holds the stop that is over. In recorded races "ADD" went from 0 back to 33 litres for so long.</summary>
    [Fact]
    public void What_is_to_be_filled_in_does_not_come_back_when_he_leaves_the_pits()
    {
        var script = TablesStage.Script with { Field = [(Demo.DemoScript.Gt3, 4)], Player = 1, FuelAtStart = 0.25f };
        var (inside, outside) = (0f, new List<float>());
        TablePicture? picture = null;
        TablesStage.Play(script, 1300, after: now =>
        {
            var pits = now.Race.Pits[1];
            if (!pits.IsIn) return;
            picture ??= Draw(now);
            picture.Again();
            var add = float.Parse(picture.Lines[1].Split(' ')[2]);
            if (pits.InLane) inside = add;
            else outside.Add(add);
        });
        Assert.NotEmpty(outside);
        Assert.All(outside, add => Assert.Equal(inside, add, 1f));
    }

    /// <summary>A whole race: what the overlay says two laps before the driver stops is what he then does.</summary>
    [Fact]
    public void The_last_lap_for_a_stop_is_the_one_on_which_the_invented_driver_runs_dry()
    {
        var script = TablesStage.Script with { Field = [(Demo.DemoScript.Gt3, 4)], Player = 1, FuelAtStart = 0.25f };
        var said = new Dictionary<int, string>();
        TablePicture? picture = null;
        var stoppedOn = 0;
        TablesStage.Play(script, 1200, each: frame => stoppedOn = stoppedOn == 0 && frame.Cars[1].OnPitRoad ? frame.Cars[1].Lap : stoppedOn, after: now =>
        {
            if (stoppedOn > 0 || now.Race.Frame.Cars[1].LapsCompleted < 3) return;
            picture ??= Draw(now);
            picture.Again();
            said[now.Race.Frame.Cars[1].Lap] = picture.Lines[^1];
        });
        // He comes in when there is less than 1.6 laps in the tank, so one lap later at the latest it would have been over.
        Assert.InRange(stoppedOn, 5, 12);
        Assert.All(said.Where(lap => lap.Key < stoppedOn && lap.Value.StartsWith("STOP BY", StringComparison.Ordinal)), lap => Assert.InRange(int.Parse(lap.Value["STOP BY L".Length..].Split(' ')[0]), stoppedOn, stoppedOn + 1));
        Assert.Contains(said.Values, text => text.StartsWith("STOP BY", StringComparison.Ordinal));
    }
}
