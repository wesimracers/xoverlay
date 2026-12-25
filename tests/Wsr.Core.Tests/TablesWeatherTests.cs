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

    /// <summary>Small letters do not shrink as much as their columns.</summary>
    [Fact]
    public void Every_word_of_the_heading_can_be_read_in_every_size()
    {
        var context = Under(Sky(3) with { DeclaredWet = true });
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Track), TrackTrend.Steady);
        context.Race.Weather.Take([new RainPoint(context.Race.Frame.SessionTime + 10, context.Race.Frame.SessionTime + 2000, 0.8f, 0.3f, FromDriver: true)]);
        for (var pixels = 11; pixels < 60; pixels++)
        {
            var picture = TablesStage.Draw(new WeatherOverlay(), context, pixels: pixels);
            Assert.Equal("AIR TRACK WETS OK RAIN DUE RUBBER", picture.Lines[0]);
            Assert.All(picture.Texts, text => Assert.True(text.Font.Measure(text.Text) <= text.Box.Width + 0.01f && !picture.Texts.Exists(other => other.Covers(text)), $"{text.Text} at {pixels}"));
        }
    }

    [Theory]
    [InlineData(1.2f, 5, Trust.Measured, "5 CARS", "DRY \u22121.2")]
    [InlineData(1.2f, 1, Trust.Estimated, "1 CAR", "DRY ~ \u22121.2")]
    [InlineData(-3.4f, 0, Trust.Estimated, "0 CARS", "DRY ~ +3.4")]
    public void The_other_tyres_take_the_place_of_the_rubber_while_the_question_is_open(float gain, int cars, Trust trust, string heading, string text)
    {
        var context = Under(Sky(3));
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Rubber), "high");
        TablesStage.Put(context.Race.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Gain = gain, Cars = cars, Trust = trust });
        var picture = Draw(context);
        Assert.EndsWith(heading, picture.Lines[0], StringComparison.Ordinal);
        Assert.EndsWith(text, picture.Lines[1], StringComparison.Ordinal);
        Assert.DoesNotContain("HIGH", picture.Lines[1], StringComparison.Ordinal);
        Assert.Equal(gain > 0 ? picture.Style.Theme.Gain : picture.Style.Theme.Loss, picture.Texts.Single(known => known.Text[0] is '+' or '\u2212').Color);
        // A rival who watches the stream has to find it out himself.
        context.HidesPlans = true;
        picture.Again();
        Assert.EndsWith("HIGH", picture.Lines[1], StringComparison.Ordinal);
        // On slicks the question is the other one.
        var onSlicks = Under(Sky(3), tyre: 'D');
        TablesStage.Put(onSlicks.Race.Weather, nameof(WeatherTrend.Crossover), new Crossover { Active = true, Gain = gain, Cars = cars, Trust = trust });
        Assert.Contains(" WET ", Draw(onSlicks).Lines[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(720, 0f, "RAIN IN", "~ 12 min")]
    [InlineData(45, 0f, "RAIN IN", "~ 1 min")]
    // It should rain by now. "In a minute" would be wrong for as long as it does not.
    [InlineData(10, 0f, "RAIN DUE", "0%")]
    [InlineData(-300, 0f, "RAIN DUE", "0%")]
    // It rains already, or it is so far away that nobody plans with it.
    [InlineData(720, 0.4f, "RAIN", "40%")]
    [InlineData(5000, 0f, "RAIN", "0%")]
    public void The_forecast_says_when_the_rain_will_come(double from, float rain, string heading, string text)
    {
        var context = Under(Sky(1, rain));
        var race = context.Race;
        race.Weather.Take([new RainPoint(0, race.Frame.SessionTime + from, 0, 0, false), new RainPoint(race.Frame.SessionTime + from, 9000, 0.8f, 0.3f, false)]);
        var picture = Draw(context);
        Assert.Equal($"AIR TRACK ROAD {heading} RUBBER", picture.Lines[0]);
        Assert.Equal($"24° 32° DRY {text} --", picture.Lines[1]);
    }

    [Theory]
    [InlineData('W', "WET")]
    [InlineData('M', "DRY")]
    [InlineData(TyreMark.Unknown, "--")]
    public void A_game_that_does_not_know_rubber_shows_his_tyres_there(char tyre, string expected)
    {
        var picture = Draw(Under(Sky(5, 0.4f), Sim.RFactor2, tyre));
        Assert.Equal(["AIR TRACK ROAD RAIN TYRES", $"24° 32° WET 40% {expected}"], picture.Lines);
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
