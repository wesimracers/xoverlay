using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class SpeechTests
{
    [Theory]
    [InlineData(Language.English, "**Box** this lap! Gap 3.8s, 0.2 s/lap.\n- Fuel: 11.5 laps\n- Tyres: 71%",
        "Box this lap! Gap three point eight seconds, two tenths a lap. Fuel: eleven point five laps. Tyres: seventy-one percent.")]
    [InlineData(Language.English, "1. P4, car #63 at 1:43.2", "P four, car sixty-three at one forty-three two.")]
    [InlineData(Language.English, "BOX BOX vs. Moreau, 4th now 👍", "Box Box against Moreau, fourth now.")]
    [InlineData(Language.English, "See [the plan](http://x.y/z) & drive ~3 laps", "See the plan and drive about three laps.")]
    [InlineData(Language.English, "2:00.0 flat into T5 – 10-12 laps left…", "Two minutes flat into turn five, ten to twelve laps left.")]
    [InlineData(Language.Brazil, "Faltam 2 voltas, 1 parada, 3,8s, -3°C, carro #827", "Faltam duas voltas, uma parada, três vírgula oito segundos, menos três graus, carro oito dois sete.")]
    [InlineData(Language.Portugal, "16 voltas a 240 km/h", "Dezasseis voltas a duzentos e quarenta quilómetros por hora.")]
    [InlineData(Language.Spain, "Quedan 21 vueltas y 21 segundos. ¿Paramos ahora?", "Quedan veintiuna vueltas y veintiún segundos. ¿Paramos ahora?")]
    [InlineData(Language.LatinAmerica, "3.8s con el auto #63", "Tres punto ocho segundos con el auto sesenta y tres.")]
    // As an AI writes them.
    [InlineData(Language.English, "Your last lap was a 1:42.3, that's 0.3 s off, half of it in T5.", "Your last lap was a one forty-two three, that's three tenths off, half of it in turn five.")]
    [InlineData(Language.English, "T1-T3 is his, +0.5 s, and you're 0.05 s up in S2.", "Turn one to turn three is his, plus half a second, and you're five hundredths up in sector two.")]
    [InlineData(Language.English, "He did a 1:42, and there are 20:15 left.", "He did a one forty-two, and there are twenty minutes and fifteen seconds left.")]
    [InlineData(Language.English, "3.15 l/lap, fronts at 57.5 %, 3 km/h less in 3rd.", "Three point one five litres a lap, fronts at fifty-seven point five percent, three kilometres an hour less in third.")]
    [InlineData(Language.Brazil, "Você perde 0,2 s na T5, freia 5 m cedo, 1:42,3 contra 1:41,9.", "Você perde dois décimos na curva cinco, freia cinco metros cedo, um quarenta e dois três contra um quarenta e um nove.")]
    [InlineData(Language.Portugal, "P4, a 1,2 s do #63, e gastas 3,15 l/volta.", "P quatro, a um vírgula dois segundos do carro sessenta e três, e gastas três vírgula quinze litros por volta.")]
    [InlineData(Language.Spain, "Pierdes 0,3 s/vuelta, sobre todo en la T5. Sube 1 clic el TC.", "Pierdes tres décimas por vuelta, sobre todo en la curva cinco. Sube un clic el TC.")]
    [InlineData(Language.LatinAmerica, "Quedan 11,5 vueltas de nafta, 80 % de lluvia en 10-15 min.", "Quedan once punto cinco vueltas de nafta, ochenta por ciento de lluvia en diez a quince minutos.")]
    // "Hold it at seven rpm" is what an engine does when it stands.
    [InlineData(Language.English, "Hold it at 7,000 rpm, the car's 1,250 kilos.", "Hold it at seven thousand rpm, the car's one thousand two hundred and fifty kilos.")]
    [InlineData(Language.Brazil, "Segura em 7.000 giros, com 3.200 de iRating.", "Segura em sete mil giros, com três mil e duzentos de iRating.")]
    [InlineData(Language.LatinAmerica, "Mantenlo a 7,000 vueltas por minuto.", "Mantenlo a siete mil vueltas por minuto.")]
    [InlineData(Language.English, "It's 0.3-0.4s a lap, or 0.4 to 0.5 seconds.", "It's three to four tenths a lap, or four tenths to half a second.")]
    [InlineData(Language.Spain, "Son 0,1 a 0,3 segundos por vuelta.", "Son una décima a tres décimas por vuelta.")]
    [InlineData(Language.English, "Low 51s, he's in the 1:50s, you're 23rd and he's 30th.", "Low fifty-ones, he's in the one fifties, you're twenty-third and he's thirtieth.")]
    [InlineData(Language.English, "The 41's tyres and the 8\u2019s pace, low 51's.", "The forty-one's tyres and the eight's pace, low fifty-one's.")]
    [InlineData(Language.English, "P10 -> P8 by the stop, at 2x the wear and on 22x.", "P ten to P eight by the stop, at two times the wear and on twenty-two points.")]
    [InlineData(Language.Brazil, "Você está em 11º, na 21ª volta, e Um 1:49,6 basta.", "Você está em décimo primeiro, na vigésima primeira volta, e Um quarenta e nove seis basta.")]
    [InlineData(Language.Spain, "Vas 23º y él 35º.", "Vas vigésimo tercero y él treinta y cinco.")]
    [InlineData(Language.Brazil, "Para 1 ou 2 voltas antes, em 1ª.", "Para uma ou duas voltas antes, em primeira.")]
    [InlineData(Language.Spain, "El MX-5 no lleva alerón.", "El MX cinco no lleva alerón.")]
    [InlineData(Language.English, "", "")]
    [InlineData(Language.English, "** - **", "")]
    public void Any_text_becomes_something_a_voice_can_say(Language language, string written, string spoken) => Assert.Equal(spoken, SpeechText.Clean(written, language));

    /// <summary>He wants to hear numbers. An AI that knows the real track writes names all the same.</summary>
    [Theory]
    [InlineData(Language.English, "Brake later in Eau Rouge, and at the Bus Stop you lose most.", "Brake later in T2, and at T18 you lose most.")]
    [InlineData(Language.English, "T2, Eau Rouge, is flat.", "T2, is flat.")]
    [InlineData(Language.English, "Eau Rouge (T2) is flat, the hairpin is not.", "T2 is flat, the hairpin is not.")]
    [InlineData(Language.Brazil, "Você perde no Bus Stop e em Eau Rouge.", "Você perde na curva 18 e na curva 2.")]
    [InlineData(Language.Portugal, "Na primeira volta, Eau Rouge a fundo.", "Na primeira volta, a curva 2 a fundo.")]
    [InlineData(Language.Spain, "Pierdes en el Bus Stop y sales mal de Eau Rouge.", "Pierdes en la curva 18 y sales mal de la curva 2.")]
    [InlineData(Language.LatinAmerica, "El Bus Stop es tu problema.", "La curva 18 es tu problema.")]
    public void Corners_are_called_by_their_number(Language language, string written, string expected) =>
        Assert.Equal(expected, CornerNumbers.Put(written, [("Eau Rouge", 2), ("Bus Stop", 18), ("Primeira", 1), ("Hairpin", 7)], language));

    [Fact]
    public void Sentences_come_out_as_soon_as_they_are_complete()
    {
        const string Text = "Copy. The gap ahead is {ahead.gap_s} now. J. Ruiz is 6.1 behind and he is safe! Fuel for {fuel.left_laps}, box on lap 71.\nThat is all for now";
        var stream = new SentenceStream();
        var sentences = new List<string>();
        foreach (var piece in Text.Chunk(7)) sentences.AddRange(stream.Add(new string(piece)));
        Assert.Equal(["Copy.", "The gap ahead is {ahead.gap_s} now.", "J. Ruiz is 6.1 behind and he is safe!", "Fuel for {fuel.left_laps}, box on lap 71."], sentences);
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
