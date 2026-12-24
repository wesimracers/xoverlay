using System.Text;
using System.Text.Json;
using Wsr.Core.Race;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Talk;

/// <summary>
/// The only two things a brain may write down, and only on the driver's word: a reminder and the forecast he has read aloud. It
/// fills in a form of ours, and this code decides whether that makes sense.
/// </summary>
internal static class Forms
{
    public const string RemindName = "remind_me", ForecastName = "note_forecast";
    private const int LongestWords = 60, MostPeriods = 12, OneDay = 1440;

    /// <summary>What each kind of reminder needs as its number.</summary>
    private static readonly (string Name, OrderWhen When, float Least, float Most, string Unit)[] Kinds =
    [
        ("every_laps", OrderWhen.EveryLaps, 1, 50, "laps between two reminders"), ("on_lap", OrderWhen.OnLap, 1, 3000, "the number of the lap"),
        ("in_laps", OrderWhen.InLaps, 1, 200, "laps from now"), ("in_minutes", OrderWhen.InMinutes, 1, OneDay, "minutes from now"), ("gap_under", OrderWhen.GapUnder, 0.1f, 120, "seconds"), ("gap_over", OrderWhen.GapOver, 0.1f, 120, "seconds"),
        ("fuel_under", OrderWhen.FuelUnder, 0.5f, 100, "laps of fuel"), ("at_turn", OrderWhen.AtTurn, 1, 40, "the number of the turn"), ("rain_starts", OrderWhen.RainStarts, 0, 0, ""),
        ("rival_pits", OrderWhen.RivalPits, 0, 0, ""), ("last_lap", OrderWhen.LastLap, 0, 0, ""), ("can_drink", OrderWhen.CanDrink, 0, 0, ""),
    ];

    private static readonly string[] Topics =
        ["fuel", "energy", "laps", "tyres", "position", "gap-ahead", "gap-behind", "gap-leader", "last-lap", "best-lap", "weather", "forecast", "pit", "rejoin", "incidents", "damage"];

    private static readonly (string Name, Side Side)[] Sides = [("ahead", Side.Ahead), ("behind", Side.Behind), ("leader", Side.Leader), ("not_said", Side.Unsaid)];

    private static readonly (string Name, float Strength)[] Rains = [("none", 0), ("light", 0.15f), ("medium", 0.4f), ("heavy", 0.8f), ("not_said", float.NaN)];

    public static ToolSpec Remind { get; } = Form(RemindName, "Only when the driver asks to be told something later or again and again. The PC watches for it and tells him.", json =>
    {
        var numbers = string.Join(", ", Kinds.Where(kind => kind.Unit.Length > 0).Select(kind => $"{kind.Name} = {kind.Unit}"));
        Choice(json, "when", $"What to wait for. The number belongs to it: {numbers}.", Kinds.Select(kind => kind.Name));
        Value(json, "number", "number", "0 when the kind needs none.");
        Choice(json, "car", "The car a gap or a stop is about.", Sides.Select(side => side.Name));
        Choice(json, "tell", "What he wants to hear then, or nothing when the reminder itself is enough.", [.. Topics, "nothing"]);
        Value(json, "for_laps", "integer", "It ends after so many laps. 0 = he has not said so.");
        Value(json, "words", "string", "When he wants to be reminded of something of his own: in his words and his language, at most eight words. Otherwise empty.");
    }, "when", "number", "car", "tell", "for_laps", "words");

    public static ToolSpec Forecast { get; } = Form(ForecastName, "Only when the driver reads a weather forecast to you. The strategist plans with it. "
        + "No periods = he wants the noted forecast deleted.", json =>
    {
        json.WriteStartObject("periods");
        json.WriteString("type", "array");
        json.WriteString("description", $"In the order he said them, at most {MostPeriods}.");
        json.WriteStartObject("items");
        Fields(json, () =>
        {
            Value(json, "from_min", "integer", "Minutes from now until it begins.");
            Value(json, "to_min", "integer", "Minutes from now until it ends, 0 = he has not said so.");
            Value(json, "chance_pct", "integer", "Chance of rain, 0 to 100. 100 when he says that it will rain, 0 when he says dry.");
            Choice(json, "rain", "How strong.", Rains.Select(rain => rain.Name));
        }, "from_min", "to_min", "chance_pct", "rain");
        json.WriteEndObject();
        json.WriteEndObject();
    }, "periods");

    /// <summary>Null when it makes no sense; then <paramref name="why"/> tells the brain what is wrong.</summary>
    public static Order? OrderFrom(string form, out string why)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        why = "";
        var (name, when, least, most, unit) = Kinds.FirstOrDefault(kind => Same(kind.Name, root.Text("when")));
        if (name is null) return Wrong("There is no such kind of reminder.", out why);
        var number = Number(root.At("number"));
        if (!(number >= least && number <= most) && unit.Length > 0) return Wrong($"\"number\" must be {least} to {most}: {unit}.", out why);
        var side = Sides.FirstOrDefault(side => Same(side.Name, root.Text("car"))).Side;
        var topic = Topics.FirstOrDefault(topic => Same(topic, root.Text("tell"))) ?? "";
        var words = Clean(root.Text("words"));
        var laps = Math.Clamp((int)root.Number("for_laps"), 0, 200);
        if (when is not (OrderWhen.OnLap or OrderWhen.InLaps or OrderWhen.InMinutes or OrderWhen.AtTurn or OrderWhen.EveryLaps)) words = "";
        if (when == OrderWhen.EveryLaps && topic.Length == 0 && words.Length == 0) return Wrong("Say what he wants to hear: \"tell\" or \"words\".", out why);
        if (when is not (OrderWhen.GapUnder or OrderWhen.GapOver or OrderWhen.RivalPits)) side = SideOf(topic);
        else topic = when == OrderWhen.RivalPits || side == Side.Unsaid ? "" : $"gap-{side.ToString().ToLowerInvariant()}";
        return new Order(when, unit.Length > 0 ? number : 0, when == OrderWhen.RainStarts ? "weather" : topic, side, when == OrderWhen.EveryLaps ? laps : 0, words);
    }

    /// <param name="now">Session time.</param>
    /// <returns>Null when it makes no sense. Empty = he wants the old one deleted.</returns>
    public static IReadOnlyList<RainPoint>? ForecastFrom(string form, double now, out string why)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        why = "";
        if (root.At("periods").ValueKind != JsonValueKind.Array) return Wrong("\"periods\" is missing.", out why, (IReadOnlyList<RainPoint>?)null);
        var points = new List<RainPoint>();
        foreach (var period in root.List("periods").Take(MostPeriods))
        {
            var (from, to, chance) = (period.Number("from_min"), period.Number("to_min"), period.Number("chance_pct"));
            if (from is < 0 or > OneDay || to > OneDay || chance is < 0 or > 100) return Wrong("Minutes must be 0 to 1440 from now, the chance 0 to 100.", out why, (IReadOnlyList<RainPoint>?)null);
            var rain = Rains.LastOrDefault(rain => Same(rain.Name, period.Text("rain")), Rains[^1]).Strength;
            if (rain == 0) chance = 0;
            points.Add(new RainPoint(now + (from * 60), to > from ? now + (to * 60) : double.NaN, chance / 100f, chance == 0 ? 0 : rain, FromDriver: true));
        }
        points.Sort((one, other) => one.From.CompareTo(other.From));
        // What has no end lasts until the next period begins, the last one for half an hour.
        for (var i = 0; i < points.Count; i++)
            if (double.IsNaN(points[i].To)) points[i] = points[i] with { To = i + 1 < points.Count ? points[i + 1].From : points[i].From + 1800 };
        return points;
    }

    private static T? Wrong<T>(string what, out string why, T? nothing) where T : class
    {
        why = what;
        return nothing;
    }

    private static Order? Wrong(string what, out string why) => Wrong(what, out why, (Order?)null);

    /// <summary>Some brains change capitals, or write a line for a space.</summary>
    private static bool Same(string ours, string theirs) => string.Equals(ours.Replace('-', '_'), theirs.Trim().Replace('-', '_').Replace(' ', '_'), StringComparison.OrdinalIgnoreCase);

    private static float Number(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var number) ? number : float.NaN;

    /// <summary>His words are spoken later: letters, digits and pauses, nothing that a voice takes for something else.</summary>
    private static string Clean(string words)
    {
        var text = Ai.Spoken.Only(words);
        return text.Length <= LongestWords ? text : text.LastIndexOf(' ', LongestWords) is > 0 and var space ? text[..space] : text[..LongestWords];
    }

    private static Side SideOf(string topic) => Sides.FirstOrDefault(side => topic == $"gap-{side.Name}").Side;

    // ---- how the forms are described to the brains ----

    /// <summary>Only what all services understand: every field is required, no limits, no empty values.</summary>
    private static ToolSpec Form(string name, string description, Action<Utf8JsonWriter> fields, params string[] names) => new(name, description, JsonElement.Parse(AiJson.Write(json =>
    {
        json.WriteStartObject();
        Fields(json, () => fields(json), names);
        json.WriteEndObject();
    }).Span));

    private static void Fields(Utf8JsonWriter json, Action fields, params string[] names)
    {
        json.WriteString("type", "object");
        json.WriteStartObject("properties");
        fields();
        json.WriteEndObject();
        json.WriteStartArray("required");
        foreach (var field in names) json.WriteStringValue(field);
        json.WriteEndArray();
        json.WriteBoolean("additionalProperties", false);
    }

    private static void Value(Utf8JsonWriter json, string name, string type, string description)
    {
        json.WriteStartObject(name);
        json.WriteString("type", type);
        json.WriteString("description", description);
        json.WriteEndObject();
    }

    private static void Choice(Utf8JsonWriter json, string name, string description, IEnumerable<string> values)
    {
        json.WriteStartObject(name);
        json.WriteString("type", "string");
        json.WriteString("description", description);
        json.WriteStartArray("enum");
        foreach (var value in values) json.WriteStringValue(value);
        json.WriteEndArray();
        json.WriteEndObject();
    }
}
