using Wsr.Core.Model;

namespace Wsr.Core.Recording;

/// <summary>Whether two moments belong to one session.</summary>
internal enum Kinship : byte { Other, Unsure, Same }

/// <summary>How far a session was at one moment, and who was there: enough to find it again after a restart.</summary>
/// <param name="Time">Clock of the session.</param>
/// <param name="Me">The driver's car, -1 when unknown.</param>
internal sealed record SessionMoment(RaceInfo Info, int Index, double Time, DateTimeOffset At, int Me, CarSample[] Cars)
{
    /// <summary>Seconds. The clock of the game may hop back by so much, and it began at the same time of day give or take this.</summary>
    private const double Hiccup = 5, SameStart = 30;

    private SessionKind Kind => Info.Session(Index)?.Kind ?? SessionKind.Unknown;

    public static SessionMoment Of(Frame frame, RaceInfo info, DateTimeOffset at) => new(info, frame.SessionIndex, frame.SessionTime, at, frame.PlayerIndex, [.. frame.Cars.AsSpan(0, frame.CarCount)]);

    /// <summary>The first look: facts of another track or event cannot be about the same session, whatever comes later.</summary>
    public static bool CanBe(RaceInfo one, RaceInfo other) => one.Sim == other.Sim && one.Track.Key == other.Track.Key && one.EventKey == other.EventKey;

    /// <summary>
    /// Is this the same session, some time later, and he in the same car? iRacing gives every session a name and every car a
    /// number. The others do not: there it takes the same people, and a clock that began at the same time of day. Offline it falls
    /// behind while the game is paused; then the best laps tell, because no two sessions have the same ones.
    /// </summary>
    public Kinship With(SessionMoment earlier)
    {
        var (then, now) = (earlier.Info, Info);
        if (!CanBe(then, now) || earlier.Index != Index || earlier.Kind != Kind || !(Time > earlier.Time - Hiccup)) return Kinship.Other;
        // Unknown while somebody else of the team drives.
        if (then.PlayerCar.Path != now.PlayerCar.Path && then.PlayerCar.Path.Length > 0 && now.PlayerCar.Path.Length > 0) return Kinship.Other;
        if (now.EventKey.Length > 0) return Me >= 0 && earlier.Me >= 0 && Me != earlier.Me ? Kinship.Other : Kinship.Same;
        var (there, stayed, timed, equal) = (earlier.Cars.Count(IsThere), 0, 0, 0);
        foreach (var (car, place) in Places(now, then).Index())
        {
            if (place < 0 || car >= Cars.Length || place >= earlier.Cars.Length || !IsThere(Cars[car]) || !IsThere(earlier.Cars[place])) continue;
            stayed++;
            if (!(earlier.Cars[place].BestLap > 0)) continue;
            timed++;
            if (Cars[car].BestLap == earlier.Cars[place].BestLap) equal++;
        }
        if (there == 0 || stayed * 4 < there * 3) return Kinship.Other;
        if (Math.Abs((At.AddSeconds(-Time) - earlier.At.AddSeconds(-earlier.Time)).TotalSeconds) < SameStart) return Kinship.Same;
        return timed == 0 ? Kinship.Unsure : equal * 2 >= timed ? Kinship.Same : Kinship.Other;
    }

    /// <summary>In LMU and rFactor 2 the list also has those who have left.</summary>
    private static bool IsThere(CarSample car) => car.InWorld || car.Position > 0 || car.LapsCompleted >= 0;

    /// <summary>For every car index of now the one the same entry had in the earlier facts, -1 when it was not there: LMU and rFactor 2 have no numbers of their own that outlive a restart of this app.</summary>
    public static int[] Places(RaceInfo now, RaceInfo earlier)
    {
        var places = new int[now.Drivers.Count];
        Array.Fill(places, -1);
        Pair(static driver => driver.EntryId);
        // In a team somebody else may sit in the car by now.
        Pair(static driver => (driver.TeamName, driver.CarNumber, driver.ClassName));
        return places;

        void Pair<T>(Func<DriverEntry, T> name) where T : notnull
        {
            var left = Named(earlier.Drivers, index => !places.Contains(index), name);
            foreach (var (key, cars) in Named(now.Drivers, index => places[index] < 0, name))
                if (cars.Count == 1 && left.GetValueOrDefault(key) is [var place]) places[cars[0]] = place;
        }

        static Dictionary<T, List<int>> Named<T>(IReadOnlyList<DriverEntry?> drivers, Predicate<int> wanted, Func<DriverEntry, T> name) where T : notnull
        {
            var named = new Dictionary<T, List<int>>();
            for (var index = 0; index < drivers.Count; index++)
            {
                if (drivers[index] is not { } driver || !wanted(index)) continue;
                if (named.TryGetValue(name(driver), out var cars)) cars.Add(index);
                else named[name(driver)] = [index];
            }
            return named;
        }
    }
}
