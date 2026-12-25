using System.Numerics;
using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>A straight that ends with braking: from the corner before it to the braking point.</summary>
/// <param name="Corner">Number of the corner that follows.</param>
internal readonly record struct Straight(float From, float Braking, float Metres, int Corner)
{
    /// <summary>The longest first. A bend that is taken flat out does not end a straight.</summary>
    public static Straight[] Of(TrackModel track, float shortest, int most)
    {
        var slow = track.Corners.Where(corner => corner.Slows).ToArray();
        return [.. slow.Select((corner, i) => (corner, From: slow[(i + slow.Length - 1) % slow.Length].Exit))
            .Select(way => new Straight(way.From, way.corner.BrakingStart, TrackCorners.Ahead(way.From, way.corner.BrakingStart) * track.Length, way.corner.Number))
            .Where(straight => straight.Metres >= shortest).OrderByDescending(straight => straight.Metres).Take(most)];
    }
}

/// <summary>
/// Who of the others saves fuel? LMU shows how much energy every car uses. Elsewhere only the way into the corners tells it: a
/// driver who is off the gas long before the place where he usually begins to slow down, on several straights and lap after lap.
/// </summary>
internal sealed class StrategyLifts(RaceState race)
{
    private const int Straights = 8, Latest = 3;
    private const float Shortest = 300;
    private const double Every = 0.05;
    /// <summary>Metres behind the braking point of the player in which everybody has begun to slow down.</summary>
    private const float Behind = 80;
    /// <summary>The highest speed of the straight has fallen by this share: he rolls, or he brakes.</summary>
    private const float Falls = 0.012f;
    /// <summary>Seconds earlier than usual that count as lifting. Who is so close behind somebody else lifts because of him.</summary>
    private const float Early = 0.4f, Follows = 1;
    /// <summary>Metres per lap by which the latest places fade: over hundreds of laps they would get later and later, until every lap looks like saving.</summary>
    private const float Fading = 0.4f;
    /// <summary>So much less energy than on his thirsty laps is saving: a good tow alone brings less.</summary>
    private const float LessEnergy = 0.05f;
    /// <summary>Straights that make a saving lap, and how many of the last laps must be such.</summary>
    private const int Several = 2, Lately = 4, MostOfThem = 3, FewestLaps = 6;

    private readonly Driver?[] _drivers = new Driver?[Frame.MaxCars];
    private IReadOnlyList<Corner>? _corners;
    private Straight[] _straights = [];
    private double _next;

    private sealed class Driver
    {
        /// <summary>For every straight how many metres before its end he began to slow down, the three latest places, the latest first.</summary>
        public readonly float[] Usual = new float[Straights * Latest];
        /// <summary>The straight he is on, -1 = none, its highest speed, and where the speed fell from there: NaN = not yet.</summary>
        public int On = -1;
        public float Top, FellAt;
        public bool Follows;
        /// <summary>Straights of the running lap: judged, and with a lift.</summary>
        public int Judged, Lifted;
        /// <summary>One bit per lap, the newest is the lowest: a saving lap.</summary>
        public int Laps;
        public bool Saves;

        public Driver() => Forget();

        public void Forget()
        {
            Array.Fill(Usual, float.PositiveInfinity);
            (On, Judged, Lifted, Laps, Saves) = (-1, 0, 0, 0, false);
        }
    }

    public bool Saves(int car) => _drivers[car] is { Saves: true };

    public void Reset()
    {
        Array.Clear(_drivers);
        (_corners, _straights, _next) = (null, [], 0);
    }

    public void Forget(int car) => _drivers[car] = null;

    /// <summary>In every frame.</summary>
    public void Watch()
    {
        // Where they slowed down meanwhile nobody saw.
        if (race.Session.Away > 0)
            foreach (var driver in _drivers) driver?.On = -1;
        if (race.Now < _next || race.Me < 0 || race.Session is not { IsRace: true, Racing: true, Neutralised: false }) return;
        _next = race.Now + Every;
        if (!ReferenceEquals(race.Track.Corners, _corners)) FindStraights();
        if (_straights.Length < Several) return;
        // On a wet road everybody brakes at other places: what was usual is over.
        if (race.Weather.Track is TrackTrend.Drying or TrackTrend.GettingWetter)
        {
            foreach (var driver in _drivers) driver?.Forget();
            return;
        }
        for (var car = 0; car < race.Frame.CarCount; car++)
            if (car != race.Me && race.SameClass(car, race.Me)) Follow(car, _drivers[car] ??= new Driver());
    }

    private void FindStraights()
    {
        _corners = race.Track.Corners;
        var found = Straight.Of(race.Track, Shortest, Straights);
        var isSame = found.Length == _straights.Length;
        for (var i = 0; isSame && i < found.Length; i++) isSame = found[i].Corner == _straights[i].Corner;
        _straights = found;
        if (isSame) return;
        foreach (var driver in _drivers) driver?.Forget();
    }

    private void Follow(int car, Driver driver)
    {
        ref readonly var sample = ref race.Frame.Cars[car];
        if (!sample.InWorld || race.Pits[car].InLane || !(sample.Speed > 0))
        {
            driver.On = -1;
            return;
        }
        var place = sample.LapFraction;
        if (driver.On >= 0 && !IsOn(_straights[driver.On], place))
        {
            Judge(driver);
            driver.On = -1;
        }
        if (driver.On < 0)
        {
            for (var i = 0; i < _straights.Length && driver.On < 0; i++)
                if (IsOn(_straights[i], place)) driver.On = i;
            (driver.Top, driver.FellAt) = (0, float.NaN);
            if (driver.On < 0) return;
        }
        if (sample.Speed > driver.Top) (driver.Top, driver.FellAt) = (sample.Speed, float.NaN);
        else if (sample.Speed > driver.Top * (1 - (Falls / 2))) driver.FellAt = float.NaN;
        else if (float.IsNaN(driver.FellAt) && sample.Speed < driver.Top * (1 - Falls)) (driver.FellAt, driver.Follows) = (place, IsClose(car, place, sample.Speed));
    }

    private bool IsOn(in Straight straight, float place) => TrackCorners.Ahead(straight.From, place) * race.Track.Length < straight.Metres + Behind;

    private bool IsClose(int car, float place, float speed)
    {
        for (var other = 0; other < race.Frame.CarCount; other++)
            if (other != car && race.Frame.Cars[other].InWorld && !race.Frame.Cars[other].OnPitRoad && TrackCorners.Ahead(place, race.Frame.Cars[other].LapFraction) * race.Track.Length < speed * Follows) return true;
        return false;
    }

    /// <summary>The end of a straight: was he off the gas earlier than he usually is?</summary>
    private void Judge(Driver driver)
    {
        var straight = _straights[driver.On];
        var before = float.IsNaN(driver.FellAt) ? 0 : Math.Max(0, straight.Metres + Behind - (TrackCorners.Ahead(straight.From, driver.FellAt) * race.Track.Length));
        if (before > 0 && driver.Follows) return;
        var usual = driver.Usual.AsSpan(driver.On * Latest, Latest);
        if (float.IsFinite(usual[^1]))
        {
            driver.Judged++;
            if ((before - usual[^1]) / driver.Top >= Early) driver.Lifted++;
        }
        for (var i = 0; i < usual.Length; i++)
        {
            usual[i] += Fading;
            if (before < usual[i]) (usual[i], before) = (before, usual[i]);
        }
    }

    /// <summary>A car has finished a lap.</summary>
    public void TakeLap(int car)
    {
        if (_drivers[car] is not { } driver) return;
        if (SavedEnergy(car) is { } saved) driver.Laps = saved;
        else if (driver.Judged >= Several) driver.Laps = (driver.Laps << 1) | (driver.Lifted >= Several ? 1 : 0);
        (driver.Judged, driver.Lifted) = (0, 0);
        var laps = BitOperations.PopCount((uint)driver.Laps & ((1 << Lately) - 1));
        driver.Saves = laps >= (driver.Saves ? MostOfThem - 1 : MostOfThem);
    }

    /// <summary>Which of his last laps took less energy than his thirsty ones. Null where the game does not show it.</summary>
    private int? SavedEnergy(int car)
    {
        Span<float> uses = stackalloc float[40];
        var (count, saved) = (0, 0);
        var laps = race.Laps[car].All;
        for (var i = laps.Length - 1; i >= 0 && count < uses.Length; i--)
            if (laps[i].CountsForFuel && laps[i].EnergyUsed > 0) uses[count++] = laps[i].EnergyUsed;
        if (count == 0) return null;
        if (count < FewestLaps) return 0;
        Span<float> newest = stackalloc float[Lately];
        uses[..Lately].CopyTo(newest);
        uses[..count].Sort();
        var usual = uses[count * 4 / 5];
        for (var i = 0; i < newest.Length; i++) saved |= newest[i] < usual * (1 - LessEnergy) ? 1 << i : 0;
        return saved;
    }
}
