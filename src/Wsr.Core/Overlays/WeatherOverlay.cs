using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// One line: temperatures, how wet the track is, rain or when it will come. While the track dries or gets wet, the place of
/// the rubber says what the other kind of tyre would bring: then the rubber means nothing any more.
/// </summary>
public sealed class WeatherOverlay : Overlay
{
    /// <summary>Degrees in ten minutes from which on the track is said to change.</summary>
    private const float Changing = 1;
    /// <summary>Seconds. Rain that is further away changes no decision yet, and rain that is so close may begin at any moment.</summary>
    private const float Soon = 3600, Now = 30;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "weather", Title = "Weather", Purpose = "What does the track do, and is it time for other tyres?", Rate = 1, OnByDefault = true, InGarageByDefault = true,
        Columns =
        [
            new("air", "AIR", "Air temperature", 3.8f, Align: TextAlign.Left),
            new("track", "TRACK", "Track temperature (an arrow: it changes)", 5, Align: TextAlign.Left),
            new("wet", "ROAD", "Dry, damp or wet (and where it goes)", 5.6f, Align: TextAlign.Center),
            new("condition", "STATE", "The game's own word for it", 11, OnByDefault: false, Align: TextAlign.Left),
            new("rain", "RAIN", "How hard it rains (or in how many minutes)", 5.8f, Align: TextAlign.Left),
            new("rubber", "RUBBER", "Rubber (while it dries or gets wet: the faster tyres)", 9.4f, Align: TextAlign.Left),
        ],
        Options = [new SwitchOption("headers", "Column headers", "", true)],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (style.TableWidth, style.RowHeight + (style.Switch("headers") ? style.HeaderHeight : 0));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, theme) = (context.Race, style.Theme);
        var weather = race.Frame.Weather;
        var y = style.Switch("headers") ? style.HeaderHeight : 0;
        Span<char> heading = stackalloc char[24];
        foreach (var column in style.Columns)
        {
            var cell = new Box(column.X, y, column.Width, style.RowHeight);
            scoped ReadOnlySpan<char> title = column.Header;
            var color = theme.Label;
            switch (column.Spec.Id)
            {
                case "air": Degrees(list, style, cell, weather.AirTemp, float.NaN); break;
                case "track": Degrees(list, style, cell, weather.TrackTemp, race.Weather.TrackTempChange); break;
                case "wet":
                    Road(list, style, cell, weather.Wetness);
                    if (race.Weather.Track is not (TrackTrend.Drying or TrackTrend.GettingWetter) && !weather.DeclaredWet) break;
                    title = race.Weather.Track switch { TrackTrend.Drying => "DRYING", TrackTrend.GettingWetter => "WETTER", _ => "WETS OK" };
                    color = theme.Text;
                    break;
                case "condition": list.Text(cell, InWords(weather.Wetness), style.Value, weather.Wetness > 0 ? theme.Text : theme.Off); break;
                case "rain" when !(weather.Rain > 0) && race.Weather is { RainIn: < Soon and var seconds, ForecastTrust: Trust.Estimated }:
                    // The forecast says now and the sky says no: both stand there.
                    if (seconds < Now) Rain(list, style, cell, weather.Rain);
                    else RainIn(list, style, cell, seconds);
                    title = seconds < Now ? "RAIN DUE" : "RAIN IN";
                    color = theme.Text;
                    break;
                case "rain": Rain(list, style, cell, weather.Rain); break;
                case "rubber" when !context.HidesPlans && race.Weather.Crossover is { Active: true, Gain: not float.NaN } && race.Me >= 0 && race.Tyres.Kind(race.Me) is not TyreKind.Unknown and var mine:
                    title = OtherTyres(list, style, cell, race.Weather.Crossover, mine, heading);
                    color = theme.Text;
                    break;
                case "rubber" when race.Info.Sim == Sim.RFactor2:
                    // It says nothing about rubber: there the place is always for the tyres.
                    var kind = race.Me < 0 ? TyreKind.Unknown : race.Tyres.Kind(race.Me);
                    list.Text(cell, kind switch { TyreKind.Wet => "WET", TyreKind.Dry => "DRY", _ => Format.Missing }, style.Value, kind switch { TyreKind.Wet => theme.Wet, TyreKind.Dry => theme.Text, _ => theme.Off });
                    title = "TYRES";
                    break;
                case "rubber": list.Text(cell, Short(race.Weather.Rubber, heading), style.Value, race.Weather.Rubber.Length > 0 ? theme.Text : theme.Off); break;
            }
            if (y > 0) TableParts.Header(list, style, column, 0, title, color);
        }
    }

    private static void Degrees(DisplayList list, OverlayStyle style, Box cell, float celsius, float change)
    {
        Span<char> buffer = stackalloc char[14], number = stackalloc char[12];
        if (float.IsNaN(celsius))
        {
            list.Text(cell, Format.Missing, style.Value, style.Theme.Off);
            return;
        }
        var text = TableParts.Join(buffer, Format.Number(number, style.Units.Temperature(celsius)), "°");
        list.Text(cell, text, style.ValueBold, style.Theme.Key);
        if (!(MathF.Abs(change) > Changing)) return;
        var size = style.Label.CapHeight + 2;
        list.Shape(new Box(cell.X + (int)style.ValueBold.Measure(text) + (style.Unit / 2), cell.Y + ((cell.Height - size) / 2), size, size), change > 0 ? Shapes.TriangleUp : Shapes.TriangleDown, style.Theme.Label);
    }

    /// <summary>One word on a plate that gets bluer with the water.</summary>
    private static void Road(DisplayList list, OverlayStyle style, Box cell, byte wetness)
    {
        var theme = style.Theme;
        if (wetness == 0) list.Text(cell, Format.Missing, style.Value, theme.Off, TextAlign.Center);
        else if (wetness == 1) TableParts.Tag(list, style, cell, "DRY", theme.Line, theme.Key);
        else TableParts.Tag(list, style, cell, wetness <= 3 ? "DAMP" : "WET", wetness <= 3 ? theme.Wet.Mix(theme.Panel, 0.55f) : theme.Wet, wetness <= 3 ? theme.Key : theme.Panel);
    }

    private static string InWords(byte wetness) => wetness switch { 1 => "Dry", 2 => "Mostly dry", 3 => "Very lightly wet", 4 => "Lightly wet", 5 => "Moderately wet", 6 => "Very wet", 7 => "Extremely wet", _ => Format.Missing };

    private static void Rain(DisplayList list, OverlayStyle style, Box cell, float rain)
    {
        Span<char> buffer = stackalloc char[14], number = stackalloc char[12];
        if (float.IsNaN(rain))
        {
            list.Text(cell, Format.Missing, style.Value, style.Theme.Off);
            return;
        }
        // A drizzle of less than half a percent is not "no rain".
        var percent = rain > 0 ? Math.Max(1, (int)MathF.Round(rain * 100)) : 0;
        list.Text(cell, TableParts.Join(buffer, Format.Whole(number, percent), "%"), percent > 0 ? style.ValueBold : style.Value, percent > 0 ? style.Theme.Wet : style.Theme.Label);
    }

    /// <summary>"~12 min", as long as the sky has not proved the forecast wrong.</summary>
    private static void RainIn(DisplayList list, OverlayStyle style, Box cell, float seconds)
    {
        Span<char> number = stackalloc char[8];
        var minutes = TableParts.Value(list, style, cell, Format.Whole(number, (int)MathF.Round(seconds / 60, MidpointRounding.AwayFromZero)), Trust.Estimated, style.Theme.Wet, style.ValueBold, TextAlign.Left);
        list.Text(Box.FromEdges(minutes.Right + (style.Unit / 2), cell.Y, cell.Right, cell.Bottom), "min", style.Label, style.Theme.Label);
    }

    /// <summary>"DRY −1.2 s": what a lap on the other tyres would be shorter. The heading says on how many cars that rests.</summary>
    private static ReadOnlySpan<char> OtherTyres(DisplayList list, OverlayStyle style, Box cell, Crossover crossover, TyreKind mine, Span<char> heading)
    {
        Span<char> text = stackalloc char[24], number = stackalloc char[12];
        var theme = style.Theme;
        var word = mine == TyreKind.Wet ? "DRY " : "WET ";
        list.Text(cell, word, style.ValueBold, theme.Key);
        var width = (int)MathF.Ceiling(style.ValueBold.Measure(word));
        TableParts.Value(list, style, cell with { X = cell.X + width, Width = cell.Width - width }, TableParts.Join(text, Format.Signed(number, -crossover.Gain), " s"), crossover.Trust, theme.ForDelta(-crossover.Gain, 0.05f),
            style.ValueBold, TextAlign.Left);
        return crossover.Cars <= 0 ? "NOBODY YET" : TableParts.Join(heading, Format.Whole(number, crossover.Cars), crossover.Cars == 1 ? " CAR" : " CARS");
    }

    /// <summary>iRacing's and our words for the rubber, short enough for a glance. A word we do not know is shown as far as it fits.</summary>
    private static ReadOnlySpan<char> Short(string rubber, Span<char> buffer)
    {
        const int most = 7;
        var known = rubber switch
        {
            "simulated green" => "GREEN", "moderately low" => "LO-MED", "moderate" => "MEDIUM", "moderately high" => "MED-HI", "heavily rutted" => "RUTTED", "saturated" or "maximum" => "FULL", "" => Format.Missing, _ => "",
        };
        return known.Length > 0 ? known : buffer[..rubber.AsSpan(0, Math.Min(most, rubber.Length)).ToUpperInvariant(buffer)];
    }
}
