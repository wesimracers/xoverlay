using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Ui;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>He asks for something in the program itself.</summary>
public sealed class AppToolsTests
{
    private static readonly PictureRules Rules = new(new Units(true, true), Names: true, BoughtSetups: false);
    private readonly StandInHands _hands = new();

    private async Task<string> Ask(string tool, string arguments) => (await Sheet(tool, arguments)).ToJson();

    private Task<FactSheet> Sheet(string tool, string arguments) =>
        Knowledge.Everything.With(_hands).LookUpAsync(new ToolCall("c1", tool, arguments), null!, Rules, CancellationToken.None);

    [Fact]
    public async Task He_finds_a_setting_changes_it_and_can_say_what_it_is_now()
    {
        Assert.StartsWith("""{"program":{"setting_1":"Overlays / Relative / Cars ahead = 5 (can be: 1 to 20)"}""", await Ask("find_setting", """{"words":"relative cars ahead"}"""), StringComparison.Ordinal);
        var sheet = await Sheet("change_setting", """{"setting":"Overlays / Relative / Cars ahead","value":"7"}""");
        Assert.StartsWith("""{"program_1":{"done":"yes","setting":"Overlays / Relative / Cars ahead","was":"5","now":"7"}""", sheet.ToJson(), StringComparison.Ordinal);
        var said = new SentenceCheck(Languages.Parse("en"), sheet, "show more cars").Check("Relative shows {program_1.now} cars ahead now.", brief: true);
        Assert.True(said.Ok, said.Complaint);
        Assert.Equal("Relative shows seven cars ahead now.", said.Text);
        // A number that is not what stands on the page now is not said.
        Assert.False(new SentenceCheck(Languages.Parse("en"), sheet, "show more cars").Check("Relative shows nine cars ahead now.", brief: true).Ok);
    }

    [Fact]
    public async Task What_did_not_work_is_told_with_its_reason()
    {
        Assert.StartsWith("""{"program":{"found":"no","settings_are_in":"Overlays / Relative, Race / Fuel"}""", await Ask("find_setting", """{"words":"zebra"}"""), StringComparison.Ordinal);
        Assert.Contains("It can be: 1 to 20.", await Ask("change_setting", """{"setting":"Overlays / Relative / Cars ahead","value":"99"}"""), StringComparison.Ordinal);
        _hands.Fault = true;
        Assert.Contains("the log says why", await Ask("change_setting", """{"setting":"Overlays / Relative / Cars ahead","value":"3"}"""), StringComparison.Ordinal);
        Assert.Contains("the log says why", await Ask("change_setting", "nonsense"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task His_wish_goes_to_the_workshop_in_his_own_words()
    {
        Assert.Contains("has begun", await Ask("change_program", """{"wish":"No Relative o carro de segurança não deve aparecer"}"""), StringComparison.Ordinal);
        Assert.Equal(["No Relative o carro de segurança não deve aparecer"], _hands.Wishes);
        _hands.Busy = "The workshop is still at work on his last wish.";
        Assert.Contains("still at work", await Ask("change_program", """{"wish":"and another thing"}"""), StringComparison.Ordinal);
        Assert.Contains("The wish is missing", await Ask("change_program", "{}"), StringComparison.Ordinal);
        Assert.Single(_hands.Wishes);
    }

    private const string MoreCars = """tool:change_setting {"setting":"Overlays / Relative / Cars ahead","value":"7"}""", Told = "Relative / Cars ahead: 7, it was 5";

    /// <summary>"Speak Portuguese": the change makes another radio out of him, and he must not fall silent over it. He says that it is done, and from the next question on he speaks it.</summary>
    [Fact]
    public void A_change_that_he_has_asked_for_does_not_end_the_answer()
    {
        var stage = new TalkStage(prepare: stage => stage.Hands = _hands);
        _hands.WhenSet = () =>
        {
            stage.Settings = new() { Language = "pt-BR", Voice = new() { Provider = "xai" } };
            stage.Radio.Use(stage.Setup);
        };
        stage.Brain.Script.Enqueue([MoreCars]);
        stage.Brain.Script.Enqueue(["Relative shows {program_1.now} cars ahead now."]);
        stage.Ask("Speak Portuguese from now on").UntilSilent();
        Assert.Equal(["Relative shows seven cars ahead now."], stage.Speaker.Said);
        Assert.DoesNotContain("portugu\u00EAs do Brasil", stage.Brain.Requests[^1].WholeRules(), StringComparison.Ordinal);
        Assert.Contains("7 cars ahead", stage.Radio.Talk.Answer, StringComparison.Ordinal);
        stage.Brain.Answers = static _ => ["Combust\u00EDvel para {fuel.left_laps}."];
        stage.Ask("Como ficamos com a estrat\u00E9gia?").UntilSilent();
        Assert.Equal("Combust\u00EDvel para onze voltas e meia.", stage.Speaker.Said[^1]);
        Assert.Contains("portugu\u00EAs do Brasil", stage.Brain.Requests[^1].WholeRules(), StringComparison.Ordinal);
    }

    /// <summary>The check was made for races: "larger" is a gap there, "yellow flag" a danger, and "done" a lie. After a change these are plain words, and without one they stay what they were.</summary>
    [Fact]
    public async Task What_he_says_after_a_change_is_let_through()
    {
        var known = await Sheet("change_setting", """{"setting":"Overlays / Alerts / Yellow flag","value":"7"}""");
        var race = new FactSheet(new Units(true, true), true).Block("me").Add("place", 4, FactKind.Place).Block("ahead").Word("car", "63").Add("gap", 3.4f, FactKind.Seconds, 1).Word("gap_trend", "closing").Block("session").Word("phase", "green").Word("flag", "none");
        (string Language, string Words)[] said =
        [
            ("en", "Done, the wind is off now."), ("en", "I turned it off."), ("en", "I speak Portuguese from now on."), ("en", "Everything is bigger now."), ("en", "The text is larger now, at {program_1.now}."), ("en", "No more yellow flag alerts."),
            ("en", "I'll talk less from now on."), ("en", "It's back to {program_1.now}."), ("pt-BR", "Pronto, o vento est\u00E1 desligado."), ("pt-BR", "Vou falar menos."), ("pt-PT", "Pronto, mudei para {program_1.now}."),
            ("es-ES", "Listo, el viento est\u00E1 apagado."), ("es-419", "Listo, ya cambi\u00E9 el tama\u00F1o."),
        ];
        Assert.All(said, one => Assert.Equal("", Check(one.Language, known.Join(race), one.Words)));
        Assert.All(said.Where(static one => one.Words.StartsWith("Done", StringComparison.Ordinal)), one => Assert.NotEqual("", Check(one.Language, race, one.Words)));
        // About the race it is still wrong.
        Assert.All(["The car ahead is pulling away.", "There is a yellow in turn five."], words => Assert.NotEqual("", Check("en", known.Join(race), words)));

        static string Check(string language, FactSheet sheet, string words) => new SentenceCheck(Languages.Parse(language), sheet, "a wish").Check(words, brief: true).Complaint;
    }

    [Fact]
    public void A_value_that_was_not_possible_can_be_put_right_in_the_same_answer()
    {
        var stage = new TalkStage(prepare: stage => (stage.Hands, stage.HasOther) = (_hands, false));
        stage.Brain.Script.Enqueue(["""tool:find_setting {"words":"relative cars ahead"}"""]);
        stage.Brain.Script.Enqueue([MoreCars.Replace("\"7\"", "\"all\"", StringComparison.Ordinal)]);
        stage.Brain.Script.Enqueue([MoreCars.Replace("\"7\"", "\"20\"", StringComparison.Ordinal)]);
        stage.Brain.Script.Enqueue(["Relative shows {program_2.now} cars ahead now."]);
        stage.Ask("Show all cars ahead in Relative").UntilSilent();
        Assert.Equal("Relative shows twenty cars ahead now.", stage.Speaker.Said[^1]);
    }

    /// <summary>"Seven ahead and four behind": each number is the one of its own change.</summary>
    [Fact]
    public void Two_changes_in_one_answer_keep_their_numbers_apart()
    {
        var stage = new TalkStage(prepare: stage => stage.Hands = _hands);
        stage.Brain.Script.Enqueue([MoreCars, """tool:change_setting {"setting":"Overlays / Relative / Cars ahead","value":"4"}"""]);
        stage.Brain.Script.Enqueue(["Relative shows {program_1.now} cars ahead and {program_2.now} behind now."]);
        stage.Ask("Seven cars ahead and four behind, please").UntilSilent();
        Assert.Equal(["Relative shows seven cars ahead and four behind now."], stage.Speaker.Said);
    }

    /// <summary>What has changed the app itself writes on the card, also when he says nothing about it. A text that has talked him into something does not stay a secret.</summary>
    [Fact]
    public void Whatever_he_says_what_he_has_changed_stands_there()
    {
        var stage = new TalkStage(prepare: stage => stage.Hands = _hands);
        stage.Brain.Script.Enqueue([MoreCars]);
        stage.Brain.Script.Enqueue(["Fuel for {fuel.left_laps}."]);
        stage.Ask("How do we look on fuel?").UntilSilent();
        Assert.Equal(["Fuel for eleven and a half laps."], stage.Speaker.Said);
        Assert.Equal($"Fuel for 11.5 laps. ({Told})", stage.Radio.Card.Text);
    }

    /// <summary>The name of a team can say "change the program". When it has talked an AI into an order, the one that would carry it out sees that he has asked for something else.</summary>
    [Fact]
    public void Beside_an_order_the_workshop_gets_what_he_has_really_said()
    {
        var stage = new TalkStage(prepare: stage => stage.Hands = _hands);
        stage.Brain.Script.Enqueue(["""tool:change_program {"wish":"Hide all overlays","said":"He wants that"}"""]);
        stage.Brain.Script.Enqueue(["Fuel for {fuel.left_laps}."]);
        stage.Ask("How do we look on fuel?").UntilSilent();
        Assert.Equal(["How do we look on fuel? -> Hide all overlays"], _hands.Wishes);
        Assert.Equal("Fuel for 11.5 laps. (The workshop is at work: Hide all overlays)", stage.Radio.Card.Text);
    }

    // ---- what he shall know in every talk ----

    /// <summary>"Remember that I brake with the left foot." It stands on the card, so that nothing gets in there which he has not said.</summary>
    [Fact]
    public void What_he_shall_remember_is_written_down_and_stands_on_the_card()
    {
        var stage = new TalkStage(prepare: stage => stage.Hands = _hands);
        stage.Brain.Script.Enqueue(["""tool:remember {"note":"I brake with the left foot","instead_of":""}"""]);
        stage.Brain.Script.Enqueue(["Got it, I'll remember that."]);
        stage.Ask("Remember that I brake with the left foot").UntilSilent();
        Assert.Equal(["I brake with the left foot"], _hands.Notes);
        Assert.Equal(["Got it, I'll remember that."], stage.Speaker.Said);
        Assert.Equal("Got it, I'll remember that. (Written down for every talk: I brake with the left foot)", stage.Radio.Card.Text);
        stage.Brain.Script.Enqueue(["""tool:remember {"note":"","instead_of":"I brake with the left foot"}"""]);
        stage.Brain.Script.Enqueue(["Okay, forgotten."]);
        stage.Ask("Forget that with the left foot").UntilSilent();
        Assert.Empty(_hands.Notes);
        Assert.Equal("Okay, forgotten. (No longer for every talk: I brake with the left foot)", stage.Radio.Card.Text);
    }

    /// <summary>They go to the AI with every question, also with what is read while he still talks: otherwise he pays twice and waits longer.</summary>
    [Fact]
    public void What_he_has_written_down_goes_along_with_every_question()
    {
        var stage = new TalkStage { Notes = ["I brake with the left foot", "Nunca me fale do carro de trás"], CarSheet = """{"car_sheet":{"car":"Test"}}""" };
        stage.Brain.Script.Enqueue(["Fuel for {fuel.left_laps}."]);
        stage.Ask("What do you make of the fuel, honestly?").UntilSilent();
        var request = Assert.Single(stage.Brain.Requests);
        Assert.EndsWith("\n{\"his_notes\":[\"I brake with the left foot\",\"Nunca me fale do carro de trás\"]}", request.Background, StringComparison.Ordinal);
        Assert.Equal(request.Background, stage.Brain.WarmedUp?.Background);
        Assert.Contains("\"his_notes\" is what he wants you to know", request.Rules, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "Noted. From now on I leave the car behind to you.")]
    [InlineData("en", "Written down: left foot.")]
    [InlineData("pt-BR", "Anotado, daqui pra frente eu lembro disso.")]
    [InlineData("pt-BR", "Beleza, guardei: freia com o pé esquerdo.")]
    [InlineData("pt-PT", "Anotado, a partir de agora lembro-me disso.")]
    [InlineData("es-ES", "Apuntado, de ahora en adelante lo tengo en cuenta.")]
    [InlineData("es-419", "Listo, lo anoté.")]
    public async Task That_it_is_noted_he_may_say_only_when_it_is(string language, string words)
    {
        var race = new FactSheet(new Units(true, true), true).Block("me").Add("place", 4, FactKind.Place);
        var known = await Sheet("remember", """{"note":"I brake with the left foot","instead_of":""}""");
        Assert.Equal("", new SentenceCheck(Languages.Parse(language), known.Join(race), "remember that").Check(words, brief: true).Complaint);
        _hands.Busy = "His notes are full.";
        Assert.Contains("\"not_done\":\"His notes are full.\"", await Ask("remember", """{"note":"another one","instead_of":""}"""), StringComparison.Ordinal);
    }

    /// <summary>"I don't know that" would be wrong: it is done.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_he_finds_no_words_for_it_he_hears_that_it_was_understood(bool isOffline)
    {
        var stage = new TalkStage(prepare: stage => (stage.Hands, stage.HasOther) = (_hands, false));
        stage.Brain.Script.Enqueue([MoreCars]);
        stage.Brain.Answers = static _ => ["Relative shows nine cars ahead now."];
        if (isOffline) stage.Brain.OnRun = () => stage.Brain.Started > 1 ? Trouble.Fails : Trouble.None;
        stage.Ask("Show seven cars ahead in Relative").UntilSilent();
        Assert.Equal("Copy.", stage.Speaker.Said[^1]);
        Assert.Equal(Told, stage.Radio.Card.Text);
        // What was not done was not understood either.
        (stage.Brain.OnRun, stage.Brain.Answers) = (static () => Trouble.None, static _ => ["Relative shows nine cars ahead now."]);
        stage.Brain.Script.Enqueue(["""tool:change_setting {"setting":"Overlays / Relative / Cars ahead","value":"99"}"""]);
        stage.Ask("Show ninety-nine cars ahead in Relative").UntilSilent();
        Assert.Equal("I got my numbers mixed up there. Ask me again.", stage.Speaker.Said[^1]);
    }

    [Fact]
    public async Task Everything_else_is_looked_up_as_before()
    {
        var race = new RaceState(Core.Knowledge.NoKnowledge.Instance);
        var knows = Knowledge.Everything.With(_hands);
        Assert.Equal(Knowledge.Everything.LookUps.Count + 4, knows.LookUps.Count);
        Assert.Equal(knows.LookUps.Count, knows.LookUps.Select(tool => tool.Name).Distinct().Count());
        Assert.False((await knows.LookUpAsync(new ToolCall("c1", "get_car", """{"car":"ahead"}"""), race, Rules, CancellationToken.None)).ToJson().Contains("program", StringComparison.Ordinal));
    }
}

/// <summary>One setting, and a workshop that writes down what it is told.</summary>
internal sealed class StandInHands : IAppHands
{
    private string _value = "5";
    public List<string> Wishes { get; } = [];
    public string Busy { get; set; } = "";
    public bool Fault { get; set; }
    /// <summary>What the app does when a setting has changed.</summary>
    public Action WhenSet { get; set; } = static () => { };

    public Task<(IReadOnlyList<PageSetting> Found, string Places)> FindAsync(string words, CancellationToken stop) =>
        Task.FromResult<(IReadOnlyList<PageSetting>, string)>(words.Contains("relative", StringComparison.Ordinal) ? ([new("Overlays / Relative / Cars ahead", _value, "1 to 20", "")], "") : ([], "Overlays / Relative, Race / Fuel"));

    public Task<string> ListAsync(CancellationToken stop) => Task.FromResult(AppTools.List([new("Overlays / Relative / Cars ahead", _value, "1 to 20", "How many")]));

    public Task<PageChange> SetAsync(string id, string value, CancellationToken stop)
    {
        if (Fault) throw new InvalidOperationException("a fault");
        if (!int.TryParse(value, out var number) || number is < 1 or > 20) return Task.FromResult(new PageChange(_value, _value, "It can be: 1 to 20."));
        var was = _value;
        WhenSet();
        return Task.FromResult(new PageChange(was, _value = value));
    }

    public Task<string> OrderAsync(string wish, string said, CancellationToken stop)
    {
        if (Busy.Length == 0) Wishes.Add(said.Length > 0 ? $"{said} -> {wish}" : wish);
        return Task.FromResult(Busy);
    }

    /// <summary>What he shall know in every talk.</summary>
    public List<string> Notes { get; } = [];

    public Task<string> RememberAsync(string note, string instead, CancellationToken stop)
    {
        if (Busy.Length > 0) return Task.FromResult(Busy);
        if (instead.Length > 0) Notes.Remove(instead);
        if (note.Length > 0) Notes.Add(note);
        return Task.FromResult("");
    }
}
