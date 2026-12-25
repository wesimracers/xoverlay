using System.Reflection;
using System.Runtime.CompilerServices;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>What the strategist and others conclude, planted, and what the engineer makes of it: signs, units, and who is meant.</summary>
[Collection(FactsCollection.Name)]
public sealed class FactsPlansTests : IDisposable
{
    /// <summary>Lap 10 of a race of 40 minutes, the player third of five in his class.</summary>
    private static readonly Lazy<FactsRace> Shared = new(() => new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 6)], Player = 2, RaceSeconds = 2400 }).WithoutStrategist().To(900).To(960, 0.1));
    private readonly List<Action> _undo = [];

    private static FactsRace Play => Shared.Value;
    private static RaceState Race => Play.Race;
    private static int Lap => Race.Frame.PlayerCar.Lap;

    private FactsPlansTests Plant(object module, string property, object? value)
    {
        var before = module.GetType().GetProperty(property)!.GetValue(module);
        _undo.Add(() => FactsRace.Plant(module, property, before));
        FactsRace.Plant(module, property, value);
        return this;
    }

    private FactsPlansTests PlantPlan(params PlannedStop[] stops) => Plant(Race.Strategy, "Plan", new StopOption { Stops = stops });

    public void Dispose() => _undo.ForEach(undo => undo());

    private static string? Say(string call, CallSubject? subject = null, float room = float.PositiveInfinity)
    {
        var sheet = Play.For(call, subject);
        foreach (var language in Enum.GetValues<Language>())
            Assert.Equal(new Phrases(language, Character.CalmPro, new SpeakingTime(language)).Say(call, sheet) is null, new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say(call, sheet) is null);
        return new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say(call, sheet, room)?.Text;
    }

    /// <summary>Who changes to slicks has to know where they will not hold yet.</summary>
    [Fact]
    public void When_slicks_are_faster_he_names_the_corner_that_is_still_damp()
    {
        Plant(Race.Weather, "Crossover", new Crossover { Active = true, Better = TyreKind.Dry, Gain = 1.2f, Cars = 4, Trust = Trust.Measured });
        var (corner, damp, wetness) = (Race.Track.Corners[3], typeof(WeatherTrend).GetField("_damp", BindingFlags.NonPublic | BindingFlags.Instance)!, Race.Frame.Weather.Wetness);
        _undo.Add(() => (Race.Frame.Weather.Wetness, _) = (wetness, Damp(0)));
        Race.Frame.Weather.Wetness = 2;
        Assert.Equal("Slicks are faster now, by about one point two a lap.", Advice());
        Damp(1UL << (int)(corner.Apex * FieldScout.Parts));
        Assert.Matches("^Slicks are faster now, by about one point two a lap. Still damp (in|after|on the straight after) turn .+\\.$", Advice());
        // When half of the lap is wet, no corner is worth naming.
        Damp(0xFFFFF);
        Assert.Equal("Slicks are faster now, by about one point two a lap.", Advice());

        int Damp(ulong parts)
        {
            damp.SetValue(Race.Weather, parts);
            return 0;
        }

        // He is on slicks himself in this race, so for him the advice would be none: the facts are those of the question about the weather.
        static string? Advice() => new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("tyres.switch", Play.For("answer.weather"))?.Text;
    }

    /// <summary>In a recorded race he stood by two stops for twenty laps, because the plan with one was five seconds better but not surely so. A brain was told that the next best one costs 0 seconds.</summary>
    [Theory]
    [InlineData(0, 12, "stop.next_best_costs_s", 12)]
    [InlineData(5, 0, "stop.next_best_costs", float.NaN)]
    public void The_price_of_the_next_best_plan_counts_from_the_plan_that_stands(float mine, float other, string path, float costs)
    {
        var plan = new StopOption { Stops = [new PlannedStop(Lap + 4, 40, float.NaN, 'D')], Cost = mine };
        Plant(Race.Strategy, "Plan", plan).Plant(Race.Strategy, "Options", new[] { plan, new StopOption { Cost = other, Chance = 0.6f } });
        Assert.Equal(costs, Play.For("box.next").Facts.Single(fact => fact.Path == path).Value);
    }

    [Fact]
    public void A_stop_at_the_end_of_this_lap_is_box_now_and_a_later_one_is_told_when_it_comes()
    {
        PlantPlan(new PlannedStop(Lap, 40, float.NaN, 'D'));
        Assert.Equal("Box, box. Box this lap.", Say("box.now"));
        Assert.Null(Say("box.next"));
        PlantPlan(new PlannedStop(Lap + 1, 40, float.NaN, 'D'));
        Assert.Equal("Next lap. Box next lap.", Say("box.next"));
        Assert.Null(Say("box.now"));
        PlantPlan(new PlannedStop(Lap + 4, 40, float.NaN, 'D'));
        Assert.Equal($"New plan. Box on lap {Speaker.For(Language.English).Number(Lap + 4)}, one stop to go.", Say("plan.changed"));
        PlantPlan();
        Assert.Equal("New plan. We go to the end without another stop.", Say("plan.changed"));
        Assert.Equal("No more stops. We go to the end on this fuel.", Say("answer.pit"));
    }

    [Fact]
    public void Without_a_plan_nobody_is_told_to_stop_or_to_stay_out()
    {
        foreach (var call in new[] { "box.now", "box.next", "box.changed", "plan.changed", "window.any", "box.clean-air", "tyres.free", "pit.ask" }) Assert.Null(Say(call));
        Assert.Equal("I don't have a plan yet. I need a few clean laps.", Say("answer.pit"));
        Assert.Equal("the strategist needs some clean laps first", Play.Whole().Text("not_known_yet.plan"));
    }

    /// <summary>Whoever cannot do another lap after this one is called in, plan or not. On the last lap he only has to get home.</summary>
    [Fact]
    public void An_empty_tank_calls_him_in_but_not_on_the_last_lap()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 2, RaceSeconds = 900 });
        var (race, called) = (play.Race, 0);
        // Always a little more fuel than this lap takes, but never enough for the next one.
        play.Twist = frame => frame.Player.FuelLitres = race.Fuel.PerLap > 0 && frame.HasPlayer ? race.Fuel.PerLap * (1.4f - frame.PlayerCar.LapFraction) : frame.Player.FuelLitres;
        play.To(500, each: () => Count(isLast: false));
        Assert.True(called > 10, $"called {called} times");
        called = 0;
        Assert.True(play.Until(() => race.Finish.LastLap, 900, 0.1));
        play.Until(() => Count(isLast: true) || race.Finish.Finished, 200, 0.1);
        Assert.True(race.Finish.Finished);

        bool Count(bool isLast)
        {
            var sheet = play.For("box.empty");
            if (sheet.Text("stop.why") is null) return false;
            called++;
            Assert.False(isLast, "called in on the last lap");
            // The brain must not say "stay out" while the PC says "box".
            foreach (var one in new[] { sheet, play.Whole() }) Assert.Equal(("fuel", "box"), (one.Text("stop.why"), one.Text("stop.call")));
            Assert.InRange(sheet.Value("fuel.left_laps"), 0, 2);
            Assert.Equal("Fuel for this lap only. Box.", new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("box.empty", sheet)!.Text);
            return true;
        }
    }

    /// <summary>The tank alone asks for the longest race that may still come, the strategist for the likely one. A brain that sees both says one now and the other in a minute.</summary>
    [Fact]
    public void There_is_one_amount_to_save_and_one_price_for_a_stop_now()
    {
        var fuel = Race.Fuel.PerLap;
        Plant(Race.Fuel, "SaveTarget", fuel - 0.4f).Plant(Race.Fuel, "Margin", -1.4f).Plant(Race.Strategy, "PitLoss", Reading.Measured(66));
        Assert.Equal(0.4, Play.Whole().Value("fuel.save_l_per_lap"), 0.011);
        Assert.Equal(66, Play.Whole().Value("stop.loss_s"));
        Plant(Race.Strategy, "Plan", new StopOption { Save = 0.1f }).Plant(Race.Strategy, "Goal", new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 5, 5, 0.1f, 5));
        Plant(Race.Strategy, "Rejoin", new[] { new RejoinForecast { ClassPosition = 4, CarAhead = -1, CarBehind = -1, PitLoss = 27, Trust = Trust.Estimated } });
        var sheet = Play.Whole();
        Assert.Equal((0.1f, 0.1f), (sheet.Value("fuel.save_l_per_lap"), sheet.Value("goal.save_l_per_lap")));
        Assert.Equal(fuel - 0.1, sheet.Value("fuel.target_l_per_lap"), 0.0051);
        Assert.Equal((27, 4), (sheet.Value("stop.loss_s"), sheet.Value("stop.now_place")));
        // Without a stop and with nothing to save there is no target.
        Plant(Race.Strategy, "Plan", new StopOption()).Plant(Race.Strategy, "Goal", PaceGoal.None);
        Assert.DoesNotContain(Play.Whole().Facts, fact => fact.Path is "fuel.target_l_per_lap" or "fuel.save_l_per_lap" or "goal.save_l_per_lap");
    }

    /// <summary>70 litres are 18.49 gallons. Told as 18 he takes two litres too little; the overlays round up to 18.5, and so does the voice.</summary>
    [Fact]
    public void Gallons_to_fill_in_are_never_rounded_down()
    {
        PlantPlan(new PlannedStop(Lap + 4, 70, float.NaN, 'D'));
        var sheet = Play.Whole(FactsRace.Rules with { Units = new Units(false, false) });
        Assert.Equal((18.5f, 70f), (sheet.Value("stop.add_gal"), Play.Whole().Value("stop.add_l")));
        Assert.Equal("We add nineteen gallons.", new SentenceCheck(Language.English, sheet).Check("We add {stop.add_l}.").Text);
    }

    /// <summary>36 litres are 9.51 gallons: he heard 9.5 and read 9.6.</summary>
    [Fact]
    public void What_he_fills_in_is_the_same_number_for_the_ear_as_on_the_overlays()
    {
        foreach (var units in new[] { new Units(false, false), new Units(true, true) })
            foreach (var key in new[] { "add", "fill_to" })
                for (var litres = 1f; litres < 110; litres++) Assert.Equal(units.Refill(litres), new FactSheet(units, sendNames: true).Block("fuel").Add(key, litres, FactKind.Litres).Facts[0].Value);
    }

    /// <summary>In the first laps of a caution the pit lane of iRacing is closed. Whoever is called in then is punished.</summary>
    [Fact]
    public void Nobody_is_called_into_a_closed_pit_lane()
    {
        PlantPlan(new PlannedStop(Lap, 40, float.NaN, 'D'));
        Race.Frame.PitsOpen = false;
        _undo.Add(() => Race.Frame.PitsOpen = true);
        foreach (var call in new[] { "box.now", "box.empty", "box.clean-air", "box.next" }) Assert.Null(Say(call));
        var whole = Play.Whole();
        Assert.Equal("stay_out", whole.Text("stop.call"));
        foreach (var (language, said) in new[]
        {
            (Language.English, "Stay out, the pit lane is closed."), (Language.Brazil, "Fica na pista, o box está fechado."), (Language.Portugal, "Fica em pista, as boxes estão fechadas."),
            (Language.Spain, "Quédate en pista, los boxes están cerrados."), (Language.LatinAmerica, "Quédate en pista, los pits están cerrados."),
        })
            Assert.Equal("", new SentenceCheck(language, whole, "").Check(said).Complaint);
        Assert.NotEqual("", new SentenceCheck(Language.English, whole).Check("Box now, the pit lane is open.").Complaint);
    }

    /// <summary>"Two stops" with one made has one left, exactly like "one stop" before the race.</summary>
    [Fact]
    public async Task The_letter_of_a_plan_stays_right_after_a_stop()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 2, RaceSeconds = 7200 }).WithoutStrategist();
        PlannedStop At(int lap) => new(lap, 40, float.NaN, 'D');
        void Plan(params PlannedStop[] left)
        {
            FactsRace.Plant(play.Race.Strategy, "Letters", new (char, StopOption)[] { ('A', new StopOption { Stops = [At(20)] }), ('B', new StopOption { Stops = [At(20), At(50)] }) });
            FactsRace.Plant(play.Race.Strategy, "Plan", new StopOption { Stops = left });
        }

        play.To(600);
        Plan(At(21));
        Assert.Equal("a", play.For("plan.letter").Text("plan.letter"));
        Plan(At(21), At(48));
        Assert.Equal("b", play.For("plan.letter").Text("plan.letter"));
        Assert.True(play.Until(() => play.Race.Pits[play.Race.Me].Count == 1, 5000, 0.5));
        Plan(At(51));
        Assert.Equal("b", play.For("plan.letter").Text("plan.letter"));
        Plan();
        Assert.Equal("a", play.For("plan.letter").Text("plan.letter"));
        Plan(At(40), At(51));
        Assert.Null(play.For("plan.letter").Text("plan.letter"));
        var plans = await Lookups.AnswerAsync(new ToolCall("1", "test_plan", """{"stop_in_laps":3,"tyres":"keep","fuel":-1}"""), play.Race, FactsRace.Rules, CancellationToken.None);
        Assert.Equal((0, 1, 50), (plans.Value("plan_a.stops_left"), plans.Value("plan_b.stops_left"), plans.Value("plan_b.next_stop_on_lap")));
        Assert.False(plans.Has("plan_a.next_stop_on_lap"));
    }

    /// <summary>With a plan for the next lap and fuel for this one only, the plan has to give way, in the picture too.</summary>
    [Fact]
    public void An_empty_tank_comes_before_the_plan()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 2, RaceSeconds = 3600 }) { Twist = frame => frame.Player.FuelLitres = frame.SessionTime < 900 ? frame.Player.FuelLitres : 3.4f }.WithoutStrategist();
        play.To(900).To(905, 0.1);
        var lap = play.Race.Frame.PlayerCar.Lap;
        FactsRace.Plant(play.Race.Strategy, "Plan", new StopOption { Stops = [new PlannedStop(lap + 1, 60, float.NaN, 'D')] });
        FactsRace.Plant(play.Race.Strategy, "Window", (lap + 1, lap + 1));
        var sheet = play.Whole();
        Assert.Equal(("box", "fuel", lap), (sheet.Text("stop.call"), sheet.Text("stop.why"), (int)sheet.Value("stop.on_lap")));
        Assert.False(sheet.Has("stop.in_laps") || sheet.Has("stop.from_lap"));
    }

    /// <summary>The engineer waits twenty seconds before he calls somebody in whom the plan did not want until now. Asked meanwhile he does not say it either.</summary>
    [Fact]
    public void A_stop_that_the_plan_has_only_just_thought_of_is_no_order_yet()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 2, RaceSeconds = 3600 }).WithoutStrategist();
        play.To(900).To(905, 0.1);
        var (desk, lap) = (play.Race.Strategy, play.Race.Frame.PlayerCar.Lap);
        FactsRace.Plant(desk, "Plan", new StopOption { Stops = [new PlannedStop(lap, 60, float.NaN, 'D')] });
        Sudden(desk) = play.Race.Now - 5;
        Assert.Equal((false, lap), (play.Whole().Has("stop.call"), (int)play.Whole().Value("stop.on_lap")));
        Assert.DoesNotContain("ox this lap", Answer(), StringComparison.Ordinal);
        Sudden(desk) = play.Race.Now - 21;
        Assert.Equal(("box", "Box this lap."), (play.Whole().Text("stop.call"), Answer()));

        string Answer() => new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("answer.pit", play.For("answer.pit"))!.Text;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_sudden")]
    private static extern ref double Sudden(StrategyDesk desk);

    /// <summary>Behind the way into the pits "box this lap" comes too late. The panel and the calls know that, so his answer has to know it too.</summary>
    [Fact]
    public void Who_has_passed_the_pit_entry_is_not_called_in_on_this_lap()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 2, RaceSeconds = 6000 }).WithoutStrategist();
        var race = play.Race;
        Assert.True(play.Until(() => !float.IsNaN(race.Track.PitEntry) && !race.Pits[race.Me].InLane && race.Fuel.PerLap > 0, 5000, 0.5));
        // Never enough for another lap, however much he saves.
        play.Twist = frame => frame.Player.FuelLitres = race.Fuel.PerLap * (1.6f - frame.PlayerCar.LapFraction);
        Assert.True(play.Until(() => race.Frame.PlayerCar.LapFraction is > 0.5f and < 0.7f, 300));
        FactsRace.Plant(race.Strategy, "Plan", new StopOption { Stops = [new PlannedStop(race.Frame.PlayerCar.Lap + 1, 60, float.NaN, 'D')] });
        Assert.Equal("fuel", play.Whole().Text("stop.why"));
        Assert.True(play.Until(() => race.Frame.PlayerCar.LapFraction > race.Track.PitEntry + 0.003f, 100));
        var sheet = play.Whole();
        Assert.Equal(("stay_out", null, 1f), (sheet.Text("stop.call"), sheet.Text("stop.why"), sheet.Value("stop.in_laps")));
    }

    /// <summary>The strategist finds the braking zone into which a low sun will shine. Voice and strip name the same corner, also laps before the sun is low.</summary>
    [Fact]
    public void The_low_sun_is_told_at_the_corner_that_stands_on_the_strip()
    {
        var corner = Race.Track.Corners.Last(corner => corner.Slows);
        Plant(Race.Strategy, "Next", new NextMark[] { new(NextKind.StopWindow, Lap, Lap + 2, -1), new(NextKind.LowSun, Lap + 2, Lap + 9, -1, corner.Apex) });
        Assert.True(Play.For("sun.low").Find("sun.where") is { Where: var where } && where == Race.Track.PlaceAt(corner.Apex));
        Plant(Race.Strategy, "Next", Array.Empty<NextMark>());
        Assert.False(Play.For("sun.low").Has("sun.where"));
    }

    /// <summary>"Any time from lap 14 to lap 14" and "hold this pace" while he should push are no advice.</summary>
    [Fact]
    public void Of_the_window_and_the_pace_only_what_holds_now_is_said()
    {
        PlantPlan(new PlannedStop(Lap + 3, 40, float.NaN, 'D')).Plant(Race.Strategy, "Window", (Lap + 1, Lap + 4));
        Assert.NotNull(Say("window.any"));
        Plant(Race.Strategy, "Window", (Lap + 3, Lap + 3));
        Assert.Null(Say("window.any"));
        Plant(Race.Strategy, "Goal", new PaceGoal(GoalKind.Push, GoalReason.CarBehindIsAThreat, -1, 3, 1, float.NaN, Lap));
        Assert.NotNull(Say("goal.push"));
        Assert.Null(Say("goal.hold"));
        Assert.Null(Say("goal.save"));
    }

    /// <summary>25 seconds with all stops counted are not 25 seconds on the road.</summary>
    [Fact]
    public void A_net_gap_is_told_as_one()
    {
        Plant(Race.Strategy, "Goal", new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 25, 14, float.NaN, Lap));
        var sheet = Play.Whole();
        Assert.NotInRange(sheet.Value("ahead.gap_s"), 24, 26);
        foreach (var (language, right, wrong) in new[]
        {
            (Language.English, "With all stops counted it's {0} to the car ahead.", "The car ahead is {0} up the road."), (Language.Brazil, "Contando as paradas, são {0} para o da frente.", "O da frente está a {0}."),
            (Language.Spain, "Contando las paradas, son {0} con el de delante.", "El de delante está a {0}."),
        })
            foreach (var number in new[] { "{goal.net_gap_ahead_s}", Speaker.For(language).Say(sheet.Find("goal.net_gap_ahead_s")!.Value) })
            {
                Assert.Equal("", new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(right, number)).Complaint);
                Assert.NotEqual("", new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(wrong, number)).Complaint);
            }
    }

    /// <summary>What goes in is said once: by the strategist when he has a plan, else by how much is missing.</summary>
    [Fact]
    public void With_a_plan_nobody_hears_two_amounts_of_fuel()
    {
        PlantPlan(new PlannedStop(Lap + 3, 40, float.NaN, 'D'));
        var sheet = Play.Whole();
        Assert.Equal(40, sheet.Value("stop.add_l"));
        Assert.False(sheet.Has("fuel.add_l"));
        PlantPlan(new PlannedStop(Lap + 3, 0, float.NaN, 'D'));
        Assert.False(Play.Whole().Has("stop.add_l"));
    }

    /// <summary>On the grid the plan is there and can be asked for. "Stay out" would be no advice yet.</summary>
    [Fact]
    public async Task Before_the_start_he_hears_the_plan_but_no_order()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 2, RaceSeconds = 7200 }).WithoutStrategist();
        Assert.True(play.Until(() => play.Race.Session is { IsRace: true, Racing: false } && play.Race.Me >= 0, 5));
        var plan = new StopOption { Stops = [new PlannedStop(24, 60, float.NaN, 'D')] };
        FactsRace.Plant(play.Race.Strategy, "Plan", plan);
        FactsRace.Plant(play.Race.Strategy, "Letters", new (char, StopOption)[] { ('A', plan) });
        var sheet = play.Whole();
        Assert.Equal((24, 60), (sheet.Value("stop.on_lap"), sheet.Value("stop.add_l")));
        Assert.False(sheet.Has("stop.call"));
        var asked = await Lookups.AnswerAsync(new ToolCall("1", "test_plan", """{"stop_in_laps":3,"tyres":"best","fuel":-1}"""), play.Race, FactsRace.Rules, CancellationToken.None);
        Assert.Equal(24, asked.Value("plan_a.next_stop_on_lap"));
        Assert.False(asked.Has("problem.why"));
    }

    [Fact]
    public void What_a_stop_brings_is_said_as_a_forecast()
    {
        PlantPlan(new PlannedStop(Lap, 40, float.NaN, 'D'), new PlannedStop(Lap + 9, 20, float.NaN, TyreMark.Unknown));
        Plant(Race.Strategy, "Window", (Lap, Lap + 3)).Plant(Race.Strategy, "FreeTyres", 4);
        Plant(Race.Strategy, "IfStopNow", new RejoinForecast { ClassPosition = 5, CarAhead = 4, GapAhead = 2.6f, CarBehind = -1, GapBehind = float.NaN, TrafficCost = 0.2f, PitLoss = 41, Trust = Trust.Estimated });
        Assert.Equal("If you stop now, you come out P five, about two point six behind the next car, I think.", Say("answer.rejoin"));
        Assert.Equal("Box this lap. Clean air.", Say("box.clean-air"));
        Assert.Equal("Take new tyres at the stop. They cost no time, the fuel takes longer.", Say("tyres.free"));
        Assert.Equal("For the stop: forty litres and slicks. Press confirm and I'll set it.", Say("pit.ask"));
        var whole = Play.Whole();
        Assert.Equal((2, "box"), (whole.Value("stop.stops_left"), whole.Text("stop.call")));
        Assert.Equal(Race.Info.Driver(4)!.CarNumber, whole.Text("stop.now_ahead_car"));
        Assert.All(whole.Facts.Where(fact => fact.Path.StartsWith("stop.now_", StringComparison.Ordinal) && !float.IsNaN(fact.Value)), fact => Assert.Equal(Trust.Estimated, fact.Trust));
    }

    [Theory]
    [InlineData(GoalKind.Push, GoalReason.CarBehindIsAThreat, "goal.push", "Push now. The car behind can still take your place.")]
    [InlineData(GoalKind.Push, GoalReason.CarAheadIsInReach, "goal.push", "Push now. The place ahead is in reach.")]
    [InlineData(GoalKind.Hold, GoalReason.NobodyNear, "goal.hold", "Hold this pace. With all stops counted it's about thirty-five seconds ahead and about fifty-three seconds behind.")]
    [InlineData(GoalKind.Hold, GoalReason.PointsNearlyGone, "goal.hold", "Hold this pace and leave room. Any contact is a penalty now.")]
    [InlineData(GoalKind.Save, GoalReason.SavingSkipsAStop, "goal.save", "Save fuel now, on every lap. It spares us a stop.")]
    public void The_word_for_the_pace_comes_with_its_reason(GoalKind kind, GoalReason reason, string call, string spoken)
    {
        Plant(Race.Strategy, "Goal", new PaceGoal(kind, reason, 1, 35.2f, 52.8f, 0.1f, Lap));
        Assert.Equal(spoken, Say(call));
        foreach (var other in new[] { "goal.push", "goal.hold", "goal.save" }.Where(other => other != call))
            Assert.True(Say(other) is null || other == "goal.hold", other);
    }

    /// <summary>The goal counts all stops. "The car ahead is in reach" would send him after the wrong car when that rival drives far behind him.</summary>
    [Fact]
    public void A_rival_on_the_other_side_of_him_on_the_road_is_not_the_car_ahead()
    {
        var mine = Race.Standings.PlaceOf(Race.Me);
        int At(int place) => Enumerable.Range(0, Race.Frame.CarCount).First(car => Race.SameClass(car, Race.Me) && Race.Standings.PlaceOf(car) == place);
        void Push(GoalReason reason, int car) => Plant(Race.Strategy, "Goal", new PaceGoal(GoalKind.Push, reason, car, 3, 2, float.NaN, Lap));
        PlantPlan(new PlannedStop(Lap + 4, 40, float.NaN, 'D'));
        Push(GoalReason.CarAheadIsInReach, At(mine - 1));
        Assert.Equal("Push now. The place ahead is in reach.", Say("goal.push"));
        Push(GoalReason.CarBehindIsAThreat, At(mine + 1));
        Assert.Equal("Push now. The car behind can still take your place.", Say("goal.push"));
        foreach (var (reason, car) in new[] { (GoalReason.CarAheadIsInReach, At(mine + 1)), (GoalReason.CarBehindIsAThreat, At(mine - 1)) })
        {
            Push(reason, car);
            Assert.Equal("Push now. After the stops it will be close, every second counts.", Say("goal.push"));
        }
    }

    /// <summary>
    /// The pit menu of LMU asks what shall be in the car after the stop, and of a car with virtual energy it takes no litres but a fuel ratio. A driver with 41 percent left
    /// heard "seven percent energy", set that, got nothing and had to stop twice more.
    /// </summary>
    [Theory]
    [InlineData(Language.English, "Energy to forty-seven percent and mediums.", "Energy to forty-seven percent, fuel ratio zero point nine eight, and mediums.", "Fuel to forty-six litres, no tyres.", "Nine litres and mediums.")]
    [InlineData(Language.Brazil, "Energia em quarenta e sete por cento e médios.", "Energia em quarenta e sete por cento, fuel ratio zero vírgula noventa e oito, e médios.", "Combustível até quarenta e seis litros, sem trocar pneus.", "Nove litros e médios.")]
    [InlineData(Language.Portugal, "Energia a quarenta e sete por cento e médios.", "Energia a quarenta e sete por cento, fuel ratio zero vírgula noventa e oito, e médios.", "Combustível até quarenta e seis litros, sem trocar pneus.", "Nove litros e médios.")]
    [InlineData(Language.Spain, "Energía al cuarenta y siete por ciento y medios.", "Energía al cuarenta y siete por ciento, ratio cero coma noventa y ocho, y medios.", "Combustible hasta cuarenta y seis litros, sin cambiar neumáticos.", "Nueve litros y medios.")]
    [InlineData(Language.LatinAmerica, "Energía al cuarenta y siete por ciento y medias.", "Energía al cuarenta y siete por ciento, ratio cero punto noventa y ocho, y medias.", "Combustible hasta cuarenta y seis litros, sin cambiar llantas.", "Nueve litros y medias.")]
    public void In_LMU_he_hears_what_he_has_to_set_in_the_pit_menu(Language language, string energy, string withRatio, string litres, string inRFactor2)
    {
        var stop = new PlannedStop(12, 9, 7, 'M') { FuelAfter = 46, EnergyAfter = 47 };
        Assert.Equal(energy, Told(Sim.LeMansUltimate, DemoScript.Gt3, stop, fuel: 32));
        Assert.Equal(withRatio, Told(Sim.LeMansUltimate, DemoScript.Gt3, stop, fuel: 28));
        Assert.Equal(withRatio, Told(Sim.LeMansUltimate, DemoScript.Gt3, stop, fuel: 38));
        Assert.Equal(litres, Told(Sim.LeMansUltimate, DemoScript.Lmp2, stop with { Energy = float.NaN, Tyres = TyreMark.Unknown }, fuel: 32));
        Assert.Equal(inRFactor2, Told(Sim.RFactor2, DemoScript.Gt3, stop with { Energy = float.NaN }, fuel: 32));

        string? Told(Sim sim, DemoClass car, PlannedStop stop, float fuel)
        {
            var play = new FactsRace(DemoScript.Dry with { Sim = sim, Field = [(car, 3)], Player = 1, RaceSeconds = 2400 }).WithoutStrategist().To(300);
            FactsRace.Plant(play.Race.Strategy, "Plan", new StopOption { Stops = [stop] });
            foreach (var (plan, level, use) in new[] { (play.Race.Fuel, fuel, 2.87f), (play.Race.Energy, 33f, 2.95f) })
            {
                FactsRace.Plant(plan, "Level", level);
                FactsRace.Plant(plan, "PerLap", use);
            }
            return new Phrases(language, Character.CalmPro, new SpeakingTime(language)).Say("pit.tell", play.For("pit.tell"), room: 1)?.Text;
        }
    }

    /// <summary>LMU has a forecast, but it is read only when he has switched that on. Nobody had told him.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate, false, "I have no forecast. You can switch it on in the app.")]
    [InlineData(Sim.LeMansUltimate, true, "I don't have a forecast.")]
    [InlineData(Sim.RFactor2, false, "I don't have a forecast.")]
    public void Who_asks_for_the_forecast_hears_where_he_can_switch_it_on(Sim sim, bool isOn, string answer)
    {
        var play = new FactsRace(DemoScript.Dry with { Sim = sim, Field = [(DemoScript.Gt3, 2)], Player = 1 }).WithoutStrategist().To(100);
        play.Race.Settings = new RaceSettings { LmuLocalPage = isOn };
        Assert.Equal(answer, new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("answer.forecast", play.For("answer.forecast"))?.Text);
    }

    /// <summary>"Half a litre to the flag" he can drive. When it is next to nothing the word alone has to do.</summary>
    [Fact]
    public void Who_has_to_save_to_the_flag_hears_how_much_in_all()
    {
        var toGo = Race.Finish.LapsToGo;
        void Save(float litres) => Plant(Race.Strategy, "Goal", new PaceGoal(GoalKind.Save, GoalReason.SavingReachesTheFlag, -1, 35.2f, 52.8f, litres / toGo, Lap));
        Save(0.5f);
        Assert.Equal("Save about zero point five litres to the flag. Then we need no other stop.", Say("goal.save"));
        Assert.Equal(0.5f, Play.Whole().Value("goal.save_total_l"), 0.01f);
        Save(0.04f);
        Assert.Equal("Save fuel now. That way we reach the flag without another stop.", Say("goal.save"));
        // In LMU it is the energy that ends first.
        Plant(Race.Energy, "Available", true).Plant(Race.Energy, "LapsLeft", 1f);
        Save(3);
        Assert.Equal("Save about three percent energy to the flag. Then we need no other stop.", Say("goal.save"));
        Plant(Race.Strategy, "Goal", new PaceGoal(GoalKind.Save, GoalReason.SavingSkipsAStop, -1, 35.2f, 52.8f, 0.1f, Lap));
        Assert.Equal("Save energy now, on every lap. It spares us a stop.", Say("goal.save"));
    }

    /// <summary>In a recorded race he heard "he still has to stop, just follow" about a car that was right behind him.</summary>
    [Fact]
    public void Whom_he_shall_follow_is_in_front_of_him()
    {
        foreach (var row in Race.Standings.Mine!.Rows)
            if (row.Car != Race.Me)
                Assert.Equal(Race.Frame.Cars[row.Car].RaceDistance > Race.Frame.PlayerCar.RaceDistance ? "ahead" : "behind", Assert.Single(Play.For("race.he-stops", new CallSubject(row.Car)).Facts, fact => fact.Path == "fight.he_is").Text);
        foreach (var language in Enum.GetValues<Language>())
        {
            string Words(string where) => new Phrases(language, Character.CalmPro, new SpeakingTime(language)).Say("race.he-stops", new FactSheet(default, sendNames: false).Block("fight").Word("he_stops", "yes").Word("he_is", where), 2)!.Text;
            Assert.NotEqual(Words("ahead"), Words("behind"));
            if (language == Language.English) Assert.Equal(("He still has to stop. Just follow.", "He still has to stop. Let him go."), (Words("ahead"), Words("behind")));
        }
    }

    [Fact]
    public void Every_door_is_told_by_its_own_call()
    {
        Plant(Race.Strategy, "Doors", new Door[] { new(DoorKind.SkipAStop, Lap + 2, 30, 0.03f), new(DoorKind.OtherTyres, Lap + 5, 12, float.NaN) });
        string At(int laps) => Speaker.For(Language.English).Number(Lap + laps);
        Assert.Equal("Last chance to skip the stop. Save three percent.", Say("door.skip-stop"));
        Assert.Equal($"Wets pay only until lap {At(5)}. Decide now, I think.", Say("door.tyres"));
    }

    [Fact]
    public void Saving_is_called_too_dear_only_when_the_laps_to_come_cost_more_than_a_stop()
    {
        var toGo = Race.Finish.LapsToGo;
        Plant(Race.Strategy, "Saving", new SavingBill(50 / toGo, 10, 35, 8, 52, [2, 5], Trust.Estimated));
        Assert.Equal("While you save we lose more than a stop costs. Drive normally.", Say("saving.too-dear"));
        Assert.StartsWith("Lift fifty metres earlier", Say("saving.where"), StringComparison.Ordinal);
        Plant(Race.Strategy, "Saving", new SavingBill(20 / toGo, 90, 35, 8, 52, [], Trust.Estimated));
        Assert.Null(Say("saving.too-dear"));
        Assert.Null(Say("saving.where"));
        Plant(Race.Strategy, "Saving", new SavingBill(float.NaN, float.NaN, 35, 6, float.NaN, [], Trust.Unknown));
        Assert.Equal("You are saving. Give me a few normal laps, so I can see what it costs.", Say("saving.unknown"));
    }

    [Fact]
    public void The_drivers_own_rules_and_orders_are_read_back_as_he_gave_them()
    {
        Assert.Equal("Your rule: calm until lap ten.", Say("rule.due", new CallSubject(-1, Rule: new OwnRule { Kind = OwnRuleKind.CalmUntilLap, Value = 10 })));
        Assert.Equal("Your rule: careful from eight points on.", Say("rule.due", new CallSubject(-1, Rule: new OwnRule { Kind = OwnRuleKind.CarefulFromPoints, Value = 8 })));
        Assert.Equal("Your rule: leave room in turn one.", Say("rule.due", new CallSubject(-1, Rule: new OwnRule { Kind = OwnRuleKind.LeaveRoomAtTurn, Value = 1 })));
        Assert.Equal("Your rule: stop no later than lap twenty-four.", Say("rule.due", new CallSubject(-1, Rule: new OwnRule { Kind = OwnRuleKind.StopNoLaterThanLap, Value = 24 })));
        Assert.Null(Say("rule.due"));
        (Order Order, string Spoken)[] orders =
        [
            (new Order(OrderWhen.GapUnder, 1, "gap-behind", Side.Behind), "Copy. I'll tell you when he is within one second behind."), (new Order(OrderWhen.GapOver, 2.5f, "gap-ahead", Side.Ahead), "Copy. I'll tell you when the gap ahead is over two point five."),
            (new Order(OrderWhen.EveryLaps, 1, "gap-behind", Side.Behind, 5), "Copy. Every lap, for five laps."), (new Order(OrderWhen.EveryLaps, 3, "fuel"), "Copy. Every three laps."),
            (new Order(OrderWhen.OnLap, 20), "Copy. I'll remind you on lap twenty."), (new Order(OrderWhen.InLaps, 3), "Copy. I'll remind you in three laps."), (new Order(OrderWhen.InMinutes, 10), "Copy. I'll remind you in ten minutes."),
            (new Order(OrderWhen.FuelUnder, 2, "fuel"), "Copy. I'll tell you when there's fuel for two laps."), (new Order(OrderWhen.AtTurn, 5), "Copy. I'll remind you in turn five."), (new Order(OrderWhen.RainStarts), "Copy. I'll tell you."),
            (new Order(OrderWhen.LapsLeft, 10, "laps"), "Copy. I'll tell you with ten laps to go."), (new Order(OrderWhen.MinutesLeft, 30, "laps"), "Copy. I'll tell you with thirty minutes to go."),
        ];
        foreach (var (order, spoken) in orders) Assert.Equal(spoken, Say("order.set", new CallSubject(-1, Order: order)));
        Assert.Equal("Lap twenty. You asked me to remind you.", Say("order.due", new CallSubject(-1, Order: new Order(OrderWhen.OnLap, 20))));
    }

    [Fact]
    public void A_forecast_the_driver_has_read_is_told_with_its_chance_and_grows_old()
    {
        var now = Race.Frame.SessionTime;
        Race.Weather.Take([new RainPoint(now, now + 1200, 0.1f, 0, true), new RainPoint(now + 1200, now + 3000, 0.6f, 0.3f, true)]);
        _undo.Add(() => Race.Weather.Take([]));
        Assert.Equal("I think rain is coming in twenty minutes. Chance is sixty percent.", Say("answer.forecast"));
        Assert.Equal(20, Play.Whole().Value("weather.rain_in_min"));
        Race.Weather.Take([new RainPoint(now, now + 9000, 0.1f, 0, false)]);
        Assert.Equal("No rain in the forecast.", Say("answer.forecast"));
        // Ten minutes of dry weather say nothing about the whole race.
        Race.Weather.Take([new RainPoint(now, now + 600, 0.1f, 0, false)]);
        Assert.Equal("The chance of rain is ten percent at most.", Say("answer.forecast"));
        Race.Weather.Take([new RainPoint(now - 900, now - 1, 0.9f, 0, false)]);
        Assert.Equal("I don't have a forecast.", Say("answer.forecast"));
    }

    /// <summary>"How long will it rain?" The brain must not have to read that out of a list, and without a brain there is a forecast too.</summary>
    [Fact]
    public void While_it_rains_he_says_how_long()
    {
        var play = new FactsRace(DemoScript.RainBegins with { Field = [(DemoScript.Gtp, 3)], Player = 1 }).To(1740).To(1800, 0.1);
        var now = play.Frame.SessionTime;
        string? Say() => new Phrases(Language.English, Character.CalmPro, new SpeakingTime(Language.English)).Say("answer.forecast", play.For("answer.forecast"))?.Text;
        Assert.Equal("I don't have a forecast.", Say());
        play.Race.Weather.Take([new RainPoint(now - 60, now + 600, 0.8f, 0.3f, true), new RainPoint(now + 600, now + 1500, 0.6f, 0.1f, true), new RainPoint(now + 1500, now + 5000, 0.1f, 0, true)]);
        Assert.Equal("I think the rain goes on for twenty-five minutes.", Say());
        Assert.False(play.Whole().Has("weather.rain_in_min"));
        play.Race.Weather.Take([new RainPoint(now - 60, now + 600, 0.8f, 0.3f, true)]);
        Assert.Equal("I think it rains for at least ten minutes.", Say());
        // "It's going to rain in a minute." How long he has not said, and half an hour is only what the strategist takes it for.
        play.Race.Weather.Take(Forms.ForecastFrom("""{"periods":[{"from_min":1,"to_min":0,"chance_pct":100,"rain":"light"}]}""", now - 120, out _)!);
        Assert.Equal("It's raining. The forecast doesn't say how long.", Say());
        Assert.DoesNotContain(play.Whole().Facts, fact => fact.Path.StartsWith("weather.rain_", StringComparison.Ordinal) && fact.Kind == FactKind.Minutes);
    }

    [Fact]
    public void Ahead_of_and_behind_the_last_race_are_not_mixed_up()
    {
        Plant(Race.Delta, "AgainstLastRace", Reading.Measured(14.2f));
        Assert.Equal("You are fourteen seconds ahead of your last race here.", Say("last-race"));
        Plant(Race.Delta, "AgainstLastRace", Reading.Measured(-8.6f));
        Assert.Equal("You are nine seconds behind your last race here.", Say("last-race"));
    }

    [Fact]
    public void A_place_the_game_does_not_call_by_name_is_never_a_turn()
    {
        Assert.Equal("Many make mistakes in turn ten today. Leave some margin.", Say("trap", new CallSubject(-1, new Place(PlaceKind.Turn, 10, "", 0.4f))));
        Assert.Equal("Careful at Raidillon. You've had trouble there before.", Say("hotspot", new CallSubject(-1, new Place(PlaceKind.Turn, 4, "Raidillon", 0.2f))));
        Assert.Null(Say("hotspot"));
    }
}
