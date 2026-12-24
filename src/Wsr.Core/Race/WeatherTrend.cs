using Wsr.Core.Model;

namespace Wsr.Core.Race;

public enum TrackTrend : sbyte { Unknown = -2, Drying = -1, Steady = 0, GettingWetter = 1 }

/// <summary>Is it time for the other kind of tyre? Built from what every car of every class loses against its own dry pace.</summary>
public readonly record struct Crossover
{
    /// <summary>There are cars on both kinds, or the track changes: the question is real.</summary>
    public bool Active { get; init; }
    /// <summary>The kind that is faster now, Unknown when too close to call.</summary>
    public TyreKind Better { get; init; }
    /// <summary>Seconds per lap the other kind would bring the player, negative when it would cost.</summary>
    public float Gain { get; init; }
    /// <summary>Change of <see cref="Gain"/> per lap.</summary>
    public float GainTrend { get; init; }
    /// <summary>Cars on the other kind that this rests on, and their laps.</summary>
    public int Cars { get; init; }
    public int Laps { get; init; }
    public Trust Trust { get; init; }
}

/// <summary>A piece of a rain forecast. iRacing gives apps none: then it is what the driver read aloud.</summary>
/// <param name="From">Session time.</param>
/// <param name="Chance">0..1.</param>
/// <param name="Rain">Expected strength 0..1, NaN when unknown.</param>
public readonly record struct RainPoint(double From, double To, float Chance, float Rain, bool FromDriver);

/// <summary>What the weather does and what it means for the tyres.</summary>
public sealed class WeatherTrend(RaceState race) : RaceModule(race)
{
    public TrackTrend Track { get; private set; } = TrackTrend.Unknown;
    /// <summary>Change of the track temperature over the last ten minutes, NaN when unknown.</summary>
    public float TrackTempChange { get; private set; } = float.NaN;
    public bool Raining { get; private set; }
    public Crossover Crossover { get; private set; }

    /// <summary>In order of time, empty when there is none.</summary>
    public IReadOnlyList<RainPoint> Forecast { get; private set; } = [];
    /// <summary>Our clock when the forecast was taken.</summary>
    public double ForecastAt { get; private set; } = double.NaN;

    /// <summary>A new forecast replaces the old one. On the race thread.</summary>
    public void Take(IReadOnlyList<RainPoint> forecast) => (Forecast, ForecastAt) = (forecast, Race.Now);

    /// <summary>Wind along the car in m/s: positive = headwind. NaN when the game has no wind.</summary>
    public float HeadWind { get; private set; } = float.NaN;
    /// <summary>Wind across the car in m/s: positive = pushes to the right.</summary>
    public float SideWind { get; private set; } = float.NaN;
    /// <summary>Strong enough to change braking points or balance.</summary>
    public bool WindMatters { get; private set; }

    /// <summary>Rubber on the track in the game's words, empty when unknown.</summary>
    public string Rubber { get; private set; } = "";

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
