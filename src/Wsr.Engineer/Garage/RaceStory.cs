using System.Text;
using System.Text.Json;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Facts;

namespace Wsr.Engineer.Garage;

/// <summary>
/// One session that is over, as facts: for the talk after a race, for the summary and for questions of a later day. It rests on the entry of
/// the session and on its numbers file, both without the names of people: the rivals have their car numbers.
/// </summary>
internal static class RaceStory
{
    private const int MostCorners = 3, MostSpots = 3;
    /// <summary>Seconds: less than this on a usual lap is no place to look for time.</summary>
    private const float WorthLooking = 0.08f;
    /// <summary>Metres between his brake points from which it is worth a word: less than a car length nobody can do better.</summary>
    private const float WorthAWord = 5;
    /// <summary>Passes of a corner, and free laps, before they say what is usual.</summary>
    private const int EnoughPasses = 4, EnoughLaps = 5;
    /// <summary>Share of the lap between two incidents at the same place.</summary>
    private const float SamePlace = 0.03f;

    /// <param name="numbers">The numbers file, null when there is none: short races have none.</param>
    /// <param name="isRead">It is for a page: there a place without a name can be told as well, "at 15% of the lap". On the radio that helps nobody.</param>
    public static FactSheet Of(SessionRecord race, string? numbers, Units units, bool isRead = false)
    {
        var sheet = new FactSheet(units, sendNames: false);
        Result(sheet, race);
        if (race.Bills is [var bill, ..]) Bill(sheet, race, bill);
        if (numbers is null || !AiJson.TryParse(Encoding.UTF8.GetBytes(numbers), out var all)) return sheet;
        Pace(sheet, all);
        Corners(sheet, all, isRead);
        Trouble(sheet, all, race, isRead);
        Stops(sheet, all);
        return sheet;
    }

    private static void Result(FactSheet sheet, SessionRecord race)
    {
        sheet.Block("race").Word("kind", race.Kind.ToString().ToLowerInvariant()).Outside("track", race.Track, 40)
            // rFactor 2 has no names of models: there a car is called like its team or its driver.
            .Outside("car", race.Sim == Sim.RFactor2 ? race.Class : race.Car, 40).Word("date", race.At.ToString("yyyy-MM-dd"));
        if (race.Laps > 0) sheet.Add("laps", race.Laps, FactKind.Count);
        if (race.Minutes > 0) sheet.Add("time", race.Minutes * 60, FactKind.Minutes);
        if (race.Incidents >= 0) sheet.Add("points", race.Incidents, FactKind.Points);
        if (race.Kind != SessionKind.Race) return;
        sheet.Word("end", race.End.ToString().ToLowerInvariant());
        if (race.ClassPlace > 0) sheet.Add("place", race.ClassPlace, FactKind.Place);
        if (race.CarsInClass > 0) sheet.Add("cars", race.CarsInClass, FactKind.Count);
        if (race.Stops >= 0) sheet.Add("stops", race.Stops, FactKind.Count);
        if (race.StartedFrom <= 0) return;
        sheet.Add("start_place", race.StartedFrom, FactKind.Place);
        if (race.ClassPlace <= 0) return;
        var won = race.StartedFrom - race.ClassPlace;
        if (won != 0) sheet.Add(won > 0 ? "gained" : "lost", Math.Abs(won), FactKind.Places);
        else sheet.Word("moved", "no");
    }

    /// <summary>Against the winner of the class, or the second for whoever has won: once in two numbers for a sentence, once line by line for a brain.</summary>
    private static void Bill(FactSheet sheet, SessionRecord race, RaceBill bill)
    {
        var hasWon = race is { End: SessionEnd.Finished, ClassPlace: 1 };
        if (bill.Place != (hasWon ? 2 : 1)) return;
        Blocks.InTwoNumbers(sheet.Block("bill"), bill, hasWon);
        if (bill.Number.Length > 0) Blocks.EveryLine(sheet, bill, bill.Number);
        // Where on the lap most of it went, when it sits somewhere.
        if (bill.Gap > 0 && bill.Places is [var most, ..]) sheet.Where("most_of_it_where", most);
    }

    private static void Pace(FactSheet sheet, JsonElement all)
    {
        var pace = all.At("pace");
        var (best, usual, classBest) = (Number(pace, "bestSeconds"), Number(pace, "typicalSeconds"), Number(pace, "classBestSeconds"));
        sheet.Block("pace");
        Known("best_time", best, FactKind.LapTime);
        Known("usual_time", usual, FactKind.LapTime);
        Known("ideal_time", Number(pace, "bestSectorsTogetherSeconds"), FactKind.LapTime);
        // A few free laps are always close together.
        if (all.List("stints").Sum(stint => Number(stint, "lapsThatCount") is > 0 and var laps ? laps : 0) >= EnoughLaps) Known("spread", Number(pace, "spreadSeconds"), FactKind.Seconds, 1);
        if (classBest > 0 && best - classBest >= 0.05f) sheet.Add("behind_class_best", best - classBest, FactKind.Seconds, 1);
        else if (classBest > 0 && best > 0) sheet.Word("best_of_the_class", "yes");
        Known("lost_in_traffic", Number(pace, "lostInTrafficSecondsEstimated"), FactKind.Seconds);
        if (Number(pace, "fuelPerLapLitres") is > 0 and var fuel) sheet.Block("fuel").Add("use", fuel, FactKind.LitresPerLap, 2);

        void Known(string name, float value, FactKind kind, int decimals = 0)
        {
            if (value > 0) sheet.Add(name, value, kind, decimals);
        }
    }

    /// <summary>Where he usually loses most against his own best passes.</summary>
    private static void Corners(FactSheet sheet, JsonElement all, bool isRead)
    {
        var known = all.List("corners").Where(corner => Number(corner, "passes") >= EnoughPasses).ToList();
        var worst = known.Where(corner => Number(corner, "typicalLossSeconds") >= WorthLooking).OrderByDescending(corner => Number(corner, "typicalLossSeconds")).ToList();
        // Some games and some recordings tell too little about the corners: then nobody knows.
        if (known.Count > 0 && worst.Count == 0) sheet.Block("corners").Word("none_stands_out", "yes");
        foreach (var (number, corner) in worst.Where(corner => PlaceOf(corner, isRead) is not null).Take(MostCorners).Index())
        {
            sheet.Block($"corner_{number + 1}").Where("where", PlaceOf(corner, isRead)!.Value).Add("lost", Number(corner, "typicalLossSeconds"), FactKind.Seconds, 1);
            if (Number(corner, "brakePointSpreadMetres") is >= WorthAWord and var spread) sheet.Add("brake_apart", spread, FactKind.Metres);
            if (Number(corner, "slides") is > 0 and var slides) sheet.Add("slides", slides, FactKind.Count);
        }
    }

    /// <summary>
    /// Incidents, and the places where they came again and again: proven only when that is no luck. The places are those of all evenings on
    /// this track: they belong here only when it went wrong there this time too.
    /// </summary>
    private static void Trouble(FactSheet sheet, JsonElement all, SessionRecord race, bool isRead)
    {
        var incidents = all.List("incidents").ToList();
        var real = incidents.Count(incident => !Is(incident, "onlyACloseCall"));
        sheet.Block("trouble").Add("count", real, FactKind.Count);
        if (real == 0 && race.Incidents == 0) sheet.Word("none", "yes");
        var spots = all.List("placesWithRepeatedTrouble").Where(spot => PlaceOf(spot, isRead) is not null && incidents.Exists(incident => IsThere(incident, spot))).Take(MostSpots);
        foreach (var (number, spot) in spots.Index())
        {
            sheet.Block($"spot_{number + 1}").Where("where", PlaceOf(spot, isRead)!.Value).Add("times", Number(spot, "times"), FactKind.Count).Add("evenings", Number(spot, "sessions"), FactKind.Count);
            sheet.Word("verdict", Is(spot, "proven") ? "proven" : "maybe chance");
            if (spot.Text("moreOftenWhen") is { Length: > 0 } when) sheet.Word("more_often_when", when);
        }

        // The way round the lap, also over the line.
        static bool IsThere(JsonElement one, JsonElement other) => MathF.Abs(Number(one, "fraction") - Number(other, "fraction")) is var apart && MathF.Min(apart, 1 - apart) < SamePlace;
    }

    private static void Stops(FactSheet sheet, JsonElement all)
    {
        var stops = all.List("pitVisits").Where(stop => !Is(stop, "driveThrough")).ToList();
        if (stops.Count == 0) return;
        sheet.Block("pit").Add("stops", stops.Count, FactKind.Count);
        Mean("in_the_lane", "laneSeconds");
        Mean("way_to_the_box", "fromPitEntryToStandingSeconds");
        Mean("late_go", "standingAfterTheWorkSeconds");

        void Mean(string name, string key)
        {
            var known = stops.Select(stop => Number(stop, key)).Where(float.IsFinite).ToList();
            if (known.Count > 0) sheet.Add(name, known.Average(), FactKind.Seconds);
        }
    }

    // ---- questions about it ----

    /// <summary>Some of its laps, stops or rivals, as the numbers file has them.</summary>
    public static FactSheet Part(string? numbers, string part, int from, int count, Units units)
    {
        var sheet = new FactSheet(units, sendNames: false);
        if (numbers is null || !AiJson.TryParse(Encoding.UTF8.GetBytes(numbers), out var all)) return sheet.Block("race").Word("numbers", "none were kept: it was shorter than eleven laps");
        count = Math.Clamp(count, 1, 12);
        switch (part)
        {
            case "stops":
                foreach (var stop in all.List("pitVisits").Take(12))
                {
                    sheet.Block($"stop_on_lap_{(int)Number(stop, "lap")}");
                    Copy(sheet, stop, ("laneSeconds", "lane", FactKind.Seconds), ("standingSeconds", "standing", FactKind.Seconds), ("fromPitEntryToStandingSeconds", "way_to_the_box", FactKind.Seconds),
                        ("standingAfterTheWorkSeconds", "late_go", FactKind.Seconds), ("fuelAddedLitres", "add", FactKind.Litres));
                    if (stop.Text("tyreAfter") is { Length: > 0 } tyre) sheet.Word("new_tyres", Is(stop, "newTyres") ? tyre : "no");
                    if (Is(stop, "driveThrough")) sheet.Word("was", "a drive-through");
                }
                break;
            case "rivals":
                foreach (var (number, rival) in all.List("classRivals").Take(8).Index())
                {
                    sheet.Block($"rival_{number + 1}").Outside("car", rival.Text("number"), 6);
                    Copy(sheet, rival, ("place", "place", FactKind.Place), ("bestSeconds", "best_time", FactKind.LapTime), ("typicalSeconds", "usual_time", FactKind.LapTime),
                        ("stops", "stops", FactKind.Count), ("pitLaneSeconds", "in_the_lane", FactKind.Seconds));
                }
                break;
            default:
                foreach (var lap in all.List("laps").Where(lap => Number(lap, "lap") >= from).Take(count))
                {
                    sheet.Block($"lap_{(int)Number(lap, "lap")}");
                    Copy(sheet, lap, ("seconds", "time", FactKind.LapTime), ("tyreLaps", "tyres_used", FactKind.Laps), ("fuelUsedLitres", "fuel_used", FactKind.Litres),
                        ("trafficSecondsEstimated", "lost_in_traffic", FactKind.Seconds));
                    if (lap.Text("marks") is { Length: > 0 } marks) sheet.Word("marks", marks);
                }
                break;
        }
        return sheet;
    }

    private static void Copy(FactSheet sheet, JsonElement from, params ReadOnlySpan<(string Key, string Name, FactKind Kind)> values)
    {
        foreach (var (key, name, kind) in values)
            if (Number(from, key) is var value && float.IsFinite(value)) sheet.Add(name, value, kind, 1);
    }

    private static bool Is(JsonElement from, string name) => from.At(name).ValueKind == JsonValueKind.True;

    private static float Number(JsonElement from, string name) => from.At(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetSingle(out var number) ? number : float.NaN;

    /// <summary>"turn 5", "after turn 5" or a name, as the numbers file writes places. Null when it only has a fraction and nobody reads it.</summary>
    private static Place? PlaceOf(JsonElement placed, bool isRead)
    {
        const string after = "after ", turn = "turn ";
        var words = placed.Text("place");
        if (words.Length == 0) return isRead && Number(placed, "fraction") is >= 0 and <= 1 and var share ? new Place(PlaceKind.Share, 0, "", share) : null;
        var kind = words.StartsWith(after, StringComparison.Ordinal) ? PlaceKind.StraightAfterTurn : PlaceKind.Turn;
        if (kind == PlaceKind.StraightAfterTurn) words = words[after.Length..];
        var isNumber = words.StartsWith(turn, StringComparison.Ordinal) && int.TryParse(words.AsSpan(turn.Length), out _);
        return new Place(kind, isNumber ? int.Parse(words.AsSpan(turn.Length)) : 0, isNumber ? "" : words, Number(placed, "fraction"));
    }
}
