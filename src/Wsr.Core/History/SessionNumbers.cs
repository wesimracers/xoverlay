using System.Text.Json;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Review;
using Wsr.Core.Util;

namespace Wsr.Core.History;

/// <summary>Laps in a row between two stops.</summary>
/// <param name="Average">Mean of the laps that count for pace, NaN when there are none.</param>
/// <param name="FuelPerLap">Litres, median of the laps that count for fuel.</param>
internal sealed record StintNumbers(int FromLap, int ToLap, char Tyre, int PaceLaps, float Average, float Best, float FuelPerLap);

/// <summary>A car of the driver's class, by its number: names have no place here. Stops and LaneSeconds are -1 and NaN when we did not see them all.</summary>
internal sealed record RivalNumbers(string Number, string Car, int Place, int Laps, float BestLap, float TypicalLap, int Stops, float LaneSeconds);

/// <summary>Something with its place on the lap: the fraction, and what people call it when that is certain.</summary>
internal readonly record struct Placed<T>(T What, float Fraction, string? Place);

/// <summary>
/// One session in numbers, for the summary that the engineer writes later and for people who like numbers: one file per
/// session of more than ten laps in summaries / track / car. The unit is part of every name; what is unknown is left out.
/// It holds no names of people. Of the setup it says only what the shelf calls it: neither the values nor the name of a bought setup may travel this way.
/// </summary>
internal sealed record SessionNumbers
{
    public required SessionRecord Session { get; init; }
    public required RaceInfo Info { get; init; }
    /// <summary>What the shelf calls the setup, empty when it does not know it.</summary>
    public string Setup { get; init; } = "";
    public required LapRecord[] Laps { get; init; }
    public required PitStop[] Stops { get; init; }
    public required IReadOnlyList<RivalNumbers> Rivals { get; init; }
    public required float Typical { get; init; }
    public required float Possible { get; init; }
    public required float Spread { get; init; }
    public required float ClassBest { get; init; }
    public required float Ideal { get; init; }
    public required float FuelPerLap { get; init; }
    public required float LostInTraffic { get; init; }
    public required IReadOnlyList<float> LostBySection { get; init; }
    public required LapDriving? BestLapDriving { get; init; }
    public required IReadOnlyList<Placed<CornerSummary>> Corners { get; init; }
    public required IReadOnlyList<Slide> Slides { get; init; }
    public required IReadOnlyList<Placed<IncidentRecord>> Incidents { get; init; }
    public required IReadOnlyList<Placed<HotSpot>> HotSpots { get; init; }
    /// <summary>Which piece of the road counts for which turn.</summary>
    public required IReadOnlyList<TurnZone> Zones { get; init; }
    /// <summary>What he usually loses in a turn against his own best.</summary>
    public required IReadOnlyList<(int Turn, float Seconds)> LostByTurn { get; init; }

    /// <summary>Copies everything out of the race state: on the race thread, before the session is forgotten. Then the frame belongs to the next one already, where another car index can be ours.</summary>
    public static SessionNumbers Of(RaceState race, int me, SessionRecord session) => new()
    {
        Session = session, Info = race.Info, Laps = race.Laps[me].All.ToArray(), Stops = race.Pits[me].Stops.ToArray(), Rivals = RivalsOf(race, me),
        Typical = race.Pace[me].Typical, Possible = race.Pace[me].Potential, Spread = race.Pace[me].Noise, ClassBest = race.Laps.ClassBest(race.Info.Driver(me)?.ClassId ?? -1), Ideal = race.Sectors.Ideal(me),
        FuelPerLap = race.Fuel.PerLap, LostInTraffic = race.Traffic.TimeLost, LostBySection = race.Me == me ? race.Driving.LossBySection() : [], BestLapDriving = race.Driving.BestLap,
        Corners = WithPlaces(race, race.Driving.Corners, corner => race.Track.Corners.FirstOrDefault(known => known.Number == corner.Corner)?.Apex ?? float.NaN), Slides = [.. race.Driving.Slides],
        Incidents = WithPlaces(race, race.Incidents.Session, incident => incident.Fraction), HotSpots = WithPlaces(race, race.Incidents.HotSpots, spot => spot.Fraction),
        Zones = TurnZones.Of(race.Track.Corners, race.Info.Track.LengthMetres, NumberOf),
        LostByTurn = [.. race.Driving.Corners.Select(corner => (Corner: race.Track.Corners.FirstOrDefault(known => known.Number == corner.Corner), corner.TypicalLoss)).Where(one => one.Corner is not null && one.TypicalLoss > 0)
            .GroupBy(one => NumberOf(one.Corner!)).Select(turn => (turn.Key, turn.Sum(one => one.TypicalLoss)))],
    };

    /// <summary>The number that everybody knows it by, else our own: every turn has one.</summary>
    private static int NumberOf(Corner corner) => corner.Official > 0 ? corner.Official : corner.Number;

    private static List<Placed<T>> WithPlaces<T>(RaceState race, IReadOnlyList<T> all, Func<T, float> where) =>
        [.. all.Select(one => (One: one, Fraction: where(one))).Select(one => new Placed<T>(one.One, one.Fraction, WordsFor(race.Track.PlaceAt(one.Fraction))))];

    /// <summary>"turn 5", "after turn 5" or a name. Null when only the fraction is certain: our own count of the corners is not the official one.</summary>
    internal static string? WordsFor(Place place) => (place.Kind, place.Name is { Length: > 0 } name ? name : place.Turn > 0 ? $"turn {place.Turn}" : "") switch
    {
        (PlaceKind.Turn, { Length: > 0 } turn) => turn,
        (PlaceKind.StraightAfterTurn, { Length: > 0 } turn) => $"after {turn}",
        _ => null,
    };

    /// <summary>The same on the track where he is, and "right-hander at 2950 m" for a corner that has neither number nor name.</summary>
    internal static string WordsFor(RaceState race, float fraction) => WordsFor(race.Track.PlaceAt(fraction)) ?? WordsFor(race.Track.CornerAt(fraction), fraction, race.Info.Track.LengthMetres);

    /// <summary>Which way the road goes is certain, and he sees it before him. A number of our own could be wrong.</summary>
    /// <param name="length">Metres of a lap, NaN when nobody knows.</param>
    internal static string WordsFor(Corner? corner, float fraction, float length) =>
        corner?.Left switch { true => "left-hander at ", false => "right-hander at ", _ => "at " } + (length > 0 ? $"{MathF.Round(fraction * length / 10) * 10:F0} m" : $"{fraction * 100:F0} % of the lap");

    public static List<StintNumbers> StintsOf(ReadOnlySpan<LapRecord> laps)
    {
        var stints = new List<StintNumbers>();
        for (var from = 0; from < laps.Length;)
        {
            var to = from + 1;
            while (to < laps.Length && (laps[to].Marks & LapMarks.Out) == 0 && (laps[to - 1].Marks & LapMarks.In) == 0) to++;
            var (pace, fuel) = (new List<float>(), new List<float>());
            foreach (var lap in laps[from..to])
            {
                if (lap.CountsForPace) pace.Add(lap.Time);
                if (lap.CountsForFuel && lap.FuelUsed > 0) fuel.Add(lap.FuelUsed);
            }
            fuel.Sort();
            stints.Add(new StintNumbers(laps[from].Number, laps[to - 1].Number, laps[to - 1].Tyre, pace.Count, pace.Count == 0 ? float.NaN : pace.Average(), pace.Count == 0 ? float.NaN : pace.Min(), fuel.Count == 0 ? float.NaN : fuel[fuel.Count / 2]));
            from = to;
        }
        return stints;
    }

    /// <summary>The first three of the class and the three before and behind the driver.</summary>
    private static List<RivalNumbers> RivalsOf(RaceState race, int me)
    {
        var rivals = new List<RivalNumbers>();
        if (race.Standings.Mine is not { } table) return rivals;
        var rows = table.Rows;
        var mine = 0;
        while (mine < rows.Length && rows[mine].Car != me) mine++;
        for (var i = 0; i < rows.Length; i++)
        {
            var car = rows[i].Car;
            if (car == me || (i >= 3 && Math.Abs(i - mine) > 3) || race.Info.Driver(car) is not { } driver) continue;
            var laps = race.Laps[car];
            var lane = 0f;
            foreach (var stop in race.Pits[car].Stops) lane += stop.LaneSeconds;
            var known = race.Pits[car].Count;
            rivals.Add(new RivalNumbers(driver.CarNumber, Nameless.IsTeam(race.Info, driver.CarName) ? "" : driver.CarName, rows[i].ClassPosition, laps.All.Length == 0 ? 0 : laps.All[^1].Number, laps.Best, race.Pace[car].Typical, known, known < 0 ? float.NaN : lane));
        }
        return rivals;
    }

    // ---- the file, written on the worker ----

    public byte[] ToJson(IReadOnlyList<RaceBill> bills)
    {
        var bytes = new MemoryStream();
        using (var json = new Utf8JsonWriter(bytes))
        {
            json.WriteStartObject();
            json.WriteNumber("format", 1);
            json.WriteString("note", "What is missing is unknown. Lap marks say why a lap is not comparable. Fractions run from 0 at the line to 1, wetness steps from 1 = dry to 7 = extremely wet.");
            WriteSession(json);
            WriteBills(json, bills);
            WriteLaps(json);
            WriteDriving(json);
            WriteIncidents(json);
            json.WriteEndObject();
        }
        return ReadableJson.From(bytes.ToArray());
    }

    private void WriteSession(Utf8JsonWriter json)
    {
        json.WriteStartObject("session");
        json.WriteString("date", Session.At.ToString("yyyy-MM-dd HH:mm"));
        json.WriteString("game", Session.Sim.ToString());
        json.WriteString("gameVersion", Info.GameBuild);
        json.WriteString("kind", Session.Kind.ToString());
        json.WriteString("track", Session.Track);
        json.WriteString("car", Nameless.IsTeam(Info, Session.Car) ? Session.Class : Session.Car);
        json.WriteString("class", Session.Class);
        if (Setup.Length > 0) json.WriteString("setup", Setup);
        json.WriteBoolean("fixedSetup", Info.Rules.FixedSetup);
        Known(json, "minutes", Session.Minutes);
        json.WriteEndObject();

        json.WriteStartObject("result");
        json.WriteString("end", Session.End.ToString());
        Known(json, "place", Session.ClassPlace);
        json.WriteNumber("carsInClass", Session.CarsInClass);
        Known(json, "startedFrom", Session.StartedFrom);
        json.WriteNumber("laps", Session.Laps);
        if (Session.Stops >= 0) json.WriteNumber("stops", Session.Stops);
        if (Session.Incidents >= 0) json.WriteNumber("incidentPoints", Session.Incidents);
        json.WriteEndObject();

        json.WriteStartObject("conditions");
        Known(json, "airCelsius", Session.AirTemp);
        Known(json, "trackCelsiusLowest", Session.CoolestTrack);
        Known(json, "trackCelsiusHighest", Session.HottestTrack);
        Known(json, "wetnessStepLowest", Session.Driest);
        Known(json, "wetnessStepHighest", Session.Wettest);
        json.WriteBoolean("rain", Session.Rain);
        json.WriteEndObject();

        json.WriteStartObject("pace");
        Known(json, "bestSeconds", Session.BestLap);
        Known(json, "typicalSeconds", Typical);
        Known(json, "possibleOnAFreeLapSeconds", Possible);
        Known(json, "spreadSeconds", Spread);
        Known(json, "bestSectorsTogetherSeconds", Ideal);
        Known(json, "classBestSeconds", ClassBest);
        Known(json, "fuelPerLapLitres", FuelPerLap);
        if (LostInTraffic > 0) Known(json, "lostInTrafficSecondsEstimated", LostInTraffic);
        json.WriteEndObject();
    }

    private static void WriteBills(Utf8JsonWriter json, IReadOnlyList<RaceBill> bills)
    {
        if (bills.Count == 0) return;
        json.WriteString("aboutTimeToOthers", "Seconds, positive = lost to that car. The parts add up to secondsBehind. They say where the time went, not why.");
        List(json, "timeToOthers", bills, bill =>
        {
            json.WriteString("number", bill.Number);
            Known(json, "place", bill.Place);
            json.WriteNumber("lapsCompared", bill.Laps);
            Known(json, "secondsBehind", bill.Gap);
            foreach (var line in bill.Lines) Known(json, $"{char.ToLowerInvariant(line.Part.ToString()[0])}{line.Part.ToString()[1..]}{(line.IsEstimate ? "EstimatedWithin" : "")}", line.Seconds);
        });
    }

    private void WriteLaps(Utf8JsonWriter json)
    {
        List(json, "stints", StintsOf(Laps), stint =>
        {
            json.WriteNumber("fromLap", stint.FromLap);
            json.WriteNumber("toLap", stint.ToLap);
            Tyre(json, "tyre", stint.Tyre);
            json.WriteNumber("lapsThatCount", stint.PaceLaps);
            Known(json, "averageSeconds", stint.Average);
            Known(json, "bestSeconds", stint.Best);
            Known(json, "fuelPerLapLitres", stint.FuelPerLap);
        });
        List(json, "pitVisits", Stops, stop =>
        {
            json.WriteNumber("lap", stop.Lap);
            Known(json, "laneSeconds", stop.LaneSeconds);
            if (stop.Neutralised) json.WriteBoolean("underCaution", true);
            if (stop.DriveThrough)
            {
                json.WriteBoolean("driveThrough", true);
                return;
            }
            Known(json, "standingSeconds", stop.StandSeconds);
            Known(json, "fromPitEntryToStandingSeconds", stop.ApproachSeconds);
            Known(json, "standingAfterTheWorkSeconds", stop.WaitSeconds);
            json.WriteBoolean("newTyres", stop.NewTyres);
            Tyre(json, "tyreBefore", stop.TyreBefore);
            Tyre(json, "tyreAfter", stop.TyreAfter);
            Known(json, "fuelAddedLitres", stop.FuelAdded);
            Known(json, "energyAddedPercent", stop.EnergyAdded);
        });
        List(json, "classRivals", Rivals, rival =>
        {
            json.WriteString("number", rival.Number);
            if (rival.Car.Length > 0) json.WriteString("car", rival.Car);
            json.WriteNumber("place", rival.Place);
            json.WriteNumber("laps", rival.Laps);
            Known(json, "bestSeconds", rival.BestLap);
            Known(json, "typicalSeconds", rival.TypicalLap);
            if (rival.Stops >= 0) json.WriteNumber("stops", rival.Stops);
            Known(json, "pitLaneSeconds", rival.LaneSeconds);
        });
        List(json, "laps", Laps, lap =>
        {
            json.WriteNumber("lap", lap.Number);
            Known(json, "seconds", lap.Time);
            if (lap.Marks != LapMarks.None) json.WriteString("marks", lap.Marks.ToString());
            Tyre(json, "tyre", lap.Tyre);
            Known(json, "tyreLaps", lap.TyreLaps);
            Known(json, "fuelUsedLitres", lap.FuelUsed);
            Known(json, "fuelLeftLitres", lap.FuelLeft);
            Known(json, "energyUsedPercent", lap.EnergyUsed);
            Known(json, "trackCelsius", lap.TrackTemp);
            Known(json, "wetnessStep", lap.Wetness);
            if (lap.TrafficCost > 0) Known(json, "trafficSecondsEstimated", lap.TrafficCost);
        });
    }

    private void WriteDriving(Utf8JsonWriter json)
    {
        if (LostBySection.Count > 0)
        {
            json.WriteStartArray("lostToTheThreeBestOfTheClassSecondsPerTwentiethOfTheLap");
            foreach (var lost in LostBySection)
            {
                if (float.IsFinite(lost)) json.WriteNumberValue(Short(lost));
                else json.WriteNullValue();
            }
            json.WriteEndArray();
        }
        List(json, "corners", Corners, placed =>
        {
            var corner = placed.What;
            Where(json, placed.Fraction, placed.Place);
            json.WriteNumber("passes", corner.Passes);
            Known(json, "typicalSeconds", corner.TypicalTime);
            Known(json, "bestSeconds", corner.BestTime);
            Known(json, "typicalLossSeconds", corner.TypicalLoss);
            Known(json, "brakePointSpreadMetres", corner.BrakePointSpread);
            json.WriteNumber("slides", corner.Slides);
            Known(json, "balanceDegreesPositiveIsUndersteer", corner.Balance);
        });
        if (BestLapDriving is { } best)
        {
            json.WriteStartObject("bestLapDriving");
            json.WriteNumber("lap", best.Lap);
            Known(json, "fullThrottleShare", best.FullThrottle);
            Known(json, "brakingShare", best.Braking);
            Known(json, "coastingShare", best.Coasting);
            Known(json, "balanceDegreesPositiveIsUndersteer", best.Balance);
            Known(json, "slideSeconds", best.SlideSeconds);
            json.WriteEndObject();
        }
        json.WriteNumber("slides", Slides.Count);
        json.WriteNumber("spins", Slides.Count(slide => slide.Spin));
    }

    private void WriteIncidents(Utf8JsonWriter json)
    {
        List(json, "incidents", Incidents, placed =>
        {
            var incident = placed.What;
            json.WriteNumber("lap", incident.Lap);
            Where(json, placed.Fraction, placed.Place);
            if (incident.CloseCall) json.WriteBoolean("onlyACloseCall", true);
            if (incident.Points >= 0) json.WriteNumber("points", incident.Points);
            if (incident.Cause != IncidentCause.Unknown) json.WriteString("gameSays", incident.Cause.ToString());
            Known(json, "tyreLaps", incident.TyreLaps);
            Known(json, "secondsToCarAhead", incident.GapAhead);
            Known(json, "secondsToCarBehind", incident.GapBehind);
            if (incident.Chain.Count > 0) json.WriteString("before", string.Join(", ", incident.Chain));
        });
        List(json, "placesWithRepeatedTrouble", HotSpots, placed =>
        {
            var spot = placed.What;
            Where(json, placed.Fraction, placed.Place);
            json.WriteNumber("times", spot.Count);
            json.WriteNumber("sessions", spot.Sessions);
            Known(json, "chanceThatItIsLuck", spot.ByChance);
            json.WriteBoolean("proven", spot.Proven);
            if (spot.Condition != Condition.None) json.WriteString("moreOftenWhen", spot.Condition.ToString());
        });
        List(json, "momentsMarkedByTheDriver", Session.Marks, mark =>
        {
            json.WriteNumber("lap", mark.Lap);
            Where(json, mark.Place.Fraction, WordsFor(mark.Place));
            if (mark.Before.Count > 0) json.WriteString("before", string.Join(", ", mark.Before));
        });
    }

    private static void List<T>(Utf8JsonWriter json, string name, IReadOnlyList<T> entries, Action<T> write)
    {
        if (entries.Count == 0) return;
        json.WriteStartArray(name);
        foreach (var entry in entries)
        {
            json.WriteStartObject();
            write(entry);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private static double Short(float value) => Math.Round((double)value, 3);

    private static void Known(Utf8JsonWriter json, string name, float value)
    {
        if (float.IsFinite(value)) json.WriteNumber(name, Short(value));
    }

    /// <summary>Places, laps and steps count from 1.</summary>
    private static void Known(Utf8JsonWriter json, string name, int value)
    {
        if (value > 0) json.WriteNumber(name, value);
    }

    private static void Where(Utf8JsonWriter json, float fraction, string? place)
    {
        Known(json, "fraction", fraction);
        if (place is not null) json.WriteString("place", place);
    }

    private static void Tyre(Utf8JsonWriter json, string name, char tyre)
    {
        if (tyre != TyreMark.Unknown) json.WriteString(name, tyre switch { 'S' => "soft", 'M' => "medium", 'H' => "hard", 'W' => "wet", _ => "dry" });
    }
}
