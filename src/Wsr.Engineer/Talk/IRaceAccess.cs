using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Engineer.Talk;

/// <summary>The engineer's window into the race. The race state itself belongs to the race thread.</summary>
public interface IRaceAccess
{
    /// <summary>
    /// Runs on the race thread after every frame; null stops it. Quick, no waiting, no allocation: notice events, choose the
    /// moment to speak, stop speech when the driver gets busy, and hand everything else to your own thread.
    /// </summary>
    void Follow(Action<RaceState>? everyFrame);

    /// <summary>Our steady clock now. Minus <see cref="RaceState.Now"/> it is the age of the data: the race state stands still when the game stops sending.</summary>
    double Clock { get; }

    /// <summary>
    /// Asks the running session on the race thread. What the driver sees may be a replay: then <see cref="RaceState.OnScreen"/> is
    /// what he asks about. A question that was given up before its turn is not asked any more: its answer could be taken for one to the next.
    /// </summary>
    Task<T> AskAsync<T>(Func<RaceState, T> question, CancellationToken stop);
}

/// <summary>What to set for the next stop. Null = leave as it is.</summary>
/// <param name="Services">Everything that shall be on, the rest goes off. The same flags the game reports back in <see cref="PlayerSample.PitRequest"/>.</param>
public sealed record PitOrder(float? FuelLitres, PitService? Services, int? TyreIndex)
{
    /// <summary>What it is about. Everything else stays as the driver has it, also what he changes himself before he agrees.</summary>
    public PitService About { get; init; } = PitDialog.Everything;
}

public interface IPitCommands
{
    bool Supported { get; }

    Task<PitOrderResult> SendAsync(PitOrder order, CancellationToken stop);
}
