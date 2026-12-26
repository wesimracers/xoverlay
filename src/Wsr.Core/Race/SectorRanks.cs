using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>How a car stands in one sector among the cars of its class on the same kind of tyre, each of them with the time it usually needs there now.</summary>
/// <param name="Usual">Seconds of the car itself.</param>
/// <param name="Middle">Of the middle one of all the others.</param>
/// <param name="Quickest">Of the quickest one, and which car that is.</param>
/// <param name="Place">1 = nobody is quicker here.</param>
/// <param name="Cars">All that count, itself among them.</param>
/// <param name="Doubt">Seconds: a smaller difference says nothing.</param>
public readonly record struct SectorRank(float Usual, float Middle, float Quickest, int QuickestCar, int Place, int Cars, float Doubt)
{
    public bool IsKnown => Cars >= SectorRanks.Fewest;

    /// <summary>Seconds it loses here against the middle of its class, negative when it wins.</summary>
    public float Lost => Usual - Middle;

    /// <summary>1 = quicker than the middle of its class, -1 = slower, 0 = too close to say.</summary>
    public int Verdict => !IsKnown || MathF.Abs(Lost) < Doubt ? 0 : Lost < 0 ? 1 : -1;
}

/// <summary>
/// "Where am I weaker than everybody, where am I fine, where am I faster?" In a race the usual time of a car is the mean of its best three of the newest five clean laps on the tyres it has: the laps in traffic fall out.
/// Tried on three recorded races: a difference that counts here was on the same side five laps later in 84 of 100 cases, and clearly on the other one in four; with the middle of the laps it were 74 and eleven. Outside of
/// races people roll, look for a gap and cool their tyres, so there it is the best one. Worked out when somebody asks.
/// </summary>
public static class SectorRanks
{
    /// <summary>With fewer cars there is no middle.</summary>
    internal const int Fewest = 4;
    /// <summary>Laps of a car that are looked at, at most, on a road that stays as it is and on one that dries or gets wet. How many it needs, and how many of them count.</summary>
    private const int Newest = 5, NewestInChange = 2, Needed = 2, Best = 3;
    /// <summary>Of his laps: whoever has not driven a clean one for so long is not compared.</summary>
    private const float Lately = 8;
    /// <summary>What counts as a difference: a share of the time for the sector, and seconds at least.</summary>
    private const float Share = 0.005f, Least = 0.1f;

    public static SectorRank Of(RaceState race, int car, int sector)
    {
        var mine = Usual(race, car, sector);
        if (!(mine > 0)) return default;
        Span<float> others = stackalloc float[Frame.MaxCars];
        var (count, quicker, quickest, by) = (0, 0, mine, car);
        for (var other = 0; other < race.Frame.CarCount; other++)
        {
            if (other == car || !race.SameClass(other, car) || !IsLikeHim(race, other, car) || Usual(race, other, sector) is not (> 0 and var seconds)) continue;
            others[count++] = seconds;
            if (seconds < mine) quicker++;
            if (seconds < quickest) (quickest, by) = (seconds, other);
        }
        return new SectorRank(mine, TrackLap.MiddleOf(others[..count]), quickest, by, quicker + 1, count + 1, MathF.Max(Least, Share * mine));
    }

    /// <summary>On wets he is not compared with slicks. What nobody knows does not keep anybody out.</summary>
    private static bool IsLikeHim(RaceState race, int other, int car) => race.Tyres.Kind(other) is var kind && (kind == race.Tyres.Kind(car) || kind == TyreKind.Unknown || race.Tyres.Kind(car) == TyreKind.Unknown);

    /// <summary>Seconds that a car needs for a sector now, NaN when it has not driven enough.</summary>
    public static float Usual(RaceState race, int car, int sector)
    {
        if (!race.Session.IsRace) return race.Sectors.Best(car, sector);
        var laps = race.Laps[car].All;
        var most = race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter ? NewestInChange : Newest;
        Span<float> times = stackalloc float[Newest];
        var count = 0;
        for (var i = laps.Length - 1; i >= 0 && count < most; i--)
        {
            ref readonly var lap = ref laps[i];
            // Before that it was on other tyres.
            if ((lap.Marks & LapMarks.Out) != 0 || race.Frame.SessionTime - lap.EndedAt > Lately * lap.Time) break;
            if (lap.IsClean && race.Sectors.OfLap(car, lap.Number, sector) is > 0 and var seconds) times[count++] = seconds;
        }
        if (count < Needed) return float.NaN;
        times[..count].Sort();
        var (sum, used) = (0f, Math.Min(count, Best));
        foreach (var time in times[..used]) sum += time;
        return sum / used;
    }
}
