using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

public sealed class TablesWeatherTests
{
    private static OverlayContext Under(WeatherSample weather, Sim sim = Sim.IRacing, char tyre = 'W') => TablesStage.Alone(sim, show: frame => (frame.Weather, frame.Cars[0].Tyre) = (weather, tyre));

    private static WeatherSample Sky(byte wetness, float rain = 0) => WeatherSample.Unknown with { AirTemp = 24.4f, TrackTemp = 31.6f, Wetness = wetness, Rain = rain };

    private static TablePicture Draw(OverlayContext context, LookSettings? look = null) => TablesStage.Draw(new WeatherOverlay(), context, look: look);

    [Fact]
    public void A_steady_dry_day_is_grey_and_white()
    {
        var context = Under(Sky(1));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Rubber), "moderately high");
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Track), TrackTrend.Steady);
        var picture = Draw(context);
        Assert.Equal(["AIR TRACK ROAD RAIN RUBBER", "24° 32° DRY 0% MED-HI"], picture.Lines);
        var theme = picture.Style.Theme;
        Assert.All(picture.Texts, text => Assert.Contains(text.Color, new[] { theme.Key, theme.Text, theme.Label }));
        Assert.Equal(0, picture.Count(DrawKind.Shape, theme.Label));
    }

    [Theory]
    [InlineData(2, "DAMP")]
    [InlineData(3, "DAMP")]
    [InlineData(4, "WET")]
    [InlineData(7, "WET")]
    [InlineData(0, "--")]
    public void One_word_says_how_wet_it_is(byte wetness, string word) => Assert.Contains($" {word} ", Draw(Under(Sky(wetness))).Lines[1], StringComparison.Ordinal);

    [Fact]
    public void The_heading_says_where_the_track_goes()
    {
        var context = Under(Sky(3) with { DeclaredWet = true });
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Track), TrackTrend.Steady);
        var picture = Draw(context);
        Assert.Contains("WETS OK", picture.Lines[0], StringComparison.Ordinal);
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Track), TrackTrend.Drying);
        picture.Again();
        Assert.Contains("DRYING", picture.Lines[0], StringComparison.Ordinal);
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Track), TrackTrend.GettingWetter);
        picture.Again();
        Assert.Contains("WETTER", picture.Lines[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1.2f, 5, Trust.Measured, "5 CARS", "DRY \u22121.2 s")]
    [InlineData(1.2f, 1, Trust.Estimated, "1 CAR", "DRY  ~ \u22121.2 s")]
    [InlineData(-3.4f, 0, Trust.Estimated, "NOBODY YET", "DRY  ~ +3.4 s")]
    public void The_other_tyres_take_the_place_of_the_rubber_while_the_question_is_open(float gain, int cars, Trust trust, string heading, string text)
    {
        var context = Under(Sky(3));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Rubber), "high");
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Gain = gain, Cars = cars, Trust = trust });
        var picture = Draw(context);
        Assert.EndsWith(heading, picture.Lines[0], StringComparison.Ordinal);
        Assert.EndsWith(text.Replace("DRY ", "DRY  ", StringComparison.Ordinal).Replace("   ", "  ", StringComparison.Ordinal), picture.Lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain("HIGH", picture.Lines[1], StringComparison.Ordinal);
        Assert.Equal(gain > 0 ? picture.Style.Theme.Gain : picture.Style.Theme.Loss, picture.Texts.Single(known => known.Text.EndsWith(" s", StringComparison.Ordinal)).Color);
        // On slicks the question is the other one.
        context.Race.Frame.Cars[0].Tyre = 'D';
    }

    [Fact]
    public void As_long_as_nobody_can_say_a_number_the_rubber_stays()
    {
        var context = Under(Sky(3));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Rubber), "low");
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Gain = float.NaN });
        Assert.EndsWith("LOW", Draw(context).Lines[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0f, "0%")]
    [InlineData(0.002f, "1%")]
    [InlineData(0.4f, "40%")]
    [InlineData(float.NaN, "--")]
    public void A_drizzle_is_not_no_rain_and_unknown_is_not_zero(float rain, string expected)
    {
        var picture = Draw(Under(Sky(4, rain)));
        var column = picture.Style.Columns.ToArray().Single(known => known.Spec.Id == "rain");
        var text = picture.Texts.Single(known => known.Box.X == column.X && known.Box.Y > 0);
        Assert.Equal(expected, text.Text);
        Assert.Equal(rain > 0, text.Color == picture.Style.Theme.Wet);
    }

    [Theory]
    [InlineData("", "--")]
    [InlineData("simulated green", "GREEN")]
    [InlineData("slight", "SLIGHT")]
    [InlineData("extensive and more", "EXTENSI")]
    public void Rubber_is_one_short_word(string rubber, string expected)
    {
        var context = Under(Sky(1));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Rubber), rubber);
        Assert.EndsWith(expected, Draw(context).Lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void An_arrow_comes_with_a_track_that_gets_warmer()
    {
        var context = Under(Sky(1));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.TrackTempChange), 0.8f);
        var picture = Draw(context);
        Assert.Equal(0, picture.Count(DrawKind.Shape, picture.Style.Theme.Label));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.TrackTempChange), 1.4f);
        picture.Again();
        Assert.Equal(1, picture.Count(DrawKind.Shape, picture.Style.Theme.Label));
    }

    [Fact]
    public void Who_reads_Fahrenheit_gets_it() => Assert.StartsWith("76° 89° ", Draw(Under(Sky(1)), new LookSettings { Celsius = false }).Lines[1], StringComparison.Ordinal);
}
