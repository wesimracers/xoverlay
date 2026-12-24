namespace Wsr.Core.Race;

/// <summary>
/// When the race ends for the player. A timed race ends when the overall leader crosses the line for the first time after
/// the clock reached zero; everybody else finishes at their next crossing. A lap limit counts too, whichever comes first.
/// Stops the leader still needs count too: <see cref="StrategyDesk.PlanOf"/> and <see cref="StrategyDesk.PitLoss"/>, one frame old.
/// iRacing shows the chequered flag up to 7 s before the leader crosses the line: a car that crosses in that time has not finished.
/// </summary>
public sealed class RaceFinish(RaceState race) : RaceModule(race)
{
    /// <summary>Laps the player will most likely have done at the finish, -1 when unknown.</summary>
    public int LapsTotal { get; private set; } = -1;
    /// <summary>The next most likely number, equal to <see cref="LapsTotal"/> when there is no real doubt.</summary>
    public int LapsTotalOther { get; private set; } = -1;
    /// <summary>The largest number that still has a chance of more than 3%. Fuel and energy are planned for this one: the extra lap costs a second, running dry costs the race.</summary>
    public int LapsTotalSafe { get; private set; } = -1;
    /// <summary>Chance that <see cref="LapsTotal"/> is right, 0..1.</summary>
    public float Certainty { get; private set; } = float.NaN;
    /// <summary>Laps still to drive including the rest of this one, as a decimal number. NaN when unknown.</summary>
    public float LapsToGo { get; private set; } = float.NaN;
    /// <summary>Seconds until the player crosses the line for the last time.</summary>
    public float SecondsToGo { get; private set; } = float.NaN;
    /// <summary>The car that ends the race, -1 when unknown.</summary>
    public int Leader { get; private set; } = -1;
    public float LeaderLapsToGo { get; private set; } = float.NaN;
    /// <summary>The player is on the last lap.</summary>
    public bool LastLap { get; private set; }
    /// <summary>The player has taken the flag.</summary>
    public bool Finished { get; private set; }

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
