using System.Text;
using System.Text.Json;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Recording;

/// <summary>What people put into the race state besides the frames of the game: a replay needs it to come to the same results.</summary>
internal sealed record RaceInputs(RaceSettings Settings, IReadOnlyList<Order> Orders, IReadOnlyList<RainPoint> Forecast, IReadOnlyList<string> Muted)
{
    public static RaceInputs Of(RaceState race) => new(race.Settings, [.. race.Orders.Open], race.Weather.Forecast, [.. race.Orders.Muted]);

    /// <summary>Compares without allocating: it runs with every frame.</summary>
    public bool Are(RaceState race) => ReferenceEquals(Settings, race.Settings) && PromisesAre(race);

    /// <summary>The same for what the driver said himself: he will not say it again after a restart.</summary>
    public bool PromisesAre(RaceState race)
    {
        var open = race.Orders.Open;
        if (!ReferenceEquals(Forecast, race.Weather.Forecast) || Orders.Count != open.Count || Muted.Count != race.Orders.Muted.Count) return false;
        for (var i = 0; i < open.Count; i++)
            if (!ReferenceEquals(Orders[i], open[i])) return false;
        return true;
    }

    /// <param name="before">What was given to the race state last.</param>
    /// <param name="withSettings">False = the driver's settings of now stay.</param>
    public void GiveTo(RaceState race, RaceInputs? before, bool withSettings)
    {
        if (withSettings) race.Settings = Settings;
        if (before is null ? Forecast.Count > 0 : !Forecast.SequenceEqual(before.Forecast)) race.Weather.Take(Forecast);
        foreach (var gone in race.Orders.Open.Except(Orders).ToList()) race.Orders.Remove(gone);
        foreach (var added in Orders.Except(race.Orders.Open).ToList()) race.Orders.GiveBack(added);
        foreach (var kind in Muted) race.Orders.Mute(kind);
    }

    // Orders and forecast are written by hand: describing these few types to the JSON writer would add 100 KB to the program.

    public byte[] ToText()
    {
        var text = new StringBuilder(Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(Settings, SettingsJson.Default.RaceSettings)).ReplaceLineEndings(" "));
        foreach (var order in Orders) text.Append($"\norder\t{order.When}\t{order.Value:R}\t{order.Topic}\t{order.Side}\t{order.ForLaps}\t{order.Words.ReplaceLineEndings(" ").Replace('\t', ' ')}");
        foreach (var rain in Forecast) text.Append($"\nrain\t{rain.From:R}\t{rain.To:R}\t{rain.Chance:R}\t{rain.Rain:R}\t{rain.FromDriver}");
        foreach (var kind in Muted) text.Append($"\nmuted\t{kind}");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    public static RaceInputs FromText(byte[] bytes)
    {
        var lines = Encoding.UTF8.GetString(bytes).Split('\n');
        var (orders, forecast, muted) = (new List<Order>(), new List<RainPoint>(), new List<string>());
        foreach (var line in lines[1..])
        {
            switch (line.Split('\t'))
            {
                case ["order", var when, var value, var topic, var side, var laps, var words] when Enum.TryParse<OrderWhen>(when, out var known):
                    orders.Add(new Order(known, float.Parse(value), topic, Enum.Parse<Side>(side), int.Parse(laps), words));
                    break;
                case ["rain", var from, var to, var chance, var rain, var driver]: forecast.Add(new RainPoint(double.Parse(from), double.Parse(to), float.Parse(chance), float.Parse(rain), bool.Parse(driver))); break;
                case ["muted", var kind]: muted.Add(kind); break;
            }
        }
        return new RaceInputs(JsonSerializer.Deserialize(lines[0], SettingsJson.Default.RaceSettings) ?? new RaceSettings(), orders, forecast, muted);
    }
}

/// <summary>What the race state noticed, one line per event.</summary>
internal static class EventText
{
    public static byte[] From(List<RaceEvent> events)
    {
        var text = new StringBuilder();
        foreach (var e in events) text.Append($"{e.Number}\t{e.Kind}\t{e.Clock:F3}\t{e.SessionTime:F3}\t{e.Car}\t{e.Other}\t{e.Value:R}\t{e.Before:R}\t{e.Lap}\t{e.Fraction:F5}\n");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    public static IEnumerable<RaceEvent> To(byte[] bytes)
    {
        foreach (var line in Encoding.UTF8.GetString(bytes).Split('\n'))
            if (line.Split('\t') is [var number, var kind, var clock, var time, var car, var other, var value, var before, var lap, var fraction])
                yield return new RaceEvent(long.Parse(number), Enum.TryParse<RaceEventKind>(kind, out var known) ? known : RaceEventKind.None, double.Parse(clock), double.Parse(time), int.Parse(car), int.Parse(other), float.Parse(value), float.Parse(before), int.Parse(lap), float.Parse(fraction));
    }
}
