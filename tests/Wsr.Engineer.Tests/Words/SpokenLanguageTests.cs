using Wsr.Engineer.Ai;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;
using Wsr.Engineer.Tests.FactTests;

namespace Wsr.Engineer.Tests.Words;

/// <summary>"Speaks portuguese with very strong accent": he was asked in Portuguese and answered with the voice for English.</summary>
public sealed class SpokenLanguageTests
{
    /// <summary>A wrong guess is worse than none: then he would speak a language that nobody has spoken. None in more than 1200 sentences of drivers, and none in the questions of the exam, which nobody has looked at while the lists were made.</summary>
    [Fact]
    public void No_sentence_is_taken_for_one_of_another_language_and_most_are_clear()
    {
        var (wrong, long_, clear) = (new List<string>(), 0, 0);
        foreach (var (language, said) in Picture.Lines("heard.txt").Select(line => (Languages.Parse(line[0]), line[1]))
            .Concat(ExamPaper.Questions.Where(question => question.Call.Length == 0).SelectMany(question => Enum.GetValues<Language>().Select(language => (language, question.Asked(language))))))
            foreach (var before in Enum.GetValues<Language>())
            {
                var guess = SpokenLanguage.Of(said, before);
                if (guess.Any(one => Family(one) != Family(language))) wrong.Add($"{language} \"{said}\" is {guess[0]}");
                if (before != Language.English || said.Split(' ').Length < 4) continue;
                long_++;
                if (guess.Count > 0) clear++;
            }
        Assert.Empty(wrong);
        Assert.True(clear > 0.85 * long_, $"{clear} of {long_}");
    }

    [Theory]
    [InlineData("qual o gap pro da frente?", Language.English, "Brazil Portugal")]
    [InlineData("Como tá o combustível?", Language.Portugal, "Portugal")]
    [InlineData("¿Cuántas vueltas quedan?", Language.English, "LatinAmerica Spain")]
    [InlineData("¿Cuántas vueltas quedan?", Language.Spain, "Spain")]
    [InlineData("What's the gap to the car behind?", Language.Brazil, "English")]
    // Racing is English everywhere, and one word may be misheard.
    [InlineData("box this lap?", Language.Brazil, "")]
    [InlineData("gap ahead", Language.Spain, "")]
    [InlineData("combustível?", Language.English, "")]
    [InlineData("", Language.English, "")]
    public void The_small_words_decide(string said, Language now, string expected) => Assert.Equal(expected, string.Join(' ', SpokenLanguage.Of(said, now)));

    private static int Family(Language language) => language switch { Language.English => 0, Language.Brazil or Language.Portugal => 1, _ => 2 };

    // ---- the radio ----

    private static readonly VoiceInfo[] English = [new("George", "George", ["en-GB"]), new("Zira", "Zira", ["en-US"])], All = [.. English, new("Maria", "Maria", ["pt-BR"]), new("Helena", "Helena", ["es-ES"])];

    private static (TalkStage Stage, List<string> Told) Radio(VoiceInfo[] voices, Action<TalkStage>? prepare = null)
    {
        var stage = new TalkStage(prepare: stage =>
        {
            // As on his PC: the free ears, and the voices of Windows.
            stage.Settings.Voice.Provider = "windows";
            stage.Windows.Voices = voices;
            prepare?.Invoke(stage);
        });
        var told = new List<string>();
        stage.Radio.ChangedOver += told.Add;
        return (stage, told);
    }

    [Fact]
    public void Whoever_speaks_Portuguese_is_answered_in_Portuguese_by_a_voice_for_it()
    {
        var (stage, told) = Radio(All);
        stage.Brain.Script.Enqueue(["O da frente está a {ahead.gap_s}."]);
        stage.Ask("Qual é a diferença para o da frente, por favor?").UntilSilent();
        Assert.StartsWith("O da frente está a", Assert.Single(stage.Speaker.Said), StringComparison.Ordinal);
        // What he says by himself goes on in it too.
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
        stage.UntilSilent();
        Assert.Equal(("pt-BR", "Maria"), stage.Windows.Spoke[^1]);
        // His settings hear of it when he is silent again, and once.
        stage.Radio.Tick();
        stage.Run(0.2);
        stage.Radio.Tick();
        stage.Run(0.2);
        Assert.Equal(["pt-BR"], told);
        Assert.Equal("pt-BR", stage.Radio.LanguageNow);

        stage.Brain.Script.Enqueue(["The car ahead is {ahead.gap_s} away."]);
        stage.Ask("And what is the gap to the car ahead now?").UntilSilent();
        Assert.Equal("en", stage.Radio.LanguageNow);
        stage.Radio.Say(new Call("answer.gap-ahead", stage.Facts));
        stage.UntilSilent();
        Assert.Equal("en", stage.Windows.Spoke[^1].Language);
    }

    [Fact]
    public void The_brain_gets_the_rules_of_his_language_with_the_same_question()
    {
        var stage = new TalkStage();
        stage.Brain.Script.Enqueue(["Você perde mais na saída da curva três."]);
        stage.Ask("Onde é que eu perco mais tempo, e por quê?").UntilSilent();
        Assert.Contains("Fale sempre português do Brasil", stage.Brain.Requests[0].WholeRules(), StringComparison.Ordinal);
    }

    /// <summary>A voice for English that reads Spanish out is what he complained about. The words then stand on the card, in the language he has chosen.</summary>
    [Fact]
    public void Without_a_voice_for_it_or_when_he_does_not_want_it_everything_stays_as_it_is()
    {
        foreach (var (voices, follows) in new[] { (English, true), (All, false) })
        {
            var (stage, told) = Radio(voices, stage => stage.Settings.FollowsLanguage = follows);
            stage.Brain.Script.Enqueue(["The car ahead is {ahead.gap_s} away."]);
            stage.Ask("Qual é a diferença para o da frente, por favor?").UntilSilent();
            stage.Radio.Tick();
            stage.Run(0.2);
            Assert.Empty(told);
            Assert.Equal("en", stage.Radio.LanguageNow);
        }
    }

    [Fact]
    public void The_voices_say_which_country_he_is_from_and_his_choice_for_English_waits_for_English()
    {
        var settings = new Core.Settings.EngineerSettings { VoiceName = "George" };
        Assert.Equal("George", AiServices.VoiceNameFor(All, settings));
        Assert.Equal("Helena", AiServices.VoiceNameFor(All, settings.In("es-ES")));
        Assert.Equal("Maria", AiServices.VoiceNameFor(All, settings.In("pt-PT")));
        var (stage, _) = Radio(All);
        stage.Brain.Script.Enqueue(["Quedan {session.to_go_laps}."]);
        stage.Ask("¿Cuántas vueltas nos quedan todavía?").UntilSilent();
        Assert.Equal("es-ES", stage.Radio.LanguageNow);
    }
}
