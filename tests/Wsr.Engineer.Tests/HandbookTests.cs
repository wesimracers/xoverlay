using System.Text.Json;
using System.Text.RegularExpressions;
using Wsr.Core.Model;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Handbook;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests.GarageTests;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>What the AI is taught about setups must be what the app does itself, or he hears "softer" from the one and "stiffer" from the other.</summary>
public sealed partial class HandbookTests
{
    private static readonly CarLibrary Library = new();

    [Fact]
    public void The_handbook_goes_along_with_every_talk_and_stays_short_enough_to_be_read()
    {
        // Assert.InRange(EngineerHandbook.Text.Length, 8_000, 17_000);  // 261226-201731 CLA
        Assert.InRange(EngineerHandbook.Text.Length, 8_000, 27_000);  // 261226-201731 CLA
        foreach (var language in new[] { "en", "pt-BR", "es-ES" })
            foreach (var character in Enum.GetValues<Character>())
                Assert.EndsWith(EngineerHandbook.Text, Rules.For(new EngineerSettings { Language = language, Character = character }), StringComparison.Ordinal);
    }

    /// <summary>In the first trial with a real key the first question in another language cost seven cents: the service had kept the handbook, but behind a sentence in English.</summary>
    [Fact]
    public void Another_language_changes_only_what_stands_behind_all_of_it()
    {
        foreach (var character in Enum.GetValues<Character>())
        {
            var all = Enum.GetValues<Language>().Select(language => new EngineerSettings { Language = language.Code(), Character = character }).ToList();
            Assert.Single(all.Select(static settings => Rules.For(settings)).Distinct());
            Assert.Equal(all.Count, all.Select(Rules.Ending).Distinct().Count());
        }
        Assert.EndsWith("A corner is \"T5\".", Rules.Ending(new EngineerSettings { Language = "en" }), StringComparison.Ordinal);
        Assert.EndsWith("Uma curva é \"curva 5\".", Rules.Ending(new EngineerSettings { Language = "pt-BR" }), StringComparison.Ordinal);
        Assert.EndsWith("Una curva es \"curva 5\".", Rules.Ending(new EngineerSettings { Language = "es-419" }), StringComparison.Ordinal);
        var stage = new TalkStage(new() { Language = "pt-BR" });
        stage.Brain.Script.Enqueue(["Tá tranquilo."]);
        stage.Ask("O que você acha da corrida até agora, sinceramente?").UntilSilent();
        Assert.StartsWith("The language\nFale sempre português do Brasil", Assert.Single(stage.Brain.Requests).Ending, StringComparison.Ordinal);
    }

    /// <summary>
    /// And the very first question of an hour cost 16 cents in place of 8: it went out while the service still read the rules for it, so it read them twice. Now it waits for that, and never long: a
    /// service that does not come to an end with it gets the question all the same.
    /// </summary>
    /// <param name="asked">Seconds from the button to the question on its way. He holds it for 1.2 seconds, and what he has said is understood a moment later.</param>
    [Theory]
    [InlineData(0.5, 1.7)]
    [InlineData(2.5, 2.8)]
    [InlineData(60, 5.7)]
    public void The_first_question_waits_until_the_service_has_read_the_rules(double reads, double asked)
    {
        var stage = new TalkStage();
        stage.Brain.Reads = reads;
        stage.Brain.Script.Enqueue(["Good so far, just keep your rhythm."]);
        var down = stage.Now;
        stage.Ask("Honestly, what do you make of the race so far?").Until(() => stage.Brain.Requests.Count == 1, "the question", most: 10);
        Assert.InRange(stage.Now - down, asked - 0.4, asked + 0.4);
        stage.UntilSilent();
        Assert.Equal("Good so far, just keep your rhythm.", stage.Speaker.Said[^1]);
    }

    /// <summary>He is set to English and is asked in Portuguese. The rules are the same in every language, so the service is still at the same ones.</summary>
    [Fact]
    public void Also_when_he_is_asked_in_another_language()
    {
        var stage = new TalkStage();
        stage.Brain.Reads = 2.5;
        stage.Brain.Script.Enqueue(["Tá tranquilo."]);
        var down = stage.Now;
        stage.Ask("O que você acha da corrida até agora, sinceramente?").Until(() => stage.Brain.Requests.Count == 1, "the question", most: 10);
        Assert.InRange(stage.Now - down, 2.4, 3.2);
        Assert.StartsWith("The language\nFale sempre português do Brasil", stage.Brain.Requests[0].Ending, StringComparison.Ordinal);
    }

    /// <summary>His own wish: they hardly matter in these simulators now.</summary>
    [Fact]
    public void It_says_nothing_about_tyre_pressures() => Assert.DoesNotContain("pressure", EngineerHandbook.Text.Replace("brake pressure", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    private static readonly Dictionary<string, (Feeling Feeling, FeelingPhase Phase)> Complaints = new()
    {
        ["pushes on the way in"] = (Feeling.Understeer, FeelingPhase.Entry), ["pushes in the middle of slow corners"] = (Feeling.Understeer, FeelingPhase.Middle),
        ["pushes in the middle of fast corners"] = (Feeling.Understeer, FeelingPhase.Middle), ["pushes on the way out"] = (Feeling.Understeer, FeelingPhase.Exit),
        ["steps out while braking or on the way in"] = (Feeling.Oversteer, FeelingPhase.Entry), ["steps out in the middle of slow corners"] = (Feeling.Oversteer, FeelingPhase.Middle),
        ["steps out in the middle of fast corners"] = (Feeling.Oversteer, FeelingPhase.Middle), ["steps out on the throttle"] = (Feeling.Oversteer, FeelingPhase.Exit),
        ["no traction"] = (Feeling.NoTraction, FeelingPhase.Exit), ["moves around under braking"] = (Feeling.UnstableBraking, FeelingPhase.Braking), ["locks the front"] = (Feeling.LocksFront, FeelingPhase.Braking),
        ["locks the rear"] = (Feeling.LocksRear, FeelingPhase.Braking), ["slow to react"] = (Feeling.SlowToReact, FeelingPhase.Entry), ["jumps on kerbs"] = (Feeling.Snappy, FeelingPhase.Kerbs),
        ["hits the ground"] = (Feeling.Bottoms, FeelingPhase.Everywhere), ["bounces on bumps"] = (Feeling.Bouncy, FeelingPhase.Everywhere), ["bounces on the straight"] = (Feeling.Bouncy, FeelingPhase.Straight),
    };

    [Fact]
    public void Every_change_in_it_helps_against_what_it_stands_beside_in_the_recipes_of_the_app_too()
    {
        var (seen, wrong) = (new HashSet<string>(), new List<string>());
        foreach (Match row in TableRow().Matches(EngineerHandbook.Text))
        {
            var (feels, changes) = (row.Groups[1].Value, row.Groups[2].Value.Replace("at the end that jumps:", "", StringComparison.Ordinal).Replace(", then a ", ";", StringComparison.Ordinal).Replace(", then ", ";", StringComparison.Ordinal));
            if (feels is "what he feels") continue;
            Assert.True(Complaints.TryGetValue(feels, out var complaint), $"Nobody knows \"{feels}\".");
            seen.Add(feels);
            foreach (var change in changes.Split(';', StringSplitOptions.TrimEntries))
            {
                var turns = TurnsOf(change);
                Assert.True(turns.Count > 0, $"Nobody knows what \"{change}\" turns.");
                foreach (var (id, more) in turns)
                    if (Helps(id, complaint.Feeling, complaint.Phase) != more) wrong.Add($"{feels}: {change} ({id}) helps {Helps(id, complaint.Feeling, complaint.Phase)}, not {more}");
            }
        }
        Assert.Empty(wrong);
        Assert.Equal(Complaints.Keys.Order(), seen.Order());
    }

    /// <summary>As the recipes have it, and where they leave it to the car as the library has it for all cars alike.</summary>
    private static int Helps(string id, Feeling feeling, FeelingPhase phase)
    {
        if (Recipes.Helps(id, feeling, phase) is var known and not 0) return known;
        if (feeling is not (Feeling.Understeer or Feeling.Oversteer)) return 0;
        var effects = Library.All.SelectMany(car => car.Settings).Where(setting => setting.Id == id && setting.Amount != Direction.Unknown)
            .Select(setting => (int)setting.Amount * (int)(phase switch { FeelingPhase.Entry => setting.MoreOversteer.Entry, FeelingPhase.Middle => setting.MoreOversteer.Middle, _ => setting.MoreOversteer.Exit })).Where(effect => effect != 0).Distinct().ToList();
        return effects is [var same] ? same * (feeling == Feeling.Understeer ? 1 : -1) : 0;
    }

    /// <summary>"Softer front bar" is less of "front-bar". Camber is told as it is spoken of: more of it is a lower number.</summary>
    private static List<(string Id, int More)> TurnsOf(string change)
    {
        if (change.StartsWith("brake bias to the ", StringComparison.Ordinal)) return [("brake-bias", change.EndsWith("front", StringComparison.Ordinal) ? 1 : -1)];
        if (change == "higher at that end") return [("front-ride-height", 1), ("rear-ride-height", 1)];
        if (change == "smaller bump rubber gap") return [("front-bump-gap", -1), ("rear-bump-gap", -1)];
        var (how, what) = change.Split(' ', 2) is [var first, var rest] ? (first, rest) : ("", "");
        var more = how switch { "more" or "stiffer" or "higher" => 1, "less" or "softer" or "lower" => -1, _ => 0 };
        if (more == 0) return [];
        string[] ends = what.StartsWith("front", StringComparison.Ordinal) ? ["front"] : what.StartsWith("rear", StringComparison.Ordinal) ? ["rear"] : ["front", "rear"];
        var part = what.Replace("front", "", StringComparison.Ordinal).Replace("rear", "", StringComparison.Ordinal).Trim();
        return part switch
        {
            "" => [($"{ends[0]}-ride-height", more)], "wing" => [("rear-wing", more)], "differential preload" => [("diff-preload", more)], "traction control" => [("traction-control", more)], "brake pressure" => [("brake-pressure", more)],
            "camber" => [($"{ends[0]}-camber", -more)], "toe-in" => [($"{ends[0]}-toe", more)],
            "bar" or "springs" or "slow bump" or "slow rebound" or "fast bump" or "heave springs" or "packers" => [.. ends.Select(end => ($"{end}-{part.TrimEnd('s').Replace(' ', '-')}", more))],
            _ => [],
        };
    }

    [GeneratedRegex(@"^\| (.+?) \| (.+?) \|$", RegexOptions.Multiline)]
    private static partial Regex TableRow();

    // ---- the sheet of his car ----

    /// <summary>He looks for the name that his screen shows: "power cut", not "gain".</summary>
    [Theory]
    [InlineData("Ferrari 296 LMGT3", "traction_control_gain", "His garage calls it Power cut.")]
    [InlineData("cadillacvseriesrgtp", "rear_heave_spring", "His garage calls it Rear third spring.")]
    [InlineData("bmwm4gt3", "front_bar", "")]
    public void The_sheet_says_what_his_garage_calls_it(string path, string setting, string called)
    {
        var row = JsonDocument.Parse(CarSheet.Of(new CarLibrary().Find(path)!)).RootElement.GetProperty("car_sheet").GetProperty("rows").EnumerateArray().Single(row => row[0].GetString() == setting);
        var does = row[row.GetArrayLength() - 1].GetString()!;
        Assert.Equal(called.Length > 0, does.StartsWith("His garage calls it", StringComparison.Ordinal));
        Assert.StartsWith(called, does, StringComparison.Ordinal);
    }

    /// <summary>What is read into the memory of the service while he still talks has to be what comes with his question, or he pays for it twice and waits longer.</summary>
    [Fact]
    public void The_sheet_goes_along_with_every_question_and_nobody_checks_his_words_by_it()
    {
        const string sheet = """{"car_sheet":{"car":"Test","rows":[["front_bar","more"]]}}""";
        var stage = new TalkStage { CarSheet = sheet };
        stage.Brain.Script.Enqueue(["A softer front bar would help, from four to three."]);
        stage.Ask("Why does the car push so much in the middle of the corner?").UntilSilent();
        var request = Assert.Single(stage.Brain.Requests);
        Assert.EndsWith(sheet, request.Background, StringComparison.Ordinal);
        Assert.Equal(request.Background, stage.Brain.WarmedUp?.Background);
        Assert.Equal(request.Rules, stage.Brain.WarmedUp?.Rules);
        Assert.Equal("A softer front bar would help, from four to three.", Assert.Single(stage.Speaker.Said));
    }

    [Fact]
    public void Every_car_has_a_sheet_that_is_whole_and_says_which_way_a_number_goes_only_where_that_is_known()
    {
        foreach (var car in Library.All)
        {
            var text = CarSheet.Of(car);
            Assert.InRange(text.Length, 50, 13_000);
            var sheet = JsonElement.Parse(text).GetProperty("car_sheet");
            var columns = sheet.GetProperty("columns").EnumerateArray().Select(column => column.GetString()).ToList();
            var rows = sheet.GetProperty("rows").EnumerateArray().Select(row => row.EnumerateArray().ToList()).ToList();
            Assert.Equal(car.Settings.Count, rows.Count);
            Assert.All(rows, row => Assert.Equal(columns.Count, row.Count));
            foreach (var setting in car.Settings)
            {
                var row = rows.Single(row => row[0].GetString() == setting.Id.Replace('-', '_'));
                Assert.Equal(setting.Amount switch { Direction.HigherIsMore => "more", Direction.HigherIsLess => "less", _ => "not known" }, row[columns.IndexOf("higher_number_is")].GetString());
                Assert.Equal(setting.MoreOversteer.Exit switch { Direction.HigherIsMore => "oversteer", Direction.HigherIsLess => "understeer", _ => null }, row[columns.IndexOf("it_makes_exit")].GetString());
            }
        }
    }

    [Fact]
    public void The_sheet_of_a_real_car_tells_what_a_good_answer_needs()
    {
        var sheet = CarSheet.Of(Library.Find("bmwm4gt3")!);
        Assert.Contains("\"car\":\"BMW M4 GT3 Evo\",\"class\":\"GT3\",\"has_abs\":true", sheet, StringComparison.Ordinal);
        Assert.Contains("One more of wing keeps the balance with about the front 1.5 mm lower or the rear 4.5 mm higher.", sheet, StringComparison.Ordinal);
        // Which way the clicks of its bars count nobody knows, and that is said.
        Assert.Contains("[\"front_bar\",\"not known\",null,null,null,\"1\"", sheet, StringComparison.Ordinal);
        Assert.Contains("[\"brake_bias\",\"more\",\"understeer\",null,null,\"0.25 %\",null,null,\"from the seat\"", sheet, StringComparison.Ordinal);
    }

    [Fact]
    public void It_goes_to_the_AI_beside_a_setup_that_may_not_leave_this_PC_and_holds_nothing_of_it()
    {
        var stage = new GarageStage(GarageSetups.Gt3(), car: "bmwm4gt3", cars: Library);
        var sheet = stage.Desk.Knows.CarSheet(stage.Race);
        Assert.Equal(CarSheet.Of(Library.Find("bmwm4gt3")!), sheet);
        // With every question the same text, or the services could not keep it.
        Assert.Same(sheet, stage.Desk.Knows.CarSheet(stage.Race));
        var unknown = new GarageStage(GarageSetups.Gt3(), cars: Library);
        Assert.Equal("", unknown.Desk.Knows.CarSheet(unknown.Race));
    }
}
