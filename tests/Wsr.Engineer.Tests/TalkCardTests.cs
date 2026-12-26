using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Talk;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests;

/// <summary>What was said, as something that can be read with one look.</summary>
public sealed class TalkCardTests
{
    [Theory]
    [InlineData(Language.English, "Gap ahead three point eight. You're closing, four tenths a lap.", "Gap ahead 3.8. You're closing, 0.4 s a lap.")]
    [InlineData(Language.English, "Out in P four, net P one, I think.", "Out in P4, net P1, I think.")]
    [InlineData(Language.English, "Your best lap is one forty-three point two.", "Your best lap is 1:43.2.")]
    [InlineData(Language.English, "Fuel target is two point six five litres a lap.", "Fuel target is 2.65 litres a lap.")]
    [InlineData(Language.English, "That's Costa, car zero zero seven, GT three.", "That's Costa, car 007, GT3.")]
    [InlineData(Language.English, "LMP two behind, three point eight. Plan two holds.", "LMP2 behind, 3.8. Plan 2 holds.")]
    [InlineData(Language.English, "Rain in twelve minutes, I think. Forty percent.", "Rain in 12 min, I think. 40%.")]
    [InlineData(Language.English, "Two hours and five minutes to go.", "2 h 5 min to go.")]
    [InlineData(Language.English, "Incidents at nine points now.", "Incidents at 9 points now.")]
    [InlineData(Language.English, "You were a tenth slower in turn five.", "You were 0.1 s slower in turn 5.")]
    // These read better as they are. Where digits could be misread the words stay, and a row of numbers that means nothing does no harm.
    [InlineData(Language.English, "Turn five in second gear.", "Turn five in second gear.")]
    [InlineData(Language.English, "One two three four five six.", "One two three four five six.")]
    [InlineData(Language.English, "Fuel is half a lap short. One moment.", "Fuel is half a lap short. One moment.")]
    [InlineData(Language.English, "Three clean laps in a row, no one behind.", "3 clean laps in a row, no one behind.")]
    [InlineData(Language.Brazil, "Combustível para onze voltas e meia. O da frente a um vírgula dois, três décimos por volta.", "Combustível para 11,5 voltas. O da frente a 1,2, 0,3 s por volta.")]
    [InlineData(Language.Portugal, "Estás em P três. A tua melhor volta é um quarenta e três e dois.", "Estás em P3. A tua melhor volta é 1:43,2.")]
    [InlineData(Language.Spain, "Uno coma dos con el de detrás, una décima por vuelta.", "1,2 con el de detrás, 0,1 s por vuelta.")]
    [InlineData(Language.LatinAmerica, "Uno punto dos con el de atrás. Quedan noventa y uno por ciento.", "1.2 con el de atrás. Quedan 91%.")]
    public void Numbers_are_written_in_digits_where_that_reads_better(Language language, string spoken, string written) => Assert.Equal(written, CardText.Of(spoken, language));

    /// <summary>On the radio "one point five quicker" is enough. A page that is read a day later needs the unit.</summary>
    [Theory]
    [InlineData(Language.English, "One minute ten behind the winner. The best lap was one point five quicker than yours, three forty-eight seven.", "70 s behind the winner. The best lap was 1.5 s quicker than yours, 3:48.7.")]
    [InlineData(Language.Brazil, "Um minuto e dez segundos atrás do vencedor. A melhor volta foi um vírgula cinco mais rápida que a sua, três quarenta e oito e sete.", "70 s atrás do vencedor. A melhor volta foi 1,5 s mais rápida que a sua, 3:48,7.")]
    [InlineData(Language.Spain, "Un minuto y diez segundos detrás del ganador. La mejor vuelta fue uno coma cinco más rápida que la tuya, tres cuarenta y ocho siete.", "70 s detrás del ganador. La mejor vuelta fue 1,5 s más rápida que la tuya, 3:48,7.")]
    public void A_time_on_a_page_has_its_unit(Language language, string spoken, string written) =>
        Assert.Equal(written, CardText.Of(spoken, language, [new("bill.behind_s", FactKind.Seconds, 70, "", Trust.Measured), new("pace.behind_class_best_s", FactKind.Seconds, 1.5f, "", Trust.Measured), new("pace.class_best", FactKind.LapTime, 228.7f, "", Trust.Measured)]));

    /// <summary>Every fixed sentence in every language: whoever reads it learns the same as whoever hears it.</summary>
    [Fact]
    public void Nothing_that_can_be_said_gets_another_meaning_on_the_card()
    {
        var (written, wrong) = (0, new List<string>());
        foreach (var language in Enum.GetValues<Language>())
        {
            var phrases = new Phrases(language, Character.CalmPro, new SpeakingTime(language));
            foreach (var call in Phrases.Calls)
                foreach (var part in Phrases.Find(call).Cases)
                {
                    if (phrases.Say(call, SampleFacts.For(part, 0, new Units(true, true))) is not { } line) continue;
                    var text = CardText.Of(line.Text, language);
                    if (text != line.Text) written++;
                    if (ClipCheck.Compare(text, line.Text, language, wording: false) is { } fault) wrong.Add($"{call}: {text} {fault}");
                }
        }
        Assert.True(written > 500);
        Assert.Empty(wrong);
    }
}
