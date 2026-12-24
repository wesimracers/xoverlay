using Wsr.Core.Race;

namespace Wsr.Engineer.Talk;

/// <summary>What the engineer needs to know every moment to choose when to speak. Refreshed every frame, readable from any thread.</summary>
/// <param name="Free">Standing, in the pits, in the garage or behind a safety car: speech never disturbs.</param>
/// <param name="SecondsToBraking">NaN when unknown.</param>
/// <param name="SecondsSinceExit">Seconds since the last corner was finished, NaN while in one.</param>
/// <param name="Fighting">A rival or a faster class is within 1.5 seconds.</param>
public sealed record TalkMoment(double Clock, bool InSession, bool Driving, bool Free, bool Busy, float SecondsToBraking, float SecondsSinceExit, bool Fighting, int Lap, float Fraction)
{
    public static readonly TalkMoment None = new(0, false, false, true, false, float.NaN, float.NaN, false, -1, float.NaN);
}

/// <summary>The engineer's window into the race. The race state itself belongs to the race thread.</summary>
public interface IRaceAccess
{
    TalkMoment Moment { get; }

    /// <summary>
    /// Runs a question on the race thread between two frames. It must be quick, must not change anything and must not
    /// return objects that keep changing.
    /// </summary>
    Task<T> AskAsync<T>(Func<RaceState, T> question);
}

public enum PitOrderResult : byte { Done, NotAccepted, NotSupported, NotNow }

/// <summary>What to set for the next stop. Null = leave as it is.</summary>
/// <param name="FuelLitres">Amount to add; 0 = no fuel.</param>
public sealed record PitOrder(float? FuelLitres, bool? Tyres, int? TyreIndex, bool? FastRepair, bool? Windscreen);

/// <summary>The one thing the app may set in a game: iRacing's pit requests, through its official commands, after the driver pressed Confirm.</summary>
public interface IPitCommands
{
    bool Supported { get; }

    /// <summary>Sends the order and reads the game's answer back.</summary>
    Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop);
}
