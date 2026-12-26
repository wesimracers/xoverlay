namespace Wsr.Core.Demo;

/// <param name="Wetness">Step 1 (dry) to 7.</param>
public readonly record struct DemoWeather(float Time, byte Wetness, float Rain);

/// <summary>An incident of the player at a given moment.</summary>
public readonly record struct DemoIncident(float Time, int Points, Model.IncidentCause Cause);

/// <summary>What really happened at a visit to the pits: the lap it ended, session times of entry, box and exit, seconds standing, litres.</summary>
public readonly record struct DemoStop(int Lap, double In, double Reached, double Out, float Stood, float Fuel, bool NewTyres);

/// <summary>A race to play: who, how long, which weather, what goes wrong. The same script always gives the same race.</summary>
public sealed record DemoScript
{
    public static readonly DemoClass
        Gtp = new("GTP", "Demo Prototype", "demogtp", 1, 0xFFDA59, 91, 17.5f, 0.0019f, 620, 23, 2.7f, 88),
        Lmp2 = new("LMP2", "Demo LMP2", "demolmp2", 2, 0x33CEFF, 87, 16.0f, 0.0016f, 520, 21, 2.9f, 75),
        Gt3 = new("GT3", "Demo GT3", "demogt3", 3, 0xFF5888, 77, 14.2f, 0.0006f, 400, 17.5f, 3.1f, 104);

    public DemoTrack Track { get; init; } = DemoTrack.Default;
    public IReadOnlyList<(DemoClass Class, int Cars)> Field { get; init; } = [(Gtp, 10), (Lmp2, 8), (Gt3, 14)];
    /// <summary>Car index of the player.</summary>
    public int Player { get; init; } = 4;
    /// <summary>Race length in seconds, 0 for a race over laps.</summary>
    public float RaceSeconds { get; init; } = 3600;
    public int RaceLaps { get; init; }
    /// <summary>Seconds of the formation lap before the green flag.</summary>
    public float Formation { get; init; } = 60;
    public IReadOnlyList<DemoWeather> Weather { get; init; } = [new(0, 1, 0)];
    public IReadOnlyList<DemoIncident> Incidents { get; init; } = [];
    public int IncidentPenaltyAt { get; init; } = 25;
    public Model.Sim Sim { get; init; } = Model.Sim.IRacing;
    public int Seed { get; init; } = 7;
    /// <summary>Lap-to-lap spread of the drivers as a share of the lap time.</summary>
    public float Noise { get; init; } = 0.004f;
    public float FuelAtStart { get; init; } = 1f;
    /// <summary>Every car starts with up to this share less, so that not all of them stop on the same lap. 0 = all alike, as in most real races.</summary>
    public float FuelSpread { get; init; } = 0.28f;
    /// <summary>Whose rules iRacing says are used for stops.</summary>
    public string SeriesTag { get; init; } = "IMSA";
    /// <summary>The crews change tyres while the fuel flows, as in iRacing's IMSA series. False = afterwards.</summary>
    public bool TyresBesideFuel { get; init; }
    /// <summary>Seconds for four tyres: about 12 in LMU, 20 in most cars of iRacing.</summary>
    public float TyreSeconds { get; init; } = 12;
    /// <summary>What goes wrong on purpose. Where two disagree, the later one in the list counts.</summary>
    public IReadOnlyList<Plant> Plants { get; init; } = [];
    /// <summary>
    /// Seconds a car loses when a faster class goes by, for equal pieces of the lap, normally 20. The faster car loses half
    /// of it. Empty = cars drive through each other for free.
    /// </summary>
    public IReadOnlyList<float> PassCost { get; init; } = [];

    public static DemoScript Dry { get; } = new();
    /// <summary>Starts wet, dries over an hour: the crossover from wet to dry tyres.</summary>
    public static DemoScript Drying { get; } = new() { Weather = [new(0, 5, 0.3f), new(600, 4, 0.1f), new(1300, 3, 0), new(2300, 2, 0), new(3000, 1, 0)], Seed = 11 };
    /// <summary>Starts dry, the rain begins after 25 minutes: the crossover from dry to wet tyres.</summary>
    public static DemoScript RainBegins { get; } = new() { Weather = [new(0, 1, 0), new(1500, 2, 0.1f), new(1700, 3, 0.2f), new(1950, 4, 0.4f), new(2300, 5, 0.5f)], Seed = 17 };
    public static DemoScript Busy { get; } = new() { Field = [(Gtp, 20), (Lmp2, 18), (Gt3, 26)], Player = 9, Incidents = [new(400, 1, Model.IncidentCause.OffTrack), new(900, 4, Model.IncidentCause.CarContact)], Seed = 23 };
}
