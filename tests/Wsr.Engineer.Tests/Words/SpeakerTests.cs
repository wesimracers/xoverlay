using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class SpeakerTests
{
    [Theory]
    [InlineData(FactKind.Seconds, 1.8f, "one point eight", "um vírgula oito", "um vírgula oito", "uno coma ocho", "uno punto ocho")]
    [InlineData(FactKind.Seconds, 0.4f, "four tenths", "quatro décimos", "quatro décimas", "cuatro décimas", "cuatro décimas")]
    [InlineData(FactKind.Seconds, 0.5f, "half a second", "meio segundo", "meio segundo", "medio segundo", "medio segundo")]
    [InlineData(FactKind.Seconds, 1, "one second", "um segundo", "um segundo", "un segundo", "un segundo")]
    [InlineData(FactKind.Seconds, 21.4f, "twenty-one seconds", "vinte e um segundos", "vinte e um segundos", "veintiún segundos", "veintiún segundos")]
    [InlineData(FactKind.Seconds, 68, "one minute and eight seconds", "um minuto e oito segundos", "um minuto e oito segundos", "un minuto y ocho segundos", "un minuto y ocho segundos")]
    [InlineData(FactKind.SecondsPerLap, 0.3f, "three tenths a lap", "três décimos por volta", "três décimas por volta", "tres décimas por vuelta", "tres décimas por vuelta")]
    [InlineData(FactKind.LapTime, 103.2f, "one forty-three two", "um quarenta e três dois", "um quarenta e três dois", "uno cuarenta y tres dos", "uno cuarenta y tres dos")]
    [InlineData(FactKind.LapTime, 80.1f, "one twenty point one", "um vinte vírgula um", "um vinte vírgula um", "uno veinte coma uno", "uno veinte punto uno")]
    [InlineData(FactKind.LapTime, 103, "one forty-three flat", "um quarenta e três cravado", "um quarenta e três zero", "uno cuarenta y tres clavado", "uno cuarenta y tres cero")]
    [InlineData(FactKind.LapTime, 65.3f, "one oh five three", "um zero cinco três", "um zero cinco três", "uno cero cinco tres", "uno cero cinco tres")]
    [InlineData(FactKind.Laps, 16, "sixteen laps", "dezesseis voltas", "dezasseis voltas", "dieciséis vueltas", "dieciséis vueltas")]
    [InlineData(FactKind.Laps, 1, "one lap", "uma volta", "uma volta", "una vuelta", "una vuelta")]
    [InlineData(FactKind.Laps, 2, "two laps", "duas voltas", "duas voltas", "dos vueltas", "dos vueltas")]
    [InlineData(FactKind.Laps, 6.5f, "six and a half laps", "seis voltas e meia", "seis voltas e meia", "seis vueltas y media", "seis vueltas y media")]
    [InlineData(FactKind.Laps, 21, "twenty-one laps", "vinte e uma voltas", "vinte e uma voltas", "veintiuna vueltas", "veintiuna vueltas")]
    [InlineData(FactKind.LapNumber, 71, "lap seventy-one", "volta setenta e um", "volta setenta e um", "vuelta setenta y uno", "vuelta setenta y uno")]
    [InlineData(FactKind.Place, 1, "P one", "P um", "P um", "P uno", "P uno")]
    [InlineData(FactKind.Places, 2, "two places", "duas posições", "duas posições", "dos posiciones", "dos posiciones")]
    [InlineData(FactKind.LitresPerLap, 2.71f, "two point seven one litres a lap", "dois vírgula setenta e um litros por volta", "dois vírgula setenta e um litros por volta",
        "dos coma setenta y uno litros por vuelta", "dos punto setenta y uno litros por vuelta")]
    [InlineData(FactKind.Percent, 71, "seventy-one percent", "setenta e um por cento", "setenta e um por cento", "setenta y uno por ciento", "setenta y uno por ciento")]
    [InlineData(FactKind.Points, 1, "one point", "um ponto", "um ponto", "un punto", "un punto")]
    [InlineData(FactKind.Celsius, -3, "minus three degrees", "menos três graus", "menos três graus", "menos tres grados", "menos tres grados")]
    [InlineData(FactKind.Minutes, 80, "one hour twenty", "uma hora e vinte", "uma hora e vinte", "una hora y veinte", "una hora y veinte")]
    [InlineData(FactKind.Gear, 3, "third gear", "terceira marcha", "terceira velocidade", "tercera marcha", "tercera marcha")]
    public void Values_sound_like_a_race_engineer_in_every_language(FactKind kind, float value, params string[] words)
    {
        foreach (var language in Enum.GetValues<Language>()) Assert.Equal(words[(int)language], Speaker.For(language).Say(new Fact("x.value", kind, value, "", default)));
    }

    [Fact]
    public void A_stop_is_a_parada_in_Brazil_and_a_paragem_in_Portugal()
    {
        var stops = new Fact("stop.stops_left", FactKind.Count, 1, "", default);
        Assert.Equal(["one stop", "uma parada", "uma paragem", "una parada", "una parada"], Enum.GetValues<Language>().Select(language => Speaker.For(language).Say(stops)));
    }

    [Theory]
    [InlineData("fuel.left_laps", 11.6f, "eleven and a half laps")]
    [InlineData("fuel.left_laps", 0.3f, "less than half a lap")]
    [InlineData("fuel.short_laps", 11.6f, "twelve laps")]
    [InlineData("session.to_go_laps", 34.2f, "thirty-five laps")]
    [InlineData("tyres.good_for_laps", 14.9f, "fourteen and a half laps")]
    [InlineData("fuel.left_laps", 30.9f, "thirty laps")]
    public void There_is_never_more_fuel_in_the_words_than_in_the_tank(string path, float laps, string words) =>
        Assert.Equal(words, Speaker.For(Language.English).Say(new Fact(path, FactKind.Laps, laps, "", default)));

    /// <summary>"Save about zero point two litres to the flag": nobody can do that with his foot.</summary>
    [Theory]
    [InlineData(0.2f, "half a litre", "meio litro", "medio litro")]
    [InlineData(0.9f, "one litre", "um litro", "un litro")]
    [InlineData(1.2f, "one and a half litres", "um litro e meio", "un litro y medio")]
    [InlineData(2.4f, "two point four litres", "dois vírgula quatro litros", "dos coma cuatro litros")]
    public void What_he_shall_save_is_told_in_halves_while_it_is_little(float litres, string english, string portuguese, string spanish)
    {
        var save = new Fact("goal.save_total_l", FactKind.Litres, litres, "", default);
        Assert.Equal([english, portuguese, spanish], new[] { Language.English, Language.Brazil, Language.Spain }.Select(language => Speaker.For(language).Say(save)));
    }

    [Fact]
    public void A_lap_time_without_its_minute_is_shorter() => Assert.Equal("quarenta e três dois", Speaker.For(Language.Brazil).LapTime(103.2, brief: true));

    [Theory]
    [InlineData(PlaceKind.Turn, 5, "", "in turn five", "na curva cinco", "na curva cinco", "en la curva cinco", "en la curva cinco")]
    [InlineData(PlaceKind.Turn, 2, "Curva do Sol", "at Curva do Sol", "na Curva do Sol", "na Curva do Sol", "en la Curva do Sol", "en la Curva do Sol")]
    [InlineData(PlaceKind.Turn, 3, "S do Sol", "at S do Sol", "no S do Sol", "no S do Sol", "en la S do Sol", "en la S do Sol")]
    [InlineData(PlaceKind.Turn, 4, "Karussell", "at Karussell", "em Karussell", "em Karussell", "en Karussell", "en Karussell")]
    // What an English name takes the article for, stands at its end. And a corner without number and name can be the first or the last one.
    [InlineData(PlaceKind.Turn, 6, "Outer Loop", "at the Outer Loop", "em Outer Loop", "em Outer Loop", "en Outer Loop", "en Outer Loop")]
    [InlineData(PlaceKind.Turn, 6, "The 90", "at the 90", "na curva 90", "na curva 90", "en la curva 90", "en la curva 90")]
    [InlineData(PlaceKind.Turn, 6, "The Carousel", "at the Carousel", "no Carousel", "no Carousel", "en el Carousel", "en el Carousel")]
    [InlineData(PlaceKind.LastCorner, 0, "", "in the last corner", "na última curva", "na última curva", "en la última curva", "en la última curva")]
    [InlineData(PlaceKind.StraightAfterTurn, 7, "", "on the straight after turn seven", "na reta depois da curva sete", "na reta depois da curva sete",
        "en la recta después de la curva siete", "en la recta después de la curva siete")]
    [InlineData(PlaceKind.Share, 0, "", "at thirty-four percent of the lap", "a trinta e quatro por cento da volta", "a trinta e quatro por cento da volta",
        "al treinta y cuatro por ciento de la vuelta", "al treinta y cuatro por ciento de la vuelta")]
    public void Places_bring_the_right_little_words(PlaceKind kind, int turn, string name, params string[] words)
    {
        foreach (var language in Enum.GetValues<Language>()) Assert.Equal(words[(int)language], Speaker.For(language).At(new Place(kind, turn, name, 0.34f)));
    }

    [Theory]
    [InlineData("63", "car sixty-three", "carro sessenta e três", "carro sessenta e três", "coche sesenta y tres", "auto sesenta y tres")]
    [InlineData("160", "car one six oh", "carro um meia zero", "carro um seis zero", "coche uno seis cero", "auto uno seis cero")]
    [InlineData("007", "car double oh seven", "carro zero zero sete", "carro zero zero sete", "coche cero cero siete", "auto cero cero siete")]
    public void Long_car_numbers_are_read_digit_by_digit(string number, params string[] words)
    {
        foreach (var language in Enum.GetValues<Language>()) Assert.Equal(words[(int)language], Speaker.For(language).CarNumber(number));
    }

    [Theory]
    [InlineData(FactKind.Laps, 11, "about eleven laps", "umas onze voltas", "umas onze voltas", "unas once vueltas", "unas once vueltas")]
    [InlineData(FactKind.Laps, 1, "about one lap", "cerca de uma volta", "cerca de uma volta", "cerca de una vuelta", "cerca de una vuelta")]
    [InlineData(FactKind.Seconds, 41, "about forty-one seconds", "cerca de quarenta e um segundos", "cerca de quarenta e um segundos", "cerca de cuarenta y un segundos", "cerca de cuarenta y un segundos")]
    [InlineData(FactKind.Minutes, 80, "about one hour twenty", "cerca de uma hora e vinte", "cerca de uma hora e vinte", "cerca de una hora y veinte", "cerca de una hora y veinte")]
    [InlineData(FactKind.Minutes, 130, "about two hours ten", "umas duas horas e dez", "umas duas horas e dez", "unas dos horas y diez", "unas dos horas y diez")]
    public void Estimates_are_said_as_estimates(FactKind kind, float value, params string[] words)
    {
        foreach (var language in Enum.GetValues<Language>()) Assert.Equal(words[(int)language], Speaker.For(language).SayAbout(new Fact("x.value", kind, value, "", default)));
    }

    [Fact]
    public void An_age_is_told_in_laps_when_the_lap_is_known()
    {
        Assert.Equal("two laps ago", Speaker.For(Language.English).Age(200, 95));
        Assert.Equal("há duas voltas", Speaker.For(Language.Brazil).Age(200, 95));
        Assert.Equal("hace tres minutos", Speaker.For(Language.Spain).Age(180, 0));
    }

    [Fact]
    public void Our_own_words_are_only_said_when_they_have_words_for_the_driver()
    {
        Assert.Equal("dianteiro esquerdo", Speaker.For(Language.Brazil).Say(new Fact("tyres.worst", FactKind.Word, float.NaN, "lf", default)));
        Assert.Equal("slicks", Speaker.For(Language.English).Say(new Fact("pit.tyres", FactKind.Word, float.NaN, "dry", default)));
        Assert.Equal("seca", Speaker.For(Language.Spain).Say(new Fact("weather.track", FactKind.Word, float.NaN, "dry", default)));
        Assert.Null(Speaker.For(Language.English).Say(new Fact("ahead.gap_trend", FactKind.Word, float.NaN, "closing", default)));
        Assert.Null(Speaker.For(Language.English).Say(new Fact("tyres.pressure", FactKind.NotReported, float.NaN, "", default)));
    }
}
