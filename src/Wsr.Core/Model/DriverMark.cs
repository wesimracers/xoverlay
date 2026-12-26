namespace Wsr.Core.Model;

/// <summary>What the driver noted about somebody else. Stays on this PC: never on the stream page, in exports, logs or towards an AI.</summary>
public sealed record DriverMark(Sim Sim, long DriverId, string Name, string Note, DateTimeOffset At)
{
    /// <summary>By id where the game gives one (iRacing), else by exact name (LMU, rFactor 2 give 0).</summary>
    public bool Fits(DriverEntry driver) => DriverId > 0 ? driver.DriverId == DriverId : driver.DriverId == 0 && Name.Length > 0 && driver.Name == Name;
}
