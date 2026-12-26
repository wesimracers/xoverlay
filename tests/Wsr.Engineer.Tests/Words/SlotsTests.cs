using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Tests.Words;

public sealed class SlotsTests
{
    [Theory]
    [InlineData(Language.English, "Fuel for {fuel.left_laps}, box on {stop.on_lap}.", "Fuel for eleven and a half laps, box on lap seventy-one, I think.")]
    [InlineData(Language.Brazil, "Combustível para {fuel.left_laps}, box na {stop.on_lap}.", "Combustível para onze voltas e meia, box na volta setenta e um, eu acho.")]
    [InlineData(Language.Portugal, "{ahead.gap_s} para o {ahead.car}.", "Três vírgula oito para o carro oito.")]
    [InlineData(Language.Spain, "Vas {me.place}, a {ahead.gap_s} del {ahead.car}.", "Vas P cuatro, a tres coma ocho del coche ocho.")]
    [InlineData(Language.LatinAmerica, "{ahead.gap_s} con el {ahead.car}.", "Tres punto ocho con el auto ocho.")]
    [InlineData(Language.Spain, "Bien. ¿{ahead.gap_s} con el {ahead.car}?", "Bien. ¿Tres coma ocho con el coche ocho?")]
    [InlineData(Language.Brazil, "O {ahead.name} está na frente, a {ahead.gap_s}.", "O Moreau está na frente, a três vírgula oito.")]
    [InlineData(Language.English, "You'd rejoin between {stop.now_ahead_car} and {stop.now_behind_car}.", "You'd rejoin between car nineteen and car seventy-seven.")]
    public void Paths_become_values_with_their_unit(Language language, string written, string spoken) => Assert.Equal(spoken, Say(language, written));

    [Theory]
    [InlineData("You're P{me.place}.", "You're P four.")]
    [InlineData("Car {ahead.car} is {ahead.gap_s} seconds ahead.", "Car eight is three point eight seconds ahead.")]
    [InlineData("Fuel for {fuel.left_laps} laps.", "Fuel for eleven and a half laps.")]
    [InlineData("You're closing by {ahead.gap_change_s_per_lap} a lap.", "You're closing by two tenths a lap.")]
    [InlineData("The front left has {tyres.lf_tread_pct}% left.", "The front left has seventy-one percent left, measured twenty-two laps ago.")]
    [InlineData("Track is {weather.track_c} °C.", "Track is twenty-seven degrees.")]
    [InlineData("Last lap was a {me.last_lap_time}.", "Last lap was a one thirty-five one.")]
    [InlineData("You're in {me.place}. {ahead.gap_s} ahead.", "You're in P four. Three point eight ahead.")]
    public void A_unit_that_was_written_too_is_not_said_twice(string written, string spoken) => Assert.Equal(spoken, Say(Language.English, written));

    [Theory]
    [InlineData(Language.English, 4, 8, "You catch him in four to eight laps.")]
    [InlineData(Language.English, 4, 4.1f, "You catch him in about four laps.")]
    [InlineData(Language.Brazil, 1, 2, "Você pega ele entre uma e duas voltas.")]
    [InlineData(Language.Brazil, 3.5f, 6, "Você pega ele entre três e meia e seis voltas.")]
    [InlineData(Language.Brazil, 2, 2, "Você pega ele em umas duas voltas.")]
    public void Two_ends_of_a_range_share_their_unit(Language language, float from, float to, string spoken)
    {
        var sheet = new FactSheet(new Units(true, true), true).Block("ahead").Word("gap_trend", "closing")
            .Add("catch_from", from, FactKind.Laps, 1, Trust.Estimated).Add("catch_to", to, FactKind.Laps, 1, Trust.Estimated);
        var written = language == Language.English ? "You catch him in {ahead.catch_from_laps} to {ahead.catch_to_laps}." : "Você pega ele entre {ahead.catch_from_laps} e {ahead.catch_to_laps}.";
        Assert.Equal(spoken, new SentenceCheck(language, sheet, isOurs: true).Check(written).Text);
    }

    [Theory]
    [InlineData(Language.English, "You lose time in {corner.where}.", "You lose time in turn five.", "You lose time on the straight after turn five.", "You lose time at S do Sol.")]
    [InlineData(Language.English, "Careful after {corner.where}.", "Careful after turn five.", "Careful after the straight after turn five.", "Careful after S do Sol.")]
    [InlineData(Language.English, "Easy into the {corner.where}.", "Easy into turn five.", "Easy into the straight after turn five.", "Easy into S do Sol.")]
    [InlineData(Language.English, "Easy in turn {corner.where}.", "Easy in turn five.", "Easy on the straight after turn five.", "Easy in turn S do Sol.")]
    [InlineData(Language.Brazil, "Você perde tempo {corner.where}.", "Você perde tempo na curva cinco.", "Você perde tempo na reta depois da curva cinco.", "Você perde tempo no S do Sol.")]
    [InlineData(Language.Brazil, "Você perde tempo na {corner.where}.", "Você perde tempo na curva cinco.", "Você perde tempo na reta depois da curva cinco.", "Você perde tempo no S do Sol.")]
    [InlineData(Language.Brazil, "Cuidado depois de {corner.where}.", "Cuidado depois da curva cinco.", "Cuidado depois da reta depois da curva cinco.", "Cuidado depois do S do Sol.")]
    [InlineData(Language.Brazil, "Óleo até a {corner.where}.", "Óleo até a curva cinco.", "Óleo até a reta depois da curva cinco.", "Óleo até o S do Sol.")]
    [InlineData(Language.Portugal, "Óleo até {corner.where}.", "Óleo até à curva cinco.", "Óleo até à reta depois da curva cinco.", "Óleo até ao S do Sol.")]
    [InlineData(Language.Spain, "Pierdes tiempo en {corner.where}.", "Pierdes tiempo en la curva cinco.", "Pierdes tiempo en la recta después de la curva cinco.", "Pierdes tiempo en la S do Sol.")]
    [InlineData(Language.LatinAmerica, "Cuidado antes del {corner.where}.", "Cuidado antes de la curva cinco.", "Cuidado antes de la recta después de la curva cinco.", "Cuidado antes de la S do Sol.")]
    [InlineData(Language.LatinAmerica, "Aceite hasta {corner.where}.", "Aceite hasta la curva cinco.", "Aceite hasta la recta después de la curva cinco.", "Aceite hasta la S do Sol.")]
    public void The_small_words_before_a_place_agree_with_it(Language language, string written, string turn, string straight, string name)
    {
        Assert.Equal(turn, At(new Place(PlaceKind.Turn, 5, "", 0.3f)));
        Assert.Equal(straight, At(new Place(PlaceKind.StraightAfterTurn, 5, "", 0.3f)));
        Assert.Equal(name, At(new Place(PlaceKind.Turn, 2, "S do Sol", 0.3f)));

        string At(Place place) => new SentenceCheck(language, new FactSheet(new Units(true, true), true).Block("corner").Where("where", place), isOurs: true).Check(written).Text;
    }

    [Theory]
    [InlineData(Language.English, "Oil from {from.where} to {to.where}.", "Oil from turn five to turn seven.")]
    [InlineData(Language.English, "Oil {from.where} and {to.where}.", "Oil in turn five and in turn seven.")]
    [InlineData(Language.Brazil, "Óleo da {from.where} até a {to.where}.", "Óleo da curva cinco até a curva sete.")]
    [InlineData(Language.Brazil, "Óleo {from.where} e {to.where}.", "Óleo na curva cinco e na curva sete.")]
    [InlineData(Language.Portugal, "Óleo entre {from.where} e {to.where}.", "Óleo entre a curva cinco e a curva sete.")]
    [InlineData(Language.Spain, "Aceite de {from.where} a {to.where}.", "Aceite de la curva cinco a la curva siete.")]
    public void Two_places_are_said_alike(Language language, string written, string spoken)
    {
        var sheet = new FactSheet(new Units(true, true), true).Block("from").Where("where", new Place(PlaceKind.Turn, 5, "", 0.3f)).Block("to").Where("where", new Place(PlaceKind.Turn, 7, "", 0.4f));
        Assert.Equal(spoken, new SentenceCheck(language, sheet, isOurs: true).Check(written).Text);
    }

    [Fact]
    public void The_other_unit_stands_for_the_one_the_driver_has_chosen()
    {
        Assert.Equal("Thirty-one litres left.", new SentenceCheck(Language.English, Picture.Fixed(), isOurs: true).Check("{fuel.left_gal} left.").Text);
        Assert.Equal("Eight point three gallons left.", new SentenceCheck(Language.English, Picture.Fixed(metric: false), isOurs: true).Check("{fuel.left_l} left.").Text);
    }

    [Theory]
    [InlineData("Fuel for {fuel.laps_left}.", "fuel.left_laps")]
    [InlineData("Gap is {gap_ahead}.", "There is no such path")]
    [InlineData("Damage is {damage.body_pct}.", "does not report")]
    [InlineData("Trend is {ahead.gap_trend}.", "not for speaking")]
    [InlineData("Fuel for {fuel.left_laps", "not complete")]
    [InlineData("Fuel for fuel.left_laps}.", "not complete")]
    public void A_path_that_cannot_be_said_is_refused_with_the_reason(string written, string reason)
    {
        var result = new SentenceCheck(Language.English, Picture.Fixed(), isOurs: true).Check(written);
        Assert.False(result.Ok);
        Assert.Equal("", result.Text);
        Assert.Equal(ProblemKind.Slot, Assert.Single(result.Problems).Kind);
        Assert.Contains(reason, result.Complaint);
    }

    private static string Say(Language language, string written)
    {
        var result = new SentenceCheck(language, Picture.Fixed(), isOurs: true).Check(written);
        Assert.True(result.Ok, result.Complaint);
        return result.Text;
    }
}
