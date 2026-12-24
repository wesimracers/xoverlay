using System.Text.Json;
using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.History;

/// <summary>Laps in a row on one set of tyres between two stops.</summary>
/// <param name="Average">Mean of the laps that count for pace, NaN when there are none.</param>
/// <param name="FuelPerLap">Litres, median of the laps that count for fuel.</param>
public sealed record StintNumbers(int FromLap, int ToLap, char Tyre, int PaceLaps, float Average, float Best, float FuelPerLap);

/// <summary>A car of the driver's class, by its number: names have no place here.</summary>
public sealed record RivalNumbers(string Number, string Car, int Place, int Laps, float BestLap, float TypicalLap, int Stops, float PitLaneSeconds);

/// <summary>
/// One session in numbers, for the summary that the engineer writes afterwards and for people who like numbers. One file per
/// session of more than ten laps in summaries / track / car. Seconds, litres, Celsius, m/s; unknown = null.
/// It holds no names of people. Of the setup it says only the name: the values of a bought setup must not travel this way.
/// </summary>
public sealed record SessionNumbers
{
    public int Format { get; init; } = 1;
    public string GameBuild { get; init; } = "";
    /// <summary>What the list of races shows, without the people.</summary>
    public SessionRecord Session { get; init; } = new();
    public string Setup { get; init; } = "";
    public bool FixedSetup { get; init; }
    public IReadOnlyList<LapRecord> Laps { get; init; } = [];
    public IReadOnlyList<StintNumbers> Stints { get; init; } = [];
    public IReadOnlyList<PitStop> Stops { get; init; } = [];
    /// <summary>A normal lap, what was possible on a free lap, and the spread from lap to lap.</summary>
    public float TypicalLap { get; init; } = float.NaN;
    public float PossibleLap { get; init; } = float.NaN;
    public float Spread { get; init; } = float.NaN;
    public float ClassBestLap { get; init; } = float.NaN;
    /// <summary>Best sectors added up.</summary>
    public float IdealLap { get; init; } = float.NaN;
    /// <summary>The first three of the class and the three before and behind the driver.</summary>
    public IReadOnlyList<RivalNumbers> Rivals { get; init; } = [];
    /// <summary>Seconds per lap lost to the class in each twentieth of the lap.</summary>
    public IReadOnlyList<float> LostBySection { get; init; } = [];
    public LapDriving? BestLapDriving { get; init; }
    public IReadOnlyList<CornerSummary> Corners { get; init; } = [];
    public int Slides { get; init; }
    public int Spins { get; init; }
    public IReadOnlyList<IncidentRecord> Incidents { get; init; } = [];
    public IReadOnlyList<HotSpot> HotSpots { get; init; } = [];
    /// <summary>Litres per lap that the plans were based on at the end.</summary>
    public float FuelPerLap { get; init; } = float.NaN;
    /// <summary>Estimated seconds lost in traffic.</summary>
    public float LostInTraffic { get; init; }

    /// <summary>Copies everything out of the race state, on the race thread and before it is forgotten.</summary>
    internal static SessionNumbers Of(RaceState race, int me, SessionRecord record)
    {
        var (info, laps, stops) = (race.Info, race.Laps[me].All.ToArray(), race.Pits[me].Stops.ToArray());
        return new SessionNumbers
        {
            GameBuild = info.GameBuild, Session = record with { People = [] }, Setup = info.PlayerCar.SetupName, FixedSetup = info.Rules.FixedSetup,
            Laps = laps, Stints = StintsOf(laps), Stops = stops,
            TypicalLap = race.Pace[me].Typical, PossibleLap = race.Pace[me].Potential, Spread = race.Pace[me].Noise, ClassBestLap = race.Laps.ClassBest(info.Driver(me)?.ClassId ?? -1), IdealLap = race.Sectors.Ideal(me),
            Rivals = RivalsOf(race, me), LostBySection = [.. race.Driving.LossBySection()], BestLapDriving = race.Driving.BestLap, Corners = [.. race.Driving.Corners],
            Slides = race.Driving.Slides.Count, Spins = race.Driving.Slides.Count(slide => slide.Spin), Incidents = [.. race.Incidents.Session], HotSpots = [.. race.Incidents.HotSpots],
            FuelPerLap = race.Fuel.PerLap, LostInTraffic = race.Traffic.TimeLost,
        };
    }

    internal static List<StintNumbers> StintsOf(ReadOnlySpan<LapRecord> laps)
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
            var stops = race.Pits[car].Stops;
            var lane = 0f;
            foreach (var stop in stops) lane += stop.LaneSeconds;
            rivals.Add(new RivalNumbers(driver.CarNumber, driver.CarName, rows[i].ClassPosition, laps.All.Length == 0 ? 0 : laps.All[^1].Number, laps.Best, race.Pace[car].Typical, stops.Length, lane));
        }
        return rivals;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, IgnoreReadOnlyProperties = true, Converters = [typeof(ShortNumber), typeof(ShortTime)])]
[JsonSerializable(typeof(SessionNumbers))]
public sealed partial class SessionNumbersJson : JsonSerializerContext;
