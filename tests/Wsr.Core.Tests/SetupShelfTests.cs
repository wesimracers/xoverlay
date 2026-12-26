using System.Reflection;
using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Setup;

namespace Wsr.Core.Tests;

public sealed class SetupShelfTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 20, 0, 0, TimeSpan.Zero);
    private readonly MemoryKnowledge _knowledge = new();
    private readonly SetupShelf _shelf;

    public SetupShelfTests() => _shelf = new SetupShelf(_knowledge, new StageCars(SetupStage.Facts));

    private ShelfSetup Take(SetupSheet sheet, ShelfSetup? before = null, int minute = 0) => _shelf.Take(Sim.IRacing, sheet, before, "2026.12.16.02", Now.AddMinutes(minute))!;

    private SetupOrigin OriginOf(SetupSheet sheet) => ((ISetupShelf)_shelf).OriginOf(sheet);

    [Fact]
    public void Nothing_is_known_about_a_new_setup_until_somebody_says_it()
    {
        var setup = Take(SetupStage.Gt3("downloaded"));
        Assert.Equal(SetupOrigin.Unknown, OriginOf(setup.Sheet));
        Assert.True(_shelf.ForAi(setup.Sheet).IsRestricted);
        _shelf.Tell(Sim.IRacing, "demogt3", setup.Print, SetupOrigin.Own);
        Assert.False(_shelf.ForAi(setup.Sheet).IsRestricted);
        Assert.Equal(SetupOrigin.Own, OriginOf(SetupStage.Gt3("the same under another name")));
    }

    [Fact]
    public void In_a_fixed_session_the_setup_is_that_of_the_series_also_when_it_is_loaded_later()
    {
        Take(SetupStage.Gt3("fixed") with { Origin = SetupOrigin.Series });
        Assert.Equal(SetupOrigin.Series, OriginOf(SetupStage.Gt3("my copy of it")));
    }

    [Fact]
    public void What_the_game_delivers_is_open_from_the_start() =>
        Assert.False(_shelf.ForAi(Take(SetupStage.Gt3("baseline") with { Origin = SetupOrigin.Game }).Sheet).IsRestricted);

    [Fact]
    public void Every_change_in_the_garage_inherits_the_origin_step_by_step_until_nothing_is_left_of_the_original()
    {
        var setup = Take(SetupStage.Gt3("shop"));
        _shelf.Tell(Sim.IRacing, "demogt3", setup.Print, SetupOrigin.Bought);
        (string, string)[] changes = [("Chassis/Rear/ArbBlades", "1"), ("Chassis/FrontBrakes/ArbBlades", "7"), ("Chassis/Rear/RearWingAngle", "3 degrees"), ("Chassis/GearsDifferential/DiffPreload", "20 Nm"), ("Chassis/LeftFront/SpringRate", "300 N/mm"),
            ("Chassis/RightFront/SpringRate", "300 N/mm"), ("Chassis/LeftRear/SpringRate", "300 N/mm"), ("Chassis/RightRear/SpringRate", "300 N/mm"), ("Dampers/FrontDampers/LowSpeedCompressionDamping", "1 clicks"), ("Chassis/FrontBrakes/BrakePads", "High")];
        for (var i = 1; i <= changes.Length; i++) setup = Take(SetupStage.Gt3("shop", i + 1, changes[..i]), before: setup, minute: i);
        Assert.Equal(SetupOrigin.Bought, OriginOf(setup.Sheet));
        // Saved under a harmless name it is still the same content.
        Assert.Equal(SetupOrigin.Bought, OriginOf(SetupStage.Gt3("mine", 1, changes)));
    }

    [Fact]
    public void A_copy_that_was_changed_while_we_were_not_looking_is_recognised_as_bought()
    {
        var shop = Take(SetupStage.Gt3("shop"));
        _shelf.Tell(Sim.IRacing, "demogt3", shop.Print, SetupOrigin.Bought);
        var own = Take(SetupStage.Gt3("all mine", 1, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/LeftRear/ToeIn", "+1.2 mm"), ("Chassis/RightRear/ToeIn", "+1.2 mm")), minute: 5);
        Assert.Equal(SetupOrigin.Bought, OriginOf(own.Sheet));
        Assert.True(_shelf.ForAi(own.Sheet).IsRestricted);
    }

    [Fact]
    public void A_setup_that_is_only_a_little_like_an_open_one_stays_closed()
    {
        Take(SetupStage.Gt3("baseline") with { Origin = SetupOrigin.Game });
        var other = Take(SetupStage.Gt3("found somewhere", 1, ("Chassis/Rear/ArbBlades", "1"), ("Chassis/FrontBrakes/ArbBlades", "7"), ("Chassis/Rear/RearWingAngle", "3 degrees"), ("Chassis/GearsDifferential/DiffPreload", "20 Nm")), minute: 5);
        Assert.Equal(SetupOrigin.Unknown, OriginOf(other.Sheet));
    }

    [Fact]
    public void A_bought_setup_that_looks_like_the_games_own_is_not_opened_together_with_it()
    {
        // Shops start from the game's own setup too, and here both were seen before the driver has said anything.
        var game = Take(SetupStage.Gt3("baseline"));
        var shop = Take(SetupStage.Gt3("shop race", 1, ("Chassis/Rear/ArbBlades", "1"), ("Chassis/FrontBrakes/ArbBlades", "7"), ("Chassis/GearsDifferential/DiffPreload", "20 Nm")), minute: 1);
        _shelf.Tell(Sim.IRacing, "demogt3", game.Print, SetupOrigin.Game);
        Assert.Equal(SetupOrigin.Unknown, OriginOf(shop.Sheet));
        Assert.True(_shelf.ForAi(shop.Sheet).IsRestricted);
        // Also not when the first one goes away.
        _shelf.Remove(Sim.IRacing, "demogt3", game.Print);
        Assert.Equal(SetupOrigin.Unknown, OriginOf(shop.Sheet));
        // The other way round it follows: what looks like a bought one was made from it.
        _shelf.PutBack(Sim.IRacing, "demogt3", game with { Told = SetupOrigin.Bought });
        var copy = Take(SetupStage.Gt3("my race", 1, ("Chassis/Rear/ArbBlades", "2"), ("Chassis/GearsDifferential/DiffPreload", "40 Nm")), minute: 2);
        Assert.Equal(SetupOrigin.Bought, OriginOf(copy.Sheet));
    }

    [Fact]
    public void Another_file_with_the_name_of_an_open_setup_is_not_taken_for_a_changed_copy()
    {
        var own = Take(SetupStage.Gt3("race"));
        _shelf.Tell(Sim.IRacing, "demogt3", own.Print, SetupOrigin.Own);
        (string, string)[] others = [("Chassis/Rear/ArbBlades", "1"), ("Chassis/FrontBrakes/ArbBlades", "7"), ("Chassis/Rear/RearWingAngle", "3 degrees"), ("Chassis/GearsDifferential/DiffPreload", "20 Nm"), ("Chassis/LeftFront/SpringRate", "300 N/mm"), ("Chassis/RightFront/SpringRate", "300 N/mm"),
            ("Chassis/LeftRear/SpringRate", "300 N/mm"), ("Chassis/RightRear/SpringRate", "300 N/mm"), ("Dampers/FrontDampers/LowSpeedCompressionDamping", "1 clicks"), ("Chassis/FrontBrakes/BrakePads", "High"), ("Chassis/LeftRear/Camber", "-1.0 deg"), ("Chassis/RightRear/Camber", "-1.0 deg")];
        Assert.Equal(SetupOrigin.Unknown, OriginOf(Take(SetupStage.Gt3("race", 1, others), before: own, minute: 1).Sheet));
        // Some changes at once are normal: LMU only shows them when the car leaves the garage.
        Assert.Equal(SetupOrigin.Own, OriginOf(Take(SetupStage.Gt3("race", 1, others[..5]), before: own, minute: 2).Sheet));
    }

    [Fact]
    public void Two_setups_without_a_name_have_nothing_to_do_with_each_other()
    {
        // LMU does not say which file is on the car, and a file that was deleted has no name any more.
        var own = Take(SetupStage.Lmu(""));
        _shelf.Tell(Sim.IRacing, "demolmu", own.Print, SetupOrigin.Own);
        var other = Take(SetupStage.Lmu("", 2, ("REARWING/RW", "7.9 deg", 19), ("SUSPENSION/FrontAntiSway", "P5", 5), ("DRIVELINE/DiffPreload", "80 Nm", 16)), before: own with { Laps = 3 }, minute: 1);
        Assert.InRange(SetupShelf.Alike(own.Sheet, other.Sheet), 0.8f, 0.9f);
        Assert.Equal(SetupOrigin.Unknown, OriginOf(other.Sheet));
        Assert.True(_shelf.ForAi(other.Sheet).IsRestricted);
    }

    [Fact]
    public void The_content_from_before_is_not_the_games_own_because_the_name_is_already_the_next_ones()
    {
        var shop = Take(SetupStage.Gt3("shop"));
        // The driver loads the game's own setup, and its name is there a moment before its values.
        Take(SetupStage.Gt3("baseline") with { Origin = SetupOrigin.Game }, before: shop, minute: 1);
        Assert.Equal(SetupOrigin.Unknown, OriginOf(shop.Sheet));
        Assert.Equal(SetupOrigin.Game, OriginOf(Take(SetupStage.Gt3("baseline", 2, ("Chassis/Rear/ArbBlades", "1")) with { Origin = SetupOrigin.Game }, before: shop, minute: 2).Sheet));
    }

    [Fact]
    public void When_the_driver_marks_a_setup_everything_made_from_it_follows()
    {
        var first = Take(SetupStage.Gt3("race"));
        var second = Take(SetupStage.Gt3("race", 2, ("Chassis/Rear/ArbBlades", "4")), before: first, minute: 1);
        var third = Take(SetupStage.Gt3("race", 3, ("Chassis/Rear/ArbBlades", "5")), before: second, minute: 2);
        _shelf.Tell(Sim.IRacing, "demogt3", first.Print, SetupOrigin.Bought);
        Assert.Equal(SetupOrigin.Bought, OriginOf(third.Sheet));
        _shelf.Tell(Sim.IRacing, "demogt3", first.Print, SetupOrigin.Own);
        Assert.Equal(SetupOrigin.Own, OriginOf(third.Sheet));
        // Going back to the start closes the chain to a ring. That must not hang or lose the origin.
        _shelf.AddLaps(Sim.IRacing, "demogt3", third.Print, 3);
        Take(SetupStage.Gt3("race", 4), before: third with { Laps = 3 }, minute: 3);
        Assert.Equal(SetupOrigin.Own, OriginOf(third.Sheet));
    }

    [Fact]
    public void A_removed_setup_leaves_its_origin_to_its_copies()
    {
        var first = Take(SetupStage.Gt3("shop"));
        _shelf.Tell(Sim.IRacing, "demogt3", first.Print, SetupOrigin.Bought);
        var second = Take(SetupStage.Gt3("shop", 2, ("Chassis/Rear/ArbBlades", "4")), before: first, minute: 1);
        _shelf.Remove(Sim.IRacing, "demogt3", first.Print);
        Assert.Equal(SetupOrigin.Bought, OriginOf(second.Sheet));
    }

    [Fact]
    public void The_shelf_survives_a_restart_and_never_grows_without_end()
    {
        var bought = Take(SetupStage.Gt3("shop"));
        _shelf.Tell(Sim.IRacing, "demogt3", bought.Print, SetupOrigin.Bought);
        _shelf.AddLaps(Sim.IRacing, "demogt3", bought.Print, 12);
        for (var i = 0; i < 80; i++) Take(SetupStage.Gt3("tinkering", i, ("Chassis/LeftFront/SpringRate", $"{100 + i} N/mm")), minute: i + 1);
        var again = new SetupShelf(_knowledge, NoCars.Instance).Of(Sim.IRacing, "demogt3");
        Assert.Equal(40, again.Count);
        Assert.Equal("Chassis/LeftFront/SpringRate=179 N/mm", $"Chassis/LeftFront/SpringRate={again[0].Sheet.Values["Chassis/LeftFront/SpringRate"]}");
        // The driven one is kept although it is the oldest, with its laps and its origin.
        Assert.Equal((12, SetupOrigin.Bought), again.Where(setup => setup.Name == "shop").Select(setup => (setup.Laps, setup.Told)).Single());
    }

    [Fact]
    public void Steps_that_nobody_has_driven_are_forgotten_on_the_way_to_the_next_one()
    {
        var file = Take(SetupStage.Gt3("race"));
        _shelf.Tell(Sim.IRacing, "demogt3", file.Print, SetupOrigin.Bought);
        var setup = file;
        for (var blades = 1; blades <= 7; blades++)
            if (blades != 3) setup = Take(SetupStage.Gt3("race", blades, ("Chassis/Rear/ArbBlades", $"{blades}")), before: setup, minute: blades);
        Assert.Equal(["7", "3"], Blades());
        Assert.Equal(SetupOrigin.Bought, OriginOf(setup.Sheet));
        // One that was driven stays, and so does one with a name of its own.
        _shelf.AddLaps(Sim.IRacing, "demogt3", setup.Print, 5);
        setup = Take(SetupStage.Gt3("race", 8, ("Chassis/Rear/ArbBlades", "6")), before: setup with { Laps = 5 }, minute: 8);
        setup = Take(SetupStage.Gt3("race softer", 9, ("Chassis/Rear/ArbBlades", "5")), before: setup, minute: 9);
        Take(SetupStage.Gt3("race softer", 10), before: setup, minute: 10);           // and back to the file
        Assert.Equal(["3", "6", "7"], Blades());

        IEnumerable<string> Blades() => _shelf.Of(Sim.IRacing, "demogt3").Select(entry => entry.Sheet.Values["Chassis/Rear/ArbBlades"]);
    }

    [Fact]
    public void Several_setups_of_one_file_name_say_what_is_different()
    {
        var first = Take(SetupStage.Gt3("race"));
        var bar = Take(SetupStage.Gt3("race", 2, ("Chassis/Rear/ArbBlades", "5")), before: first with { Laps = 3 }, minute: 1);
        var more = Take(SetupStage.Gt3("race", 3, ("Chassis/Rear/ArbBlades", "5"), ("Chassis/InCarAdjustments/AbsSetting", "6 (ABS)"), ("Chassis/GearsDifferential/DiffPreload", "60 Nm")), before: bar with { Laps = 3 }, minute: 2);
        var two = Take(SetupStage.Gt3("race", 4, ("Chassis/InCarAdjustments/AbsSetting", "6 (ABS)"), ("Chassis/LeftFront/SpringRate", "250 N/mm"), ("Chassis/RightFront/SpringRate", "250 N/mm")), before: more with { Laps = 3 }, minute: 3);
        var also = Take(SetupStage.Gt3("race", 5, ("Chassis/Rear/ArbBlades", "1"), ("Chassis/InCarAdjustments/AbsSetting", "3 (ABS)"), ("Chassis/GearsDifferential/DiffPreload", "40 Nm")), before: two with { Laps = 3 }, minute: 4);
        var titles = SetupShelf.Titles([first, bar, more, two, also]);
        Assert.Equal(["race", "race, rear anti-roll bar 5", "race, 3 changes", "race, front spring 250 N/mm, ABS 6 (ABS)", "race, 3 changes (2)"], new[] { first, bar, more, two, also }.Select(setup => titles[setup.Print]));
        // Towards an AI a closed setup is not used to describe an open one.
        _shelf.Tell(Sim.IRacing, "demogt3", first.Print, SetupOrigin.Bought);
        _shelf.Tell(Sim.IRacing, "demogt3", bar.Print, SetupOrigin.Own);
        Assert.Equal("race", _shelf.ForAi(bar.Sheet).Label);
    }

    // ---- what may leave this PC ----

    private const string Secret = "SECRET";

    [Fact]
    public void Nothing_of_a_restricted_setup_reaches_the_view_for_an_ai_not_even_a_difference()
    {
        var open = Take(SetupStage.Gt3("baseline") with { Origin = SetupOrigin.Game });
        var closed = Take(SetupStage.Gt3($"{Secret}_Shop_Race", 1, ("Chassis/Rear/ArbBlades", $"{Secret} 7"), ("Chassis/FrontBrakes/BrakePads", Secret), ("Chassis/Rear/RearWingAngle", "3 degrees"), ("Chassis/GearsDifferential/DiffPreload", "20 Nm")), minute: 1);
        foreach (var origin in (SetupOrigin[])[SetupOrigin.Unknown, SetupOrigin.Bought])
        {
            _shelf.Tell(Sim.IRacing, "demogt3", closed.Print, origin);
            var view = _shelf.ForAi(closed.Sheet);
            Assert.Empty(view.Settings);
            Assert.DoesNotContain(Secret, JsonSerializer.Serialize(view), StringComparison.Ordinal);
            Assert.Null(_shelf.ChangesForAi(open.Sheet, closed.Sheet));
            Assert.Null(_shelf.ChangesForAi(closed.Sheet, open.Sheet));
        }
        Assert.Equal("bought setup 1", _shelf.ForAi(closed.Sheet).Label);

        _shelf.BoughtAllowed = true;
        Assert.Contains(Secret, JsonSerializer.Serialize(_shelf.ForAi(closed.Sheet)), StringComparison.Ordinal);
        Assert.NotNull(_shelf.ChangesForAi(open.Sheet, closed.Sheet));
    }

    [Fact]
    public void A_setup_the_shelf_has_never_seen_is_restricted() => Assert.True(_shelf.ForAi(SetupStage.Prototype(Secret)).IsRestricted);

    [Fact]
    public void Tyre_pressures_are_never_told_to_an_ai()
    {
        var one = Take(SetupStage.Gt3("baseline") with { Origin = SetupOrigin.Game });
        var two = Take(SetupStage.Gt3("baseline", 2, ("TiresAero/LeftFront/StartingPressure", "145 kPa")) with { Origin = SetupOrigin.Game }, before: one, minute: 1);
        Assert.DoesNotContain(_shelf.ForAi(one.Sheet).Settings, setting => setting.Id.Contains("pressure", StringComparison.Ordinal) && setting.Id != "brake-pressure");
        Assert.Empty(_shelf.ChangesForAi(one.Sheet, two.Sheet)!);
        // The driver himself sees them in a comparison.
        Assert.Equal("138 kPa", Assert.Single(SetupDifference.Between(one.Sheet, two.Sheet, null)).From);
    }

    [Fact]
    public void An_open_difference_says_which_way_it_goes_on_this_car()
    {
        // On this car a lower number is a stiffer front bar. Without that an AI would guess, and guess wrong.
        var one = Take(SetupStage.Gt3("baseline") with { Origin = SetupOrigin.Game });
        var two = Take(SetupStage.Gt3("mine", 1, ("Chassis/FrontBrakes/ArbBlades", "2"), ("Chassis/Rear/RearWingAngle", "8 degrees"), ("TiresAero/AeroBalanceCalc/RearWingAngle", "8 degrees")), minute: 1);
        _shelf.Tell(Sim.IRacing, "demogt3", two.Print, SetupOrigin.Own);
        Assert.Equal(["Rear wing: 1 step more wing", "Front anti-roll bar: 2 steps stiffer"], _shelf.ChangesForAi(one.Sheet, two.Sheet)!.Select(change => $"{change.Name}: {change.Words}"));
    }

    /// <summary>The engineer is another project and sees public members only. None of them may give out a sheet with its values, or a difference that was not checked.</summary>
    [Fact]
    public void Other_projects_find_no_way_to_the_values()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        Assert.DoesNotContain(typeof(SetupSheet).GetProperties(BindingFlags.Public | BindingFlags.Instance), property => property.Name is "Values" or "Positions" or "Name");
        Assert.DoesNotContain(typeof(SetupSheet).GetMethods(BindingFlags.Public | BindingFlags.Instance), method => method.Name == "Deconstruct");
        Assert.DoesNotContain(Secret, SetupStage.Gt3($"{Secret} shop", 1, ("Chassis/Rear/ArbBlades", Secret)).ToString(), StringComparison.Ordinal);

        // Differences come out in these places, all of them behind the shelf. Asked, InTheCar and AtTheStop have no values in them, a DialTurn only the numbers that the game shows in the cockpit, and what is made for the screen is no difference any more: its type fits only on the card.
        var ways = typeof(SetupSheet).Assembly.GetExportedTypes().SelectMany(type => type.GetMembers(all).Where(IsPublic).Where(member => Shows(member, typeof(SettingChange)) || Shows(member, typeof(TestStep)) || Shows(member, typeof(TestPlan)) || Shows(member, typeof(SettingForAi)))
            .Select(member => $"{type.Name}.{member.Name}")).Where(name => !name.Contains("Equals", StringComparison.Ordinal) && !name.Contains("Clone", StringComparison.Ordinal) && !name.Contains(".ctor", StringComparison.Ordinal) && !name.Contains("get_", StringComparison.Ordinal)
            && !name.Contains("set_", StringComparison.Ordinal) && !name.Contains("Deconstruct", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
        Assert.Equal(["DialTurn.Change", "PlanForAi.Plan", "ResultForAi.Changes", "SetupForAi.Settings", "SetupLab.Asked", "SetupLab.AtTheStop", "SetupLab.InTheCar", "TestForAi.Also", "TestForAi.Kept", "TestForAi.ToDo", "TestPlan.Steps", "TestStep.Changes", "TriedForAi.Changes"], ways);

        static bool IsPublic(MemberInfo member) => member switch { MethodInfo method => method.IsPublic, PropertyInfo property => property.GetMethod?.IsPublic == true, FieldInfo field => field.IsPublic, _ => false };

        static bool Shows(MemberInfo member, Type type) => (member switch { MethodInfo method => method.ReturnType, PropertyInfo property => property.PropertyType, FieldInfo field => field.FieldType, _ => typeof(void) }) is var shown
            && Holds(shown, type);

        static bool Holds(Type shown, Type type) => shown == type || shown.GetElementType() == type || shown.GetGenericArguments().Any(part => Holds(part, type));
    }

    // ---- learned from the garage ----

    [Fact]
    public void Steps_are_learned_from_the_setups_of_this_season()
    {
        foreach (var (rate, i) in ((string, int)[])[("230 N/mm", 0), ("250 N/mm", 1), ("240 N/mm", 2), ("300 N/mm", 3)]) Take(SetupStage.Gt3("race", i, ("Chassis/LeftFront/SpringRate", rate), ("Chassis/RightFront/SpringRate", rate)), minute: i);
        Assert.Equal(10, SetupShelf.LearnedSteps(_shelf.Of(Sim.IRacing, "demogt3"))["front-spring"]);
    }

    [Fact]
    public void An_update_that_changes_the_garage_is_noticed()
    {
        var old = SetupStage.Gt3("race");
        _shelf.Take(Sim.IRacing, old, null, "2026.09.08.02", Now.AddDays(-60));
        var values = new Dictionary<string, string>(old.Values) { ["Chassis/Front/HeaveSpring"] = "120 N/mm" };
        values.Remove("Dampers/RearDampers/LowSpeedReboundDamping");
        var now = Take(new SetupSheet("demogt3", "race", 1, values));
        var (more, gone) = SetupShelf.GarageNews(_shelf.Of(Sim.IRacing, "demogt3"), now);
        Assert.Equal(["Front heave spring"], more);
        Assert.Equal(["Rear slow rebound"], gone);
        // A patch in the middle of a season changes nothing.
        Assert.Empty(SetupShelf.GarageNews([now with { Build = "2027.01.12.01" }, now], now with { Build = "2027.01.12.01" }).New);
        // With the next setup of the new season it is no news any more.
        var next = Take(new SetupSheet("demogt3", "race 2", 1, new Dictionary<string, string>(values) { ["Chassis/Rear/ArbBlades"] = "1" }), minute: 1);
        Assert.Empty(SetupShelf.GarageNews(_shelf.Of(Sim.IRacing, "demogt3"), next).New);
    }

    [Fact]
    public void In_LMU_a_setting_at_its_lowest_position_is_not_taken_for_a_missing_one()
    {
        _shelf.Take(Sim.LeMansUltimate, SetupStage.Lmu("race", 1, ("SUSPENSION/RearAntiSway", "Detached", 0)), null, "1.4.2", Now.AddDays(-30));
        var now = _shelf.Take(Sim.LeMansUltimate, SetupStage.Lmu("race"), null, "1.5.0.2", Now)!;
        var (more, gone) = SetupShelf.GarageNews(_shelf.Of(Sim.LeMansUltimate, "demolmu"), now);
        Assert.Empty(more.Concat(gone));
    }

    [Fact]
    public void Heights_that_move_with_the_fuel_teach_no_step()
    {
        foreach (var (height, i) in ((string, int)[])[("50.0 mm", 0), ("50.7 mm", 1), ("52.0 mm", 2), ("53.3 mm", 3), ("49.5 mm", 4)]) Take(SetupStage.Gt3("race", i, ("Chassis/LeftFront/RideHeight", height), ("Chassis/RightFront/RideHeight", height)), minute: i);
        Assert.DoesNotContain("front-ride-height", SetupShelf.LearnedSteps(_shelf.Of(Sim.IRacing, "demogt3")).Keys);
    }
}
