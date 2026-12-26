using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Words;

/// <summary>Made-up facts for every call: for hearing a character before a race, for the table of all sentences and for the tests.</summary>
public static class SampleFacts
{
    /// <summary>How many different sets of values there are: one lap, two laps, half a lap and so on.</summary>
    public const int Sets = 6;

    private static readonly (string Ending, FactKind Kind, float[] Values)[] Numbers =
    [
        ("_s_per_lap", FactKind.SecondsPerLap, [0.3f, 0.1f, 1.2f, 0.5f, 0.2f, 0.04f]), ("_l_per_lap", FactKind.LitresPerLap, [2.65f, 2.05f, 3, 2.7f, 1.95f, 12.4f]),
        ("_laps", FactKind.Laps, [11.5f, 1, 2, 21, 0.5f, 4]),
        ("_time", FactKind.LapTime, [103.2f, 65, 80.1f, 131.4f, 58.3f, 119.9f]), ("lap.time", FactKind.LapTime, [87.7f, 65, 80.1f, 131.4f, 58.3f, 119.9f]), ("_lap", FactKind.LapNumber, [71, 1, 12, 21, 30, 101]), (".lap", FactKind.LapNumber, [71, 1, 12, 21, 30, 101]), ("_s", FactKind.Seconds, [3.8f, 0.4f, 1, 12, 0.5f, 68]),
        ("_l", FactKind.Litres, [31.4f, 63, 8.3f, 1, 21, 45]), ("_pct", FactKind.Percent, [71, 30, 60, 1, 100, 45]),
        ("_min", FactKind.Minutes, [600, 3192, 60, 90, 4800, 1260]), ("_m", FactKind.Metres, [10, 5, 1, 21, 15, 2.5f]),
        ("_c", FactKind.Celsius, [27, 1, -3, 40, 21, 12]), ("points", FactKind.Points, [9, 1, 2, 21, 16, 5]), ("stops_left", FactKind.Count, [1, 2, 3, 1, 2, 4]), ("stop.count", FactKind.Count, [3, 2, 1, 3, 2, 1]), ("place", FactKind.Place, [4, 1, 12, 21, 2, 3]),
        ("_kmh", FactKind.Speed, [0.84f, 0.28f, 1.4f, 2.8f, 0.56f, 5.9f]), ("_deg", FactKind.Angle, [0.052f, 0.017f, 0.035f, 0.07f, 0.087f, 0.026f]),
        (".stops", FactKind.Count, [1, 2, 3, 1, 2, 4]), (".cars", FactKind.Count, [3, 4, 5, 3, 6, 21]), (".changes", FactKind.Count, [2, 3, 4, 2, 5, 3]), (".clicks", FactKind.Count, [2, 3, 4, 2, 5, 3]), (".slides", FactKind.Count, [3, 4, 5, 3, 6, 7]), (".right", FactKind.Count, [8, 9, 7, 11, 10, 6]), (".asked", FactKind.Count, [10, 12, 11, 15, 13, 10]), (".page", FactKind.Count, [12, 3, 21, 1, 7, 30]), (".trouble", FactKind.Count, [3, 4, 5, 3, 6, 7]), (".races", FactKind.Count, [4, 6, 10, 5, 9, 10]), (".times", FactKind.Count, [3, 4, 2, 5, 3, 6]), ("race.laps", FactKind.Count, [24, 11, 32, 71, 15, 40]),
        ("race.gained", FactKind.Places, [2, 1, 3, 5, 4, 1]), ("race.lost", FactKind.Places, [2, 1, 3, 5, 4, 1]), ("since_start", FactKind.Places, [2, 1, 3, 5, 4, 1]), (".gear", FactKind.Gear, [3, 2, 4, 1, 5, 6]), ("corner.turn", FactKind.Corner, [5, 1, 12, 3, 9, 21]),
        // ("place_all", FactKind.Place, [7, 1, 30, 41, 16, 9]), ("event.gained", FactKind.Places, [1, 2, 3, 1, 2, 1]), ("event.lost", FactKind.Places, [1, 2, 3, 1, 2, 1]),  // 261226-201731 CLA
        ("_sector", FactKind.Sector, [2, 1, 3, 2, 1, 3]), ("place_all", FactKind.Place, [7, 1, 30, 41, 16, 9]), ("event.gained", FactKind.Places, [1, 2, 3, 1, 2, 1]), ("event.lost", FactKind.Places, [1, 2, 3, 1, 2, 1]),  // 261226-201731 CLA
    ];

    /// <summary>What a corner costs: nobody loses four seconds there.</summary>
    private static readonly float[] LostInCorner = [0.3f, 0.1f, 0.5f, 1.2f, 0.2f, 0.7f];
    // private static readonly string[] CornerBlocks = ["corner", "tip.", "lap.", "rhythm."];  // 261226-201731 CLA
    private static readonly string[] CornerBlocks = ["corner", "tip.", "lap.", "rhythm.", "stand.", "split."];  // 261226-201731 CLA

    private static readonly (string Ending, string[] Values)[] Texts =
    [
        (".car", ["63", "7", "007", "827", "160", "21"]), (".name", ["A. Moreau", "Jo Ruiz", "K. Weber", "Ana Lima", "T. Berg", "S. Novak"]), (".class", ["GT3", "GTP", "LMP2", "Hypercar", "GT4", "LMP3"]),
        ("fuel.to_the_end", [.. Enumerable.Repeat("too close to call", Sets)]), ("tyres.worst", ["rr", "lf", "rf", "lr", "rr", "lf"]), ("damage.flat_tyre", ["lf", "rr", "rf", "lr", "lf", "rr"]), ("weather.track", ["mostly dry", "lightly wet", "very lightly wet", "moderately wet", "very wet", "extremely wet"]),
        ("penalty.kind", ["drive_through", "stop_and_go", "time", "drive_through", "stop_and_go", "time"]),
        ("penalty.reason", ["pit_speeding", "track_limits", "jump_start", "contact", "too_much_energy", "track_limits"]),
        ("cockpit.set", ["7", "3", "54.5", "1", "2", "11"]), ("cockpit.usual", ["4", "1", "53", "2", "5", "8"]),
        ("corner.phase", ["braking", "middle", "exit", "braking", "middle", "exit"]), ("feel.phase", ["entry", "middle", "exit", "braking", "kerbs", "straight"]), ("feel.what", ["understeer", "oversteer", "snappy", "no_grip", "bouncy", "locks_front"]), ("feel.helps", ["against_understeer", "against_oversteer", "against_snappy", "against_no_grip", "against_bouncy", "against_locks_front"]), ("lead.corners", ["slow_corners", "medium_corners", "fast_corners", "slow_corners", "medium_corners", "fast_corners"]), ("word.said", ["sleepy", "boba", "nerviosa", "sleepy", "boba", "nerviosa"]),
        ("race.track", ["Demo Park", "Lime Rock Park", "Interlagos", "Spa", "Monza", "Demo Park"]), ("test.from", ["4", "8", "52.0", "Soft", "12", "0.4"]), ("test.to", ["3", "7", "50.0", "Medium", "15", "0.8"]), ("test.about", ["69", "48", "207", "51.5", "63", "1.2"]), ("test.shows", ["50.2", "76", "1.95", "49", "51.5", "60"]), ("lead.back_to", ["54", "4", "52.5", "7", "3", "56.25"]), ("pit.fuel_ratio", ["0.97", "1.02", "0.90", "1", "0.88", "1.1"]), ("pit.tyres", ["dry", "wet", "soft", "medium", "hard", "new"]), (".row", ["twenty litres, no tyres", "no fuel, new tyres", "a full tank", "thirty litres, left side tyres only", "clean windscreen", "no fast repair"]),
        ("tip.is", ["brakes_a_touch_early_1", "slow_inside_2", "late_throttle_3", "lifts_1", "slow_exit_2", "rolls_3"]), ("tip.do", ["brake_later_1", "more_speed_2", "throttle_earlier_3", "keep_down_1", "brake_later_2", "more_speed_3"]),
        ("tip.briefly", ["brake_later_1", "more_speed_2", "throttle_earlier_1", "keep_down_2", "brake_later_1", "more_speed_2"]),
    ];

    private static readonly (string Setting, string Way)[] Changes = [("front-bar", "soften"), ("rear-wing", "lower"), ("front-ride-height", "raise"), ("diff-preload", "increase"), ("brake-bias", "rearward"), ("rear-spring", "stiffen")];

    private static readonly string[] Screws = ["rear-pushrod", "front-pushrod", "rear-perch", "front-torsion-turns"];

    private static readonly string[] Dials = ["brake-bias", "traction-control", "abs", "front-bar", "rear-bar", "diff-preload", "engine-map"];

    private static readonly Place[] Places =
    [
        new(PlaceKind.Turn, 5, "", 0.3f), new(PlaceKind.Turn, 1, "", 0.1f), new(PlaceKind.StraightAfterTurn, 7, "", 0.5f),
        new(PlaceKind.Turn, 3, "Eau Rouge", 0.2f), new(PlaceKind.Share, 0, "", 0.34f), new(PlaceKind.LastCorner, 0, "", 0.9f),
    ];

    /// <summary>One sheet for every case of a call, in the order of the texts.</summary>
    public static IReadOnlyList<FactSheet> For(string call, int set, Units units) => [.. Phrases.Find(call).Cases.Select(part => For(part, set, units))];

    internal static FactSheet For(Phrases.Case part, int set, Units units)
    {
        var sheet = new FactSheet(units, sendNames: true);
        var paths = part.Wordings.SelectMany(wording => Paths(wording.Short).Concat(Paths(wording.Long))).Concat(part.Conditions.Where(condition => condition[0] != '!')).Distinct();
        var given = paths.Where(path => path.Contains('=', StringComparison.Ordinal)).ToList();
        foreach (var path in paths.Except(given).Where(path => !given.Exists(other => other.StartsWith(path + "=", StringComparison.Ordinal))).Concat(given))
        {
            var (name, text) = path.Split('=') is [var left, var right] ? (left, right) : (path, null);
            var dot = name.IndexOf('.', StringComparison.Ordinal);
            var key = name[(dot + 1)..];
            sheet.Block(name[..dot]);
            if (Numbers.FirstOrDefault(number => name.EndsWith(number.Ending, StringComparison.Ordinal)) is { Ending: { } ending } known && text is not "yes")
            {
                var values = known.Kind == FactKind.Seconds && CornerBlocks.Any(block => name.Contains(block, StringComparison.Ordinal)) ? LostInCorner : known.Values;
                var value = text is null ? values[set % Sets] : float.Parse(text);
                // var bare = ending[0] == '_' && known.Kind is not (FactKind.LapNumber or FactKind.LapTime) ? key[..^ending.Length] : key;  // 261226-201731 CLA
                var bare = ending[0] == '_' && known.Kind is not (FactKind.LapNumber or FactKind.LapTime or FactKind.Sector) ? key[..^ending.Length] : key;  // 261226-201731 CLA
                if (text is null && known.Kind == FactKind.Laps && (name.EndsWith("used_laps", StringComparison.Ordinal) || name.Split('.')[0] is "order" or "test")) value = MathF.Ceiling(value);
                sheet.Add(bare, value, known.Kind, known.Kind is FactKind.LitresPerLap or FactKind.SecondsPerLap ? 2 : 1);
            }
            else if (key.EndsWith("where", StringComparison.Ordinal) || name == "tip.corner") sheet.Where(key, Places[set % Sets]);
            else if (key is "change" or "second" or "at_stop") sheet.Change(key, Changes[(set + key.Length) % Sets].Setting, Changes[(set + key.Length) % Sets].Way);
            else if (key is "with") sheet.Change(key, Screws[set % Screws.Length], "");
            else if (key.StartsWith("dial_", StringComparison.Ordinal)) sheet.Change(key, Dials[(set + key[^1]) % Dials.Length], "");
            else if (key is "name") sheet.Name(key, Text());
            else if (key is "class" or "track" or "said" or "row" && text is null && name != "weather.track") sheet.Outside(key, Text(), 24);
            else if (text is null && (name.StartsWith("cockpit.", StringComparison.Ordinal) || name is "test.from" or "test.to" or "test.about" or "test.shows" or "lead.back_to" or "pit.fuel_ratio")) sheet.Setting(key, Text());
            else sheet.Word(key, Text());

            string Text() => text ?? Texts.First(known => name.EndsWith(known.Ending, StringComparison.Ordinal)).Values[set % Sets];
        }
        return sheet;
    }

    internal static IEnumerable<string> Paths(string text)
    {
        for (var open = text.IndexOf('{'); open >= 0; open = text.IndexOf('{', open + 1)) yield return text[(open + 1)..text.IndexOf('}', open)];
    }
}
