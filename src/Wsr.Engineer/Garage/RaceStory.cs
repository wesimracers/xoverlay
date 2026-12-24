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

    /// <param name="numbers">The numbers file, null when there is none: short races have none.</param>
    public static FactSheet Of(SessionRecord race, string? numbers, Units units)
    {
        var sheet = new FactSheet(units, sendNames: false);
        Result(sheet, race);
        if (race.Bills is [var bill, ..]) Bill(sheet, race, bill);
        if (numbers is null || !AiJson.TryParse(Encoding.UTF8.GetBytes(numbers), out var all)) return sheet;
        Pace(sheet, all);
        Corners(sheet, all);
        Trouble(sheet, all, race);
        Stops(sheet, all);
        return sheet;
    }

    private static void Result(FactSheet sheet, SessionRecord race)
    {
        sheet.Block("race").Word("kind", race.Kind.ToString().ToLowerInvariant()).Outside("track", race.Track, 40).Outside("car", race.Car, 40).Word("date", race.At.ToString("yyyy-MM-dd"));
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

    private static readonly (BillPart Part, string Word)[] Parts =
    [
        (BillPart.Pace, "pace"), (BillPart.SlowLaps, "slow_laps"), (BillPart.LapToLap, "small_things"), (BillPart.PitLane, "pit_lane"), (BillPart.InAndOutLaps, "in_and_out_laps"), (BillPart.FirstLap, "first_lap"), (BillPart.Yellow, "yellow"),
    ];

    /// <summary>Against the winner of the class, or the second for whoever has won: the gap, what made most of it and what worked against that.</summary>
    private static void Bill(FactSheet sheet, SessionRecord race, RaceBill bill)
    {
        const float much = 0.25f, least = 1;
        sheet.Block("bill");
        if (bill.Number.Length > 0) sheet.Word("against_car", bill.Number);
        if (bill.Place > 0) sheet.Add("against_place", bill.Place, FactKind.Place);
        sheet.Word("against", bill.Place == 1 ? "winner" : bill.Place == 2 && race.ClassPlace == 1 ? "second" : "other").Word("result", bill.Gap > 0 ? "behind" : race is { End: SessionEnd.Finished, ClassPlace: 1 } ? "won" : "in_front");
        sheet.Add(bill.Gap > 0 ? "behind" : race is { End: SessionEnd.Finished, ClassPlace: 1 } ? "won_by" : "ahead", MathF.Abs(bill.Gap), FactKind.Seconds, 1);
        // When too many laps were not seen, every other line can mislead.
        var unseen = bill.Lines.FirstOrDefault(line => line.Part == BillPart.NotSeen);
        if (Math.Max(unseen.MyCount, unseen.TheirCount) > bill.Laps * much) return;
        var lines = bill.Lines.Where(line => !line.IsEstimate && line.Part != BillPart.NotSeen).ToList();
        if (lines.Count == 0) return;
        var (lost, won) = (lines.MaxBy(line => line.Seconds), lines.MinBy(line => line.Seconds));
        var (most, back) = bill.Gap > 0 ? (lost, won) : (won, lost);
        if (MathF.Abs(most.Seconds) < least) return;
        sheet.Word("most", WordOf(most.Part)).Add("most", MathF.Abs(most.Seconds), FactKind.Seconds);
        if (most.Part == BillPart.Pace && bill.Laps > 0) sheet.Add("pace", MathF.Abs(most.Seconds) / bill.Laps, FactKind.SecondsPerLap, 1);
        if (MathF.Abs(back.Seconds) >= Math.Max(least, much * MathF.Abs(most.Seconds)) && MathF.Sign(back.Seconds) != MathF.Sign(most.Seconds)) sheet.Word("back", WordOf(back.Part)).Add("back", MathF.Abs(back.Seconds), FactKind.Seconds);

        static string WordOf(BillPart part) => Array.Find(Parts, known => known.Part == part).Word ?? "small_things";
    }

    private static void Pace(FactSheet sheet, JsonElement all)
    {
        var pace = all.At("pace");
        var (best, usual, classBest) = (Number(pace, "bestSeconds"), Number(pace, "typicalSeconds"), Number(pace, "classBestSeconds"));
        sheet.Block("pace");
        Known("best_time", best, FactKind.LapTime);
        Known("usual_time", usual, FactKind.LapTime);
        Known("ideal_time", Number(pace, "bestSectorsTogetherSeconds"), FactKind.LapTime);
        Known("spread", Number(pace, "spreadSeconds"), FactKind.Seconds, 1);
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
    private static void Corners(FactSheet sheet, JsonElement all)
    {
        var worst = all.List("corners").Where(corner => Number(corner, "passes") >= 4 && Number(corner, "typicalLossSeconds") >= WorthLooking && PlaceOf(corner) is not null).OrderByDescending(corner => Number(corner, "typicalLossSeconds")).Take(MostCorners);
        foreach (var (number, corner) in worst.Index())
        {
            sheet.Block($"corner_{number + 1}").Where("where", PlaceOf(corner)!.Value).Add("lost", Number(corner, "typicalLossSeconds"), FactKind.Seconds, 1);
            if (Number(corner, "brakePointSpreadMetres") is >= WorthAWord and var spread) sheet.Add("brake_apart", spread, FactKind.Metres);
            if (Number(corner, "slides") is > 0 and var slides) sheet.Add("slides", slides, FactKind.Count);
        }
    }

    /// <summary>Incidents, and the places where they came again and again: proven only when that is no luck.</summary>
    private static void Trouble(FactSheet sheet, JsonElement all, SessionRecord race)
    {
        var real = all.List("incidents").Count(incident => incident.At("onlyACloseCall").ValueKind != JsonValueKind.True);
        sheet.Block("trouble").Add("count", real, FactKind.Count);
        if (real == 0 && race.Incidents == 0) sheet.Word("none", "yes");
        var spots = all.List("placesWithRepeatedTrouble").Where(spot => PlaceOf(spot) is not null).Take(MostSpots);
        foreach (var (number, spot) in spots.Index())
            sheet.Block($"spot_{number + 1}").Where("where", PlaceOf(spot)!.Value).Add("times", Number(spot, "times"), FactKind.Count).Word("verdict", spot.At("proven").ValueKind == JsonValueKind.True ? "proven" : "maybe chance");
    }

    private static void Stops(FactSheet sheet, JsonElement all)
    {
        var stops = all.List("pitVisits").Where(stop => stop.At("driveThrough").ValueKind != JsonValueKind.True).ToList();
        if (stops.Count == 0) return;
        sheet.Block("pit").Add("stops", stops.Count, FactKind.Count);
        Mean("costs", "laneSeconds");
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
                    Copy(sheet, stop, ("laneSeconds", "lane", FactKind.Seconds), ("standingSeconds", "standing", FactKind.Seconds), ("fromPitEntryToStandingSeconds", "way_to_the_box", FactKind.Seconds), ("standingAfterTheWorkSeconds", "late_go", FactKind.Seconds), ("fuelAddedLitres", "add", FactKind.Litres));
                    if (stop.Text("tyreAfter") is { Length: > 0 } tyre) sheet.Word("new_tyres", stop.At("newTyres").ValueKind == JsonValueKind.True ? tyre : "no");
                    if (stop.At("driveThrough").ValueKind == JsonValueKind.True) sheet.Word("was", "a drive-through");
                }
                break;
            case "rivals":
                foreach (var (number, rival) in all.List("classRivals").Take(8).Index())
                {
                    sheet.Block($"rival_{number + 1}").Word("car", rival.Text("number"));
                    Copy(sheet, rival, ("place", "place", FactKind.Place), ("bestSeconds", "best_time", FactKind.LapTime), ("typicalSeconds", "usual_time", FactKind.LapTime), ("stops", "stops", FactKind.Count), ("pitLaneSeconds", "in_the_lane", FactKind.Seconds));
                }
                break;
            default:
                foreach (var lap in all.List("laps").Where(lap => Number(lap, "lap") >= from).Take(count))
                {
                    sheet.Block($"lap_{(int)Number(lap, "lap")}");
                    Copy(sheet, lap, ("seconds", "time", FactKind.LapTime), ("tyreLaps", "tyres_used", FactKind.Laps), ("fuelUsedLitres", "fuel_used", FactKind.Litres), ("trafficSecondsEstimated", "lost_in_traffic", FactKind.Seconds));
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

    private static float Number(JsonElement from, string name) => from.At(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetSingle(out var number) ? number : float.NaN;

    /// <summary>"turn 5", "after turn 5" or a name, as the numbers file writes places. Null when it only has a fraction: that helps nobody.</summary>
    private static Place? PlaceOf(JsonElement placed)
    {
        const string after = "after ", turn = "turn ";
        var words = placed.Text("place");
        if (words.Length == 0) return null;
        var kind = words.StartsWith(after, StringComparison.Ordinal) ? PlaceKind.StraightAfterTurn : PlaceKind.Turn;
        if (kind == PlaceKind.StraightAfterTurn) words = words[after.Length..];
        var isNumber = words.StartsWith(turn, StringComparison.Ordinal) && int.TryParse(words.AsSpan(turn.Length), out _);
        return new Place(kind, isNumber ? int.Parse(words.AsSpan(turn.Length)) : 0, isNumber ? "" : words, Number(placed, "fraction"));
    }
}
