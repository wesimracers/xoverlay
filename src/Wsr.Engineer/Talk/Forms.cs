using System.Text;
using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// The only four things a brain may write down, and only on the driver's word: a reminder, the forecast he has read aloud, what he says
/// about his car or a setup test, and what he orders for his next stop, which he hears read back and has to agree to himself. It fills in a
/// form of ours, and this code decides whether that makes sense.
/// </summary>
internal static class Forms
{
    public const string RemindName = "remind_me", ForecastName = "note_forecast", SetupName = "setup_work", StopName = "order_for_the_stop";
    private const int LongestWords = 60, MostPeriods = 12, OneDay = 1440;

    /// <summary>What each kind of reminder needs as its number.</summary>
    private static readonly (string Name, OrderWhen When, float Least, float Most, string Unit)[] Kinds =
    [
        ("every_laps", OrderWhen.EveryLaps, 1, 50, "laps between two reminders"), ("on_lap", OrderWhen.OnLap, 1, 3000, "the number of the lap"),
        ("in_laps", OrderWhen.InLaps, 1, 200, "laps from now"), ("in_minutes", OrderWhen.InMinutes, 1, OneDay, "minutes from now"), ("gap_under", OrderWhen.GapUnder, 0.1f, 120, "seconds"), ("gap_over", OrderWhen.GapOver, 0.1f, 120, "seconds"),
        ("fuel_under", OrderWhen.FuelUnder, 0.5f, 100, "laps of fuel"), ("at_turn", OrderWhen.AtTurn, 1, 40, "the number of the turn"), ("rain_starts", OrderWhen.RainStarts, 0, 0, ""),
        ("rival_pits", OrderWhen.RivalPits, 0, 0, ""), ("last_lap", OrderWhen.LastLap, 0, 0, ""), ("can_drink", OrderWhen.CanDrink, 0, 0, ""),
        ("laps_left", OrderWhen.LapsLeft, 1, 200, "laps to go in the race"), ("minutes_left", OrderWhen.MinutesLeft, 1, OneDay, "minutes to go in the race"),
    ];

    /// <summary>The opposite of a reminder: he wants to hear less.</summary>
    private static readonly (string Name, HeardKind Kind)[] Endings = [("no_more", HeardKind.StopOrder), ("be_quiet", HeardKind.Quiet), ("talk_again", HeardKind.Talk)];

    private static readonly string[] Topics =
        ["fuel", "energy", "laps", "tyres", "position", "gap-ahead", "gap-behind", "gap-leader", "last-lap", "best-lap", "weather", "forecast", "pit", "rejoin", "incidents", "damage"];

    private static readonly (string Name, Side Side)[] Sides = [("ahead", Side.Ahead), ("behind", Side.Behind), ("leader", Side.Leader), ("not_said", Side.Unsaid)];

    private static readonly (string Name, float Strength)[] Rains = [("none", 0), ("light", 0.15f), ("medium", 0.4f), ("heavy", 0.8f), ("not_said", float.NaN)];

    public static ToolSpec Remind { get; } = Form(RemindName, "Only when the driver asks to be told something later or again and again, or wants to hear less. The PC watches for it and tells him.", json =>
    {
        var numbers = string.Join(", ", Kinds.Where(kind => kind.Unit.Length > 0).Select(kind => $"{kind.Name} = {kind.Unit}"));
        Choice(json, "when", $"What to wait for. The number belongs to it: {numbers}. "
            + "no_more = he does not want to hear what stands in \"tell\" any more, or with nothing there what he has just heard. be_quiet = only what he must know, until talk_again.", [.. Kinds.Select(kind => kind.Name), .. Endings.Select(ending => ending.Name)]);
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

    /// <summary>What the driver wants or answers, and which of our own words it is.</summary>
    private static readonly (string Name, Says Says)[] Wishes =
    [
        ("nothing_of_these", Says.None), ("plan_a_test", Says.Test), ("compare_his_setups", Says.Compare), ("stop_the_test", Says.Stop), ("what_comes_next", Says.Next), ("try_another_way_in_a_corner", Says.Try),
        ("yes", Says.Yes), ("no", Says.No), ("cannot_tell", Says.Unsure), ("nothing_bothers_him", Says.Nothing), ("better", Says.Better), ("the_same", Says.Same), ("worse", Says.Worse), ("keep_the_new_version", Says.Keep), ("once_more", Says.Repeat), ("back_to_the_setup_from_before", Says.Back),
        ("quick_tests", Says.Quick), ("one_change_properly", Says.Thorough), ("it_is_on_the_car", Says.Done), ("enough_laps", Says.Enough), ("leave_this_one_out", Says.Skip), ("leave_the_car_as_it_is_now", Says.Stay), ("one_moment", Says.Wait),
    ];

    private static readonly (string Name, int More)[] Ways = [("not_said", 0), ("more", 1), ("less", -1)];

    public static ToolSpec Setup { get; } = Form(SetupName, "Only when the driver wants to test his setup, agrees to try what you have told him to change, or answers what the app has asked him about a test. The app leads through it, asks him afterwards how it feels and remembers what has come of it. When he only tells how the car feels or asks what to change, answer him yourself.", json =>
    {
        Choice(json, "says", "What he wants or answers.", Wishes.Select(wish => wish.Name));
        Value(json, "minutes", "integer", "How long he has for testing, 0 = he has not said so.");
        Choice(json, "complaint", "What bothers him about the car.", GarageLookups.FeelingNames);
        Choice(json, "where", "In which part of the corner.", GarageLookups.PhaseNames);
        Value(json, "setting", "string", "The one thing that you have told him to change and that he wants to try, by its name in car_sheet or values: front_bar. Empty = the app chooses.");
        Choice(json, "way", "What shall become of that setting. More is stiffer, higher, more wing, more camber, more help, more to the front.", Ways.Select(way => way.Name));
        Value(json, "turn", "integer", "Number of the turn, 0 = he has not said so.");
        Value(json, "gear", "integer", "The gear he wants to try there, 0 = none.");
        Value(json, "brake_later_m", "integer", "Metres he wants to brake later there, below 0 = earlier, 0 = none.");
    }, "says", "minutes", "complaint", "where", "setting", "way", "turn", "gear", "brake_later_m");

    private static readonly (string Name, StopFuel Fuel, StopUnit Unit)[] Fuels =
    [
        ("not_said", StopFuel.Unsaid, StopUnit.Own), ("none", StopFuel.Nothing, StopUnit.Own), ("litres", StopFuel.Amount, StopUnit.Litres), ("gallons", StopFuel.Amount, StopUnit.Gallons), ("for_laps", StopFuel.Amount, StopUnit.Laps),
        ("number_without_unit", StopFuel.Amount, StopUnit.Own), ("to_the_end", StopFuel.ToTheEnd, StopUnit.Own), ("full_tank", StopFuel.FullTank, StopUnit.Own), ("he_has_not_said_how_much", StopFuel.Some, StopUnit.Own),
    ];

    private static readonly (string Name, int Change)[] Changes = [("exactly", 0), ("more_than_before", 1), ("less_than_before", -1)];

    private static readonly (string Name, PitService? Wheels)[] Tyres =
    [
        ("not_said", null), ("all_four", PitService.AllTyres), ("none", PitService.None), ("left_side", PitService.LeftFront | PitService.LeftRear), ("right_side", PitService.RightFront | PitService.RightRear),
        ("front", PitService.LeftFront | PitService.RightFront), ("rear", PitService.LeftRear | PitService.RightRear),
        ("front_left", PitService.LeftFront), ("front_right", PitService.RightFront), ("rear_left", PitService.LeftRear), ("rear_right", PitService.RightRear),
    ];

    private static readonly (string Name, char Mark)[] TyreKinds = [("not_said", '\0'), ("dry", 'D'), ("wet", 'W'), ("soft", 'S'), ("medium", 'M'), ("hard", 'H')];

    private static readonly (string Name, bool? Wanted)[] Extras = [("not_said", null), ("yes", true), ("no", false)];

    public static ToolSpec Stop { get; } = Form(StopName, "Only when the driver orders something for his next pit stop. The app reads it back and asks him: nothing is set before he has said yes to that. Everything that he does not name is not_said and stays as it is.", json =>
    {
        Choice(json, "fuel", "What the number is, or how much without a number.", Fuels.Select(fuel => fuel.Name));
        Value(json, "number", "number", "How much, 0 when there is none.");
        Choice(json, "how", "Whether the number is all of it, or so much more or less than ordered before.", Changes.Select(change => change.Name));
        Choice(json, "tyres", "Which ones are changed.", Tyres.Select(tyres => tyres.Name));
        Choice(json, "kind", "Of the new tyres.", TyreKinds.Select(kind => kind.Name));
        Choice(json, "windscreen", "Whether it is cleaned.", Extras.Select(extra => extra.Name));
        Choice(json, "fast_repair", "Whether he wants it.", Extras.Select(extra => extra.Name));
    }, "fuel", "number", "how", "tyres", "kind", "windscreen", "fast_repair");

    /// <summary>What he has ordered for the stop, as if he had said it in the words we know. Never a yes: that has to come from him.</summary>
    /// <returns>Null when there is nothing in it.</returns>
    public static StopWish? StopFrom(string form, out string why)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        why = "";
        var (_, fuel, unit) = Array.Find(Fuels, fuel => Same(fuel.Name, root.Text("fuel")));
        var number = (float)root.Amount("number");
        if (fuel == StopFuel.Amount && !(number is > 0 and < 1000)) return Wrong<StopWish>("\"number\" is missing.", out why);
        var isAmount = fuel == StopFuel.Amount;
        var wish = new StopWish
        {
            Fuel = fuel, Amount = isAmount ? number : float.NaN, Unit = unit, Change = isAmount ? Array.Find(Changes, change => Same(change.Name, root.Text("how"))).Change : 0,
            Tyres = Array.Find(Tyres, tyres => Same(tyres.Name, root.Text("tyres"))).Wheels, Kind = Array.Find(TyreKinds, kind => Same(kind.Name, root.Text("kind"))).Mark,
            Windscreen = Array.Find(Extras, extra => Same(extra.Name, root.Text("windscreen"))).Wanted, FastRepair = Array.Find(Extras, extra => Same(extra.Name, root.Text("fast_repair"))).Wanted, IsOrder = true,
        };
        if (wish.Tyres == PitService.None) wish = wish with { Kind = '\0' };
        // Everything off: he has called the stop off.
        if (wish is { Fuel: StopFuel.Nothing, Tyres: PitService.None, Windscreen: false, FastRepair: false }) wish = new StopWish { Nothing = true, IsOrder = true };
        return wish.Names ? wish : Wrong<StopWish>("The form is empty. Answer him yourself.", out why);
    }

    /// <summary>What he has said about the car, in the words of our own hearing.</summary>
    /// <param name="said">His words as they were understood.</param>
    /// <param name="own">What his own words for the car mean. That counts more than what a brain takes them for, and a word that nobody knows makes its complaint a guess.</param>
    /// <returns>Null when there is nothing in it.</returns>
    public static GarageWords? SetupFrom(string form, string said, Language language, IReadOnlyList<OwnWord> own, out string why)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        why = "";
        var says = Array.Find(Wishes, wish => Same(wish.Name, root.Text("says"))).Says;
        var (minutes, metres) = (root.Amount("minutes"), root.Amount("brake_later_m"));
        var words = new GarageWords
        {
            Text = said, Has = metres < 0 ? says | Says.Earlier : metres > 0 ? says | Says.Later : says, Minutes = minutes is > 0 and <= OneDay ? (float)minutes : float.NaN, Complaint = GarageLookups.FeelingOf(root.Text("complaint")), Where = GarageLookups.PhaseOf(root.Text("where")),
            Chosen = Array.Find(Ways, way => Same(way.Name, root.Text("way"))).More is not 0 and var more && root.Text("setting").Trim() is { Length: > 0 and < 40 } setting ? (setting.Replace('_', '-').Replace(' ', '-').ToLowerInvariant(), more) : null,
            Turn = Whole("turn", 99), Gear = Whole("gear", 9), Metres = metres is > 0 or < 0 ? Math.Abs((float)metres) : float.NaN, FromBrain = true,
        };
        var heard = GarageWords.Read(said, language, own);
        if (heard is { Own: { } his, HasComplaint: true }) words = words with { Complaint = heard.Complaint, Where = heard.Where, Own = his };
        else if (heard is not { HasComplaint: true })
        {
            var strange = heard is { Puzzle.Length: > 0 } ? heard.Puzzle : GarageWords.StrangeIn(said, language);
            // "The Porsche is sleepy": that this is his car only the brain knows, and what it means only he.
            words = words.HasComplaint && own.LastOrDefault(one => GarageWords.IsSame(one.Word, strange)) is { } known ? words.As(known.Means, known.Where) with { FromBrain = true, Own = known } : words with { Puzzle = strange };
        }
        if (words.Has != Says.None || !float.IsNaN(words.Minutes) || words.HasComplaint) return words;
        why = "The form is empty. Answer him yourself.";
        return null;

        int Whole(string name, int most) => root.Amount(name) is > 0 and var number && number <= most ? (int)number : 0;
    }

    /// <summary>When he wants to hear less, or more again: as if he had said it in the words we know. Null = it is a reminder.</summary>
    public static Heard? EndingFrom(string form)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        var (name, kind) = Array.Find(Endings, ending => Same(ending.Name, root.Text("when")));
        return name is null ? null : new Heard(kind, kind == HeardKind.StopOrder ? TopicIn(root) : "");
    }

    /// <summary>Null when it makes no sense; then <paramref name="why"/> tells the brain what is wrong.</summary>
    public static Order? OrderFrom(string form, out string why)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        why = "";
        var (name, when, least, most, unit) = Kinds.FirstOrDefault(kind => Same(kind.Name, root.Text("when")));
        if (name is null) return Wrong<Order>("There is no such kind of reminder.", out why);
        var number = (float)root.Amount("number");
        if (!(number >= least && number <= most) && unit.Length > 0) return Wrong<Order>($"\"number\" must be {least} to {most}: {unit}.", out why);
        var side = Sides.FirstOrDefault(side => Same(side.Name, root.Text("car"))).Side;
        var topic = TopicIn(root);
        var words = Clean(root.Text("words"));
        var laps = root.Amount("for_laps") is > 0 and var ends ? (int)Math.Min(ends, 200) : 0;
        if (when is not (OrderWhen.OnLap or OrderWhen.InLaps or OrderWhen.InMinutes or OrderWhen.AtTurn or OrderWhen.EveryLaps)) words = "";
        if (when == OrderWhen.EveryLaps && topic.Length == 0 && words.Length == 0) return Wrong<Order>("Say what he wants to hear: \"tell\" or \"words\".", out why);
        if (when is not (OrderWhen.GapUnder or OrderWhen.GapOver or OrderWhen.RivalPits)) side = SideOf(topic);
        else topic = when == OrderWhen.RivalPits || side == Side.Unsaid ? "" : $"gap-{side.ToString().ToLowerInvariant()}";
        if (when is OrderWhen.LapsLeft or OrderWhen.MinutesLeft && topic.Length == 0) topic = "laps";
        return new Order(when, unit.Length > 0 ? number : 0, when == OrderWhen.RainStarts ? "weather" : topic, side, when == OrderWhen.EveryLaps ? laps : 0, words);
    }

    /// <param name="now">Session time.</param>
    /// <returns>Null when it makes no sense. Empty = he wants the old one deleted.</returns>
    public static IReadOnlyList<RainPoint>? ForecastFrom(string form, double now, out string why)
    {
        _ = AiJson.TryParse(Encoding.UTF8.GetBytes(form), out var root);
        why = "";
        if (root.At("periods").ValueKind != JsonValueKind.Array) return Wrong<IReadOnlyList<RainPoint>>("\"periods\" is missing.", out why);
        var points = new List<RainPoint>();
        foreach (var period in root.List("periods").Take(MostPeriods))
        {
            var (from, to, chance) = (period.Amount("from_min"), period.Amount("to_min"), period.Amount("chance_pct"));
            if (from is not (>= 0 and <= OneDay) || to > OneDay || chance is not (>= 0 and <= 100)) return Wrong<IReadOnlyList<RainPoint>>("\"from_min\" must be 0 to 1440 minutes from now, \"chance_pct\" 0 to 100.", out why);
            var rain = Rains.LastOrDefault(rain => Same(rain.Name, period.Text("rain")), Rains[^1]).Strength;
            if (rain == 0) chance = 0;
            points.Add(new RainPoint(now + (from * 60), to > from ? now + (to * 60) : double.NaN, (float)(chance / 100), chance == 0 ? 0 : rain, FromDriver: true));
        }
        points.Sort((one, other) => one.From.CompareTo(other.From));
        // What has no end lasts until the next period begins, the last one for half an hour.
        for (var i = 0; i < points.Count; i++)
            if (double.IsNaN(points[i].To)) points[i] = points[i] with { To = i + 1 < points.Count ? points[i + 1].From : points[i].From + RainPoint.Assumed };
        return points;
    }

    private static string TopicIn(JsonElement form) => Topics.FirstOrDefault(topic => Same(topic, form.Text("tell"))) ?? "";

    private static T? Wrong<T>(string what, out string why) where T : class
    {
        why = what;
        return null;
    }

    /// <summary>Some brains change capitals, or write a line for a space.</summary>
    private static bool Same(string ours, string theirs) => string.Equals(ours.Replace('-', '_'), theirs.Trim().Replace('-', '_').Replace(' ', '_'), StringComparison.OrdinalIgnoreCase);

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
