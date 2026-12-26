using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class CarsTests : WithFolder
{
    private static readonly CarLibrary Ours = new();
    private static readonly List<CarFacts> All = [.. Ours.All];

    private static CarFacts Car(string path) => Ours.Find(path)!;

    private static SettingFacts Setting(CarFacts car, string id) => car.Settings.Single(setting => setting.Id == id);

    private CarLibrary WithOwn(string json)
    {
        var file = Path.Combine(_folder, "my-cars.json");
        File.WriteAllText(file, json);
        return new CarLibrary(file);
    }

    // ---- our own data ----

    /// <summary>iRacing lets the crew change more than fuel and tyres. Of some of these settings nothing else is written down, and the garage shows them all the same.</summary>
    [Theory]
    [InlineData("ferrari296gt3", "rear-wing front-bar rear-bar")]
    [InlineData("porsche992cup", "rear-wing front-bar rear-bar")]
    [InlineData("porsche9922cup", "rear-wing front-bar rear-bar")]
    [InlineData("bmwm8gte", "front-bar rear-bar")]
    [InlineData("dallarap217", "rear-wing dive-planes")]
    [InlineData("bmwm4gt4", "")]
    public void What_the_crew_can_change_at_a_stop_is_known(string car, string settings) => Assert.Equal(settings, string.Join(' ', new CarLibrary().Find(car)!.InPits));

    [Fact]
    public void Our_own_facts_have_no_mistake_in_their_form()
    {
        Assert.Empty(Ours.Problems);
        Assert.True(All.Count > 100);
        var paths = All.SelectMany(car => car.Paths).ToList();
        Assert.Equal(paths.Count, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var car in All)
        {
            Assert.All(car.Paths, path => Assert.Same(car, Ours.Find(path)));
            Assert.False(string.IsNullOrEmpty(car.Class), car.Name);
            Assert.True(float.IsNaN(car.Wheelbase) || car.Wheelbase is > 1.8f and < 3.8f, car.Name);
            Assert.True(car.ManualUrl.Length == 0
                || (car.ManualUrl.StartsWith("https://s100.iracing.com/", StringComparison.Ordinal) && car.ManualUrl.EndsWith(".pdf", StringComparison.Ordinal)), car.Name);
            Assert.All(car.Dials.Values, id => Assert.Contains(car.Settings, setting => setting.Id == id));
            Assert.All(car.Settings, setting => Assert.True(setting.Name.Length > 0 && setting.Effect.EndsWith('.'), $"{car.Name}, {setting.Id}"));
        }
    }

    /// <summary>Laps from before that month are no measure for the car of today.</summary>
    [Theory]
    [InlineData("amvantageevogt3", "2025.06")]      // the tyres of the whole class
    [InlineData("bmwm4gt3", "2025.09")]
    [InlineData("porsche992rgt3", "2026.12")]
    [InlineData("fordmustanggt4", "2026.12")]
    [InlineData("porsche963gtp", "")]
    public void It_is_known_since_when_a_car_has_its_tyres_and_its_suspension(string path, string month) => Assert.Equal(month, Car(path).RebuiltIn);

    [Theory]
    [InlineData("GTP", 6), InlineData("LMP2", 2), InlineData("LMP3", 5), InlineData("GT3", 12), InlineData("GT4", 7), InlineData("Hypercar", 14), InlineData("LMGT3", 10)]
    public void Every_class_of_an_endurance_race_is_covered(string name, int least) => Assert.True(All.Count(car => car.Class == name) >= least);

    [Fact]
    public void Nobody_hears_advice_about_tyre_pressures()
    {
        Assert.DoesNotContain(All.SelectMany(car => car.Settings), setting => setting.Id.Contains("tyre", StringComparison.Ordinal));
        var texts = All.SelectMany(car => car.Notes.Concat(car.Settings.SelectMany(setting => (string[])[setting.Name, setting.Effect, setting.Note])));
        Assert.DoesNotContain(texts, text => text.Contains("tyre pressure", StringComparison.OrdinalIgnoreCase)
            || text.Contains("psi", StringComparison.Ordinal) || text.Contains("kPa", StringComparison.Ordinal));
    }

    [Fact]
    public void Where_the_direction_is_unknown_nothing_is_said_about_the_balance()
    {
        foreach (var setting in All.SelectMany(car => car.Settings).Where(setting => setting.Amount == Direction.Unknown)) Assert.Equal(default, setting.MoreOversteer);
        // There is no manual for this car, so its anti-roll bars may count either way.
        Assert.Equal(Direction.Unknown, Setting(Car("ferrari499p"), "rear-bar").Amount);
    }

    [Theory]
    [InlineData("mercedesamgevogt3", "traction-control", Direction.HigherIsLess)]
    [InlineData("ferrari296gt3", "traction-control", Direction.HigherIsMore)]
    [InlineData("amvantageevogt3", "front-bar", Direction.HigherIsLess)]
    [InlineData("amvantageevogt3", "rear-bar", Direction.HigherIsMore)]
    [InlineData("chevyvettez06rgt3", "rear-bar", Direction.HigherIsLess)]
    [InlineData("porsche992rgt3", "front-slow-bump", Direction.HigherIsLess)]
    [InlineData("acuransxevo22gt3", "front-slow-bump", Direction.HigherIsMore)]
    [InlineData("mclaren720sgt3", "front-bar", Direction.Unknown)]
    [InlineData("acuraarx06gtp", "front-heave-perch", Direction.HigherIsLess)]
    [InlineData("Lexus RC F LMGT3", "front-slow-bump", Direction.HigherIsMore)]
    [InlineData("Lamborghini Huracan LMGT3 Evo", "front-slow-bump", Direction.Unknown)]
    public void The_same_dial_counts_up_on_one_car_and_down_on_the_next(string car, string id, Direction higher) => Assert.Equal(higher, Setting(Car(car), id).Amount);

    [Fact]
    public void A_dial_that_counts_backwards_also_turns_round_what_it_does_to_the_balance()
    {
        // A stiffer front bar always means understeer. On the Aston the higher number is the softer bar.
        Assert.Equal(Direction.HigherIsMore, Setting(Car("amvantageevogt3"), "front-bar").MoreOversteer.Middle);
        Assert.Equal(Direction.HigherIsLess, Setting(Car("fordmustanggt3"), "front-bar").MoreOversteer.Middle);
    }

    [Fact]
    public void An_anti_roll_bar_whose_numbers_jump_is_listed_from_soft_to_stiff() =>
        Assert.Equal(["1 2 3 4 7 5 6", "1 2 3 4 5 7 6"], new[] { "front-bar", "rear-bar" }.Select(id => string.Join(' ', Setting(Car("porsche9922cup"), id).Choices)));

    [Fact]
    public void A_differential_calms_a_GTP_car_on_the_throttle_and_stirs_up_a_GT3_car()
    {
        Assert.Equal(Direction.HigherIsLess, Setting(Car("bmwlmdh"), "diff-preload").MoreOversteer.Exit);
        Assert.Equal(Direction.HigherIsMore, Setting(Car("bmwm4gt3"), "diff-preload").MoreOversteer.Exit);
        // The manual says both on different pages.
        Assert.Equal(Direction.Unknown, Setting(Car("dallarap217"), "diff-preload").MoreOversteer.Exit);
    }

    [Fact]
    public void The_wing_is_tested_first_and_the_order_of_the_manual_stays_beside_it()
    {
        foreach (var car in All.Where(car => car.TestOrder.Contains("rear-wing"))) Assert.Equal("rear-wing", car.TestOrder[0]);
        Assert.Equal("front-heave-spring", Car("cadillacvseriesrgtp").ManualOrder[0]);
        Assert.Equal("front-torsion-turns", Car("dallarap217").ManualOrder[0]);
        Assert.Empty(Car("ferrari296gt3").ManualOrder);
    }

    [Fact]
    public void One_more_wing_on_the_LMP2_is_not_simply_the_opposite_of_one_less()
    {
        var rule = Car("dallarap217").Wing!;
        Assert.Equal((-3, 3.5f, 2, -5), (rule.FrontPerStepUp, rule.RearPerStepUp, rule.FrontPerStepDown, rule.RearPerStepDown));
        Assert.True(rule.Checked);
        // The aerodynamics of this car were changed after its manual was written.
        Assert.False(Car("ferrari296gt3").Wing!.Checked);
    }

    [Fact]
    public void Misleading_names_in_the_cockpit_are_known()
    {
        Assert.Equal(InCarControl.BrakeBiasMigration, Car("cadillacvseriesrgtp").ControlNames["dcABS"]);
        Assert.Equal(InCarControl.BrakeBiasTarget, Car("bmwlmdh").ControlNames["dcBrakeMisc"]);
        Assert.False(Car("ferrari499p").ControlNames.ContainsKey("dcBrakeMisc"));
        Assert.Empty(Car("bmwm4gt3").ControlNames);
        // The first traction control is the slip on most GTP cars, but the gain on the Acura.
        Assert.Equal("traction-control-slip", Car("porsche963gtp").Dials[InCarControl.TractionControl]);
        Assert.Equal("traction-control-gain", Car("acuraarx06gtp").Dials[InCarControl.TractionControl]);
        Assert.Equal(("stability-control", "engine-map"), (Car("bmwm4gt4").Dials[InCarControl.TractionControl], Car("bmwm4gt4").Dials[InCarControl.ThrottleShape]));
    }

    [Fact]
    public void A_wider_gap_on_the_LMP2_is_more_gap_and_lets_that_end_sink()
    {
        // Elsewhere this place holds a perch, whose number runs against the height.
        Assert.Equal((Direction.HigherIsMore, Direction.HigherIsMore), Heave("dallarap217", "front"));
        Assert.Equal((Direction.HigherIsMore, Direction.HigherIsLess), Heave("dallarap217", "rear"));
        Assert.Equal((Direction.HigherIsLess, Direction.HigherIsMore), Heave("ligierjsp320", "front"));

        static (Direction, Direction) Heave(string car, string end) => (Setting(Car(car), $"{end}-heave-perch").Amount, Setting(Car(car), $"{end}-heave-perch").MoreOversteer.Middle);
    }

    [Fact]
    public void What_an_update_has_changed_since_the_manual_is_no_longer_told()
    {
        // The manual still says "pit change only" and names no numbers. Release notes of June 2022, March 2023 and December 2024.
        var lmp2 = Car("dallarap217");
        Assert.Contains("power-steering", lmp2.InCockpit);
        Assert.Equal((1, 5, true), (Setting(lmp2, "power-steering").Min, Setting(lmp2, "power-steering").Max, Setting(lmp2, "power-steering").Checked));
        Assert.Equal((0.25f, true), (Setting(lmp2, "brake-bias").Step, Setting(lmp2, "brake-bias").Checked));
        // GT3 cars have no fuel saving maps since June 2023, and older cars of that class got new driver aids after their manuals.
        Assert.DoesNotContain(All.Where(car => car.Class == "GT3").SelectMany(car => car.Settings), setting => setting.Id == "engine-map");
        Assert.All((string[])["ferrari488gt3", "ferrarievogt3", "audir8gt3", "mercedesamggt3", "porsche911rgt3"], old => Assert.False(Setting(Car(old), "traction-control").Checked));
        // The pedal of this car was turned round in December 2023, the text of its manual was not.
        Assert.DoesNotContain("1 is linear", Setting(Car("lamborghinievogt3"), "throttle-shape").Effect, StringComparison.Ordinal);
    }

    [Fact]
    public void Whoever_knows_the_dials_of_a_car_also_knows_that_they_turn_while_driving() =>
        Assert.All(All.Where(car => car.Settings.Count is > 0 and < 10), car => Assert.NotEmpty(car.InCockpit));

    [Fact]
    public void Numbers_that_nobody_checked_say_so()
    {
        Assert.False(Setting(Car("bmwlmdh"), "rear-wing").Checked);
        // What a whole class has in common was looked up for one of its cars only.
        Assert.Equal((false, true), (Setting(Car("bmwlmdh"), "front-bar").Checked, Setting(Car("acuraarx06gtp"), "front-bar").Checked));
        Assert.True(Setting(Car("chevyvettez06rgt3"), "front-bar").Checked);
        Assert.Equal((0, 6), (Setting(Car("chevyvettez06rgt3"), "front-bar").Min, Setting(Car("chevyvettez06rgt3"), "front-bar").Max));
        // The car was rebuilt in September 2025, its manual was not.
        Assert.True(float.IsNaN(Setting(Car("bmwm4gt3"), "front-slow-bump").Max));
    }

    // ---- finding a car ----

    [Fact]
    public void An_iRacing_car_is_only_found_under_its_exact_name()
    {
        Assert.Equal("Mazda MX-5 Cup", Car("mx5 mx52016").Name);
        Assert.Equal("Mazda MX-5 Cup", Car(@"mx5\mx52016").Name);
        // Next year's car is not this year's car.
        Assert.Null(Ours.Find("ferrari296gt3evo"));
        Assert.Null(Ours.Find(""));
    }

    [Theory]
    [InlineData("Ferrari 296 LMGT3 Evo", "Ferrari 296 LMGT3")]
    [InlineData("Aston Martin Vantage AMR LMGT", "Aston Martin Vantage LMGT3")]
    [InlineData("Aston Martin Vantage AMR LMGT3", "Aston Martin Vantage LMGT3")]
    [InlineData("Aston Martin Vantage AMR LMGTE", "Aston Martin Vantage GTE")]
    [InlineData("Aston Martin Vantage AMR", "Aston Martin Vantage GTE")]
    [InlineData("Cadillac_V_lmdh", "Cadillac V-Series.R")]
    [InlineData("Mercedes_AMG_GT3", "Mercedes-AMG LMGT3")]
    [InlineData("Chevrolet Camaro ZL1", "Chevrolet Camaro ZL1")]
    [InlineData("Lamborghini Huracán LMGT3 Ev", "Lamborghini Huracan LMGT3 Evo2")]
    [InlineData("Chevrolet Corvette Z06 LMGT3.", "Chevrolet Corvette Z06 LMGT3.R")]
    [InlineData("Oreca_07", "Oreca 07")]
    [InlineData("Peugeot 9X8 2024", "Peugeot 9X8 2024")]
    [InlineData("Peugeot 9X8", "Peugeot 9X8")]
    public void An_LMU_car_is_found_with_words_behind_its_name_and_cut_short(string name, string car) => Assert.Equal(car, Car(name).Name);

    [Fact]
    public void The_Ferrari_of_iRacing_and_the_Ferrari_of_LMU_are_two_cars()
    {
        Assert.Equal("GTP", Car("ferrari499p").Class);
        Assert.Equal("Hypercar", Car("Ferrari 499P").Class);
        Assert.Equal("Ferrari 499P", Car("Ferrari 499P").Name);
    }

    // ---- the user's own file ----

    [Fact]
    public void What_the_user_writes_wins_and_everything_else_stays()
    {
        var cars = WithOwn("""
            {
              // softer than the manual says
              "Ferrari 296 GT3": { "wheelbase": 2661, "settings": { "{}-bar": { "min": 1, "max": 4, "higher": "less", "note": "Tried it." }, "gears": null }, "notes": ["Nervous when empty."], },
              "porsche963gtp": { "class": "GTP car" },
              "Ferrari 499P (LMU)": { "kg": 1060 },
              "My new GT3": { "kind": "gt3", "paths": ["mynewgt3"], "settings": { "magic": { "name": "Magic button", "effect": "Does magic." } } }
            }
            """);
        Assert.Empty(cars.Problems);
        var ferrari = cars.Find("ferrari296gt3")!;
        var bar = Setting(ferrari, "rear-bar");
        Assert.Equal((2.661f, 4, Direction.HigherIsLess, "Tried it.", true), (ferrari.Wheelbase, bar.Max, bar.Amount, bar.Note, bar.Checked));
        Assert.DoesNotContain(ferrari.Settings, setting => setting.Id == "gears");
        Assert.Contains("Nervous when empty.", ferrari.Notes);
        Assert.Equal(1350, ferrari.WeightKg);
        Assert.Equal(12, Setting(ferrari, "abs").Max);
        Assert.Equal("GTP car", cars.Find("porsche963gtp")!.Class);
        Assert.Equal(1060, cars.Find("Ferrari 499P")!.WeightKg);
        Assert.True(float.IsNaN(cars.Find("ferrari499p")!.WeightKg));
        var added = cars.Find("mynewgt3")!;
        Assert.Equal(("My new GT3", "GT3", true), (added.Name, added.Class, added.HasAbs));
        Assert.Equal("Does magic.", Setting(added, "magic").Effect);
    }

    [Fact]
    public void A_broken_entry_is_told_in_plain_words_and_our_fact_counts_again()
    {
        var cars = WithOwn("""
            {
              "Ferrari 296 GT3": {
                "wheelbase": "long", "colour": "red", "abs": 1,
                "settings": { "front-bar": { "higher": "stiffer", "step": -1, "balance": "less" }, "abs": { "min": 30, "max": 3 }, "frontbar": { "step": 1 }, "rear-bar": 5 },
                "wing": { "up": [1], "upp": 2, "down": [1e99, 2], "most": "all" }, "cockpit": ["brake-bias", "horn"], "controls": { "dcHorn": "Horn" }
              },
              "Porsche 963": 12,
              "New car": { "kind": "gt5", "paths": "newcar" }
            }
            """);
        Assert.Equal(
        [
            "Porsche 963: after the name of a car comes { ... }. Skipped.",
            "Ferrari 296 GT3: \"colour\" is unknown here. Possible are kind, paths, names, class, wheelbase, kg, abs, rideHeight, wing, settings, order, manualOrder, cockpit, pits, controls, dials, notes, manual, rebuilt. Skipped.",
            "Ferrari 296 GT3: there is no setting \"frontbar\". For a new one add a \"name\". Skipped.",
            "Ferrari 296 GT3, rear-bar: after the name of a setting comes { ... }. Skipped.",
            "Ferrari 296 GT3, front-bar: \"higher\" must be \"more\", \"less\", \"unknown\". Skipped.",
            "Ferrari 296 GT3, front-bar: \"balance\" must be three signs for entry, middle and exit: + more oversteer, - more understeer, ? unknown. Skipped.",
            "Ferrari 296 GT3, front-bar: \"step\" must be a number above 0. Skipped.",
            "Ferrari 296 GT3, abs: the smallest number is larger than the largest. Both are skipped.",
            "Ferrari 296 GT3: \"wheelbase\" must be a number from 500 to 6000. Skipped.",
            "Ferrari 296 GT3: \"abs\" must be true or false. Skipped.",
            "Ferrari 296 GT3, wing: \"upp\" is unknown here. Possible are up, down, most. Skipped.",
            "Ferrari 296 GT3, wing: \"up\" must be two numbers in millimetres, front and rear: [-1.5, 4.5]. Skipped.",
            "Ferrari 296 GT3, wing: \"down\" must be two numbers in millimetres, front and rear: [-1.5, 4.5]. Skipped.",
            "Ferrari 296 GT3, wing: \"most\" must be a number. Skipped.",
            "Ferrari 296 GT3: there is no setting \"horn\". Skipped.",
            "Ferrari 296 GT3: there is no control \"Horn\". Skipped.",
        ], cars.Problems.SkipLast(2));
        Assert.StartsWith("New car: \"kind\" must be one of gtp, lmp2, ", cars.Problems[^2], StringComparison.Ordinal);
        Assert.Equal((18, "New car: \"paths\" must be a list of texts: [\"one\", \"two\"]. Skipped."), (cars.Problems.Count, cars.Problems[^1]));
        var ferrari = cars.Find("ferrari296gt3")!;
        Assert.Equal((2.66f, true, Direction.HigherIsMore, -1), (ferrari.Wheelbase, ferrari.HasAbs, Setting(ferrari, "front-bar").Amount, ferrari.Wing!.FrontPerStepUp));
    }

    [Fact]
    public void Whatever_he_calls_a_car_our_names_go_on_finding_it_and_no_car_is_still_no_car()
    {
        var cars = WithOwn("""{ "Ferrari 296 GT3": { "paths": [] }, "Porsche 963": { "paths": ["porsche963new"] }, "Mine": { "class": "X", "paths": ["", " ", "\\"], "names": ["", "Ferrari 499P"] } }""");
        Assert.Equal("Ferrari 296 GT3", cars.Find("ferrari296gt3")?.Name);
        Assert.Equal(("Porsche 963", "Porsche 963"), (cars.Find("porsche963gtp")?.Name, cars.Find("porsche963new")?.Name));
        Assert.All((string[])["", " ", "\\"], nothing => Assert.Null(cars.Find(nothing)));
        // He has another idea of this car, so his counts, however much of the name the game shows.
        Assert.Equal(("Mine", "Mine"), (cars.Find("Ferrari 499P")?.Name, cars.Find("Ferrari 499P Evo")?.Name));
    }

    [Fact]
    public void A_control_that_does_not_exist_never_reaches_the_reader_of_the_game()
    {
        // The reader puts its value into an array: a number or the end of the list would lie behind it.
        var cars = WithOwn("""{ "Ferrari 296 GT3": { "controls": { "dcA": "99", "dcB": "Count", "dcC": "abs", "dcABS": "Abs" }, "dials": { "-1": "abs" } } }""");
        Assert.Equal((string[])["dcABS"], cars.Find("ferrari296gt3")!.ControlNames.Keys);
        Assert.Empty(cars.Find("ferrari296gt3")!.Dials);
        Assert.Equal(["99", "Count", "abs", "-1"], cars.Problems.Select(problem => problem.Split('"')[1]));
    }

    [Theory]
    [InlineData("utf-8"), InlineData("utf-16"), InlineData("utf-16BE")]
    public void The_mark_some_editors_put_before_a_text_is_no_mistake(string kind)
    {
        var file = Path.Combine(_folder, "my-cars.json");
        File.WriteAllText(file, """{ "ferrari296gt3": { "kg": 1400, "notes": ["Größer"] } }""", System.Text.Encoding.GetEncoding(kind));
        var cars = new CarLibrary(file);
        Assert.Empty(cars.Problems);
        Assert.Equal((1400, "Größer"), (cars.Find("ferrari296gt3")!.WeightKg, cars.Find("ferrari296gt3")!.Notes[^1]));
    }

    [Fact]
    public void A_car_that_stands_there_twice_is_told()
    {
        var cars = WithOwn("""{ "Ferrari 296 GT3": { "kg": 1400, "wheelbase": 2661 }, "ferrari296gt3": { "kg": 1410, "manual": "http://example.com/x.pdf" } }""");
        Assert.Equal(["ferrari296gt3: this car stands there twice. Only the last one counts.", "Ferrari 296 GT3: \"manual\" must be an address that begins with https://. Skipped."], cars.Problems);
        Assert.Equal((2.66f, 1410), (cars.Find("ferrari296gt3")!.Wheelbase, cars.Find("ferrari296gt3")!.WeightKg));
        Assert.StartsWith("https://s100.iracing.com/", cars.Find("ferrari296gt3")!.ManualUrl, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\n  \"Ferrari 296 GT3\": {\n    \"kg\": 1350\n    \"abs\": true\n  }\n}", "my-cars.json has a mistake near line 4, so nothing of it is used. Often a comma or a quotation mark is missing.")]
    [InlineData("[]", "my-cars.json must begin with { and end with }, so nothing of it is used.")]
    [InlineData("{ \"Ferrari 296 GT3\": { \"class\": \"\\ud800\" } }", "my-cars.json cannot be understood, so nothing of it is used.")]
    public void A_file_that_cannot_be_read_costs_none_of_our_facts(string json, string problem)
    {
        var cars = WithOwn(json);
        Assert.Equal([problem], cars.Problems);
        Assert.Equal(2.66f, cars.Find("ferrari296gt3")!.Wheelbase);
    }

    [Fact]
    public void The_example_for_the_user_is_correct_and_changes_nothing_until_he_uses_it()
    {
        var cars = new CarLibrary(Path.Combine(_folder, "my-cars.json"));
        var file = cars.PrepareOwn();
        cars.ReadOwn();
        Assert.Empty(cars.Problems);
        Assert.Equal(All.Count, cars.All.Count());
        // Every example works when its strokes are removed.
        var examples = File.ReadLines(file).Select(line => line.Trim() is ['/', '/', ' ', var first, ..] example && first is '"' or ' ' or '}' ? example[3..] : line);
        cars = WithOwn(string.Join('\n', examples));
        Assert.Empty(cars.Problems);
        Assert.Equal(Direction.HigherIsLess, Setting(cars.Find("ferrari296gt3")!, "front-bar").Amount);
        Assert.Equal(2.7f, cars.Find("mynewgt3")!.Wheelbase);
        // What he has written is never overwritten.
        Assert.Equal(file, cars.PrepareOwn());
        Assert.Equal(All.Count + 1, new CarLibrary(file).All.Count());
    }

    [Fact]
    public void A_correction_counts_without_starting_the_app_again()
    {
        var cars = WithOwn("{}");
        var file = Path.Combine(_folder, "my-cars.json");
        File.WriteAllText(file, """{ "ferrari296gt3": { "kg": 1400 } }""");
        Assert.Equal(1350, cars.Find("ferrari296gt3")!.WeightKg);
        cars.ReadOwn();
        Assert.Equal(1400, cars.Find("ferrari296gt3")!.WeightKg);
        File.Delete(file);
        cars.ReadOwn();
        Assert.Equal(1350, cars.Find("ferrari296gt3")!.WeightKg);
    }
}
