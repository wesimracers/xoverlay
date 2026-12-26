using System.Runtime.CompilerServices;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Setup.Cars;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Tests.FactTests;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests.GarageTests;

/// <summary>The garage with a brain in between: what it gets to know, what it may write down, and what of its words the driver hears.</summary>
public sealed class GarageBrainTests
{
    private const string Manual = "RACER | GARAGE\nFRONT\nHEAVE SPRING\nIt holds the nose up. The spring goes from 90 to 450 N/mm in steps of 30.\nTIRE DATA\nCOLD PRESSURES\nStart with 152 kPa.\nRACER | USER MANUAL\t1\n";

    private static GarageStage Garage(SessionKind kind = SessionKind.Testing, string language = "en", KeptKnowledge? shelf = null) => new(GarageSetups.Gt3(), kind: kind, set: settings => settings.Engineer.Language = language, shelf: shelf, car: "bmwm4gt3", cars: new CarLibrary(), manual: _ => Manual);

    /// <summary>One question to him, and what came of it.</summary>
    private static async Task<(Outcome Outcome, string Said, Planned Brain)> Ask(GarageStage stage, string question, params string[] rounds)
    {
        var (brain, voice, settings) = (new Planned(rounds), new Mute(), stage.Settings.Engineer);
        var parts = new EngineerParts(new(null, "", ""), new(brain, "deep", ""), new(null, "", ""), new(voice, "", ""), new(null, "", ""), "");
        var setup = new RadioSetup(parts, voice, settings, new PictureRules(new Units(true, true), Names: false, stage.Settings.SetupLab.BoughtSetupsAllowed, stage.Lab.Shelf)) { Knows = stage.Desk.Knows };
        var thinker = new Thinker(setup, new Still(stage.Race), stage.Director.Handle, new SpeakingTime(Languages.Parse(settings.Language)), TimeProvider.System);
        // The app hears every question first: whoever names the manual may have it read.
        if (Hearing.Understand(question, Languages.Parse(settings.Language), stage.Lab.Words).Car is { } words) stage.Desk.Take(words, stage.Race, canThink: true);
        var said = new List<string>();
        var outcome = await thinker.AnswerAsync(new Inquiry(new Story(), question, sentence => said.Add(sentence.Text), static (_, _) => { }, CancellationToken.None));
        return (outcome, string.Join(' ', said), brain);
    }

    // ---- free words ----

    [Fact]
    public async Task What_no_list_of_words_could_understand_is_noted_with_the_form()
    {
        var stage = Garage(SessionKind.Practice);
        stage.GoOut();
        stage.Live(300);
        const string said = "Mate, the thing just refuses to come round once I'm back on the loud pedal";
        var (outcome, spoken, _) = await Ask(stage, said, """tool:setup_work {"says":"nothing_of_these","minutes":0,"complaint":"understeer","where":"exit","turn":0,"gear":0,"brake_later_m":0}""");
        Assert.Equal((Outcome.Noted, ""), (outcome, spoken));
        stage.Live(8);
        Assert.StartsWith("Copy, understeer on the exit.", stage.Line.Heard[^1].Text, StringComparison.Ordinal);
        // His own words stay with the feeling, for the talk about it later.
        Assert.Contains(stage.Lab.ForAi().Said, felt => felt.Note.Words == said);
    }

    [Fact]
    public async Task A_whole_plan_in_one_sentence_leaves_only_the_questions_that_are_open()
    {
        var stage = Garage();
        stage.WantsTest();
        stage.Live(3);
        await Ask(stage, "Got about three quarters of an hour and she's understeering like a barge the moment I touch the throttle", """tool:setup_work {"says":"plan_a_test","minutes":"45","complaint":"understeer","where":"exit","turn":0,"gear":0,"brake_later_m":0}""");
        stage.Live(8);
        Assert.Equal("setup.origin", stage.Said.Last());
    }

    /// <summary>The old setup is on the car now: what "as she sits" means only the app knows.</summary>
    [Theory]
    [InlineData("leave_the_car_as_it_is_now", 0)]
    [InlineData("back_to_the_setup_from_before", 0)]
    [InlineData("keep_the_new_version", 2)]
    public async Task What_he_decides_in_his_own_words_is_done(string says, int kept)
    {
        var stage = GarageTalkTests.AtTheDecision();
        await Ask(stage, "Nah mate, whatever, just go with that then", $$"""tool:setup_work {"says":"{{says}}","minutes":0,"complaint":"none","where":"everywhere","turn":0,"gear":0,"brake_later_m":0}""");
        stage.Live(8);
        Assert.Equal((TestPhase.Load, kept), (stage.Lab.ForAi().Test!.Phase, stage.Lab.ForAi().Test!.Kept!.Count));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"says":"nothing_of_these","minutes":0,"complaint":"none","where":"everywhere"}""")]
    [InlineData("""{"says":"sell_the_car","minutes":-20,"complaint":"rust","gear":99,"turn":"seven"}""")]
    public async Task A_form_without_sense_changes_nothing_and_the_brain_answers_itself(string form)
    {
        var stage = Garage(SessionKind.Practice);
        stage.Live(30);
        var before = stage.Line.Heard.Count;
        var (outcome, said, brain) = await Ask(stage, "What do you make of it?", "tool:setup_work " + form, "Tell me first what bothers you.");
        Assert.Equal((Outcome.Answered, "Tell me first what bothers you."), (outcome, said));
        Assert.Contains("noted\":\"no", brain.LastRequest, StringComparison.Ordinal);
        stage.Live(20);
        Assert.Equal(before, stage.Line.Heard.Count);
    }

    // ---- his own words ----

    private const string TakesItForSlow = """tool:setup_work {"says":"nothing_of_these","minutes":0,"complaint":"slow_to_react","where":"exit","turn":0,"gear":0,"brake_later_m":0}""";

    /// <summary>Everybody would take "sleepy" for a car that reacts slowly.</summary>
    [Fact]
    public async Task A_brain_reads_what_his_words_mean_and_cannot_make_something_else_of_them()
    {
        var stage = Garage(SessionKind.Practice);
        stage.Lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Entry);
        var (outcome, _, brain) = await Ask(stage, "Why does it get so sleepy when the fuel goes down?", TakesItForSlow);
        Assert.Contains("sleepy = no_grip entry", brain.LastRequest, StringComparison.Ordinal);
        stage.Live(12);
        Assert.Equal((Outcome.Noted, "Sleepy, so no grip, front and rear, on the way in."), (outcome, stage.Line.Heard[^2].Text));
    }

    [Theory]
    [InlineData("Yes.", Feeling.SlowToReact, FeelingPhase.Exit)]
    [InlineData("Yes, but on entry.", Feeling.SlowToReact, FeelingPhase.Entry)]
    [InlineData("No, it has no grip.", Feeling.NoGrip, FeelingPhase.Everywhere)]
    [InlineData("Forget about it, mate.", null, null)]
    public async Task What_a_brain_takes_a_strange_word_for_is_only_kept_when_he_says_yes(string answer, Feeling? kept, FeelingPhase? where)
    {
        var stage = Garage(SessionKind.Practice);
        var (outcome, _, _) = await Ask(stage, "Why does it get so sleepy when I go on the power?", TakesItForSlow);
        stage.Live(12);
        Assert.Equal((Outcome.Noted, "By sleepy, do you mean slow reactions, on the exit?"), (outcome, stage.Line.Heard[^1].Text));
        Assert.Empty(stage.Lab.Words);
        stage.Tell(answer);
        stage.Live(12);
        Assert.Equal((kept, where), (stage.Lab.Words.SingleOrDefault()?.Means, stage.Lab.Words.SingleOrDefault()?.Where));
    }

    /// <summary>He did not want to explain it, or he has gone to the kitchen. The brain still takes it for something, and that counts for nothing.</summary>
    [Fact]
    public async Task Whoever_did_not_explain_his_word_gets_no_guess_noted()
    {
        var stage = Garage(SessionKind.Practice);
        stage.Tell("It feels sleepy.");
        stage.Live(12);
        stage.Tell("Forget it.");
        stage.Live(12);
        var before = stage.Line.Heard.Count;
        var (outcome, said, _) = await Ask(stage, "It feels sleepy again", TakesItForSlow, "All right.");
        stage.Live(12);
        Assert.Equal((Outcome.Answered, "All right.", before), (outcome, said, stage.Line.Heard.Count));
        Assert.Empty(stage.Lab.ForAi().Said);
    }

    /// <summary>Our own ears cannot tell that the Porsche is his. The brain can, and then he is asked.</summary>
    [Theory]
    [InlineData("The Porsche is sleepy", "sleepy")]
    [InlineData("My car sort of sleeps", "sleeps")]
    [InlineData("Mate, whenever I touch the throttle out there the whole car gets sleepy and I can't do anything about it", "sleepy")]
    public async Task A_word_that_only_the_brain_ties_to_his_car_is_a_guess_too(string said, string word)
    {
        var stage = Garage(SessionKind.Practice);
        var (outcome, _, _) = await Ask(stage, said, TakesItForSlow);
        stage.Live(12);
        Assert.Equal((Outcome.Noted, $"By {word}, do you mean slow reactions, on the exit?"), (outcome, stage.Line.Heard[^1].Text));
        Assert.Empty(stage.Lab.Words);
    }

    /// <summary>He has explained it long ago. That the Porsche is his only the brain knows, and what "sleepy" means only he.</summary>
    [Fact]
    public async Task A_word_that_he_has_explained_is_never_a_guess()
    {
        var stage = Garage(SessionKind.Practice);
        stage.Lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
        var (outcome, _, _) = await Ask(stage, "The Porsche is sleepy", TakesItForSlow);
        stage.Live(12);
        Assert.Equal((Outcome.Noted, "Sleepy, so no grip, front and rear, on the exit."), (outcome, stage.Line.Heard[^2].Text));
    }

    /// <summary>Worn wet tyres on a drying track: in a race "no grip" is a matter of tyres and road, and who sees the race knows which. "We look at that after the race" would help nobody.</summary>
    [Fact]
    public async Task No_grip_in_a_race_is_answered_by_whoever_sees_the_race()
    {
        const string noGrip = """tool:setup_work {"says":"nothing_of_these","minutes":0,"complaint":"no_grip","where":"everywhere","turn":0,"gear":0,"brake_later_m":0}""";
        var stage = Garage(SessionKind.Race);
        stage.Director.CanThink = true;
        stage.Lab.LearnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere);
        stage.GoOut();
        stage.Live(60);
        var before = stage.Line.Heard.Count;
        var (outcome, said, brain) = await Ask(stage, "The car is sleepy", noGrip, "That is the road, not the setup.");
        stage.Live(12);
        Assert.Equal((Outcome.Answered, "That is the road, not the setup."), (outcome, said));
        Assert.Contains("sleepy = no_grip", brain.LastRequest, StringComparison.Ordinal);
        Assert.DoesNotContain(stage.Said.Skip(before), call => call.StartsWith("feel.", StringComparison.Ordinal));
    }

    /// <summary>He was asked, and explains it as no list of words could hold it.</summary>
    [Fact]
    public async Task His_explanation_goes_through_the_brain_and_back_to_him()
    {
        var stage = Garage(SessionKind.Practice);
        stage.Tell("It feels sleepy.");
        stage.Live(12);
        var (_, _, brain) = await Ask(stage, "Like somebody had poured marbles under all of it", """tool:setup_work {"says":"nothing_of_these","minutes":0,"complaint":"no_grip","where":"everywhere","turn":0,"gear":0,"brake_later_m":0}""");
        Assert.Contains("what he means by sleepy", brain.LastRequest, StringComparison.Ordinal);
        stage.Live(12);
        Assert.Equal(("By sleepy, do you mean no grip, front and rear?", true), (stage.Line.Heard[^1].Text, stage.Desk.WantsYes));
        stage.Press(CommandKind.Confirm);
        stage.Live(20);
        Assert.Equal([new OwnWord("sleepy", Feeling.NoGrip, FeelingPhase.Everywhere, 0)], stage.Lab.Words);
        // What it means against the car comes right behind it.
        Assert.Equal(["word.learned", "lead.try", "lead.why"], stage.Said.TakeLast(3));
    }

    [Fact]
    public async Task On_the_track_nobody_asks_him_and_nothing_is_made_of_the_word()
    {
        var stage = Garage(SessionKind.Practice);
        stage.GoOut();
        stage.Live(200);
        var (outcome, said, _) = await Ask(stage, "It feels sleepy on exit", TakesItForSlow, "I don't know what you mean by that. Tell me when you are back.");
        Assert.Equal((Outcome.Answered, "I don't know what you mean by that."), (outcome, said.Split(". Tell")[0] + "."));
        Assert.Empty(stage.Lab.ForAi().Said);
    }

    // ---- questions about the setup ----

    [Fact]
    public async Task He_explains_why_with_the_numbers_of_the_car_as_the_garage_shows_them()
    {
        var stage = Garage();
        stage.IsOwn();
        var (_, said, brain) = await Ask(stage, "Why would you take off wing?", """tool:get_setup {"about":"what_to_change","complaint":"understeer","where":"exit"}""", "It goes from {change_1.from} to {change_1.to}. Less wing moves the balance forward.");
        Assert.Equal("It goes from seven degrees to six degrees. Less wing moves the balance forward.", said);
        Assert.Contains("\"rear-wing: lower\"", brain.LastRequest, StringComparison.Ordinal);
        // Which way the bars of this car count nobody knows. The app never proposes them, but whoever can think may say what they shall do.
        Assert.Contains("softer front_bar", brain.LastRequest, StringComparison.Ordinal);
        Assert.Contains("stiffer rear_bar", brain.LastRequest, StringComparison.Ordinal);
    }

    // ---- his advice and the app that leads ----

    /// <summary>"Then a stiffer rear spring." "Okay, let's try it." The app would have begun with the wing: the driver would hear two engineers.</summary>
    [Fact]
    public async Task What_the_brain_has_told_him_to_change_is_what_the_app_leads_him_through()
    {
        var stage = Garage(SessionKind.Practice);
        stage.IsOwn();
        var (outcome, _, _) = await Ask(stage, "Okay, let's try that", """tool:setup_work {"says":"yes","minutes":0,"complaint":"understeer","where":"middle","setting":"rear_spring","way":"more","turn":0,"gear":0,"brake_later_m":0}""");
        Assert.Equal(Outcome.Noted, outcome);
        stage.Live(20);
        Assert.Equal(["lead.try", "lead.why"], stage.Said.TakeLast(2));
        Assert.Equal(("rear-spring", TestPhase.Load), (stage.Lab.Asked[0].SettingId, stage.Lab.ForAi().Test!.Phase));
        Assert.Contains("stiffen the rear springs", stage.Line.Heard[^2].Text, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"It pushes in the slow corners, what do we change?" He was answered, and heard right after it: "How does the car feel? Does it push?"</summary>
    [Fact]
    public void Whoever_has_said_how_the_car_feels_is_not_asked_for_it_but_after_his_change_how_it_is_now()
    {
        foreach (var hasTold in new[] { false, true })
        {
            var stage = Garage(SessionKind.Practice);
            stage.Director.CanThink = true;
            stage.IsOwn();
            stage.GoOut();
            stage.Live(1.5 * stage.UsualLap);
            // A brain answers it.
            if (hasTold) Assert.False(stage.Tell("It pushes in the slow corners, what do we change?"));
            stage.Live(5 * stage.UsualLap);
            stage.ComeIn();
            stage.Live(60);
            Assert.Equal(!hasTold, stage.Said.Contains("lead.ask"));
            if (!hasTold) continue;
            var from = stage.Line.Heard.Count;
            // Without a change there is nothing to ask for.
            stage.GoOut();
            stage.Live(4.5 * stage.UsualLap);
            stage.ComeIn();
            stage.Live(30);
            Assert.DoesNotContain("lead.how", stage.Said.Skip(from));
            stage.Change(("Chassis/FrontBrakes/ArbBlades", "3"));
            stage.Live(30);
            Assert.DoesNotContain("lead.how", stage.Said.Skip(from));
            stage.GoOut();
            stage.Live(4.5 * stage.UsualLap);
            stage.ComeIn();
            stage.Live(30);
            Assert.Single(stage.Said.Skip(from), "lead.how");
            // His answer is for the brain that has given the advice.
            Assert.False(stage.Tell("Better, but now the rear is loose in turn three."));
        }
    }

    /// <summary>"I've got twenty minutes left, what should I do?" He was answered, and in the same breath came "How does the car feel? Does it push, or does the rear step out?"</summary>
    [Fact]
    public void Right_behind_an_answer_he_asks_nothing_from_a_list()
    {
        var stage = Garage(SessionKind.Practice);
        stage.Director.CanThink = true;
        stage.IsOwn();
        stage.GoOut();
        stage.Live(1.5 * stage.UsualLap);
        Assert.False(stage.Tell("I've got twenty minutes left before the race, what should I do?"));
        // Clean laps enough to ask. While they talk he does not.
        stage.Live(150);
        Assert.DoesNotContain("lead.ask", stage.Said);
        Assert.False(stage.Tell("And why is that?"));
        stage.Live(150);
        Assert.DoesNotContain("lead.ask", stage.Said);
        stage.Live(3 * stage.UsualLap);
        Assert.Single(stage.Said, "lead.ask");
    }

    /// <summary>Counted from his own comparisons on other tracks. With two against two nobody knows it.</summary>
    [Theory]
    [InlineData(1, 3, "In this car the setup with more understeer was better, three of four times.")]
    [InlineData(2, 2, "")]
    public async Task He_knows_which_balance_suits_him_in_this_car(int less, int more, string expected)
    {
        var shelf = new KeptKnowledge();
        shelf.Save(new KnowledgeKey("balance", Sim.IRacing, Car: "bmwm4gt3"), new SuitsDocument { Tracks = [new SuitsOnTrack("elsewhere", less, more)] }, SuitsJson.Default.SuitsDocument);
        var (_, said, brain) = await Ask(Garage(shelf: shelf), "Which balance do I like?", """tool:get_setup {"about":"test_results"}""", "In this car the setup with more understeer was better, {suits_him.times} of {suits_him.of} times.");
        Assert.Equal(expected, said);
        Assert.Equal(expected.Length > 0, brain.LastRequest.Contains("better_for_a_race\":\"the setup with more understeer", StringComparison.Ordinal));
    }

    [Theory]
    // No advice about pressures, and he can press nothing.
    [InlineData("I have changed the wing for you.")]
    [InlineData("I'll set the rear bar for you.")]
    [InlineData("Take the pressures down to one hundred and forty.")]
    public async Task What_he_has_not_done_and_must_not_advise_is_never_spoken(string lie)
    {
        var stage = Garage();
        stage.IsOwn();
        var (outcome, said, _) = await Ask(stage, "What would you change?", """tool:get_setup {"about":"what_to_change","complaint":"understeer","where":"exit"}""", lie, lie);
        Assert.Equal((Outcome.Nothing, ""), (outcome, said));
    }

    [Fact]
    public async Task Of_a_bought_setup_a_brain_learns_that_it_is_restricted_and_nothing_else()
    {
        var stage = Garage();
        stage.Lab.SetupIsFrom(SetupOrigin.Bought);
        stage.Live(2);
        var (_, said, brain) = await Ask(stage, "What's on the car?", """tool:get_setup {"about":"setup_on_the_car"}""", """tool:get_setup {"about":"what_to_change","complaint":"understeer","where":"exit"}""", """tool:get_settings {"which":"all"}""", "That one is on your screen.");
        Assert.Equal("That one is on your screen.", said);
        Assert.Contains("restricted", brain.LastRequest, StringComparison.Ordinal);
        foreach (var secret in new[] { "\"7\"", "7 degrees", "230", "RearWingAngle", "rear_wing", "52.5", "138", "100 Nm" }) Assert.DoesNotContain(secret, brain.LastRequest, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>"I was loading setup per setup of ringmeister in each car to know what cars have TC=3." He asks before a race, in any car.</summary>
    [Fact]
    public async Task Which_cars_have_it_in_a_setup_of_the_game_is_looked_up_and_what_is_not_known_is_said()
    {
        var stage = Garage();
        var evening = new DateTimeOffset(2026, 12, 26, 19, 0, 0, TimeSpan.Zero);
        foreach (var (path, name, tc) in new[] { ("bmwm4gt3", "BMW M4 GT3 EVO", 3), ("acuransxevo22gt3", "Acura NSX GT3 EVO 22", 4) })
            stage.Lab.FromTheGame.Keep(new Wsr.Core.Model.RaceInfo
            {
                Sim = Sim.IRacing, GameBuild = "2026.12.16.02", PlayerCar = new PlayerCarInfo { Path = path, Name = name },
                Setup = new SetupSheet(path, "ringmeister.sto", 1, new Dictionary<string, string> { ["Chassis/InCarAdjustments/TcSetting"] = $"{tc} (TC)", ["TiresAero/AeroBalanceCalc/WingSetting"] = "7 degrees" }) { Origin = SetupOrigin.Game },
            }, evening);
        var (_, said, brain) = await Ask(stage, "Which cars have TC 3 in ringmeister?", """tool:compare_game_setups {"setup":"ringmeister","setting":"TC","car":""}""", "The BMW. The Acura has four.");
        Assert.Equal("The BMW. The Acura has four.", said);
        Assert.True(brain.LastRequest.Contains("BMW", StringComparison.Ordinal), brain.LastRequest[Math.Max(0, brain.LastRequest.Length - 1500)..]);
        foreach (var known in new[] { "BMW M4 GT3 EVO", "Acura NSX GT3 EVO 22", "traction_control", "all_other_cars" }) Assert.Contains(known, brain.LastRequest, StringComparison.OrdinalIgnoreCase);
        // One that he has never loaded: then he hears how it gets known, and which ones are.
        (_, _, brain) = await Ask(stage, "And in monster?", """tool:compare_game_setups {"setup":"monster","setting":"TC","car":""}""", "I don't have that one yet. Load it once.");
        Assert.Contains("how_to_get_one", brain.LastRequest, StringComparison.Ordinal);
        Assert.Contains("ringmeister in 2 cars", brain.LastRequest, StringComparison.Ordinal);
    }

    [Fact]
    public async Task His_pressures_reach_nobody()
    {
        var stage = Garage();
        stage.IsOwn();
        var (_, _, brain) = await Ask(stage, "What's on the car?", """tool:get_setup {"about":"setup_on_the_car"}""", "It's all on your screen.");
        Assert.Contains("rear_wing", brain.LastRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("138", brain.LastRequest, StringComparison.Ordinal);
        Assert.DoesNotContain("starting", brain.LastRequest, StringComparison.OrdinalIgnoreCase);
    }

    // ---- the manual ----

    [Fact]
    public async Task The_manual_is_read_for_him_when_he_asks_for_it_and_the_passage_stands_on_his_screen()
    {
        var stage = Garage();
        var (_, said, _) = await Ask(stage, "What does the manual say about the third spring?", """tool:read_manual {"about":"third spring"}""", "It goes from {manual.n1} to {manual.n2} newtons per millimetre. Page {manual.page}.");
        Assert.Equal("It goes from ninety to four hundred and fifty newtons per millimetre. Page one.", said);
        stage.Live(1);
        Assert.StartsWith("It holds the nose up.", stage.Desk.Card.Passage, StringComparison.Ordinal);
        Assert.Equal("MANUAL, PAGE 1: FRONT, HEAVE SPRING", stage.Desk.Card.Title);
    }

    [Fact]
    public async Task Without_his_question_no_text_of_a_manual_goes_to_a_service()
    {
        var stage = Garage();
        var (_, _, brain) = await Ask(stage, "Is the third spring too soft?", """tool:read_manual {"about":"third spring"}""", "I don't know that.");
        Assert.DoesNotContain("nose", brain.LastRequest, StringComparison.Ordinal);
        Assert.Contains("not given", brain.LastRequest, StringComparison.Ordinal);
    }

    [Fact]
    public async Task About_pressures_even_the_manual_gives_only_its_page()
    {
        var stage = Garage();
        var (_, said, brain) = await Ask(stage, "What does the manual say about tyre pressures?", """tool:read_manual {"about":"tyre pressure"}""", "That's on page {manual.page}. I give no advice on pressures.");
        Assert.DoesNotContain("152", brain.LastRequest, StringComparison.Ordinal);
        Assert.StartsWith("That's on page one.", said, StringComparison.Ordinal);
        Assert.Equal("", stage.Desk.Card.Passage);
    }

    [Theory]
    [InlineData("en", "What does the manual say about the third spring?", "That's on page one of the manual. The text is on your screen.")]
    [InlineData("pt-BR", "O que o manual diz sobre a terceira mola?", "Está na página um do manual. O texto está na sua tela.")]
    [InlineData("es-ES", "¿Qué dice el manual sobre el tercer muelle?", "Está en la página uno del manual. El texto está en tu pantalla.")]
    [InlineData("en", "What does the manual say about the coffee machine?", "I find nothing about that in the manual.")]
    [InlineData("en", "What does the manual say about tyre pressures?", "That's on page one of the manual. I give no advice on pressures.")]
    public void Without_a_brain_he_names_the_page_and_shows_the_passage(string language, string asked, string answer)
    {
        var stage = Garage(language: language);
        stage.Live(20);
        Assert.True(stage.Tell(asked));
        stage.Live(8);
        Assert.Contains(answer, stage.Line.Heard.Select(heard => heard.Text));
    }

    // ---- stand-ins ----
}

/// <summary>Says or asks what the test has planned, one after the other: "tool:name {arguments}" is a look-up or a form.</summary>
internal sealed class Planned(string[] rounds) : IBrain
{
    private int _round;

    /// <summary>Everything it was given with the last request.</summary>
    public string LastRequest { get; private set; } = "";
    /// <summary>The names of what it could have asked.</summary>
    public IEnumerable<string> Tools { get; private set; } = [];
    public string Provider => "planned";
    public IReadOnlyList<string> Recommended(bool quick) => [];
    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult<IReadOnlyList<string>>([]);
    public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

    public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
    {
        await Task.Yield();
        Tools = request.Tools.Select(tool => tool.Name);
        LastRequest = string.Join('\n', request.History.Select(item => item switch { RaceFacts facts => facts.Json, ToolAnswered answer => answer.ResultJson, _ => "" }));
        var next = rounds[Math.Min(_round++, rounds.Length - 1)];
        if (next.StartsWith("tool:", StringComparison.Ordinal) && request.MayLookUp)
        {
            var space = next.IndexOf(' ', StringComparison.Ordinal);
            yield return new BrainDone(StopReason.NeedsTools, new BrainTurn(request.CacheKey, request.Model, "", [new ToolCall($"c{_round}", next[5..space], next[(space + 1)..])], default));
            yield break;
        }
        yield return new BrainText(next);
        yield return new BrainDone(StopReason.Finished, new BrainTurn(request.CacheKey, request.Model, next, [], default));
    }
}
