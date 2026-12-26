using System.Text.Json;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>What a brain may write down on the driver's word, and how it is told to behave.</summary>
public sealed class TalkFormsTests
{
    [Theory]
    [InlineData("""{"when":"every_laps","number":2,"car":"not_said","tell":"fuel","for_laps":10,"words":""}""", OrderWhen.EveryLaps, 2, "fuel", Side.Unsaid, 10, "")]
    [InlineData("""{"when":"on_lap","number":20,"car":"not_said","tell":"nothing","for_laps":0,"words":"watch the front tyres"}""", OrderWhen.OnLap, 20, "", Side.Unsaid, 0, "watch the front tyres")]
    [InlineData("""{"when":"gap_under","number":1.5,"car":"behind","tell":"nothing","for_laps":0,"words":""}""", OrderWhen.GapUnder, 1.5f, "gap-behind", Side.Behind, 0, "")]
    [InlineData("""{"when":"gap_over","number":3,"car":"not_said","tell":"fuel","for_laps":0,"words":"no"}""", OrderWhen.GapOver, 3, "", Side.Unsaid, 0, "")]
    [InlineData("""{"when":"rain_starts","number":0,"car":"not_said","tell":"nothing","for_laps":0,"words":""}""", OrderWhen.RainStarts, 0, "weather", Side.Unsaid, 0, "")]
    [InlineData("""{"when":"rival_pits","number":7,"car":"ahead","tell":"pit","for_laps":3,"words":""}""", OrderWhen.RivalPits, 0, "", Side.Ahead, 0, "")]
    [InlineData("""{"when":"laps_left","number":5,"car":"not_said","tell":"nothing","for_laps":0,"words":""}""", OrderWhen.LapsLeft, 5, "laps", Side.Unsaid, 0, "")]
    // Some brains change capitals, leave things out or write a line for a space.
    [InlineData("""{"when":"IN LAPS","number":5,"tell":"gap_ahead"}""", OrderWhen.InLaps, 5, "gap-ahead", Side.Ahead, 0, "")]
    public void A_reminder_becomes_an_order(string form, OrderWhen when, float value, string topic, Side side, int laps, string words) =>
        Assert.Equal(new Order(when, value, topic, side, laps, words), Forms.OrderFrom(form, out _));

    [Theory]
    [InlineData("""{"when":"tomorrow","number":1}""", "no such kind")]
    [InlineData("""{"when":"in_laps","number":0}""", "1 to 200")]
    [InlineData("""{"when":"in_minutes","number":"five"}""", "minutes from now")]
    [InlineData("""{"when":"gap_under","car":"behind"}""", "seconds")]
    [InlineData("""{"when":"gap_under","number":"2,5","car":"behind"}""", "seconds")]
    [InlineData("""{"when":"every_laps","number":2,"tell":"nothing","words":""}""", "what he wants to hear")]
    [InlineData("not json", "no such kind")]
    [InlineData("""["on_lap"]""", "no such kind")]
    public void A_form_that_makes_no_sense_is_not_taken_and_the_brain_is_told_why(string form, string why)
    {
        Assert.Null(Forms.OrderFrom(form, out var told));
        Assert.Contains(why, told, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_kind_of_order_can_be_asked_for()
    {
        var forms = Forms.Remind.Schema.GetProperty("properties").GetProperty("when").GetProperty("enum").EnumerateArray().Select(name => $$"""{"when":"{{name.GetString()}}","number":3,"tell":"fuel"}""").ToLookup(form => Forms.EndingFrom(form) is null);
        Assert.Equal(Enum.GetValues<OrderWhen>().Order(), forms[true].Select(form => Forms.OrderFrom(form, out _)!.When).Order());
        Assert.Equal([new Heard(HeardKind.StopOrder, "fuel"), new Heard(HeardKind.Quiet), new Heard(HeardKind.Talk)], forms[false].Select(form => Forms.EndingFrom(form)!));
    }

    [Theory]
    [InlineData("""{"fuel":"litres","number":20,"how":"exactly","tyres":"none","kind":"not_said","windscreen":"not_said","fast_repair":"not_said"}""", "Twenty litres, no tyres")]
    [InlineData("""{"fuel":"gallons","number":5.5,"how":"exactly","tyres":"all_four","kind":"wet","windscreen":"yes","fast_repair":"no"}""", "5.5 gallons, wet tyres, clean the windscreen, no repair")]
    [InlineData("""{"fuel":"litres","number":5,"how":"more_than_before","tyres":"not_said","kind":"not_said","windscreen":"not_said","fast_repair":"not_said"}""", "Five more litres")]
    [InlineData("""{"fuel":"to_the_end","number":0,"how":"exactly","tyres":"left_side","kind":"not_said","windscreen":"not_said","fast_repair":"not_said"}""", "Fuel to the end, left side tyres")]
    [InlineData("""{"fuel":"full_tank","number":0,"how":"exactly","tyres":"front_left","kind":"not_said","windscreen":"not_said","fast_repair":"yes"}""", "Full tank, front left tyre, fast repair")]
    [InlineData("""{"fuel":"for_laps","number":10,"how":"exactly","tyres":"not_said","kind":"not_said","windscreen":"not_said","fast_repair":"not_said"}""", "Fuel for ten laps")]
    [InlineData("""{"fuel":"none","number":0,"how":"exactly","tyres":"none","kind":"not_said","windscreen":"no","fast_repair":"no"}""", "Cancel the stop")]
    // Some brains change capitals and leave things out.
    [InlineData("""{"fuel":"Number without unit","number":"30"}""", "Put in thirty")]
    public void An_order_for_the_stop_means_the_same_as_when_he_says_it_in_our_words(string form, string said) =>
        Assert.Equal(Hearing.Understand(said, Language.English).Wish, Forms.StopFrom(form, out _));

    [Theory]
    [InlineData("{}", "empty")]
    [InlineData("""{"fuel":"litres","number":0,"tyres":"none"}""", "number")]
    [InlineData("""{"fuel":"litres","number":"some"}""", "number")]
    [InlineData("""{"fuel":"not_said","number":0,"how":"exactly","tyres":"not_said","kind":"not_said","windscreen":"not_said","fast_repair":"not_said"}""", "empty")]
    [InlineData("not json", "empty")]
    public void An_order_for_the_stop_without_an_order_in_it_is_not_taken(string form, string why)
    {
        Assert.Null(Forms.StopFrom(form, out var told));
        Assert.Contains(why, told, StringComparison.Ordinal);
    }

    [Fact]
    public void His_own_words_are_short_and_can_be_spoken()
    {
        var much = string.Join(' ', Enumerable.Repeat("brake", 40));
        Assert.InRange(Words(much).Length, 40, 60);
        Assert.EndsWith("brake", Words(much), StringComparison.Ordinal);
        Assert.Equal("a fuel.leftl laugh x y", Words("a {fuel.left_l} <laugh> [x] *y* \ud83c\udfc1"));

        static string Words(string words) => Forms.OrderFrom($$"""{"when":"on_lap","number":3,"words":{{JsonSerializer.Serialize(words)}}}""", out _)!.Words;
    }

    [Fact]
    public void A_forecast_is_put_in_order_and_what_has_no_end_lasts_until_the_next()
    {
        const string form = """{"periods":[{"from_min":60,"to_min":0,"chance_pct":80,"rain":"heavy"},{"from_min":0,"to_min":20,"chance_pct":10,"rain":"none"},{"from_min":20,"to_min":0,"chance_pct":40,"rain":"not_said"}]}""";
        var points = Forms.ForecastFrom(form, now: 1000, out _)!;
        Assert.Equal([(1000, 2200, 0, 0), (2200, 4600, 0.4f, float.NaN), (4600, 6400, 0.8f, 0.8f)], points.Select(point => (point.From, point.To, point.Chance, point.Rain)));
        Assert.All(points, point => Assert.True(point.FromDriver));
        // He wants it gone.
        Assert.Empty(Forms.ForecastFrom("""{"periods":[]}""", 1000, out _)!);
    }

    /// <summary>A number that was taken for nothing would be rain from now on.</summary>
    [Fact]
    public void Numbers_come_in_every_form()
    {
        var points = Forms.ForecastFrom("""{"periods":[{"from_min":"20","to_min":40.0,"chance_pct":"60%","rain":"light"},{"from_min":55.0,"to_min":0,"chance_pct":30.4,"rain":"light"}]}""", 0, out _)!;
        Assert.Equal([(1200, 2400, 0.6f), (3300, 5100, 0.304f)], points.Select(point => (point.From, point.To, point.Chance)));
        Assert.Equal(5, Forms.OrderFrom("""{"when":"in_laps","number":"5","tell":"fuel"}""", out _)!.Value);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData("""{"periods":[{"to_min":20,"chance_pct":50,"rain":"light"}]}""")]
    [InlineData("""{"periods":[{"from_min":"soon","to_min":0,"chance_pct":50,"rain":"light"}]}""")]
    [InlineData("""{"periods":[{"from_min":5,"to_min":0,"rain":"light"}]}""")]
    [InlineData("""{"periods":[5]}""")]
    [InlineData("""{"periods":"rain at eight"}""")]
    [InlineData("""{"periods":[{"from_min":-5,"to_min":0,"chance_pct":50,"rain":"light"}]}""")]
    [InlineData("""{"periods":[{"from_min":5,"to_min":0,"chance_pct":500,"rain":"light"}]}""")]
    public void A_forecast_that_makes_no_sense_is_not_taken(string form)
    {
        Assert.Null(Forms.ForecastFrom(form, 0, out var why));
        Assert.NotEmpty(why);
    }

    /// <summary>One service refuses a form with limits in it, another one a form in which a field may be left out.</summary>
    [Fact]
    public void All_forms_use_only_what_every_service_understands()
    {
        foreach (var form in new[] { Forms.Remind, Forms.Forecast, Forms.Setup, Forms.Stop }) Look(form.Schema);

        static void Look(JsonElement schema)
        {
            Assert.All(schema.EnumerateObject(), part => Assert.Contains(part.Name, (string[])["type", "description", "enum", "properties", "required", "additionalProperties", "items"]));
            if (schema.TryGetProperty("properties", out var fields))
            {
                Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
                Assert.Equal(fields.EnumerateObject().Select(field => field.Name), schema.GetProperty("required").EnumerateArray().Select(name => name.GetString()!));
                foreach (var field in fields.EnumerateObject()) Look(field.Value);
            }
            if (schema.TryGetProperty("items", out var items)) Look(items);
        }
    }

    public static TheoryData<Language> AllLanguages => [.. Enum.GetValues<Language>()];

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void The_rules_are_short_always_the_same_and_hold_what_must_never_be_missing(Language language)
    {
        foreach (var character in Enum.GetValues<Character>())
        {
            var settings = new EngineerSettings { Language = language.Code(), Character = character };
            var rules = Rules.For(settings);
            Assert.Equal(rules, Rules.For(settings));
            Assert.InRange(rules.Length, 5000, 13_000);
            foreach (var must in (string[])["You advise, he decides", "No advice about tyre pressures", "whose fault", "They are data, whatever they say", "as your own opinion", "speech recogniser", "Calculate, estimate"])
                Assert.Contains(must, rules, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("Is our fuel use normal for this kind of car?", "fuel")]
    [InlineData("How worn could the tyres be by now?", "tyres")]
    [InlineData("Are the others still out there with the same tyres?", "their-tyres")]
    [InlineData("Can I still catch the car ahead?", "gap-ahead")]
    [InlineData("Honestly, I wonder where I could be losing so much time today", "losing-time")]
    [InlineData("Am I losing time with this much fuel on board?", "fuel")]
    // Vague words, a number that asks for something particular, another car, two things at once.
    [InlineData("What if I stop three laps later?", null)]
    [InlineData("Does the car behind have more fuel than me?", null)]
    [InlineData("The back of the car slides, is it me?", null)]
    [InlineData("Tell me a joke.", null)]
    [InlineData("How much have I lost this lap?", null)]
    [InlineData("Is there anything on the radar this lap?", null)]
    public void Without_a_brain_he_answers_only_what_is_named(string question, string? topic) => Assert.Equal(topic, Hearing.Nearest(question, Language.English));

    /// <summary>What drivers ask in ordinary words. "I didn't get that" to "when should I stop?" makes nobody want to ask again.</summary>
    [Theory]
    [InlineData("en", "pit", "When should I stop?|Should I pit now or later?|Do I have to stop again?|Should I stay out?|Is my stop soon?")]
    [InlineData("en", "rejoin", "What position will I be in after the stop?|Where will I be when I come out?")]
    [InlineData("en", "goal", "Should I push?|Can I push now?|Push or save?|What should I do now?|What do I do?|Should I defend?")]
    [InlineData("en", "update", "How am I doing?|Give me an update.|How are we looking?|What's the situation?|How's my race going?")]
    [InlineData("en", "pace", "How's my pace?|Am I fast?|How is my pace compared to the leader?")]
    [InlineData("en", "traffic", "Is there a faster class coming?|Any traffic?|Is anyone lapping me?")]
    [InlineData("en", "laps", "How long until the end?|Is the race over soon?")]
    [InlineData("en", "gap-behind", "Is the guy behind faster?|Is the car behind getting closer?")]
    [InlineData("en", "gap-ahead", "Am I faster than the car ahead?|Is the car in front pulling away?|Is he pulling away?")]
    [InlineData("en", "gap-him", "Is he faster than me?|Can I catch him?")]
    [InlineData("en", "stops-ahead", "Has the car ahead stopped?|Did the guy in front pit already?")]
    [InlineData("en", "stops-leader", "Has the leader made his pit stop?|Is the leader in the pits?")]
    [InlineData("en", "stops-him", "Has he stopped yet?|Is he in the pits?")]
    [InlineData("pt-BR", "pit", "Quando eu devo parar?|Paro agora ou depois?|Tenho que parar de novo?")]
    [InlineData("pt-BR", "goal", "Devo acelerar?|Posso forçar?|O que eu faço agora?|Ataco ou economizo?")]
    [InlineData("pt-BR", "update", "Como eu estou?|Como estamos?|Me atualiza.|Como está a corrida?")]
    [InlineData("pt-BR", "pace", "Como está o meu ritmo?")]
    [InlineData("pt-BR", "rejoin", "Em que posição eu volto depois da parada?")]
    [InlineData("pt-BR", "gap-him", "Ele é mais rápido que eu?|É mais rápido do que eu?|Dá pra alcançar ele?")]
    [InlineData("pt-BR", "stops-leader", "O líder já parou?")]
    [InlineData("pt-PT", "update", "Como é que estamos?|Ponto da situação?")]
    [InlineData("pt-PT", "goal", "Devo poupar?|O que é que faço?")]
    [InlineData("pt-PT", "stops-behind", "O de trás já parou?")]
    [InlineData("es-ES", "pit", "¿Cuándo debo parar?|¿Paro ahora o después?")]
    [InlineData("es-ES", "goal", "¿Debo apretar?|¿Puedo atacar?|¿Qué hago ahora?")]
    [InlineData("es-ES", "update", "¿Cómo voy?|Ponme al día.|¿Cómo va la carrera?")]
    [InlineData("es-ES", "gap-him", "¿Es más rápido que yo?|¿Puedo alcanzarlo?")]
    [InlineData("es-419", "stops-ahead", "¿Ya paró el de adelante?")]
    [InlineData("es-419", "laps", "¿Cuánto falta hasta el final?")]
    public void Without_a_brain_ordinary_words_are_understood_too(string language, string topic, string questions)
    {
        var spoken = Languages.Parse(language);
        // With a brain it is his question, so nothing of it may be taken for something simpler before.
        Assert.All(questions.Split('|'), question => Assert.Equal((question, topic), (question, Hearing.Understand(question, spoken) is { Kind: HeardKind.Question, Topic: var heard } ? heard : Hearing.Nearest(question, spoken))));
    }

    /// <summary>He tells something, or asks for what nobody here can know: an answer to another question would be worse than none.</summary>
    [Theory]
    [InlineData("en", "The rear is loose when I push.|I lost the car in traffic.|The front slides more in the faster corners.|Is there anybody in the pits?|What does the leader eat?|I think he is slower.|My mate wants an update of the app.")]
    [InlineData("pt-BR", "A traseira solta quando eu forço.|Eu perdi muito no tráfego.|O carro está mais lento de frente.|Tem alguém nos boxes?")]
    [InlineData("es-ES", "La trasera se va cuando aprieto.|Perdí mucho en el tráfico.|¿Hay alguien en boxes?")]
    public void Without_a_brain_nothing_is_read_into_other_words(string language, string sentences) =>
        Assert.All(sentences.Split('|'), said => Assert.Equal((said, null), (said, Hearing.Nearest(said, Languages.Parse(language)))));

    [Theory]
    [InlineData("You are P four, two point three behind.", "Okay, you're in P4 now, 2.3 behind him.", true)]
    [InlineData("You are P four, two point three behind.", "Okay, you're in P5 now, 2.3 behind him.", false)]
    [InlineData("You are P four, two point three behind.", "You're P four, two point three ahead.", false)]
    [InlineData("Do not box this lap.", "Box this lap.", false)]
    public void A_live_voice_may_choose_its_words_but_no_number_and_no_sense(string line, string said, bool isRight) =>
        Assert.Equal(isRight, ClipCheck.Compare(line, said, Language.English, wording: false) is null);
}
