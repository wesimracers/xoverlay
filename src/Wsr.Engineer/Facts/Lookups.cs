using System.Text;
using System.Text.Json;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Facts;

/// <summary>What the AI can ask the race. It only reads: no look-up changes anything.</summary>
public static class Lookups
{
    private const string Car = "me, ahead, behind, leader, a place such as P3 (his class) or GT3 P1 (another class), a car number such as 63 or 007, a driver's name, or a class name for its leader";

    /// <summary>Always the same list in the same order, so the services can cache it.</summary>
    public static IReadOnlyList<ToolSpec> All { get; } =
    [
        Tool("get_car", "One car now: place, gap to the driver, whose laps are quicker, lap times, stint, stops, tyres, penalties, what he will probably do. For me also tyres, damage and penalties in detail.",
            Text("car", Car)),
        Tool("get_field", "The order in a class with gaps to the driver, stops and tyres of every car.",
            Text("class", "mine, all (the leader of every class), or a class name such as GT3"), Whole("from_place", "first place to show, 1 = the leader, 0 = around the driver"), Whole("count", "1 to 8")),
        Tool("list_laps", "Finished laps of one car, newest first, with the reason when a lap does not count, the average of the clean ones and the sector times.", Text("car", Car), Whole("count", "1 to 12")),
        Tool("list_stops", "The stops of one car so far: lap, time in the pit lane and standing, tyres. For me also fuel and where time was lost.", Text("car", Car)),
        Tool("compare_cars", "Two cars: gap now and lap by lap before, whose laps are quicker and where on the lap, whether one catches the other, and for me where the time since the start went: pace, pits, slow laps, traffic.",
            Text("car_a", Car), Text("car_b", Car), Whole("laps", "laps to look ahead, 1 to 30, normally 10")),
        Tool("get_driving", "How the driver drives: where on the lap he loses time against his own best and against his class, slides, balance, consistency.",
            Text(OneCorner, $"{Corners} the places where he loses most")),
        Tool("test_plan", "What if: asks the strategist about one plan. The place after the stop, what it costs against the best plan, and what would make it the better one. Also lists the agreed plans.",
            Whole("stop_in_laps", "0 = at the end of this lap, -1 = no more stop"), Choice("tyres", "", "keep", "dry", "wet", "best"),
            Whole("fuel", "litres, or percent for cars limited by energy; -1 = as much as is best")),
        Tool("get_weather", "Track and air, rain, wind, whether slicks or wets are quicker now, slippery or damp parts of the lap, and the forecast where there is one.",
            Whole("minutes_ahead", "0 = only now, up to 120")),
        Tool("get_settings", "In-car settings: how they are now, what the driver has changed in this session, and what he normally uses.", Choice("which", "", "all", "changed")),
        Tool("list_events", "What happened lately: stops, places won and lost, incidents, penalties, flags, weather.", Whole("minutes", "1 to 60"), Choice("about", "", "everything", "my_car", "my_class", "track")),
        Tool(CompareTarget, "The driver against his target lap, his own best one or that of somebody else: how much he loses over the lap and in which corners, and what the target does there: braking, speed, throttle, gear.",
            Text(OneCorner, $"{Corners} the corners where he loses most")),
    ];

    /// <summary>When that lap may not leave this PC the app answers itself, so whoever passes on the look-ups has to know its name.</summary>
    internal const string CompareTarget = "compare_target";
    private const string OneCorner = "corner", Corners = "Official turn number, or the name that the driver or the data uses for it. Empty =";

    /// <summary>His target lap may not leave this PC: what a brain wants to know about it the driver hears from the app itself.</summary>
    internal static bool IsForUs(RaceState race) => Blocks.IsClosed(race);

    /// <summary>The corner that was asked for in <see cref="CompareTarget"/>, unknown = none in particular.</summary>
    internal static Place CornerIn(ToolCall call, RaceState race)
    {
        if (!AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var asked) || CornerIn(asked) is not { Length: > 0 } name) return default;
        return CornerWords.Of(name, race.Track) is { } corner ? race.Track.PlaceAt(corner.Apex) : new Place(PlaceKind.Turn, OwnText.TurnIn(name) is > 0 and var turn ? turn : CornerWords.WithoutNumber, "", float.NaN);
    }

    /// <summary>Models write 5, 5.0, "5" and "turn 5" for a number, and 0 for none. Empty = no corner in particular.</summary>
    private static string CornerIn(JsonElement asked) => Number(asked, OneCorner, -1) switch { 0 => "", > 0 and var turn => $"{turn}", _ => asked.Text(OneCorner).Trim() };

    /// <summary>
    /// Call it on the race thread; everything is read before it returns. Only for a plan the strategist needs a moment more, and
    /// for that nobody has to wait there. A question that makes no sense gets a sheet that says so. It never throws.
    /// </summary>
    public static async Task<FactSheet> AnswerAsync(ToolCall call, RaceState race, PictureRules rules, CancellationToken stop)
    {
        var blocks = new Blocks(race, rules);
        try
        {
            if (!AiJson.TryParse(Encoding.UTF8.GetBytes(call.ArgumentsJson), out var asked)) asked = default;
            if (call.Name == "test_plan") await blocks.PlanAsync(Number(asked, "stop_in_laps", 0), asked.Text("tyres"), Number(asked, "fuel", -1), stop).ConfigureAwait(false);
            else Answer(call.Name, asked, blocks);
        }
        catch (Exception error)
        {
            Log.Error("look-up " + call.Name, error);
            blocks = new Blocks(race, rules);
            blocks.Problem("did_not_work", "This look-up did not work. Answer from the race picture.");
        }
        return blocks.Sheet;
    }

    private static void Answer(string name, JsonElement asked, Blocks blocks)
    {
        switch (name)
        {
            case "get_car": blocks.CarNow(asked.Text("car")); break;
            case "get_field": blocks.Field(asked.Text("class"), Number(asked, "from_place", 0), Number(asked, "count", 5)); break;
            case "list_laps": blocks.LapsOf(asked.Text("car"), Number(asked, "count", 5)); break;
            case "list_stops": blocks.StopsOf(asked.Text("car")); break;
            case "compare_cars": blocks.Compare(asked.Text("car_a"), asked.Text("car_b"), Number(asked, "laps", 10)); break;
            case "get_driving": blocks.Driving(CornerIn(asked)); break;
            case "get_weather": blocks.WeatherAhead(Number(asked, "minutes_ahead", 0)); break;
            case "get_settings": blocks.Settings(asked.Text("which") != "changed"); break;
            case "list_events": blocks.Events(Number(asked, "minutes", 10), asked.Text("about")); break;
            case CompareTarget: blocks.CompareTarget(CornerIn(asked)); break;
            default: blocks.Problem("no_such_look_up", $"There is no look-up with this name. There are {string.Join(", ", All.Select(tool => tool.Name))}."); break;
        }
    }

    /// <summary>Models write 5, 5.0 and "5".</summary>
    private static int Number(JsonElement asked, string name, int otherwise) => asked.At(name) switch
    {
        { ValueKind: JsonValueKind.Number } value when value.TryGetDouble(out var number) => (int)Math.Clamp(number, -1000, 1000),
        { ValueKind: JsonValueKind.String } value when double.TryParse(value.GetString(), out var number) => (int)Math.Clamp(number, -1000, 1000),
        _ => otherwise,
    };

    // The four services understand different parts of JSON schemas. These few words work for all: every input is required,
    // nothing is nullable, limits stand in the description and are kept by us.

    internal static ToolSpec Tool(string name, string description, params (string Name, string Kind, string Description, string[] Choices)[] inputs)
    {
        var schema = AiJson.Write(json =>
        {
            json.WriteStartObject();
            json.WriteString("type", "object");
            json.WriteStartObject("properties");
            foreach (var input in inputs)
            {
                json.WriteStartObject(input.Name);
                json.WriteString("type", input.Kind);
                if (input.Description.Length > 0) json.WriteString("description", input.Description);
                if (input.Choices.Length > 0)
                {
                    json.WriteStartArray("enum");
                    foreach (var choice in input.Choices) json.WriteStringValue(choice);
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            json.WriteEndObject();
            json.WriteStartArray("required");
            foreach (var input in inputs) json.WriteStringValue(input.Name);
            json.WriteEndArray();
            json.WriteBoolean("additionalProperties", false);
            json.WriteEndObject();
        });
        return new ToolSpec(name, description, JsonElement.Parse(schema.Span));
    }

    internal static (string, string, string, string[]) Text(string name, string description) => (name, "string", description, []);

    private static (string, string, string, string[]) Whole(string name, string description) => (name, "integer", description, []);

    internal static (string, string, string, string[]) Choice(string name, string description, params string[] choices) => (name, "string", description, choices);
}
