using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class SpeechTests
{
    [Theory]
    [InlineData(Language.English, "**Box** this lap! Gap 3.8s, 0.2 s/lap.\n- Fuel: 11.5 laps\n- Tyres: 71%",
        "Box this lap! Gap three point eight seconds, zero point two seconds a lap. Fuel: eleven point five laps. Tyres: seventy-one percent.")]
    [InlineData(Language.English, "1. P4, car #63 at 1:43.2", "P four, car sixty-three at one forty-three two.")]
    [InlineData(Language.English, "BOX BOX vs. Moreau, 4th now 👍", "Box Box against Moreau, fourth now.")]
    [InlineData(Language.English, "See [the plan](http://x.y/z) & drive ~3 laps", "See the plan and drive about three laps.")]
    [InlineData(Language.English, "2:00.0 flat into T5 – 10-12 laps left…", "Two minutes flat into turn five, ten to twelve laps left.")]
    [InlineData(Language.Brazil, "Faltam 2 voltas, 1 parada, 3,8s, -3°C, carro #827", "Faltam duas voltas, uma parada, três vírgula oito segundos, menos três graus, carro oito dois sete.")]
    [InlineData(Language.Portugal, "16 voltas a 240 km/h", "Dezasseis voltas a duzentos e quarenta quilómetros por hora.")]
    [InlineData(Language.Spain, "Quedan 21 vueltas y 21 segundos. ¿Paramos ahora?", "Quedan veintiuna vueltas y veintiún segundos. ¿Paramos ahora?")]
    [InlineData(Language.LatinAmerica, "3.8s con el auto #63", "Tres punto ocho segundos con el auto sesenta y tres.")]
    [InlineData(Language.English, "", "")]
    [InlineData(Language.English, "** - **", "")]
    public void Any_text_becomes_something_a_voice_can_say(Language language, string written, string spoken) => Assert.Equal(spoken, SpeechText.Clean(written, language));

    [Fact]
    public void Sentences_come_out_as_soon_as_they_are_complete()
    {
        const string Text = "Copy. The gap ahead is {ahead.gap_s} now. J. Ruiz is 6.1 behind and he is safe! Fuel for {fuel.left_laps}, box on lap 71.\nThat is all for now";
        var stream = new SentenceStream();
        var sentences = new List<string>();
        foreach (var piece in Text.Chunk(7)) sentences.AddRange(stream.Add(new string(piece)));
        Assert.Equal(["Copy. The gap ahead is {ahead.gap_s} now.", "J. Ruiz is 6.1 behind and he is safe!", "Fuel for {fuel.left_laps}, box on lap 71."], sentences);
        Assert.Equal("That is all for now", stream.End());
        Assert.Equal("", stream.End());
    }

    [Fact]
    public void Speaking_time_is_close_to_real_radio_and_learns_the_voice()
    {
        var english = new SpeakingTime(Language.English);
        Assert.InRange(english.Seconds("Box this lap. Fuel for eleven laps."), 2, 4);
        Assert.InRange(new SpeakingTime(Language.Brazil).Seconds("Box nesta volta. Combustível para onze voltas."), 2, 4);
        var before = english.Seconds("Gap behind, one point eight.");
        for (var i = 0; i < 30; i++) english.Learn("Box this lap. Fuel for eleven laps.", 2);
        Assert.InRange(english.Seconds("Gap behind, one point eight."), before * 0.6f, before * 0.8f);
    }

    [Fact]
    public void A_clip_that_lost_words_or_found_some_has_the_wrong_length()
    {
        var time = new SpeakingTime(Language.English);
        const string Line = "Gap behind, one point eight. He is closing.";
        var usual = time.Seconds(Line);
        Assert.True(time.IsPlausible(Line, usual));
        Assert.False(time.IsPlausible(Line, usual * 0.5f));
        Assert.False(time.IsPlausible(Line, (usual * 1.7f) + 0.5f));
    }

    [Theory]
    [InlineData(Language.English, "Gap behind, one point eight.", "Gap behind 1.8.")]
    [InlineData(Language.English, "Last lap, one forty-three two.", "Last lap 1:43.2")]
    [InlineData(Language.English, "Last lap, one forty-three two.", "last lap 143.2")]
    [InlineData(Language.English, "Do not box. Stay out, about eleven and a half laps of fuel.", "Do not box, stay out, about 11.5 laps of fuel.")]
    [InlineData(Language.English, "Moreau is three tenths a lap faster.", "Moro is 3 tenths a lap faster")]
    [InlineData(Language.English, "Car double oh seven, four laps.", "Car 007, 4 laps.")]
    [InlineData(Language.Brazil, "Um vírgula oito pro da frente, chegando.", "1,8 pro da frente chegando")]
    [InlineData(Language.Brazil, "Falta uma volta.", "Falta a volta.")]
    [InlineData(Language.Portugal, "Dezasseis voltas, última volta um quarenta e três zero.", "16 voltas, última volta 1:43,0")]
    [InlineData(Language.Spain, "Te quedan dieciséis puntos antes de la sanción.", "Te quedan 16 puntos antes de la sanción")]
    [InlineData(Language.LatinAmerica, "Uno punto ocho con el de adelante.", "1.8 con el de adelante.")]
    public void A_clip_with_our_words_is_played(Language language, string line, string heard) => Assert.Null(ClipCheck.Compare(line, heard, language));

    [Theory]
    [InlineData(Language.English, "Gap behind, one point eight.", "Gap ahead, 1.8.")]
    [InlineData(Language.English, "Gap behind, one point eight.", "Gap behind, 1.9.")]
    [InlineData(Language.English, "Gap behind, one point eight.", "Gap behind.")]
    [InlineData(Language.English, "Do not box, stay out.", "Do box, stay out.")]
    [InlineData(Language.English, "Box this lap.", "Box this lap. Good luck out there, 2 more to go.")]
    [InlineData(Language.English, "Fuel for twelve laps.", "Fuel for 12 litres.")]
    [InlineData(Language.English, "Good job, keep that rhythm until the stop.", "Good evening, this is a completely other text.")]
    [InlineData(Language.Brazil, "Um vírgula oito pro da frente, chegando.", "1,8 pro de trás, chegando")]
    [InlineData(Language.Spain, "No pares ahora, quédate en pista.", "Pares ahora, quédate en pista.")]
    public void A_clip_with_other_words_is_not(Language language, string line, string heard) => Assert.NotNull(ClipCheck.Compare(line, heard, language));
}
