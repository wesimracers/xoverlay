using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>Orders for the stop by voice, from his words into the game: what was ordered is what the game gets, and nothing else, and nothing without his yes.</summary>
public sealed class StopVoiceTests
{
    private const uint Tyres = 0xF, Lefts = 0x5, Rights = 0xA, Fronts = 0x3, Rears = 0xC, Fuel = 0x10, Screen = 0x20, Repair = 0x40, All = 0x7F;

    /// <summary>Everything was on before, with thirty litres. What he does not name is still on.</summary>
    [Theory]
    [InlineData("en", "Twenty litres, no tyres.", "Yes", "Twenty litres, no tyres. Yes?", Fuel | Screen | Repair, 20)]
    [InlineData("en", "Left side tyres only", "Confirm", "Left side tyres only. Yes?", Lefts | Fuel | Screen | Repair, 30)]
    [InlineData("en", "Only the right side, forty litres", "Yep", "Forty litres, right side tyres only. Yes?", Rights | Fuel | Screen | Repair, 40)]
    [InlineData("en", "Fronts only", "Yes please", "Front tyres only. Yes?", Fronts | Fuel | Screen | Repair, 30)]
    [InlineData("en", "Just the rears", "Do it", "Rear tyres only. Yes?", Rears | Fuel | Screen | Repair, 30)]
    [InlineData("en", "No repairs", "Yes", "No fast repair. Yes?", Tyres | Fuel | Screen, 30)]
    [InlineData("en", "Don't clean the windscreen", "Yes", "No windscreen. Yes?", Tyres | Fuel | Repair, 30)]
    [InlineData("en", "Cancel the stop", "Yes", "Everything off, no fuel, no tyres, no windscreen, no fast repair. Yes?", 0, 30)]
    [InlineData("en", "Fuel only, twenty-five litres", "Go ahead", "Twenty-five litres, no tyres. Yes?", Fuel | Screen | Repair, 25)]
    [InlineData("en", "No fuel, just tyres", "Yes", "No fuel, new tyres. Yes?", Tyres | Screen | Repair, 30)]
    [InlineData("en", "Five gallons", "Yes", "Five gallons. Yes?", All, 19)]
    [InlineData("en", "Five more litres", "Yes", "Thirty-five litres. Yes?", All, 35)]
    [InlineData("en", "Ten litres less", "Yes", "Twenty litres. Yes?", All, 20)]
    [InlineData("pt-BR", "Vinte litros, sem pneus.", "Sim", "Vinte litros, sem trocar pneus. Confirma?", Fuel | Screen | Repair, 20)]
    [InlineData("pt-BR", "Só os pneus da esquerda", "Isso", "Só os pneus da esquerda. Confirma?", Lefts | Fuel | Screen | Repair, 30)]
    [InlineData("pt-BR", "Cancela a parada", "Confirma", "Tudo desligado, sem combustível, sem trocar pneus, sem limpar o para-brisa, sem reparo rápido. Confirma?", 0, 30)]
    [InlineData("pt-PT", "Mete quarenta litros e não troca os pneus", "Sim", "Quarenta litros, sem trocar pneus. Confirmas?", Fuel | Screen | Repair, 40)]
    [InlineData("es-ES", "Veinte litros, sin neumáticos.", "Sí", "Veinte litros, sin cambiar neumáticos. ¿Confirmas?", Fuel | Screen | Repair, 20)]
    [InlineData("es-ES", "Solo las ruedas delanteras", "Vale", "Solo los neumáticos delanteros. ¿Confirmas?", Fronts | Fuel | Screen | Repair, 30)]
    [InlineData("es-419", "Carga veinte litros, sin llantas", "Dale", "Veinte litros, sin cambiar llantas. ¿Confirmas?", Fuel | Screen | Repair, 20)]
    public void What_he_orders_is_what_the_game_gets_and_nothing_else(string language, string said, string yes, string readBack, uint services, float litres)
    {
        using var stage = new StopStage(settings => settings.Engineer.Language = language);
        Assert.Equal(readBack, stage.Ask(said));
        Assert.Empty(stage.Game.Received);
        stage.Ask(yes);
        Assert.Equal("pit.set", stage.Said.Last());
        Assert.Equal((services, litres), (stage.Game.PitServices, stage.Game.PitFuel));
        Assert.Equal((services, litres), ((uint)(stage.Race.Frame.Player.PitRequest & PitDialog.Everything), stage.Race.Frame.Player.PitFuelRequest));
        // A minute later nobody has touched it.
        stage.Live(60);
        Assert.Equal((services, litres), (stage.Game.PitServices, stage.Game.PitFuel));
        Assert.Single(stage.Said, call => call == "pit.set");
    }

    // ---- his yes ----

    [Fact]
    public void Without_a_yes_within_ten_seconds_nothing_is_set_and_he_hears_so()
    {
        using var stage = new StopStage();
        stage.Ask("Twenty litres, no tyres.");
        stage.Live(9);
        Assert.Equal(PitDeskState.Waiting, stage.Desk.State);
        stage.Live(5);
        Assert.Equal((PitDeskState.Nothing, "pit.expired"), (stage.Desk.State, stage.Said.Last()));
        Assert.False(stage.Director.Handle(new AppCommand(CommandKind.Confirm), stage.Race));
        // A late yes brings the question back, and only the yes to that counts.
        Assert.Equal("Twenty litres, no tyres. Shall I do it?", stage.Ask("Yes"));
        stage.Live(3);
        Assert.Empty(stage.Game.Received);
        stage.Ask("Yes");
        Assert.Equal((Fuel | Screen | Repair, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    /// <summary>Pressed in time and thought about it while speaking: that is in time.</summary>
    [Fact]
    public void Who_begins_to_say_yes_in_time_is_in_time()
    {
        using var stage = new StopStage();
        stage.Ask("Twenty litres, no tyres.");
        stage.Live(9.5);
        stage.Tell("Yes", thinks: 4);
        Assert.True(stage.Until(() => stage.Desk.State == PitDeskState.Set));
    }

    [Fact]
    public void A_yes_to_something_else_is_no_yes_to_this()
    {
        using var stage = new StopStage();
        stage.Ask("Twenty litres, no tyres.");
        stage.Ask("How much fuel do I have?");
        Assert.Equal("Twenty litres, no tyres. Shall I do it?", stage.Ask("Yes"));
        Assert.Empty(stage.Game.Received);
        stage.Ask("Yes");
        Assert.Equal((Fuel | Screen | Repair, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    [Fact]
    public void A_yes_before_he_has_heard_what_it_is_about_is_no_yes()
    {
        using var stage = new StopStage();
        stage.Tell("Twenty litres, no tyres.");
        Assert.True(stage.Until(() => stage.Line.State == LineState.Speaking));
        stage.Live(0.7);
        Assert.Equal("Twenty litres, no tyres. Shall I do it?", stage.Ask("Yes"));
        Assert.Empty(stage.Game.Received);
        // The row was over, only "Yes?" was still to come.
        stage.Ask("Forty litres.");
        stage.Tell("Fifty litres.");
        Assert.True(stage.Until(() => stage.Line.State == LineState.Speaking));
        stage.Until(() => stage.Line.State == LineState.Silent || stage.Line.Share > 0.75f);
        stage.Ask("Yes");
        Assert.Equal(50, stage.Game.PitFuel);
    }

    [Fact]
    public void What_the_ears_are_not_certain_of_is_never_done()
    {
        using var stage = new StopStage();
        Assert.Equal("Twenty litres, no tyres. Yes?", stage.Ask("Twenty litres, no tyres.", isSure: false));
        Assert.Equal("I didn't get that. Twenty litres, no tyres: yes or no?", stage.Ask("Yes", isSure: false));
        Assert.Empty(stage.Game.Received);
        // Said twice it is a yes, however softly he speaks.
        stage.Ask("Yes", isSure: false);
        Assert.Equal(20, stage.Game.PitFuel);
        // For another order it has to be said twice again.
        stage.Ask("Forty litres.");
        Assert.EndsWith("yes or no?", stage.Ask("Yes", isSure: false), StringComparison.Ordinal);
        Assert.Equal(20, stage.Game.PitFuel);
    }

    /// <summary>Noise, or half a word. He asks once more and not for ever.</summary>
    [Fact]
    public void What_nobody_understands_brings_the_question_back_once()
    {
        using var stage = new StopStage();
        stage.Ask("Twenty litres, no tyres.");
        Assert.Equal("I didn't get that. Twenty litres, no tyres: yes or no?", stage.Ask("Yeast"));
        Assert.False(stage.Tell("Yeast"));
        stage.Live(20);
        Assert.Empty(stage.Game.Received);
    }

    [Fact]
    public void No_is_a_no_and_a_yes_after_it_is_about_something_else()
    {
        using var stage = new StopStage();
        stage.Ask("Twenty litres, no tyres.");
        stage.Ask("No");
        Assert.Equal(("pit.dropped", PitDeskState.Nothing), (stage.Said.Last(), stage.Desk.State));
        stage.Tell("Yes");
        stage.Live(20);
        Assert.Equal((0, "pit.dropped"), (stage.Game.Received.Count, stage.Said.Last()));
    }

    [Fact]
    public void His_button_is_as_good_as_his_yes_and_his_other_button_as_a_no()
    {
        using var stage = new StopStage();
        stage.Ask("Twenty litres, no tyres.");
        Assert.True(stage.Director.Handle(new AppCommand(CommandKind.Confirm), stage.Race));
        Assert.True(stage.Until(() => stage.Said.Last() == "pit.set"));
        Assert.Equal((Fuel | Screen | Repair, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
        stage.Game.Received.Clear();
        stage.Ask("New tyres");
        Assert.True(stage.Director.Handle(new AppCommand(CommandKind.Dismiss), stage.Race));
        stage.Live(20);
        Assert.Equal((0, "pit.dropped"), (stage.Game.Received.Count, stage.Said.Last()));
    }

    /// <summary>The card shows what it is about, and that he may press while the voice still reads it. What has become of it he hears all the same.</summary>
    [Fact]
    public void Who_presses_in_the_middle_of_the_sentence_hears_that_it_is_set()
    {
        using var stage = new StopStage();
        stage.Tell("Twenty litres, no tyres.");
        Assert.True(stage.Until(() => stage.Line.Share is > 0.3f and < 1));
        Assert.True(stage.Director.Handle(new AppCommand(CommandKind.Confirm), stage.Race));
        Assert.True(stage.Until(() => stage.Said.LastOrDefault() == "pit.set"));
        Assert.Equal((Fuel | Screen | Repair, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    [Fact]
    public void Say_again_brings_the_same_words_and_the_yes_after_it_counts()
    {
        using var stage = new StopStage();
        var asked = stage.Ask("Twenty litres, no tyres.");
        Assert.Equal(asked, stage.Ask("Say again"));
        stage.Ask("Yes");
        Assert.Equal((Fuel | Screen | Repair, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    // ---- what he changes ----

    [Theory]
    [InlineData("en", "Twenty litres, no tyres.", "No, thirty-five.", "Thirty-five litres, no tyres.", Fuel | Screen | Repair, 35)]
    [InlineData("en", "Twenty litres, no tyres.", "Ten more.", "Thirty litres, no tyres.", Fuel | Screen | Repair, 30)]
    [InlineData("en", "Twenty litres, no tyres.", "Yes, and don't clean the windscreen.", "Twenty litres, no tyres, no windscreen.", Fuel | Repair, 20)]
    [InlineData("en", "Left side tyres only", "No, the right side.", "Right side tyres only.", Rights | Fuel | Screen | Repair, 30)]
    [InlineData("en", "Fronts only", "No, the rears.", "Rear tyres only.", Rears | Fuel | Screen | Repair, 30)]
    [InlineData("en", "Five gallons", "No, six.", "Six gallons.", All, 23)]
    [InlineData("en", "Cancel the stop", "No, twenty litres", "Twenty litres, no tyres, no windscreen, no fast repair.", Fuel, 20)]
    [InlineData("pt-BR", "Vinte litros, sem pneus.", "Não, quarenta.", "Quarenta litros, sem trocar pneus.", Fuel | Screen | Repair, 40)]
    [InlineData("pt-PT", "Vinte litros.", "Não, quarenta.", "Quarenta litros.", All, 40)]
    [InlineData("es-ES", "Veinte litros.", "No, cuarenta.", "Cuarenta litros.", All, 40)]
    [InlineData("es-419", "Veinte litros, sin llantas.", "No, cuarenta.", "Cuarenta litros, sin cambiar llantas.", Fuel | Screen | Repair, 40)]
    public void What_he_changes_before_he_agrees_is_read_back_again(string language, string first, string then, string readBack, uint services, float litres)
    {
        using var stage = new StopStage(settings => settings.Engineer.Language = language);
        stage.Ask(first);
        Assert.StartsWith(readBack, stage.Ask(then), StringComparison.Ordinal);
        Assert.Empty(stage.Game.Received);
        stage.Ask(language == "en" ? "Yes" : language[0] == 'p' ? "Sim" : "Sí");
        Assert.Equal((services, litres), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    /// <summary>"Twenty litres." "Set." "Make it thirty": it was only a moment ago.</summary>
    [Fact]
    public void An_order_that_is_set_can_be_changed_for_a_while()
    {
        using var stage = new StopStage();
        stage.Order("Twenty litres, no tyres.");
        Assert.StartsWith("Thirty litres.", stage.Order("Make it thirty"), StringComparison.Ordinal);
        Assert.Equal((Fuel | Screen | Repair, 30f), (stage.Game.PitServices, stage.Game.PitFuel));
        // Five minutes later a number alone can mean anything.
        stage.Live(300);
        Assert.False(stage.Tell("Thirty-five"));
    }

    [Fact]
    public void What_he_orders_while_the_game_still_works_on_the_order_before_comes_after_it()
    {
        using var stage = new StopStage();
        stage.Game.AnswersAfter = 12;
        stage.Ask("Twenty litres, no tyres.");
        stage.Tell("Yes");
        stage.Live(0.2);
        Assert.Equal(PitDeskState.Sent, stage.Desk.State);
        Assert.StartsWith("Forty litres.", stage.Ask("Forty litres"), StringComparison.Ordinal);
        stage.Ask("Yes");
        Assert.True(stage.Until(() => stage.Desk.State == PitDeskState.Set));
        Assert.Equal((Fuel | Screen | Repair, 40f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    // ---- how much, and what can not be ----

    /// <summary>A tank of 60 litres, 2.5 litres a lap, and 30 litres are missing to the end.</summary>
    [Theory]
    [InlineData("Eighty litres", "Sixty litres is all it holds. A full tank. Yes?", 60)]
    [InlineData("Fill it up", "Thirty litres gets you to the end. Still a full tank?", 60)]
    [InlineData("Fifty litres", "Thirty litres gets you to the end. Still fifty litres?", 50)]
    [InlineData("Thirty-two litres", "Thirty-two litres. Yes?", 32)]
    [InlineData("Twenty litres", "Four laps short. Still twenty litres?", 20)]
    [InlineData("Fuel to the end", "Fuel to the end, thirty litres. Yes?", 30)]
    [InlineData("Fuel for ten laps", "Two laps short. Still twenty-five litres for ten laps?", 25)]
    [InlineData("Put in half a tank", "Thirty litres. Yes?", 30)]
    public void Too_much_and_too_little_he_hears_once_and_gets_what_he_wants(string said, string answer, float litres)
    {
        using var stage = new StopStage { Modules = race => PlantFuel(race, toAdd: 30) };
        stage.Game.PitFuel = 7;
        Assert.Equal(answer, stage.Ask(said));
        stage.Ask("Yes");
        Assert.Equal((All, litres), (stage.Game.PitServices, stage.Game.PitFuel));
        // He knows it now. The same amount with something else beside it is not worth another word about it.
        Assert.DoesNotContain("Still", stage.Ask("No tyres"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Fuel to the end", 0f, "You have enough to the end, so no fuel. Yes?", 0f)]
    [InlineData("Twenty litres", 0f, "You have enough to the end. Still twenty litres?", 20f)]
    [InlineData("Fuel to the end", 60f, "A full tank is not enough. A full tank. Yes?", 60f)]
    [InlineData("Fuel to the end", float.NaN, "I can't work that out yet. How much do you want?", float.NaN)]
    public void To_the_end_is_what_it_takes_or_he_hears_why_not(string said, float toAdd, string answer, float litres)
    {
        using var stage = new StopStage { Modules = race => PlantFuel(race, toAdd) };
        Assert.Equal(answer, stage.Ask(said));
        if (float.IsNaN(litres))
        {
            Assert.Equal("Forty litres. Yes?", stage.Ask("Forty"));
            litres = 40;
        }
        stage.Ask("Yes");
        Assert.Equal((litres > 0 ? All : All & ~Fuel, litres > 0 ? litres : 30), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    [Theory]
    [InlineData("Five gallons", "Five gallons. Yes?", 19)]
    [InlineData("Ten", "Ten gallons. Shall I do it?", 38)]
    [InlineData("Twenty litres", "Twenty litres. Yes?", 20)]
    [InlineData("Fuel to the end", "Fuel to the end, seven point eight gallons. Yes?", 30)]
    public void Who_reads_gallons_hears_gallons_unless_he_says_litres(string said, string answer, float litres)
    {
        using var stage = new StopStage(settings => settings.Look.MetricUnits = false) { Modules = race => { if (said.Contains("end", StringComparison.Ordinal)) PlantFuel(race, toAdd: 29.5f); } };
        stage.Game.PitFuel = 7;
        if (said == "Ten") stage.Ask("Eight gallons");
        Assert.Equal(answer, stage.Ask(said));
        stage.Ask("Yes");
        Assert.InRange(stage.Game.PitFuel, litres, litres + 1);
    }

    private static void PlantFuel(RaceState race, float toAdd)
    {
        Planted.Set(race.Fuel, nameof(ResourcePlan.Capacity), 60f);
        Planted.Set(race.Fuel, nameof(ResourcePlan.PerLap), 2.5f);
        Planted.Set(race.Fuel, nameof(ResourcePlan.Margin), toAdd == 60 ? -30 : -toAdd / 2.5f);
        Planted.Set(race.Fuel, nameof(ResourcePlan.ToAdd), toAdd);
        Planted.Set(race.Fuel, nameof(ResourcePlan.ToAddIsFullTank), toAdd == 60);
    }

    [Fact]
    public void Two_tyres_he_asks_which()
    {
        using var stage = new StopStage();
        Assert.Equal("Left, right, front or rear?", stage.Ask("Two tyres and twenty litres"));
        Assert.Equal((PitDeskState.Nothing, 0), (stage.Desk.State, stage.Game.Received.Count));
        Assert.StartsWith("Twenty litres, left side tyres only.", stage.Ask("The left ones"), StringComparison.Ordinal);
        stage.Ask("Yes");
        Assert.Equal((Lefts | Fuel | Screen | Repair, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    /// <summary>One switch for all four, or one for each side: the others stay as they were, and he hears it.</summary>
    [Fact]
    public void Tyres_that_a_car_cannot_change_alone_are_not_changed()
    {
        using var stage = new StopStage();
        (stage.Game.ChangesAllTyres, stage.Game.PitServices) = (true, Screen);
        stage.Order("Twenty litres and the left side tyres");
        Assert.True(stage.Until(() => stage.Said.Last() == "pit.not-those"));
        Assert.Equal(0u, stage.Game.PitServices & Tyres);
        Assert.StartsWith("Twenty litres, new tyres.", stage.Ask("All four"), StringComparison.Ordinal);
        stage.Ask("Yes");
        Assert.Equal((Tyres | Fuel | Screen, 20f), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    [Fact]
    public void What_is_set_already_is_not_sent_again()
    {
        using var stage = new StopStage();
        stage.Order("Twenty litres, no tyres.");
        stage.Game.Received.Clear();
        Assert.Equal("It's set like that already: twenty litres, no tyres.", stage.Ask("Twenty litres, no tyres."));
        Assert.Equal((PitDeskState.Nothing, 0), (stage.Desk.State == PitDeskState.Set ? PitDeskState.Nothing : stage.Desk.State, stage.Game.Received.Count));
    }

    /// <summary>LMU and rFactor 2 take no orders from anybody. He says so and asks nothing.</summary>
    [Theory]
    [InlineData("en", "Twenty litres, no tyres.")]
    [InlineData("pt-BR", "Vinte litros, sem pneus.")]
    [InlineData("pt-PT", "Só os pneus da esquerda")]
    [InlineData("es-ES", "Veinte litros, sin neumáticos.")]
    [InlineData("es-419", "Limpia el parabrisas")]
    public void Where_the_game_takes_no_orders_he_says_so(string language, string said)
    {
        using var stage = new StopStage(settings => settings.Engineer.Language = language) { Supported = false };
        stage.Ask(said);
        Assert.Equal(("pit.no-orders", PitDeskState.Nothing), (stage.Said.Last(), stage.Desk.State));
        stage.Live(20);
        Assert.Empty(stage.Game.Received);
    }

    [Fact]
    public void Outside_the_car_and_in_the_box_of_a_race_it_is_no_time_for_orders()
    {
        using var stage = new StopStage { Truth = frame => frame.Player.Driving = false };
        stage.Live(1);
        stage.Ask("Twenty litres");
        Assert.Equal("pit.not-in-car", stage.Said.Last());
        stage.Truth = frame => frame.Player.InPitStall = true;
        stage.Live(1);
        stage.Ask("Twenty litres");
        Assert.Equal(("pit.too-late", 0), (stage.Said.Last(), stage.Game.Received.Count));
        // He has rolled into it before he could say yes.
        stage.Truth = null;
        stage.Live(1);
        stage.Ask("Twenty litres");
        stage.Truth = frame => frame.Player.InPitStall = true;
        Assert.True(stage.Until(() => stage.Said.Count(call => call == "pit.too-late") == 2));
        Assert.Equal((PitDeskState.Nothing, 0), (stage.Desk.State, stage.Game.Received.Count));
    }

    [Fact]
    public void A_game_that_does_not_listen_is_not_called_set()
    {
        using var stage = new StopStage();
        stage.Game.IsDeaf = true;
        stage.Order("Twenty litres, no tyres.");
        Assert.True(stage.Until(() => stage.Said.Last() == "pit.failed", 60));
        Assert.DoesNotContain("pit.set", stage.Said);
    }

    [Fact]
    public void No_fast_repair_is_left_and_the_rest_of_the_order_goes_on()
    {
        using var stage = new StopStage { Truth = frame => frame.Player.FastRepairsLeft = 0 };
        stage.Live(1);
        stage.Tell("Twenty litres and a fast repair");
        Assert.True(stage.Until(() => stage.Said.LastOrDefault() == "pit.order" && stage.Line.State == LineState.Silent));
        Assert.Contains("pit.no-fast-repair", stage.Said);
        stage.Ask("Yes");
        Assert.Equal(20, stage.Game.PitFuel);
    }

    // ---- beside the strategist ----

    /// <summary>The plan wants forty litres and new tyres two laps later. What he has ordered himself stays his, and only what he has not named is asked.</summary>
    [Theory]
    [InlineData("Fifty litres, no tyres.", "")]
    [InlineData("Fifty litres", "")]
    [InlineData("No tyres", "Forty litres, no tyres")]
    [InlineData("No fuel", "")]
    [InlineData("", "Forty litres, slicks")]
    public void What_he_has_ordered_himself_the_strategist_does_not_ask_again(string said, string asked)
    {
        using var stage = new StopStage();
        var lap = PlanStop(stage, 40);
        if (said.Length > 0) stage.Order(said);
        var (services, litres) = (stage.Game.PitServices, stage.Game.PitFuel);
        stage.Until(() => stage.Race.Frame.PlayerCar.Lap > lap, 300);
        var asks = stage.Line.Heard.Where(heard => heard.Call.Name.StartsWith("pit.", StringComparison.Ordinal) && heard.Call.Name is not ("pit.order" or "pit.set")).Select(heard => heard.Text).ToList();
        if (asked.Length == 0) Assert.Empty(asks);
        else Assert.Contains(asked, Assert.Single(asks.Distinct()), StringComparison.OrdinalIgnoreCase);
        Assert.Equal((services, litres), (stage.Game.PitServices, stage.Game.PitFuel));
    }

    /// <summary>"Four laps short. Still twenty?" "Yes." He knows it: nobody warns him on his way in. Who has said nothing is warned.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_wants_less_than_it_takes_is_warned_once(bool isHisWish)
    {
        using var stage = new StopStage();
        var lap = PlanStop(stage, 40);
        stage.Modules += race => PlantFuel(race, toAdd: 40);
        stage.Modules += race => Planted.Set(race.Fuel, nameof(ResourcePlan.Level), 10f);
        stage.Modules += race => Planted.Set(race.Finish, nameof(RaceFinish.LapsToGo), 20f);
        stage.Live(1);
        if (isHisWish) Assert.Contains("short", stage.Order("Twenty litres"), StringComparison.Ordinal);
        else (stage.Game.PitFuel, stage.Game.PitServices) = (20, All);
        stage.Until(() => stage.Race.Frame.PlayerCar.Lap > lap, 300);
        Assert.Equal(!isHisWish, stage.Said.Any(call => call is "pit.ask" or "pit.short"));
    }

    /// <summary>"No, sixty": the rest is as the strategist has proposed it.</summary>
    [Theory]
    [InlineData("Yes", Tyres | Fuel | Screen | Repair, 40f)]
    [InlineData("No, sixty", Tyres | Fuel | Screen | Repair, 60f)]
    [InlineData("Without tyres", Fuel | Screen | Repair, 40f)]
    public void His_proposal_can_be_agreed_to_and_changed_by_voice(string said, uint services, float litres)
    {
        using var stage = new StopStage();
        PlanStop(stage, 40);
        Assert.True(stage.Until(() => stage.Said.LastOrDefault() == "pit.ask" && stage.Line.State == LineState.Silent, 300));
        Assert.Contains("Forty litres, slicks", stage.LastText, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(stage.Game.Received);
        stage.Ask(said);
        if (said != "Yes") stage.Ask("Yes");
        Assert.Equal("pit.set", stage.Said.Last());
        Assert.Equal((services, litres), (stage.Game.PitServices, stage.Game.PitFuel));
        Assert.Single(stage.Said, call => call == "pit.set");
    }

    /// <returns>The lap at whose end he is to come in.</returns>
    private static int PlanStop(StopStage stage, float litres)
    {
        var lap = stage.Race.Frame.PlayerCar.Lap + 2;
        var plan = new StopOption { Stops = [new PlannedStop(lap, litres, float.NaN, 'D')] };
        stage.Modules = race => Planted.Set<StopOption?>(race.Strategy, nameof(StrategyDesk.Plan), plan);
        stage.Live(1);
        return lap;
    }

    /// <summary>Whatever is said while he waits for a word would be what the driver answers. So the news about the plan come after it.</summary>
    [Theory]
    [InlineData("Radio check", true)]
    [InlineData("Two tyres", false)]
    public void As_long_as_he_waits_for_a_word_he_says_nothing_that_has_time(string said, bool isHeard)
    {
        // Fifteen seconds before the next straight that is long enough.
        using var stage = new StopStage(knowledge: DirectorRace.Known, at: 310);
        var lap = PlanStop(stage, 40);
        stage.Ask(said);
        stage.Modules += race => Planted.Set(race.Strategy, nameof(StrategyDesk.Window), (lap - 1, lap + 3));
        stage.Live(24);
        Assert.True(isHeard == stage.Said.Contains("window.any"), stage.Story());
        if (isHeard) return;
        Assert.True(stage.Until(() => stage.Said.Contains("window.any"), 60));
    }

    // ---- everything at once ----

    /// <summary>He orders, agrees, refuses, asks for something else and presses, in any order and at any moment. More of them for a long check: WSR_ORDERS=500.</summary>
    [Fact]
    public void Whatever_he_says_and_presses_only_what_he_has_agreed_to_goes_to_the_game()
    {
        var races = int.TryParse(Environment.GetEnvironmentVariable("WSR_ORDERS"), out var many) ? many : 1;
        List<string[]> orders = [.. Words.Picture.Lines("ordered.txt")], others = [.. Words.Picture.Lines("heard.txt")];
        var (sent, set) = (0, 0);
        for (var seed = 0; seed < races; seed++)
        {
            var random = new Random(seed);
            T One<T>(params T[] all) => all[random.Next(all.Length)];
            var language = One("en", "pt-BR", "pt-PT", "es-ES", "es-419");
            using var stage = new StopStage(settings => settings.Engineer.Language = language);
            var story = new List<string>();
            for (var step = 0; step < 40; step++)
            {
                var (waits, before, received) = (stage.Desk.State == PitDeskState.Waiting ? stage.Desk.Proposal : null, (Services: stage.Game.PitServices, Fuel: stage.Game.PitFuel), stage.Game.Received.Count);
                var (began, heardSoFar) = (stage.Race.Now, stage.Line.Heard.Count);
                bool agrees;
                if (random.Next(6) == 0)
                {
                    var press = One(CommandKind.Confirm, CommandKind.Confirm, CommandKind.Dismiss);
                    agrees = press == CommandKind.Confirm;
                    story.Add($"presses {press}");
                    stage.Director.Handle(new AppCommand(press), stage.Race);
                }
                else
                {
                    var words = random.Next(10) switch
                    {
                        < 4 => One([.. orders.Where(line => line[0] == language)])[1], < 8 => One(language[..2] switch { "pt" => ["Sim", "Confirma", "Isso", "Pode"], "es" => ["Sí", "Confirma", "Vale", "Dale"], _ => (string[])["Yes", "Yes", "Confirm", "Do it"] }),
                        8 => language[..2] == "pt" ? "Não" : "No", _ => One([.. others.Where(line => line[0] == language)])[1],
                    };
                    var isSure = random.Next(5) > 0;
                    story.Add($"{began:0.0} \"{words}\"{(isSure ? "" : ", not clearly heard")}");
                    stage.Tell(words, isSure);
                    // The question was the last thing that he has heard, if only to its last word, when he began to speak.
                    agrees = Hearing.Understand(words, Languages.Parse(language), []).Wish?.Agrees == true
                        && stage.Line.Heard.LastOrDefault(heard => heard.From <= began) is { Call.Name: "pit.order" or "pit.again" or "pit.ask" or "pit.short" } asked && began - asked.Until <= 10;
                }
                stage.Live(One(0.3, 2, 5, 9, 14));
                stage.Until(() => stage.Desk.State != PitDeskState.Sent, 12);
                story.Add($"  {stage.Desk.State} {string.Join(" / ", stage.Line.Heard.Skip(heardSoFar).Select(heard => $"{heard.Call.Name}: {heard.Text}"))}");
                var (now, what) = ((Services: stage.Game.PitServices, Fuel: stage.Game.PitFuel), $"race {seed}, {language}\n{string.Join('\n', story)}");
                if (stage.Game.Received.Count == received)
                {
                    Assert.True(before == now, what);
                    continue;
                }
                // Nothing without his yes to the question that he has just heard, or his button.
                sent++;
                Assert.True(agrees && waits is not null, what);
                if (stage.Desk.State != PitDeskState.Set && !stage.Said.Skip(heardSoFar).Contains("pit.set")) continue;
                set++;
                // What he has agreed to, and beside it everything as it was.
                var (order, about) = (waits!.Order, waits.Order.Services is null ? 0 : (uint)waits.Order.About & ~Fuel);
                Assert.True(((now.Services ^ (uint)(order.Services ?? 0)) & about) == 0 && ((now.Services ^ before.Services) & ~about & ~Fuel) == 0, what);
                if (order.FuelLitres is not { } litres) Assert.True((now.Services & Fuel) == (before.Services & Fuel) && now.Fuel == before.Fuel, what);
                else Assert.True(litres > 0 ? (now.Services & Fuel) != 0 && now.Fuel >= litres - 0.05f && now.Fuel <= litres + 1 : (now.Services & Fuel) == 0, what);
            }
        }
        Assert.True(set > 0 && set > sent * 3 / 4, $"{sent} orders were sent and {set} set");
    }
}
