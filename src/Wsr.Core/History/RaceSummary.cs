using System.Text.Json;
using System.Text.Json.Nodes;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Review;
using Wsr.Core.Util;

namespace Wsr.Core.History;

/// <summary>What somebody has written about a race for the next time: short, and only what helps then.</summary>
/// <param name="Summary">At most 200 words.</param>
/// <param name="NextTime">One to three things to do or to leave.</param>
/// <param name="Setup">How the car was, and what to change. Empty = nothing is known.</param>
/// <param name="Weather">What it did to car and race. Empty = nothing worth keeping.</param>
public sealed record RaceText(string Summary, IReadOnlyList<string> NextTime, string Setup, string Weather)
{
    public const int MostWords = 200;
}

/// <summary>
/// One race in one small file, "races_summary/81234567.json": the driver's own wish. It has the number that the game gives the race, always the same names in the same order, so that a
/// program can read it and the engineer knows it before the next race here. The numbers come from us, the words from whoever writes them. It holds no names of people, and of a setup only
/// what the driver calls it.
/// </summary>
public static class RaceSummary
{
    public const string Folder = "races_summary";
    /// <summary>Laps from which on a race is worth a file.</summary>
    public const int LeastLaps = 3;
    /// <summary>Keys of the file. Under the two of setup and weather the words lie as <see cref="Notes"/>.</summary>
    public const string Summary = "summary", NextTime = "next_time", Setup = "setup", Weather = "weather", Notes = "notes", Incidents = "incidents_by_turn";

    /// <summary>iRacing gives every race a number. Without one (races against the computer, Le Mans Ultimate) it is our own, the time at which it began.</summary>
    internal static string FileOf(SessionRecord record, RaceInfo info)
    {
        var parts = record.EventKey.Split('-');
        var id = parts.Length > 1 && parts[1].Length > 0 && parts[1].All(char.IsAsciiDigit) ? parts[1] : record.Id;
        // Heats: several races with one number.
        return id != record.Id && info.Sessions.Count(session => session.Kind == SessionKind.Race) > 1 ? $"{id}-{record.SessionIndex}.json" : $"{id}.json";
    }

    /// <param name="before">The file as it is, with the words that somebody has written. Null = there is none yet.</param>
    internal static byte[] ToJson(SessionNumbers numbers, IReadOnlyList<RaceBill> bills, byte[]? before)
    {
        var (session, info) = (numbers.Session, numbers.Info);
        var words = TextIn(before);
        var bytes = new MemoryStream();
        using (var json = new Utf8JsonWriter(bytes))
        {
            json.WriteStartObject();
            json.WriteNumber("format", 1);
            json.WriteString("session_id", Path.GetFileNameWithoutExtension(FileOf(session, info)));
            json.WriteString("date", session.At.ToString("yyyy-MM-dd HH:mm"));
            json.WriteString("game", session.Sim.ToString());
            json.WriteString("track", session.Track);
            json.WriteString("car", Nameless.IsTeam(info, session.Car) ? session.Class : session.Car);
            json.WriteString("class", session.Class);
            json.WriteString(Summary, words?.Summary ?? "");
            json.WriteStartArray(NextTime);
            foreach (var line in words?.NextTime ?? []) json.WriteStringValue(line);
            json.WriteEndArray();

            json.WriteStartObject("result");
            json.WriteString("end", session.End.ToString().ToLowerInvariant());
            Known(json, "place", session.ClassPlace);
            Known(json, "started", session.StartedFrom);
            Known(json, "cars", session.CarsInClass);
            json.WriteNumber("laps", session.Laps);
            Known(json, "minutes", MathF.Round(session.Minutes));
            if (session.Incidents >= 0) json.WriteNumber("incident_points", session.Incidents);
            if (bills.FirstOrDefault(bill => bill.Place == (session.ClassPlace == 1 ? 2 : 1)) is { } bill) Known(json, session.ClassPlace == 1 ? "seconds_ahead_of_second" : "seconds_behind_winner", MathF.Abs(bill.Gap));
            json.WriteEndObject();

            json.WriteStartObject("pace");
            Known(json, "best_lap_s", session.BestLap);
            Known(json, "typical_lap_s", numbers.Typical);
            Known(json, "best_lap_of_class_s", numbers.ClassBest);
            Known(json, "best_sectors_together_s", numbers.Ideal);
            Known(json, "spread_s", numbers.Spread);
            json.WriteEndObject();

            json.WriteStartObject(Setup);
            if (numbers.Setup.Length > 0) json.WriteString("name", numbers.Setup);
            json.WriteBoolean("fixed", info.Rules.FixedSetup);
            json.WriteString(Notes, words?.Setup ?? "");
            json.WriteEndObject();

            json.WriteStartObject(Weather);
            Known(json, "air_c", session.AirTemp);
            Known(json, "track_c_from", session.CoolestTrack);
            Known(json, "track_c_to", session.HottestTrack);
            if (session.Wettest > 0) json.WriteString("road", session.Wettest >= WeatherSample.WetFrom ? session.Driest >= WeatherSample.WetFrom ? "wet" : "wet and dry" : "dry");
            json.WriteBoolean("rain", session.Rain);
            json.WriteString(Notes, words?.Weather ?? "");
            json.WriteEndObject();

            json.WriteStartObject("fuel_and_stops");
            Known(json, "fuel_per_lap_l", numbers.FuelPerLap);
            json.WriteStartArray("stops");
            foreach (var stop in numbers.Stops.Where(stop => !stop.DriveThrough))
            {
                json.WriteStartObject();
                json.WriteNumber("lap", stop.Lap);
                Known(json, "fuel_l", stop.FuelAdded);
                Known(json, "energy_percent", stop.EnergyAdded);
                json.WriteBoolean("new_tyres", stop.NewTyres);
                Known(json, "stood_s", stop.StandSeconds);
                Known(json, "in_the_lane_s", stop.LaneSeconds);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();

            WriteTurns(json, numbers);
            json.WriteEndObject();
        }
        return ReadableJson.From(bytes.ToArray());
    }

    /// <summary>What went wrong, and what time was lost, turn by turn: "T5". What happens on a straight has the name of the turn before it.</summary>
    private static void WriteTurns(Utf8JsonWriter json, SessionNumbers numbers)
    {
        var trouble = numbers.Incidents.Select(placed => placed.What).Where(incident => !incident.CloseCall).GroupBy(incident => TurnOf(numbers.Zones, incident.Fraction)).OrderBy(group => group.Key.Order).ToList();
        json.WriteStartObject(Incidents);
        foreach (var group in trouble)
        {
            json.WriteStartObject(group.Key.Name);
            json.WriteNumber("times", group.Count());
            if (group.Any(incident => incident.Points > 0)) json.WriteNumber("points", group.Sum(incident => Math.Max(0, incident.Points)));
            json.WriteStartArray("laps");
            foreach (var lap in group.Select(incident => incident.Lap).Distinct().Order()) json.WriteNumberValue(lap);
            json.WriteEndArray();
            var what = group.Select(incident => InWords(incident.Cause)).Where(word => word.Length > 0).Distinct().ToList();
            if (what.Count > 0) json.WriteString("what", string.Join(", ", what));
            json.WriteEndObject();
        }
        json.WriteEndObject();

        json.WriteStartObject("lost_by_turn_s_per_lap");
        foreach (var (turn, lost) in numbers.LostByTurn.Where(one => one.Seconds >= 0.02f).OrderByDescending(one => one.Seconds).Take(8)) json.WriteNumber($"T{turn}", Math.Round(lost, 2));
        json.WriteEndObject();
    }

    /// <summary>On a track whose turns nobody knows yet it is a share of the lap, in steps of a twentieth: what happens again at one place shall stand together.</summary>
    internal static (int Order, string Name) TurnOf(IReadOnlyList<TurnZone> zones, float place)
    {
        if (TurnZones.TurnAt(zones, place) is > 0 and var turn) return (turn * 2, $"T{turn}");
        if (TurnZones.TurnBefore(zones, place) is > 0 and var before) return ((before * 2) + 1, $"after T{before}");
        var share = (int)MathF.Round(LapPlace.Within(place) * 20) % 20 * 5;
        return float.IsNaN(place) ? (1000, "somewhere") : (share, $"at {share} % of the lap");
    }

    private static string InWords(IncidentCause cause) => cause switch
    {
        IncidentCause.LossOfControl => "lost control", IncidentCause.OffTrack => "off track", IncidentCause.WallContact => "wall", IncidentCause.CarContact => "contact", _ => "",
    };

    /// <summary>The words in a file, null when nobody has written any or nobody can read it.</summary>
    internal static RaceText? TextIn(byte[]? file)
    {
        try
        {
            if (file is null || JsonNode.Parse(file) is not JsonObject all || all[Summary]?.GetValue<string>() is not { Length: > 0 } summary) return null;
            return new RaceText(summary, [.. all[NextTime]?.AsArray().Select(line => line?.GetValue<string>() ?? "") ?? []], all[Setup]?[Notes]?.GetValue<string>() ?? "", all[Weather]?[Notes]?.GetValue<string>() ?? "");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The same file with these words in it. Null when nobody can read it.</summary>
    internal static byte[]? With(byte[] file, RaceText text)
    {
        try
        {
            if (JsonNode.Parse(file) is not JsonObject all) return null;
            all[Summary] = Short(text.Summary);
            all[NextTime] = new JsonArray([.. text.NextTime.Select(Short).Where(line => line.Length > 0).Select(line => (JsonNode)line)]);
            if (all[Setup] is JsonObject setup) setup[Notes] = Short(text.Setup);
            if (all[Weather] is JsonObject weather) weather[Notes] = Short(text.Weather);
            return ReadableJson.From(System.Text.Encoding.UTF8.GetBytes(all.ToJsonString()));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>For the page about the race: what it was, an empty line, and then a heading and its words in turn.</summary>
    internal static string Page(SessionRecord session, RaceText text)
    {
        var page = new System.Text.StringBuilder($"{session.Track}, {session.Car}\n\nWhat it came down to\n{text.Summary}\n");
        if (text.NextTime.Count > 0) page.Append("For next time\n").AppendJoin(' ', text.NextTime.Select(line => line[^1] is '.' or '!' or '?' ? line : line + ".")).Append('\n');
        if (text.Setup.Length > 0) page.Append("Setup\n").Append(text.Setup).Append('\n');
        if (text.Weather.Length > 0) page.Append("Weather\n").Append(text.Weather).Append('\n');
        return page.ToString();
    }

    /// <summary>Not more words than he wants to read, and no half sentence at the end.</summary>
    internal static string Short(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= RaceText.MostWords) return string.Join(' ', words);
        var some = words[..RaceText.MostWords];
        var end = Array.FindLastIndex(some, word => word[^1] is '.' or '!' or '?');
        return string.Join(' ', end > 0 ? some[..(end + 1)] : some);
    }

    private static void Known(Utf8JsonWriter json, string name, float value)
    {
        if (float.IsFinite(value)) json.WriteNumber(name, Math.Round((double)value, 3));
    }

    private static void Known(Utf8JsonWriter json, string name, int value)
    {
        if (value > 0) json.WriteNumber(name, value);
    }
}
