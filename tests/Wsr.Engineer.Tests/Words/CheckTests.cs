using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class CheckTests
{
    [Fact]
    public void True_sentences_pass_and_wrong_ones_do_not()
    {
        var sheet = Picture.Fixed();
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("right-and-wrong.txt"))
        {
            var result = new SentenceCheck(Languages.Parse(line[0]), sheet, line.ElementAtOrDefault(3) ?? "").Check(line[2]);
            if (result.Ok != (line[1] == "yes")) wrong.Add($"{line[2]} {result.Complaint}");
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public void Flags_stops_places_weather_and_damage_are_never_made_up()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("claims.txt"))
        {
            var sheet = SampleFacts.For(new Phrases.Case(line[1].Split(' '), []), 0, new Units(true, true));
            var result = new SentenceCheck(Languages.Parse(line[0]), sheet).Check(line[3]);
            if (result.Ok != (line[2] == "yes")) wrong.Add($"{line[1]}: {line[3]} {result.Complaint}");
        }
        Assert.Empty(wrong);
    }

    /// <summary>The whole lap for one corner, later for earlier, his gear for that of the target: the number is right, and the sentence is wrong.</summary>
    [Fact]
    public void What_is_said_about_the_target_lap_is_true_in_every_word()
    {
        var wrong = new List<string>();
        foreach (var line in Picture.Lines("against-target.txt"))
        {
            var sheet = new FactSheet(new Units(true, true), true).Block("ahead").Word("car", "8").Name("name", "A. Moreau").Add("gap", 1.4f, FactKind.Seconds, 1)
                .Block("against_target").Word("is", line[0]).Add("lap_time", 93.8f, FactKind.LapTime).Add("lost", 3, FactKind.Seconds, 1).Add("lost_everywhere", 2.6f, FactKind.Seconds, 1).Word("most", "everywhere")
                .Block("target_corner_1").Where("where", new Place(PlaceKind.Turn, 3, "", 0.2f)).Add("lost", 0.2f, FactKind.Seconds, 1).Word("cause", "more_speed_inside").Add("faster_inside", 18 / 3.6f, FactKind.Speed)
                .Block("target_corner_2").Where("where", new Place(PlaceKind.Turn, 5, "", 0.4f)).Add("lost", 0.1f, FactKind.Seconds, 1).Word("cause", "brakes_later").Add("brake_later", 10, FactKind.Metres)
                    .Add("throttle_earlier", 20, FactKind.Metres).Add("gear", 3, FactKind.Gear).Add("my_gear", 2, FactKind.Gear);
            var result = new SentenceCheck(Languages.Parse(line[1]), sheet, isOurs: true).Check(line[3]);
            if (result.Ok != (line[2] == "yes")) wrong.Add($"{line[3]} {result.Complaint}");
        }
        Assert.Empty(wrong);
    }

    /// <summary>He loses time to the target, and the second half of a sentence does not say who is slower there. Held back, the same question went to the AI twice, and he paid for both.</summary>
    [Theory]
    [InlineData("en", true, "You brake like the target, just a bit slower through the corner.")]
    [InlineData("en", true, "You brake where the target does, only a touch slower in the middle.")]
    [InlineData("en", true, "Your line is that of the target, but slower at the exit.")]
    [InlineData("en", true, "The target brakes where you do and is a bit quicker through the middle.")]
    [InlineData("pt-BR", true, "Você freia no mesmo ponto da referência, só que mais lento no meio da curva.")]
    [InlineData("pt-BR", true, "Você freia igual à referência, mas mais lento na saída.")]
    [InlineData("pt-BR", true, "A referência freia igual a você, só que mais rápida no meio.")]
    [InlineData("es-ES", true, "Frenas como la referencia, solo que un poco más lento en el centro.")]
    [InlineData("es-ES", true, "Frenas donde la referencia, pero más lento a la salida.")]
    // Where it is said of the target itself it has to be true.
    [InlineData("en", false, "You're quicker than the target.")]
    [InlineData("pt-BR", false, "Você tá mais rápido que a referência.")]
    [InlineData("es-ES", false, "La referencia es más lenta que tú.")]
    public void What_an_ai_adds_about_the_target_lap_is_not_taken_for_the_opposite(string language, bool isRight, string sentence)
    {
        var sheet = Picture.Fixed().Block("against_target").Word("is", "another_lap").Add("lap_time", 93.8f, FactKind.LapTime).Add("lost", 3, FactKind.Seconds, 1).Word("most", "everywhere");
        var result = new SentenceCheck(Languages.Parse(language), sheet).Check(sentence);
        Assert.True(result.Ok == isRight, result.Complaint);
    }

    /// <summary>The words that say the opposite of what a sentence relies on.</summary>
    private static readonly Dictionary<string, string> Opposites = new()
    {
        ["closing"] = "growing", ["growing"] = "closing", ["me"] = "him", ["him"] = "me", ["drying"] = "wetter", ["dry"] = "very wet", ["no"] = "yes", ["box"] = "stay_out", ["stay_out"] = "box",
    };

    /// <summary>An answer in the words an AI finds, with the facts it speaks of.</summary>
    private sealed record Answer(Language Language, string Question, string Written, FactSheet Sheet, IReadOnlyDictionary<string, string> Needs, int Seed)
    {
        public List<Fact> Facts { get; } = [.. SampleFacts.Paths(Written).Distinct().Select(path => Sheet.Facts.First(fact => fact.Path == path))];

        /// <param name="isOurs">It has to be shown by the facts. An AI may also say what they do not speak against.</param>
        public bool Passes(string text, FactSheet? sheet = null, bool isOurs = false) => new SentenceCheck(Language, sheet ?? Sheet, Question, isOurs).Check(text).Ok;

        /// <summary>With the numbers in words, one of them changed.</summary>
        public string Spoken(Fact? changed = null, float value = 0)
        {
            var text = Written;
            foreach (var fact in Facts) text = text.Replace($"{{{fact.Path}}}", Speaker.For(Language).Say(changed?.Path == fact.Path ? fact with { Value = value } : fact));
            return text;
        }
    }

    /// <summary>All of a language, on another race picture each.</summary>
    private static IEnumerable<Answer> Answers(Language language)
    {
        var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
        var seeds = new Random(5);
        foreach (var line in Picture.Lines("sentences.txt").Where(line => line[0] == language.Code()))
        {
            var needs = line[2].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToDictionary(need => need.Split('=')[0], need => need.Split('=')[1]);
            var seed = seeds.Next();
            var sheet = Picture.Random(new Random(seed), needs);
            yield return new Answer(language, line[1], phrases.Agree(line[3], sheet), sheet, needs, seed);
        }
    }

    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void True_answers_pass(Language language)
    {
        var answers = Answers(language).ToList();
        Assert.True(answers.Count > 300);
        Assert.Empty(answers.Where(answer => !answer.Passes(answer.Written)).Select(answer => answer.Written));
        Assert.Empty(answers.Where(answer => !answer.Passes(answer.Spoken())).Select(answer => answer.Spoken()));
        Assert.Empty(answers.Where(answer => !answer.Passes(answer.Written, isOurs: true)).Select(answer => answer.Written));
    }

    /// <summary>In a sentence of our own: the number or the {path} of something else, and a number that is a little off. The prototype let 7 of 100 through, in far simpler sentences.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Wrong_numbers_are_caught(Language language)
    {
        var random = new Random(5);
        var speaker = Speaker.For(language);
        var (others, near) = (0, 0);
        List<string> otherPassed = [], pathPassed = [], nearPassed = [];
        foreach (var answer in Answers(language))
        {
            var numbers = answer.Facts.Where(fact => !float.IsNaN(fact.Value)).ToList();
            if (numbers.Count == 0) continue;
            var one = numbers[random.Next(numbers.Count)];
            var strangers = answer.Sheet.Facts.Where(fact => fact.Kind == one.Kind && fact.Value > 0.35f && !IsRight(fact.Value)).ToList();
            if (strangers.Count > 0)
            {
                others++;
                var other = strangers[random.Next(strangers.Count)];
                if (answer.Passes(answer.Spoken(one, other.Value), isOurs: true)) otherPassed.Add(answer.Spoken(one, other.Value));
                var swapped = answer.Written.Replace($"{{{one.Path}}}", $"{{{other.Path}}}");
                if (answer.Passes(swapped, isOurs: true)) pathPassed.Add(swapped);
            }
            // "Four seconds" for 3.7 is only rounded, "four point four" is wrong.
            var off = one.Value + one.Kind switch
            {
                FactKind.LapTime or FactKind.Seconds or FactKind.SecondsPerLap or FactKind.LitresPerLap when one.Value is < 9 or > 80 => MathF.Round(one.Value + 0.3f, 1) % 1 == 0 ? 0.7f : 0.3f,
                FactKind.Place or FactKind.LapNumber or FactKind.Count or FactKind.Points or FactKind.Places => 1,
                _ => MathF.Ceiling(3 + (one.Value * 0.13f)),
            };
            if (IsRight(off)) continue;
            near++;
            if (answer.Passes(answer.Spoken(one, off), isOurs: true)) nearPassed.Add(answer.Spoken(one, off));

            // A tenth is only rounded; how fast a gap changes and who is faster by how much is the same to the driver.
            bool IsRight(float value) => answer.Sheet.Facts.Any(fact => Same(fact.Path) == Same(one.Path) && (Math.Abs(value - fact.Value) < 0.11f || speaker.Say(fact with { Value = value }) == speaker.Say(fact)));
        }
        AssertFew(otherPassed, others);
        AssertFew(pathPassed, others);
        AssertFew(nearPassed, near);

        static string Same(string path) => path.Replace("gap_change", "faster_by");
    }

    /// <summary>"Closing" while the gap grows, "box" when the call is to stay out: of an AI one of twelve may pass, where the words do not say enough.</summary>
    [Theory]
    [InlineData(Language.English)]
    [InlineData(Language.Brazil)]
    [InlineData(Language.Portugal)]
    [InlineData(Language.Spain)]
    [InlineData(Language.LatinAmerica)]
    public void Wrong_directions_are_caught(Language language)
    {
        var passed = new List<string>();
        var turned = 0;
        foreach (var answer in Answers(language))
        {
            var other = answer.Needs.ToDictionary(need => need.Key, need => Opposites.GetValueOrDefault(need.Value, need.Value));
            if (answer.Needs.All(need => other[need.Key] == need.Value)) continue;
            turned++;
            if (answer.Passes(answer.Written, Picture.Random(new Random(answer.Seed), other))) passed.Add(answer.Written);
        }
        Assert.True(turned > 50);
        Assert.True(passed.Count <= turned / 12, $"{passed.Count} of {turned}: {string.Join(" / ", passed)}");
    }

    /// <summary>One of forty may pass: what is ambiguous to a listener, or right when rounded.</summary>
    private static void AssertFew(List<string> passed, int all) => Assert.True(passed.Count <= all / 40, $"{passed.Count} of {all}: {string.Join(" / ", passed)}");

    [Fact]
    public void A_short_answer_is_about_what_was_asked()
    {
        Assert.True(Answer("How is fuel?", "Eleven laps."));
        Assert.True(Answer("Gap to the car behind?", "Six point one, and growing."));
        Assert.False(Answer("Gap to the car behind?", "Three point eight."));

        static bool Answer(string question, string answer) => new SentenceCheck(Language.English, Picture.Fixed(), question).Check(answer).Ok;
    }

    [Fact]
    public void The_next_sentence_goes_on_about_the_same_car_and_a_refused_one_leaves_no_trace()
    {
        var check = new SentenceCheck(Language.English, Picture.Fixed());
        Assert.True(check.Check("Moreau is next.").Ok);
        Assert.False(check.Check("Ruiz is closing.").Ok);
        Assert.True(check.Check("Three point eight, and you're closing.").Ok);
    }

    [Fact]
    public void The_drivers_own_class_names_no_other_car()
    {
        var sheet = new FactSheet(new Units(true, true), true).Block("me").Word("class", "GTP").Add("place", 4, FactKind.Place)
            .Block("ahead").Word("car", "8").Word("class", "GTP").Add("gap", 3.8f, FactKind.Seconds, 1);
        Assert.True(new SentenceCheck(Language.English, sheet).Check("You're P4 in GTP.").Ok);
        Assert.False(new SentenceCheck(Language.English, sheet).Check("You're P3 in GTP.").Ok);
    }

    [Theory]
    [InlineData("P four, six point one ahead of Ruiz.", "me.place behind.gap_s")]
    [InlineData("Copy.", "")]
    public void The_facts_a_sentence_rests_on_are_kept_for_the_proof(string sentence, string paths) =>
        Assert.Equal(paths, string.Join(' ', new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Facts.Select(fact => fact.Path)));

    [Theory]
    [InlineData("Fourteen laps left in these tyres.", "About fourteen laps left in these tyres.")]
    [InlineData("I think the plan is lap seventy-one.", "I think the plan is lap seventy-one.")]
    [InlineData("The plan is lap seventy-one.", "The plan is lap seventy-one, I think.")]
    [InlineData("Front left, seventy-one percent.", "Front left, seventy-one percent, measured twenty-two laps ago.")]
    [InlineData("Front left was at seventy-one percent at the last stop.", "Front left was at seventy-one percent at the last stop.")]
    [InlineData("Gap ahead, three point eight.", "Gap ahead, three point eight.")]
    public void Forecasts_and_old_values_are_marked_but_not_twice(string written, string spoken) => Assert.Equal(spoken, new SentenceCheck(Language.English, Picture.Fixed(), isOurs: true).Check(written).Text);

    [Theory]
    [InlineData("Lower the rear pressures by one psi.", ProblemKind.Pressure)]
    [InlineData("Hamilburg is behind you.", ProblemKind.Name)]
    [InlineData("Car 63 is closing.", ProblemKind.Name)]
    [InlineData("Box this lap.", ProblemKind.Claim)]
    [InlineData("It's raining.", ProblemKind.Claim)]
    [InlineData("Gap ahead, four point nine.", ProblemKind.Number)]
    [InlineData("You're clear on the left, go for it.", ProblemKind.Spotter)]
    [InlineData("I've told the crew to change the wing.", ProblemKind.Pretends)]
    [InlineData("I'll tell you when he's within a second.", ProblemKind.Pretends)]
    public void What_the_engineer_must_not_say_is_refused_by_its_reason(string sentence, ProblemKind kind) =>
        Assert.Contains(new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Problems, problem => problem.Kind == kind);

    /// <summary>Costa costs nothing, and a Mr Green waves no flag.</summary>
    [Theory]
    [InlineData("Costa")]
    [InlineData("Green")]
    [InlineData("Short")]
    [InlineData("Lead")]
    [InlineData("Rainer")]
    [InlineData("Verde")]
    [InlineData("Seco")]
    [InlineData("Parada")]
    [InlineData("Vuelta")]
    [InlineData("Llueve")]
    public void A_name_that_is_a_word_is_still_a_name(string name)
    {
        var facts = new FactSheet(new Units(true, true), true).Block("me").Word("car", "27").Add("place", 4, FactKind.Place)
            .Block("behind").Word("car", "41").Name("name", $"J. {name}").Add("gap", 1.2f, FactKind.Seconds, 1).Word("gap_trend", "closing").Word("faster", "him")
            .Block("fuel").Add("left", 11.5f, FactKind.Laps, 1);
        foreach (var (language, sentence) in new[]
        {
            (Language.English, $"{name} is 1.2 behind and closing."), (Language.English, $"The one behind is {name}, he is quicker."), (Language.Brazil, $"{name} está 1,2 atrás e chegando."),
            (Language.Portugal, $"O {name} está 1,2 atrás, a aproximar-se."), (Language.Spain, $"{name} está 1,2 por detrás y se acerca."), (Language.LatinAmerica, $"{name} está 1.2 atrás y se acerca."),
        })
        {
            Assert.Equal("", new SentenceCheck(language, facts).Check(sentence).Complaint);
            Assert.NotEqual("", new SentenceCheck(language, facts).Check(sentence.Replace("1,2", "7,2", StringComparison.Ordinal).Replace("1.2", "7.2", StringComparison.Ordinal).Replace("quicker", "slower", StringComparison.Ordinal)).Complaint);
        }
    }

    /// <summary>When rain begins is not when it ends, "it rains" is not "it will", and a small chance is no rain.</summary>
    [Theory]
    [InlineData("rain=yes rain_ends_in_min=25",
        "en The rain stops in 25 minutes.|en It rains for another 25 minutes.|en It's raining.|pt A chuva para em 25 minutos.|pt Ainda chove por 25 minutos.|es La lluvia para en 25 minutos.|es Seguirá lloviendo 25 minutos.",
        "en Rain in 25 minutes.|en It starts to rain in 25 minutes.|en It's dry now.|pt A chuva chega em 25 minutos.|pt Chove em 25 minutos.|es La lluvia llega en 25 minutos.|es Llueve en 25 minutos.")]
    [InlineData("rain=no rain_in_min=25 rain_chance_pct=0.6",
        "en Rain in 25 minutes.|en Rain is coming in 25 minutes, the chance is 60 percent.|en It's not raining.|pt Chove em 25 minutos.|es Llueve en 25 minutos.",
        "en It's raining.|en The rain stops in 25 minutes.|pt Está chovendo.|pt Está a chover.|pt A chuva para em 25 minutos.|es Está lloviendo.|es Deja de llover en 25 minutos.")]
    [InlineData("rain=no rain_chance_pct=0.1 forecast_covers_min=25",
        "en The chance of rain is 10 percent.|pt A chance de chuva é de 10 por cento.|es La probabilidad de lluvia es del 10 por ciento.",
        "en Rain in 25 minutes.|en Rain is coming.|en It's raining.|pt Vai chover.|pt Chove em 25 minutos.|es Va a llover.")]
    public void Of_rain_nobody_says_more_than_is_known(string known, string right, string wrong)
    {
        var facts = new FactSheet(new Units(true, true), true).Block("weather").Word("track", known.StartsWith("rain=yes", StringComparison.Ordinal) ? "lightly_wet" : "dry");
        foreach (var fact in known.Split(' ').Select(fact => fact.Split('=')))
            if (fact[0].EndsWith("_min", StringComparison.Ordinal)) facts.Add(fact[0][..^4], float.Parse(fact[1]) * 60, FactKind.Minutes);
            else if (fact[0].EndsWith("_pct", StringComparison.Ordinal)) facts.Add(fact[0][..^4], float.Parse(fact[1]), FactKind.Share);
            else facts.Word(fact[0], fact[1]);
        foreach (var sentence in right.Split('|')) Assert.Equal("", Check(sentence, isOurs: true).Complaint + Check(sentence, isOurs: false).Complaint);
        foreach (var sentence in wrong.Split('|')) Assert.True(Check(sentence, isOurs: true).Complaint.Length > 0, sentence);

        Checked Check(string sentence, bool isOurs) => new SentenceCheck(Enum.GetValues<Language>().First(language => language.Code().StartsWith(sentence[..2], StringComparison.Ordinal)), facts, isOurs: isOurs).Check(sentence[3..]);
    }

    [Fact]
    public void The_complaint_names_the_words_and_the_right_fact()
    {
        var complaint = new SentenceCheck(Language.English, Picture.Fixed()).Check("Car behind, three point eight.").Complaint;
        Assert.Contains("\"three point eight\"", complaint);
        Assert.Contains("behind.gap_s is 6.1", complaint);
    }

    /// <summary>In five laps he has pulled away, and on the last one the driver took something back: both can be told.</summary>
    [Theory]
    [InlineData("en", "You took two tenths out of him on the last lap.|In the last two laps you've been catching him again.|Moreau is pulling away.", "You're closing on him.|You're catching Moreau.|The gap to Moreau is steady.")]
    [InlineData("pt-BR", "Nas últimas duas voltas você está chegando nele.|O Moreau está abrindo.", "Você está chegando no Moreau.")]
    [InlineData("es-ES", "En las últimas dos vueltas te acercas a él.|Moreau se escapa.", "Te estás acercando a Moreau.")]
    public void What_a_gap_has_done_in_all_says_nothing_against_the_last_laps(string language, string right, string wrong)
    {
        var sheet = Picture.Fixed().Drop("ahead.gap_trend").Drop("ahead.gap_change_s_per_lap").Block("ahead").Word("gap_lately", "growing").Add("gap_4_laps_ago", 2.3f, FactKind.Seconds, 1);
        foreach (var sentence in right.Split('|')) Assert.Equal((sentence, ""), (sentence, new SentenceCheck(Languages.Parse(language), sheet).Check(sentence).Complaint));
        foreach (var sentence in wrong.Split('|')) Assert.Contains("gap_lately", new SentenceCheck(Languages.Parse(language), sheet).Check(sentence).Complaint, StringComparison.Ordinal);
    }

    /// <summary>"The six point six in front of him as well" is what a driver would have heard on trial.</summary>
    [Theory]
    [InlineData("en", "Moreau ahead of you, by 2 tenths a lap, and the nine in front of him as well.", "Moreau ahead of you, by two tenths a lap, and the nine in front of him as well.")]
    [InlineData("en", "The 41 behind you is no danger.", "The forty-one behind you is no danger.")]
    [InlineData("pt-BR", "O 41 atrás de você não é perigo.", "O quarenta e um atrás de você não é perigo.")]
    [InlineData("es-ES", "El 41 detrás de ti no es peligro.", "El cuarenta y uno detrás de ti no es peligro.")]
    [InlineData("en", "The gap ahead is 9.", "The gap ahead is three point eight.")]
    [InlineData("en", "Ruiz is 12 behind you.", "Ruiz is six point one behind you.")]
    [InlineData("pt-BR", "O da frente está a 6,1.", "O da frente está a três vírgula oito.")]
    public void Whoever_counts_cars_or_calls_one_by_its_number_speaks_of_no_gap(string language, string written, string said) =>
        Assert.Equal(said, new SentenceCheck(Languages.Parse(language), Picture.Fixed().Among(["27", "8", "41", "3", "116", "18", "19", "77", "Moreau", "Ruiz", "Weber"], [])).Check(written).Text);

    /// <summary>
    /// Whoever sends no names hears of "the 41". In Portuguese and Spanish "o 41 está a 6 segundos" became "o seis vírgula um está a seis segundos", and in English "the 8's tyres are
    /// 24 laps old" got the number of his own tyres.
    /// </summary>
    [Theory]
    [InlineData("pt-BR", "O 41 está 6 segundos atrás de você.|P4, o 8 está 3,8 na frente e o 41 está 6,1 atrás.|O 41 vem a 6 segundos.|O 41 já parou duas vezes.|O 8 tem pneus de 24 voltas.")]
    [InlineData("pt-PT", "O 41 está a 6 segundos.|O 8 vai a 3,8 de ti.")]
    [InlineData("es-ES", "El 41 está a 6 segundos.|El 41 va a 6,1 por detrás y te escapas.|El 8 está 3,8 por delante.|El 41 lleva 9 vueltas con sus neumáticos.")]
    [InlineData("es-419", "El 8 te lleva 3,8.")]
    [InlineData("en", "The 41 is 6 seconds back and losing a tenth a lap.|The 3, and he's 21.7 up the road.|The 8's tyres are 24 laps old.|The 41's last lap was a 1:35.3.|The 8 is on 24-lap-old tyres, yours are 22 laps old.")]
    // And these are counted.
    [InlineData("en", "The 3 behind you are slower.|The 3 in front of you are fighting.|Of the 16 in your class only 3 are quicker.")]
    public void A_car_that_is_only_called_by_its_number_is_a_car(string language, string right)
    {
        foreach (var sentence in right.Split('|')) Assert.Equal((SpeechText.Clean(sentence, Languages.Parse(language)), ""), (ByNumber(language, sentence).Text, ByNumber(language, sentence).Complaint));
    }

    [Theory]
    [InlineData("pt-BR", "O 41 está 9 segundos atrás.", "O quarenta e um está seis vírgula um atrás.")]
    [InlineData("es-ES", "El 8 va a 9 segundos por delante.", "El ocho va a tres coma ocho por delante.")]
    [InlineData("en", "The 41 is 9 seconds behind.", "The forty-one is six point one behind.")]
    [InlineData("en", "The 8's last lap was a 1:33.0.", "The eight's last lap was a one thirty-five four.")]
    [InlineData("en", "The 41 is ahead of you.", "")]
    // No car has tenths.
    [InlineData("en", "The 9.5 behind you is safe.", "The six point one behind you is safe.")]
    [InlineData("pt-BR", "Os 9,5 atrás de você dão tranquilidade.", "Os seis vírgula um atrás de você dão tranquilidade.")]
    public void And_what_is_wrong_about_it_is_put_right_too(string language, string written, string said) => Assert.Equal(said, ByNumber(language, written).Text);

    private static Checked ByNumber(string language, string sentence) =>
        new SentenceCheck(Languages.Parse(language), Picture.Fixed().Among(["27", "8", "41", "3", "116", "18", "19", "77", "Moreau", "Ruiz", "Weber"], [])).Check(sentence);

    [Fact]
    public void A_wrong_number_is_put_right_unless_something_follows_from_it()
    {
        Assert.Equal("Car ahead, three point eight, and you're closing.", Said("Car ahead, 6.1, and you're closing."));
        Assert.Equal("Fuel for eleven and a half laps.", Said("Fuel for 19 laps."));
        Assert.Equal("", Said("Fuel for 19 laps, so you can push."));
        Assert.Equal("", Said("He's catching you."));
        // "You're P9" can be put right. Whose place the other one shall be, nobody knows: better nothing than a second wrong one.
        Assert.Equal("You're P four.", Said("You're P9."));
        Assert.Equal("", Said("P9, and quicker than everybody."));

        static string Said(string sentence) => new SentenceCheck(Language.English, Picture.Fixed()).Check(sentence).Text;
    }
}
