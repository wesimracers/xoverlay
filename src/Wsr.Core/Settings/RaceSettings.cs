namespace Wsr.Core.Settings;

public enum OwnRuleKind : byte { CalmUntilLap, CarefulFromPoints, LeaveRoomAtTurn, StopNoLaterThanLap }

/// <summary>A rule the driver made for himself before the race. The engineer reads it back when it is about to be broken, at most twice.</summary>
public sealed class OwnRule
{
    public OwnRuleKind Kind;
    public int Value;
    /// <summary>Key of the only track where it holds, empty = everywhere: turn 1 is another corner on every track.</summary>
    public string Track = "";

    public bool HoldsAt(string track) => Track.Length == 0 || Track == track;
}

/// <summary>The driver's own choices for the calculations. The race state gets a fresh copy after every change.</summary>
public sealed class RaceSettings
{
    /// <summary>Laps that decide the fuel use per lap, and which one of them: 50 = the middle one, higher = more careful.</summary>
    public int FuelLaps = 5, FuelPercentile = 50;
    /// <summary>Extra use per lap in percent.</summary>
    public float FuelMargin;
    /// <summary>Litres that should be left at the finish.</summary>
    public float FuelReserve = 0.5f;
    /// <summary>A lap that seems to use more than this many litres was not measured correctly.</summary>
    public float MostFuelPerLap = 50;
    /// <summary>The closing alert: the gap ahead is below ClosingGap seconds and shrinks by ClosingRate seconds per second for ClosingTime seconds.</summary>
    public float ClosingRate = 0.8f, ClosingGap = 5, ClosingTime = 2;
    /// <summary>Gaps in the standings of iRacing: false = as the game measures them at the line, once per lap. True = measured all the time; on the line both say the same.</summary>
    public bool LiveGaps;
    /// <summary>Read rain forecast and pit-stop times from the page LMU serves on this PC, at most twice per session, only in the garage.</summary>
    public bool LmuLocalPage;
    /// <summary>At most four.</summary>
    public List<OwnRule> OwnRules = [];
    /// <summary>Shift points the driver set, by car path.</summary>
    public Dictionary<string, int> RedlineByCar = [];
}
