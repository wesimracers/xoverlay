using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.FactTests;

/// <summary>What the AI can ask: right answers, honest ones when a question makes no sense, and never an exception on the race thread.</summary>
[Collection(FactsCollection.Name)]
public sealed class FactsLookupTests
{
    private static readonly DemoScript Script = DemoScript.Dry with { Field = [(DemoScript.Gtp, 8), (DemoScript.Lmp2, 6), (DemoScript.Gt3, 9)], Player = 4, RaceSeconds = 3900 };
    /// <summary>Lap 35 or so, after the first stops.</summary>
    private static readonly Lazy<FactsRace> Shared = new(() => new FactsRace(Script).To(3240).To(3300, 0.1));

    private static FactSheet Ask(string name, string input, FactsRace? play = null, PictureRules? rules = null) =>
        Lookups.AnswerAsync(new ToolCall("1", name, input), (play ?? Shared.Value).Race, rules ?? FactsRace.Rules, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>OpenAI, Claude, Gemini and Grok each refuse other parts of JSON schemas. These few words work for all of them.</summary>
    [Fact]
    public void Every_schema_is_one_all_four_services_accept()
    {
        string[] allowed = ["type", "properties", "required", "additionalProperties", "description", "enum"];
        Assert.InRange(Lookups.All.Count, 5, 11);
        Assert.Equal(Lookups.All.Count, Lookups.All.Select(tool => tool.Name).Distinct().Count());
        foreach (var tool in Lookups.All)
        {
            Assert.InRange(tool.Description.Length, 30, 300);
            Assert.Equal("object", tool.Schema.GetProperty("type").GetString());
            Assert.False(tool.Schema.GetProperty("additionalProperties").GetBoolean());
            var names = tool.Schema.GetProperty("properties").EnumerateObject().Select(input => input.Name).ToList();
            // Gemini refuses an object without any input.
            Assert.NotEmpty(names);
            Assert.Equal(names, tool.Schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()));
            foreach (var input in tool.Schema.GetProperty("properties").EnumerateObject())
            {
                Assert.All(input.Value.EnumerateObject(), word => Assert.Contains(word.Name, allowed));
                Assert.Contains(input.Value.GetProperty("type").GetString(), new[] { "string", "integer" });
            }
            Assert.All(tool.Schema.EnumerateObject(), word => Assert.Contains(word.Name, allowed));
        }
        Assert.InRange(Lookups.All.Sum(tool => tool.Name.Length + tool.Description.Length + tool.Schema.GetRawText().Length), 0, 6500);
    }

    [Theory]
    [InlineData("me", "me")]
    [InlineData("Me", "me")]
    [InlineData("ahead", "ahead")]
    [InlineData("the leader", "car_{0}")]
    [InlineData("P1", "car_{0}")]
    [InlineData("p 1", "car_{0}")]
    [InlineData("GTP P1", "car_{0}")]
    [InlineData("P1 in GTP", "car_{0}")]
    [InlineData("GTP", "car_{0}")]
    [InlineData("#{0}", "car_{0}")]
    [InlineData("car {0}", "car_{0}")]
    [InlineData("0{0}", "car_{0}")]
    public void A_car_is_found_by_whatever_the_driver_calls_it(string asked, string block)
    {
        var race = Shared.Value.Race;
        var leader = race.Info.Driver(race.Standings.Mine!.Rows[0].Car)!.CarNumber;
        var sheet = Ask("get_car", JsonSerializer.Serialize(new Dictionary<string, string> { ["car"] = string.Format(asked, leader) }));
        Assert.True(sheet.Has(string.Format(block, leader) + ".car"), sheet.ToJson());
        Assert.False(sheet.Has("problem.why"));
    }

    [Fact]
    public void A_name_is_found_without_its_accents_and_two_people_of_that_name_are_both_told()
    {
        var play = Shared.Value;
        var car = play.Info.Drivers.First(driver => driver!.Name == "C. Novák")!;
        var sheet = Ask("get_car", """{"car":"novak"}""");
        Assert.Contains(sheet.Facts, fact => fact.Path == $"car_{car.CarNumber}.car");
        Assert.Equal(play.Info.Drivers.Count(driver => driver!.Name == "C. Novák") > 1 ? "which_car" : null, sheet.Text("problem.why"));
        // The names stay here, but the driver may still use them.
        var numbers = Ask("get_car", """{"car":"Novák"}""", rules: FactsRace.Rules with { Names = false });
        Assert.Contains(numbers.Facts, fact => fact.Path == $"car_{car.CarNumber}.car");
        Assert.DoesNotContain("Nov", numbers.ToJson(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_number_in_two_classes_gives_both_cars_and_asks()
    {
        var play = new FactsRace(Script);
        play.Info = play.Info with { Drivers = [.. play.Info.Drivers.Select(driver => driver!.CarIndex is 1 or 20 ? driver with { CarNumber = "8" } : driver)] };
        play.To(500);
        var sheet = Ask("get_car", """{"car":"8"}""", play);
        Assert.Equal("which_car", sheet.Text("problem.why"));
        Assert.Equal(("8", "8", "GT3"), (sheet.Text("car_8_gtp.car"), sheet.Text("car_8_gt3.car"), sheet.Text("car_8_gt3.class")));
        Assert.Equal("which_car", Ask("list_laps", """{"car":"8","count":3}""", play).Text("problem.why"));
    }

    /// <summary>An unknown car, a lap after the finish, a class that is not here: the answer says so and what there is, and holds no number to talk about.</summary>
    [Theory]
    [InlineData("get_car", """{"car":"999"}""", "unknown_car")]
    [InlineData("get_car", """{"car":"P99"}""", "unknown_car")]
    [InlineData("get_car", """{"car":""}""", "unknown_car")]
    [InlineData("get_car", "{}", "unknown_car")]
    [InlineData("get_car", "not json", "unknown_car")]
    [InlineData("get_field", """{"class":"LMP3","from_place":1,"count":5}""", "unknown_class")]
    [InlineData("list_laps", """{"car":"Hamilburg","count":5}""", "unknown_car")]
    [InlineData("compare_cars", """{"car_a":"me","car_b":"GT3 P1","laps":10}""", "other_class")]
    [InlineData("compare_cars", """{"car_a":"me","car_b":"me","laps":10}""", "same_car")]
    [InlineData("get_driving", """{"corner":77}""", "unknown_corner")]
    [InlineData("test_plan", """{"stop_in_laps":200,"tyres":"best","fuel":-1}""", "after_the_finish")]
    [InlineData("press_the_pit_button", "{}", "no_such_look_up")]
    public void A_question_without_sense_gets_an_honest_answer(string name, string input, string why)
    {
        var sheet = Ask(name, input);
        Assert.Equal(why, sheet.Text("problem.why"));
        Assert.True(sheet.Text("problem.say")!.Length > 10);
        Assert.DoesNotContain(sheet.Facts, fact => !float.IsNaN(fact.Value));
    }

    /// <summary>Where the time against a rival went: what is told makes up the gap, and nobody can turn lost into won.</summary>
    [Fact]
    public void The_bill_against_a_rival_makes_up_the_gap_and_keeps_its_direction()
    {
        (Language Language, string Lost, string Won)[] sentences =
        [
            (Language.English, "You lost {0} to him there.", "You won {0} there."), (Language.English, "Most of it was lost there, {0}.", "You won {0} back there."),
            (Language.Brazil, "Você perdeu {0} pra ele assim.", "Você ganhou {0} aí."), (Language.Portugal, "Perdeste {0} para ele assim.", "Ganhaste {0} aí."),
            (Language.Spain, "Has perdido {0} con él por eso.", "Ahí has ganado {0}."), (Language.LatinAmerica, "Perdiste {0} con él por eso.", "Ahí ganaste {0}."),
        ];
        var (lost, won) = (0, 0);
        foreach (var other in new[] { "leader", "ahead", "behind", "P2", "P8" })
        {
            var sheet = Ask("compare_cars", $$"""{"car_a":"me","car_b":"{{other}}","laps":10}""");
            var bill = sheet.Facts.Where(fact => fact.Path.StartsWith("bill_", StringComparison.Ordinal)).ToList();
            Assert.True(bill.Count > 1, $"no bill against {other}: {sheet.ToJson()}");
            var parts = bill.Where(fact => fact is { Kind: FactKind.Seconds, Trust: Trust.Measured }).ToList();
            var sum = parts.Sum(fact => fact.Path.Contains(".lost_", StringComparison.Ordinal) ? fact.Value : -fact.Value);
            var isAhead = sheet.Facts.First(fact => fact.Path.EndsWith(".side", StringComparison.Ordinal)).Text == "ahead";
            if (sheet.Facts.Where(fact => fact.Path.Contains($".gap_after_lap_{bill.First(fact => fact.Kind == FactKind.LapNumber).Value}_", StringComparison.Ordinal)).ToList() is [var after])
                Assert.InRange(sum - (isAhead ? after.Value : -after.Value), -3, 3);
            foreach (var part in parts)
            {
                var isLost = part.Path.Contains(".lost_", StringComparison.Ordinal);
                (lost, won) = isLost ? (lost + 1, won) : (lost, won + 1);
                foreach (var (language, forLost, forWon) in sentences)
                {
                    var (right, wrong) = isLost ? (forLost, forWon) : (forWon, forLost);
                    var path = "{" + part.Path + "}";
                    Assert.Equal("", new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(right, path)).Complaint);
                    Assert.True(!new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(wrong, path)).Ok, $"{part.Path} is said as: {wrong}");
                }
            }
        }
        Assert.True(lost > 2 && won > 2, $"{lost} lost, {won} won");
    }

    [Fact]
    public void After_the_flag_he_can_still_ask_where_the_race_was_lost()
    {
        var play = new FactsRace(Script with { RaceSeconds = 1000 }).To(1300);
        Assert.True(play.Race.Finish.Finished);
        var sheet = Ask("compare_cars", """{"car_a":"me","car_b":"leader","laps":10}""", play);
        Assert.Contains(sheet.Facts, fact => fact.Path.StartsWith("bill_", StringComparison.Ordinal) && fact.Kind == FactKind.Seconds);
    }

    /// <summary>In a replay the game sends no pedals and no steering. What the lap times of all cars show he hears all the same.</summary>
    [Fact]
    public void Without_measurements_of_his_driving_he_hears_where_the_leaders_are_quicker()
    {
        const string everywhere = """{"corner":0}""", inTurn3 = """{"corner":3}""";
        var play = new FactsRace(Script with { Player = 7 }) { Twist = frame => frame.Player.Clear() }.To(200);
        Assert.Equal("no_data_yet", Ask("get_driving", inTurn3, play).Text("problem.why"));
        play.To(1200);
        var most = Ask("get_driving", everywhere, play);
        // He is slower in every corner alike, so no place is named.
        Assert.Equal("everywhere", most.Text("leaders.most"));
        Assert.InRange(most.Value("leaders.lost_s_per_lap"), 0.1f, 3);
        Assert.False(most.Has("corner_1.where"));
        Assert.Equal("not_measured", Ask("get_driving", inTurn3, play).Text("problem.why"));
    }

    /// <summary>Between the brake and the throttle lies most of the time that a corner costs.</summary>
    [Fact]
    public void Of_one_corner_he_hears_brake_coasting_and_throttle_as_usual_and_as_at_his_best()
    {
        var play = new FactsRace(Script).To(900, 0.05);
        var corner = play.Race.Driving.Corners.First(known => play.Race.Driving.BestAndUsual(known.Corner) is not null).Corner;
        var (best, usual) = play.Race.Driving.BestAndUsual(corner)!.Value;
        var sheet = Ask("get_driving", $$"""{"corner":{{corner}}}""", play);
        foreach (var (name, pass) in new[] { ("usual", usual), ("best", best) })
        {
            Assert.Equal(pass.BrakePoint, sheet.Value($"corner.{name}_brake_point_m"), 0.51f);
            Assert.Equal(pass.TrailBraking * 100, sheet.Value($"corner.{name}_trail_braking_pct"), 0.51f);
            Assert.Equal(pass.CoastSeconds, sheet.Value($"corner.{name}_coasting_s"), 0.051f);
            Assert.Equal(pass.ThrottlePoint, sheet.Value($"corner.{name}_throttle_behind_slowest_point_m"), 0.51f);
        }
    }

    [Fact]
    public void Whatever_an_AI_writes_nothing_breaks()
    {
        var faults = new List<string>();
        void Note(string line) { if (line.Contains("look-up", StringComparison.Ordinal)) faults.Add(line); }
        Log.Written += Note;
        var random = new Random(3);
        string[] values = ["\"me\"", "\"P\"", "\"P-1\"", "\"p1p2\"", "\"\"", "\"{}\"", "-5", "0", "3", "1e9", "2.7", "\"7\"", "null", "true", "[]", "{\"a\":1}", "\"GT3 P\"", "\"\\uD83D\\uDE00\"", "\"all\"", "\"keep\""];
        FactsRace[] races = [Shared.Value, new FactsRace(Script).To(3), new FactsRace(Script).To(70), new FactsRace(Script with { Sim = Sim.LeMansUltimate, RaceSeconds = 600 }).To(900)];
        for (var i = 0; i < 600; i++)
        {
            var tool = Lookups.All[random.Next(Lookups.All.Count)];
            var input = "{" + string.Join(",", tool.Schema.GetProperty("properties").EnumerateObject().Select(one => $"\"{one.Name}\":{values[random.Next(values.Length)]}")) + "}";
            var sheet = Ask(tool.Name, input, races[random.Next(races.Length)]);
            using var _ = JsonDocument.Parse(sheet.ToJson());
            if (sheet.Facts.Count == 0) faults.Add($"{tool.Name} {input} says nothing");
        }
        Log.Written -= Note;
        Assert.Empty(faults);
    }

    [Fact]
    public void Laps_and_stops_are_those_that_were_driven()
    {
        var (play, me) = (Shared.Value, Script.Player);
        var laps = Ask("list_laps", """{"car":"me","count":3}""");
        var newest = play.Truth.LapsCompleted(me);
        Assert.Equal(play.Truth.LineCrossings(me)[^1] - play.Truth.LineCrossings(me)[^2], laps.Value($"me_laps.lap_{newest}_time"), 0.06);
        var visit = play.Truth.PitVisits(me)[0];
        var stops = Ask("list_stops", """{"car":"me"}""");
        Assert.Equal((visit.Lap, true), (stops.Value("me_stops.stop_1_lap"), Math.Abs(visit.Stood - stops.Value("me_stops.stop_1_standing_s")) < 1));
        Assert.InRange(stops.Value("me_stops.stop_1_fuel_added_l"), visit.Fuel - 1, visit.Fuel + 1);
        Assert.Equal("pit", Ask("list_laps", """{"car":"me","count":12}""").Text($"me_laps.lap_{visit.Lap}_does_not_count"));
        // Each lap has its own sectors, numbered as in the picture, and they make up its time.
        foreach (var lap in new[] { newest - 1, newest }) Assert.Equal(laps.Value($"me_laps.lap_{lap}_time"), Enumerable.Range(1, 3).Sum(sector => laps.Value($"me_laps.lap_{lap}_sector_{sector}_s")), 0.16);
    }

    /// <summary>Models write 3, 3.0 and "3". Of "2,5" nobody knows what is meant, and it must not become 25: then the usual number counts.</summary>
    [Theory]
    [InlineData("3", 3)]
    [InlineData("3.0", 3)]
    [InlineData("\"3\"", 3)]
    [InlineData("\"2,5\"", 5)]
    public void A_number_in_a_question_is_read_as_the_model_means_it(string count, int laps) =>
        Assert.Equal(laps, Ask("list_laps", $$"""{"car":"me","count":{{count}}}""").Facts.Count(fact => fact.Path.StartsWith("me_laps.lap_", StringComparison.Ordinal) && fact.Path.EndsWith("_time", StringComparison.Ordinal)));

    [Fact]
    public void Two_rivals_are_compared_by_who_is_in_front_and_the_past_gaps_are_the_measured_ones()
    {
        var race = Shared.Value.Race;
        var (first, second) = (race.Standings.Mine!.Rows[0].Car, race.Standings.Mine.Rows[1].Car);
        var sheet = Ask("compare_cars", """{"car_a":"P2","car_b":"P1","laps":10}""");
        var block = $"gap_{race.Info.Driver(first)!.CarNumber}_{race.Info.Driver(second)!.CarNumber}.";
        Assert.Equal(race.Info.Driver(first)!.CarNumber, sheet.Text(block + "front_car"));
        var lap = Math.Min(race.Laps[first].All[^1].Number, race.Laps[second].All[^1].Number);
        var lines = (Shared.Value.Truth.LineCrossings(second)[lap], Shared.Value.Truth.LineCrossings(first)[lap]);
        Assert.Equal(lines.Item1 - lines.Item2, sheet.Value($"{block}gap_after_lap_{lap}_s"), 0.1);
    }

    [Fact]
    public void A_stop_beyond_the_last_drop_is_impossible_and_the_strategist_is_not_waited_for_on_the_race_thread()
    {
        var play = new FactsRace(Script).To(1700).To(1760, 0.1);
        var laps = play.Whole().Value("fuel.left_laps");
        var sheet = Ask("test_plan", $$"""{"stop_in_laps":{{(int)laps + 2}},"tyres":"best","fuel":-1}""", play);
        Assert.StartsWith("no", sheet.Text("plan.possible"), StringComparison.Ordinal);
        Assert.Equal(laps, sheet.Value("plan.tank_lasts_laps"), 0.11);
        Assert.Contains(sheet.Facts, fact => fact.Path.StartsWith("plan_result.", StringComparison.Ordinal));
    }

    /// <summary>"Who's ahead?" from the only one of his class: there is nobody, which is not the same as a car we do not know.</summary>
    [Fact]
    public void Where_nobody_is_the_answer_says_so()
    {
        var play = new FactsRace(DemoScript.Dry with { Field = [(DemoScript.Gtp, 1), (DemoScript.Gt3, 6)], Player = 0, RaceSeconds = 1800 }).To(600);
        Assert.Equal("yes", play.Whole().Text("leader.is_me"));
        foreach (var side in new[] { "ahead", "behind" })
        {
            Assert.Equal("nobody_there", Ask("get_car", $$"""{"car":"{{side}}"}""", play).Text("problem.why"));
            Assert.Equal("nobody_there", Ask("compare_cars", $$"""{"car_a":"me","car_b":"{{side}}","laps":10}""", play).Text("problem.why"));
        }
        Assert.Equal("unknown_car", Ask("get_car", """{"car":"999"}""", play).Text("problem.why"));
    }

    /// <summary>Gaps between two others and to the first of another class: nobody may take them for a gap to the driver.</summary>
    [Fact]
    public void The_gaps_of_others_are_not_his()
    {
        var play = Shared.Value;
        var sheet = play.Whole().Join(Ask("get_field", """{"class":"GT3","from_place":2,"count":1}"""));
        var gap = sheet.Value("field_1.to_first_gap_s");
        foreach (var (language, sentence) in new[] { (Language.English, "The leader is {0} ahead."), (Language.Brazil, "O líder está {0} à frente."), (Language.Spain, "El líder está a {0} por delante.") })
        {
            Assert.NotEqual("", new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(sentence, "{field_1.to_first_gap_s}")).Complaint);
            if (MathF.Abs(gap - sheet.Value("leader.gap_s")) > 1) Assert.NotEqual("", new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(sentence, Speaker.For(language).Say(sheet.Find("field_1.to_first_gap_s")!.Value))).Complaint);
            Assert.Equal("", new SentenceCheck(language, sheet, isOurs: true).Check(string.Format(sentence, "{leader.gap_s}")).Complaint);
        }
    }

    /// <summary>The driver has asked something else meanwhile, or the strategist is stuck: an answer comes all the same.</summary>
    [Fact]
    public async Task A_plan_that_is_no_longer_waited_for_breaks_nothing()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var sheet = await Lookups.AnswerAsync(new ToolCall("1", "test_plan", """{"stop_in_laps":2,"tyres":"best","fuel":-1}"""), Shared.Value.Race, FactsRace.Rules, stop.Token);
        Assert.True(sheet.Has("plan_result.not_known"));
    }

    [Fact]
    public void Events_are_told_once_and_the_newest_first()
    {
        var sheet = Ask("list_events", """{"minutes":60,"about":"my_car"}""");
        var ages = sheet.Facts.Where(fact => fact.Path.EndsWith(".ago_s", StringComparison.Ordinal)).Select(fact => fact.Value).ToList();
        Assert.True(ages.Count > 1);
        Assert.Equal(ages.Order(), ages);
        Assert.All(sheet.Facts.Where(fact => fact.Path.EndsWith(".who", StringComparison.Ordinal)), fact => Assert.Equal("me", fact.Text));
        Assert.Equal("nothing", Ask("list_events", """{"minutes":1,"about":"track"}""").Text("problem.why"));
    }
}
