using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>Laps the player may have done at the flag, and the chance of it.</summary>
internal readonly record struct RaceLength(int Laps, float Chance);

/// <summary>Fuel in litres or virtual energy in percent.</summary>
/// <param name="Reserve">What the driver wants to have left at the flag.</param>
/// <param name="Noise">How much the use differs from lap to lap.</param>
/// <param name="Need">What it takes to the flag beyond what is in the tank now.</param>
internal readonly record struct Supply(float Level, float PerLap, float Capacity, float Reserve, float Noise, float Need)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsKnown => Level >= 0 && PerLap > 0 && Capacity > PerLap;
}

/// <summary>Another car.</summary>
/// <param name="Laps">Laps done, and the share of its lap time that is gone since the line.</param>
/// <param name="Exit">Share of its lap time from the line to the place where the pit lane ends.</param>
/// <param name="Lane">Seconds it still loses at the stop it is making now.</param>
/// <param name="NextStop">Laps until its next stop with some doubt, NaN when none is expected.</param>
/// <param name="LastStop">Laps after which its tank is empty and it has stopped for sure, NaN when nobody knows.</param>
/// <param name="StopLoss">Seconds that one will cost.</param>
/// <param name="NetGap">Seconds it is ahead of the player with all stops counted, NaN for other classes.</param>
internal readonly record struct StrategyCar(int Car, int Class, int Laps, float Share, float Exit, float Pace, float Lane, float NextStop, float Doubt, float LastStop, float StopLoss, float NetGap);

/// <summary>What the player's class loses when it meets another one, for equal pieces of the lap.</summary>
internal sealed record ClassPrice(int Class, float[] Seconds);

/// <summary>A plan agreed on before the race: how many stops, and the kind of tyre at each ('D', 'W', or '-' for no new ones).</summary>
internal sealed record AgreedPlan(char Letter, string Kinds);

internal readonly record struct GoalWish(GoalKind Kind, int SinceLap);

/// <summary>Rain on its way, in laps from now: how likely, and between when and when it begins.</summary>
internal readonly record struct RainAhead(float Chance, float Earliest, float Latest);

/// <summary>
/// Everything the strategist looks at, copied on the race thread. The same input always gives the same answer, so an advice can be
/// stored with it and looked at again after the race.
/// </summary>
internal sealed record StrategyInput
{
    /// <summary>The running lap, and the share of its time that is gone.</summary>
    public int Lap { get; init; }
    public float Share { get; init; }
    public float Exit { get; init; }
    /// <summary>The pit lane ends behind the line.</summary>
    public bool ExitAfterLine { get; init; } = true;
    public int Class { get; init; }
    public string ClassName { get; init; } = "";
    public float Pace { get; init; }
    /// <summary>Share of the race that is over, and how long it is in minutes. NaN when unknown.</summary>
    public float Gone { get; init; } = float.NaN;
    public float Minutes { get; init; } = float.NaN;
    /// <summary>The race has not begun: plans are agreed on now.</summary>
    public bool IsAhead { get; init; }
    /// <summary>The most likely one first.</summary>
    public RaceLength[] Lengths { get; init; } = [];
    public Supply Fuel { get; init; }
    public Supply Energy { get; init; }
    public bool HasEnergy { get; init; }
    /// <summary>The pit menu asks for the level after the stop, see <see cref="Names.FillsUpTo"/>.</summary>
    public bool FillsUpTo { get; init; }
    /// <summary>What saving costs this driver, as a multiple of what it usually costs.</summary>
    public float SavingPrice { get; init; } = 1;

    public int TyreAge { get; init; }
    /// <summary>Laps until the fitted set, and a new one, is worn to the point where it costs real time. NaN when unknown.</summary>
    public float TyreLife { get; init; } = float.NaN;
    public float NewTyreLife { get; init; } = float.NaN;
    public float Fade { get; init; }
    public bool FadeKnown { get; init; }
    /// <summary>The fitted compound, and what a dry and a wet set are called in this car.</summary>
    public char Tyre { get; init; }
    public char Dry { get; init; } = 'D';
    public char Wet { get; init; } = 'W';
    /// <summary>Sets of dry tyres left, -1 = no limit.</summary>
    public int Sets { get; init; } = -1;
    /// <summary>Seconds per lap the other kind of tyre would bring now, and how that changes per lap. NaN = no question.</summary>
    public float Gain { get; init; } = float.NaN;
    public float GainTrend { get; init; }
    public RainAhead Rain { get; init; }
    /// <summary>The track dries or gets wetter, or the car is on wet tyres and nobody knows for how long: every lap may show that other tyres are the right ones.</summary>
    public bool IsChanging { get; init; }
    /// <summary>The game's seven steps, 0 = unknown.</summary>
    public int Wetness { get; init; }
    public bool IsDrying { get; init; }

    public PitTimes Crew { get; init; } = new();
    /// <summary>Seconds through the lane, and what the laps in and out cost beside that. The part that is lost after the pit exit does not change where the car comes back.</summary>
    public float Drive { get; init; }
    public float Extra { get; init; }
    public float WayOut { get; init; }
    public float Late { get; init; }
    public bool LaneKnown { get; init; }
    /// <summary>Full-course yellows per hour, 0 where the rules have none; one is running now.</summary>
    public float Yellows { get; init; }
    public bool Yellow { get; init; }
    /// <summary>The pit lane is closed: nobody can say whether it is open again when he comes by on this lap.</summary>
    public bool Closed { get; init; }

    public StrategyCar[] Cars { get; init; } = [];
    public ClassPrice[] Prices { get; init; } = [];
    /// <summary>The plan we stand by, null when there is none.</summary>
    public PlannedStop[]? Standing { get; init; }
    public float StandingSave { get; init; }
    public AgreedPlan[] Agreed { get; init; } = [];
    /// <summary>Real stops made so far.</summary>
    public PlannedStop[] Made { get; init; } = [];
    public PaceGoal Goal { get; init; } = PaceGoal.None;
    public bool GoalPossible { get; init; }
    /// <summary>The word that was wished for last time, and since which lap: a new one is said only when it is wished for on two laps.</summary>
    public GoalWish Wish { get; init; }
    public int PointsLeft { get; init; } = -1;
}

/// <summary>What the strategist makes of it.</summary>
internal sealed record StrategyAnswer
{
    public IReadOnlyList<StopOption> Options { get; init; } = [];
    public StopOption? Plan { get; init; }
    public (int First, int Last) Window { get; init; } = (-1, -1);
    public IReadOnlyList<RejoinForecast> Rejoin { get; init; } = [];
    public int FreeTyres { get; init; }
    /// <summary>Seconds one more stop costs.</summary>
    public float ExtraStop { get; init; } = float.NaN;
    /// <summary>Seconds that every stop of the plan costs.</summary>
    public IReadOnlyList<float> StopSeconds { get; init; } = [];
    public IReadOnlyList<Door> Doors { get; init; } = [];
    public PaceGoal Goal { get; init; } = PaceGoal.None;
    public GoalWish Wish { get; init; }
    public IReadOnlyList<(char Letter, StopOption Plan)> Letters { get; init; } = [];
}
