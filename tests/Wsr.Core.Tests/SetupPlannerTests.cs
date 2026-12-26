using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using static Wsr.Core.Tests.SetupStage;

namespace Wsr.Core.Tests;

public sealed class SetupPlannerTests
{
    private static Contender Setup(string name, params (string Path, string Text)[] changes) => new(name, Gt3(name, 1, changes), [], "");

    private static readonly Contender First = Setup("fixed"), B = Setup("b", ("Chassis/Rear/ArbBlades", "4")), C = Setup("c", ("Chassis/Rear/ArbBlades", "5")), D = Setup("d", ("Chassis/Rear/ArbBlades", "6"));

    private static string Order(Route route) => string.Join(' ', route.Runs.Select(who => who.Name));

    // ---- minutes ----

    [Theory]
    [InlineData(20, false, "fixed")]                              // too short to come back: nothing new is begun
    [InlineData(30, false, "fixed b fixed")]
    [InlineData(45, false, "fixed b fixed c fixed")]
    [InlineData(60, false, "fixed b fixed c fixed d fixed")]
    [InlineData(45, true, "fixed b fixed b fixed")]
    [InlineData(30, true, "fixed b fixed")]
    public void Minutes_become_runs_and_every_plan_ends_where_it_began(int minutes, bool thorough, string order)
    {
        var route = TestPlanner.Plan(First, [B, C, D], minutes, thorough, lap: 100, noise: 0.35);
        Assert.Equal(order, Order(route));
        Assert.True(route.Minutes <= minutes);
        Assert.InRange(route.Laps, 2, 5);
    }

    [Fact]
    public void It_says_before_the_first_lap_what_can_be_proven_and_quick_plans_prove_nothing()
    {
        var quick = TestPlanner.Plan(First, [B, C], 45, thorough: false, 100, 0.35);
        Assert.True(float.IsNaN(quick.SmallestGain) && float.IsNaN(quick.Plan.SmallestGain));
        Assert.InRange(quick.SmallestHint, 0.3f, 0.7f);
        var thorough = TestPlanner.Plan(First, [B], 60, thorough: true, 100, 0.35);
        Assert.InRange(thorough.SmallestGain, 0.6f, 1.2f);
        // A steadier driver and more time prove more.
        Assert.True(TestPlanner.Plan(First, [B], 60, thorough: true, 100, 0.2).SmallestGain < thorough.SmallestGain);
        Assert.True(TestPlanner.Plan(First, [B], 120, thorough: true, 100, 0.35).SmallestGain < thorough.SmallestGain);
    }

    [Fact]
    public void What_it_promises_comes_true()
    {
        var route = TestPlanner.Plan(First, [B], 70, thorough: true, 90, 0.35);
        var order = string.Concat(route.Runs.Select(who => who == First ? 'A' : 'B'));
        var truth = new Truth(Gain: route.SmallestGain, WarmUp: 0.3);
        var proven = Enumerable.Range(0, 100).AsParallel().Count(seed => Judge.Compare(Drive(new Random((seed * 104729) + 7), order, truth, route.Laps), Wsr.Core.Setup.Measure.LapTime, 0.3, 0.35).IsProven);
        Assert.InRange(proven, 60, 95);         // "in four of five cases"
    }

    // ---- recipes ----

    [Fact]
    public void Understeer_leads_to_changes_against_it_in_the_order_of_the_car_and_with_the_numbers_of_this_car()
    {
        var ideas = Recipes.Propose(Gt3(), Facts, Feeling.Understeer, FeelingPhase.Middle);
        Assert.Equal(["rear-wing", "rear-ride-height", "front-bar", "rear-bar"], ideas.Take(4).Select(idea => idea.SettingId));
        // Less wing, a higher rear, and on this car a HIGHER number makes the front bar softer.
        Assert.Equal(("7 degrees", "6 degrees", "1 step less wing"), (ideas[0].Changes[0].From, ideas[0].Changes[0].To, ideas[0].Changes[0].Words));
        Assert.Equal(("66.0 mm", "69.0 mm"), (ideas[1].Changes[0].From, ideas[1].Changes[0].To));
        Assert.Equal(("4", "6", "2 steps softer"), (ideas[2].Changes[0].From, ideas[2].Changes[0].To, ideas[2].Changes[0].Words));
        Assert.Equal(("3", "5"), (ideas[3].Changes[0].From, ideas[3].Changes[0].To));
    }

    [Fact]
    public void Wing_brings_the_ride_height_that_keeps_the_balance_and_always_lifts_the_car()
    {
        var more = Recipes.Make(Gt3(), "rear-wing", 1, Facts)!;
        Assert.Equal([("rear-wing", "8 degrees"), ("rear-ride-height", "70.5 mm")], more.Changes.Select(change => (change.SettingId, change.To)));
        var less = Recipes.Make(Gt3(), "rear-wing", -1, Facts)!;
        Assert.Equal([("rear-wing", "6 degrees"), ("front-ride-height", "about 51.5 mm")], less.Changes.Select(change => (change.SettingId, change.To)));
        // Both wheels and both pages of the garage follow.
        Assert.Equal(("51.5 mm", "51.5 mm"), (less.Sheet.Values["Chassis/LeftFront/RideHeight"], less.Sheet.Values["Chassis/RightFront/RideHeight"]));
    }

    [Fact]
    public void A_spring_brings_back_the_ride_height_only_where_the_car_does_not_do_it_itself()
    {
        Assert.Single(Recipes.Make(Gt3(), "front-spring", 1, null)!.Changes);
        var prototype = Recipes.Make(Prototype(), "rear-spring", -1, null)!;
        Assert.Equal(["rear-spring", "rear-pushrod"], prototype.Changes.Select(change => change.SettingId));
        Assert.Equal("until the rear ride height shows 48.8 mm", prototype.Changes[1].To);
        Assert.StartsWith("about 144", prototype.Changes[0].To, StringComparison.Ordinal);      // nobody has said how large a step is
    }

    [Fact]
    public void Where_the_garage_only_shows_the_ride_height_a_screw_is_turned_until_it_is_right()
    {
        var higher = Recipes.Make(Prototype(), "rear-ride-height", 1, null)!;
        Assert.Equal(("Rear ride height: 3 mm higher", "Rear pushrod", "until the rear ride height shows 51.8 mm"), (higher.Name, higher.Changes[0].Name, higher.Changes[0].To));
        Assert.Equal("Front ride height: 2 mm lower", Recipes.Make(Prototype(), "front-ride-height", -1, null)!.Name);
        // The height is offered, and never the screws that carry it: nobody wants to turn a perch and then turn it back.
        foreach (var complaint in Enum.GetValues<Feeling>())
            foreach (var idea in Recipes.Propose(Prototype(), null, complaint, FeelingPhase.Everywhere))
            {
                Assert.DoesNotContain(idea.SettingId, (string[])["front-pushrod", "rear-pushrod", "rear-perch", "front-torsion-turns", "front-heave-perch"]);
                Assert.Equal(idea.Changes.Count, idea.Changes.Select(change => change.Path).Distinct().Count());
            }
        Assert.Contains(Recipes.Propose(Prototype(), null, Feeling.Bottoms, FeelingPhase.Everywhere), idea => idea.SettingId == "front-ride-height");
    }

    /// <summary>Below it iRacing does not let him out of the garage. The splitter counts too, and where nobody knows the rule he is not sent there.</summary>
    [Theory]
    [InlineData("bmwm4gt3", 51.5f, 60, false)]
    [InlineData("bmwm4gt3", 54, 51, false)]
    [InlineData("bmwm4gt3", 54, 56, true)]
    [InlineData("bmwm4gt3", 54, float.NaN, true)]
    [InlineData("cadillacvseriesrgtp", 30.2f, float.NaN, false)]
    [InlineData("cadillacvseriesrgtp", 33, float.NaN, true)]
    [InlineData("nobodyknows", 54, 60, false)]
    public void The_front_is_not_proposed_lower_than_the_rules_allow(string car, float front, float splitter, bool isProposed)
    {
        var sheet = car.StartsWith("cadillac", StringComparison.Ordinal) ? Prototype() : Gt3();
        var values = new Dictionary<string, string>(sheet.Values) { ["Chassis/LeftFront/RideHeight"] = FormattableString.Invariant($"{front:0.0} mm"), ["Chassis/RightFront/RideHeight"] = FormattableString.Invariant($"{front:0.0} mm") };
        if (!float.IsNaN(splitter)) values["Chassis/FrontBrakes/CenterFrontSplitterHeight"] = FormattableString.Invariant($"{splitter:0.0} mm");
        else values.Remove("Chassis/FrontBrakes/CenterFrontSplitterHeight");
        var ideas = Recipes.Propose(sheet with { CarPath = car, Values = values }, new CarLibrary().Find(car), Feeling.Understeer, FeelingPhase.Middle);
        Assert.Equal(isProposed, ideas.Any(idea => idea is { SettingId: "front-ride-height", Up: < 0 }));
        Assert.Contains(ideas, idea => idea is { SettingId: "rear-ride-height", Up: > 0 });
    }

    /// <summary>What has helped goes one step further. The first step down is a guess that mostly holds; nobody makes a second one without the lowest height that the rules allow.</summary>
    [Fact]
    public void What_has_helped_goes_down_once_more_only_where_the_lowest_height_is_known()
    {
        var lower = Recipes.Make(Prototype(), "rear-ride-height", -1, null)!;
        Assert.NotNull(Recipes.OnTopOf(lower, Prototype(), null));
        Assert.Null(Recipes.OnTopOf(lower, Prototype(), null, isFurther: true));
        Assert.NotNull(Recipes.OnTopOf(Recipes.Make(Prototype(), "rear-ride-height", 1, null)!, Prototype(), null, isFurther: true));
        // The home-made GT3 may go down to sixty.
        var (known, heights) = (Recipes.Make(Gt3(), "rear-ride-height", -1, Facts)!, new List<string>());
        for (var next = known; next is not null; next = Recipes.OnTopOf(known, next.Sheet, Facts, isFurther: true)) heights.Add(next.Sheet.Values["Chassis/LeftRear/RideHeight"]);
        Assert.Equal(["63.0 mm", "60.0 mm"], heights);
    }

    /// <summary>However often it helps: a wheel that leans outwards has no grip, and a rear axle that toes out steps out without a warning.</summary>
    [Theory]
    [InlineData("front-camber", "Chassis/LeftFront/Camber", -1)]
    [InlineData("rear-camber", "Chassis/RightRear/Camber", -1)]
    [InlineData("rear-toe", "Chassis/LeftRear/ToeIn", 1)]
    [InlineData("front-camber", "FRONTLEFT/Camber", -1)]
    public void No_step_goes_through_zero_where_the_other_side_is_wrong(string id, string path, int side)
    {
        var start = path.StartsWith("Chassis", StringComparison.Ordinal) ? Gt3() : Lmu();
        foreach (var up in (int[])[1, -1])
        {
            var (sheet, steps) = (start, 0);
            while (steps++ < 40 && Recipes.Make(sheet, id, up, Facts, _ => 0.1f) is { } next) sheet = next.Sheet;
            Assert.True(sheet.Values[path] != start.Values[path] && SetupReader.Read(sheet)[path]!.Number * side >= 0, sheet.Values[path]);
        }
    }

    [Fact]
    public void Limits_that_the_car_does_not_keep_to_are_not_its_limits_any_more()
    {
        var old = Facts with { Wing = null, Settings = [Facts.Settings[0] with { Max = 5 }] };
        Assert.Equal(["8 degrees", "6 degrees"], from up in (int[])[1, -1] select Recipes.Make(Gt3(), "rear-wing", up, old)!.Changes[0].To);
    }

    [Fact]
    public void Readings_pressures_and_directions_that_nobody_knows_are_never_proposed()
    {
        foreach (var (sheet, facts) in ((Wsr.Core.Model.SetupSheet, CarFacts?)[])[(Gt3(), Facts), (Gt3(), null), (Prototype(), null), (Lmu(), null)])
        {
            var readings = SetupReader.Read(sheet).All.Where(line => line.Meaning.Kind != LineKind.Setting || line.Meaning.Area == Area.Pressure).Select(line => line.Path).ToHashSet();
            foreach (var complaint in Enum.GetValues<Feeling>())
                foreach (var phase in Enum.GetValues<FeelingPhase>())
                    foreach (var idea in Recipes.Propose(sheet, facts, complaint, phase))
                    {
                        Assert.NotEmpty(idea.Changes);
                        Assert.All(idea.Changes, change => Assert.False(readings.Contains(change.Path) || change.IsReading || change.SettingId.Contains("tyre-pressure", StringComparison.Ordinal), $"{idea.Name}: {change}"));
                    }
        }
        // Without a manual the clicks of a bar can run either way. The complaint gets answers with real units only.
        Assert.DoesNotContain(Recipes.Propose(Gt3(), null, Feeling.Understeer, FeelingPhase.Middle), idea => idea.SettingId.EndsWith("-bar", StringComparison.Ordinal));
        Assert.Contains(Recipes.Propose(Gt3(), null, Feeling.Understeer, FeelingPhase.Middle), idea => idea.SettingId == "rear-wing");
        // On this car nobody knows what the differential does on the way out.
        Assert.DoesNotContain(Recipes.Propose(Gt3(), Facts, Feeling.Oversteer, FeelingPhase.Exit), idea => idea.SettingId == "diff-preload");
    }

    [Fact]
    public void A_setting_at_its_end_is_not_proposed_any_further()
    {
        Assert.Null(Recipes.Make(Gt3(changes: ("Chassis/Rear/ArbBlades", "8")), "rear-bar", 1, Facts));
        Assert.Equal("6", Recipes.Make(Gt3(changes: ("Chassis/Rear/ArbBlades", "8")), "rear-bar", -1, Facts)!.Changes[0].To);
        Assert.Null(Recipes.Make(Gt3(), "rear-heave-spring", 1, Facts));
        Assert.Null(Recipes.Make(Gt3(changes: ("Chassis/InCarAdjustments/TcSetting", "0 (TC)")), "traction-control", -1, null));
    }

    [Fact]
    public void Driving_aids_are_turned_down_but_never_off_and_wing_never_goes_past_the_best()
    {
        Assert.Equal("1 (TC)", Recipes.Make(Gt3(changes: ("Chassis/InCarAdjustments/TcSetting", "2 (TC)")), "traction-control", -1, Facts)!.Changes[0].To);
        Assert.Null(Recipes.Make(Gt3(changes: ("Chassis/InCarAdjustments/TcSetting", "1 (TC)")), "traction-control", -1, Facts));
        Assert.Null(Recipes.Make(Gt3(changes: [("Chassis/Rear/RearWingAngle", "9 degrees"), ("TiresAero/AeroBalanceCalc/RearWingAngle", "9 degrees")]), "rear-wing", 1, Facts));
    }

    [Fact]
    public void Where_the_garage_offers_a_list_the_next_entry_is_one_step()
    {
        var facts = new CarFacts
        {
            Settings =
            [
                new("front-bar-size", "Size", Direction.HigherIsMore, new(Direction.HigherIsLess, Direction.HigherIsLess, Direction.HigherIsLess), float.NaN, float.NaN, float.NaN, float.NaN, "") { Choices = ["Disconnected", "Soft", "Medium", "Stiff"] },
                new("front-torsion-bar", "Torsion bar", Direction.HigherIsMore, new(Direction.HigherIsLess, Direction.HigherIsLess, Direction.HigherIsLess), float.NaN, float.NaN, float.NaN, float.NaN, "") { Unit = "mm", Choices = ["13.90", "14.34", "14.76"] },
                new("stability-control", "Stability", Direction.HigherIsMore, default, float.NaN, float.NaN, float.NaN, float.NaN, "") { Choices = ["Off", "On"] },
            ],
        };
        var bar = Recipes.Make(Prototype(), "front-bar-size", 1, facts)!;
        Assert.Equal(("Front anti-roll bar size: 1 step stiffer", "Medium", "Stiff"), (bar.Name, bar.Changes[0].From, bar.Changes[0].To));
        Assert.Null(Recipes.Make(bar.Sheet, "front-bar-size", 1, facts));
        Assert.Contains(Recipes.Propose(Prototype(), facts, Feeling.Understeer, FeelingPhase.Middle), idea => idea.Name == "Front anti-roll bar size: 1 step softer");
        var torsion = Recipes.Make(Prototype(), "front-torsion-bar", 1, facts)!;
        Assert.Equal(("14.76 mm", "14.76 mm", "14.76 mm"), (torsion.Changes[0].To, torsion.Sheet.Values["Chassis/LeftFront/TorsionBarOD"], torsion.Sheet.Values["Chassis/RightFront/TorsionBarOD"]));
        Assert.Null(Recipes.Make(Prototype(changes: ("Chassis/InCarAdjustments/DscSetting", "On")), "stability-control", -1, facts));
        // Without the list a word cannot be turned.
        Assert.Null(Recipes.Make(Prototype(), "front-bar-size", 1, null));
    }

    [Fact]
    public void A_garage_in_inches_and_gallons_gets_the_same_changes()
    {
        var facts = Facts with { Settings = [.. Facts.Settings.Select(setting => setting.Id == "rear-ride-height" ? setting with { Unit = "mm" } : setting)] };
        var inches = Gt3(changes: [("Chassis/LeftFront/RideHeight", "1.969 in"), ("Chassis/RightFront/RideHeight", "1.969 in"), ("Chassis/LeftRear/RideHeight", "2.598 in"), ("Chassis/RightRear/RideHeight", "2.598 in"), ("Chassis/FrontBrakes/TotalToeIn", "-0.047 in"), ("Chassis/Rear/FuelLevel", "13.2 gal")]);
        Assert.Equal([("rear-wing", "8 degrees"), ("rear-ride-height", "about 2.775 in")], Recipes.Make(inches, "rear-wing", 1, facts)!.Changes.Select(change => (change.SettingId, change.To)));
        Assert.Equal("about 2.480 in", Recipes.Make(inches, "rear-ride-height", -1, facts)!.Changes[0].To);
        Assert.Equal("about -0.031 in", Recipes.Make(inches, "front-toe", 1, facts)!.Changes[0].To);
        Assert.NotNull(Route.SameFuel(inches, inches with { Values = new Dictionary<string, string>(inches.Values) { ["Chassis/Rear/FuelLevel"] = "10.6 gal" } }));
        Assert.Null(Route.SameFuel(inches, inches with { Values = new Dictionary<string, string>(inches.Values) { ["Chassis/Rear/FuelLevel"] = "12.9 gal" } }));
    }

    [Fact]
    public void Where_nobody_knows_what_a_higher_number_does_the_name_only_says_up_or_down()
    {
        var facts = Facts with { Settings = [new("abs", "ABS", Direction.Unknown, default, 1, 1, 12, 0, "")] };
        Assert.Equal(["ABS: 1 step up", "ABS: 1 step down", "ABS: 1 step up", "ABS: 1 step down"], from car in (CarFacts?[])[null, facts] from up in (int[])[1, -1] select Recipes.Make(Gt3(), "abs", up, car)!.Name);
    }

    [Fact]
    public void Lmu_changes_go_by_clicks_and_know_that_the_brake_bias_runs_backwards()
    {
        var forward = Recipes.Make(Lmu(), "brake-bias", 1, null)!;
        Assert.True(forward.Sheet.Positions["CONTROLS/RearBrake"].Now < 8);
        Assert.Equal("Brake bias: 1 step more to the front", forward.Name);
        Assert.Equal(("P1 (soft)", "P2"), Recipes.Make(Lmu(), "rear-bar", 1, null)!.Changes[0] is var softer ? (softer.From, softer.To) : default);        // the word belongs to the old one
        var bar = Recipes.Make(Lmu(), "front-bar", 1, null)!;
        Assert.Equal((4, "P4"), (bar.Sheet.Positions["SUSPENSION/FrontAntiSway"].Now, bar.Changes[0].To));
    }

    [Theory]
    [InlineData("FRONTLEFT/SlowBump", "B21", "front-slow-bump", "1 click up")]        // some cars count their dampers backwards: B20 or B22, nobody knows
    [InlineData("SUSPENSION/RearAntiSway", "Detached", "rear-bar", "1 click up")]
    [InlineData("CONTROLS/RearBrake", "55.0:45.0", "brake-bias", "1 click down")]     // the other half of it would stay as it was
    [InlineData("FRONTLEFT/Spring", "220 N/mm", "front-spring", "1 click up")]        // how large a step is nobody has said
    [InlineData("REARWING/RW", "P7", "rear-wing", "P8")]
    public void In_lmu_only_a_certain_number_is_told_and_otherwise_the_clicks(string path, string label, string id, string told)
    {
        var idea = Recipes.Make(Lmu(changes: (path, label, 9)), id, 1, null)!;
        Assert.Equal((label, told), (idea.Changes[0].From, idea.Changes[0].To.Replace("3 clicks", "1 click", StringComparison.Ordinal)));
    }

    [Fact]
    public void Below_the_first_step_of_lmu_comes_something_else()
    {
        // Under "P1" the bar is detached, and "P0" stands nowhere in the garage.
        Assert.Equal(("P1 (soft)", "1 click down", "1 step softer"), Recipes.Make(Lmu() with { CarPath = "demogt3" }, "rear-bar", -1, Facts)!.Changes[0] is var bar ? (bar.From, bar.To, bar.Words) : default);
        Assert.Equal("P1", Recipes.Make(Lmu(changes: ("SUSPENSION/RearAntiSway", "P3", 3)), "rear-bar", -1, Facts)!.Changes[0].To);
        // Without traction control it is another car.
        Assert.Null(Recipes.Make(Lmu(changes: ("CONTROLS/TractionControlMap", "1", 1)), "traction-control", -1, null));
        Assert.Equal("1", Recipes.Make(Lmu(changes: ("CONTROLS/TractionControlMap", "2", 2)), "traction-control", -1, null)!.Changes[0].To);
    }

    [Fact]
    public void Nothing_goes_below_zero_that_has_no_other_side()
    {
        Assert.Equal("about 0 Nm", Less("10 Nm"));
        Assert.Null(Less("0 Nm"));
        Assert.Equal("about -0.4 mm", Recipes.Make(Gt3(changes: ("Chassis/FrontBrakes/TotalToeIn", "0.0 mm")), "front-toe", -1, null)!.Changes[0].To);

        static string? Less(string preload) => Recipes.Make(Gt3(changes: ("Chassis/GearsDifferential/DiffPreload", preload)), "diff-preload", -1, null)?.Changes[0].To;
    }

    [Fact]
    public void Clicks_go_one_by_one_and_are_certain_on_a_car_that_nobody_knows() =>
        Assert.Equal(("6 clicks", "9 clicks", 3f), Recipes.Make(Gt3(), "front-slow-bump", 1, null)!.Changes[0] is var change ? (change.From, change.To, change.Steps) : default);

    [Fact]
    public void The_steps_of_a_plan_say_what_to_change_on_the_way_there_and_back_and_everybody_has_the_same_fuel()
    {
        var change = Recipes.Make(First.Sheet, "rear-wing", 1, Facts)!;
        var other = Setup("shop", ("Chassis/Rear/FuelLevel", "104.0 L"), ("Chassis/Rear/ArbBlades", "4"));
        var plan = TestPlanner.Plan(First, [change, other], 60, thorough: false, 100, 0.35).Plan;
        Assert.Empty(plan.Steps[0].Changes);
        Assert.Equal(["7 degrees > 8 degrees", "66.0 mm > 70.5 mm"], plan.Steps[1].Changes.Select(step => $"{step.From} > {step.To}"));
        Assert.Equal(["8 degrees > 7 degrees", "70.5 mm > 66.0 mm"], plan.Steps[2].Changes.Select(step => $"{step.From} > {step.To}"));
        Assert.Equal(["104.0 L > 50.0 L"], plan.Steps[3].Changes.Select(step => $"{step.From} > {step.To}"));
        Assert.Equal("shop", plan.Steps[3].Setup);
    }
}
