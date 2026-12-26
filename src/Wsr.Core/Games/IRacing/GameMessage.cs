namespace Wsr.Core.Games.IRacing;

/// <summary>
/// The only messages this app ever sends to a game, both official commands of iRacing: what to do at the next stop, and its own
/// telemetry file on or off. A message is two numbers for Windows, and there is never an answer: whoever sends one looks at the
/// data of the game to see whether it worked.
/// </summary>
public readonly record struct GameMessage(uint Command, int Amount)
{
    /// <summary>Windows gives out the number of the message under this name.</summary>
    public const string Name = "IRSDK_BROADCASTMSG";
    private const uint PitStop = 9, TelemetryFile = 10;

    internal static GameMessage ForPit(PitCommand command, int amount = 0) => new(((uint)command << 16) | PitStop, amount);

    public static GameMessage ForFile(bool on) => new(((on ? 1u : 0u) << 16) | TelemetryFile, 0);
}

internal enum PitCommand : uint
{
    Windscreen = 1,
    /// <summary>Whole litres, 0 = as much as was set before.</summary>
    Fuel = 2,
    /// <summary>The four wheels follow each other. The amount is a pressure, 0 = as it is.</summary>
    LeftFront = 3,
    NoTyres = 7, FastRepair = 8, NoWindscreen = 9, NoFastRepair = 10, NoFuel = 11, TyreKind = 12,
}
