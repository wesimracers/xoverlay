using Wsr.Core.Model;

namespace Wsr.Core.Games;

/// <summary>Raw memory a game publishes. Windows code maps it; tests hand in plain arrays.</summary>
public interface IGameMemory : IDisposable
{
    /// <summary>Opens the named block if the game has created it. Cheap enough to call once per second.</summary>
    bool TryOpen();

    bool IsOpen { get; }

    /// <summary>The block as it is right now. The game keeps writing to it: copy, then check, then use the copy.</summary>
    ReadOnlySpan<byte> Bytes { get; }

    /// <summary>The Windows event the game sets after writing, 0 when there is none.</summary>
    nint NewsEvent => 0;

    void Close();
}

public enum ReadResult : byte
{
    /// <summary>The game is not running or publishes nothing.</summary>
    NoGame,
    /// <summary>The game runs, but nothing changed since the last call.</summary>
    Nothing,
    /// <summary>The frame has been filled.</summary>
    Fresh,
}

/// <summary>The moment in the picture while the game shows a replay.</summary>
/// <param name="EventKey">The session in the picture, by the name that <see cref="RaceInfo.EventKey"/> has while it runs. Empty = no replay, or the game does not say which session it is.</param>
/// <param name="Time">Clock of that session.</param>
/// <param name="Car">Index of the car the camera follows, -1 = none.</param>
public readonly record struct ReplayMoment(string EventKey, double Time, int Car)
{
    public static readonly ReplayMoment None = new("", double.NaN, -1);
}

/// <summary>What the game itself hands out of a replay from a file: all cars at the moment in the picture, as if somebody had come into that session just now.</summary>
/// <param name="Frame">The next reading overwrites it.</param>
/// <param name="Info">With the same <see cref="RaceInfo.SessionId"/>. No running session ever has it.</param>
public sealed record ReplayPicture(Frame Frame, RaceInfo Info);

/// <summary>
/// Turns one game's own format into <see cref="Frame"/> and <see cref="RaceInfo"/>. One thread calls it. Reading never
/// waits, never takes a lock of the game and never allocates once a session is running; long texts are taken apart on a
/// worker and appear in <see cref="Info"/> when ready. It never writes to the game.
/// </summary>
public interface IGameReader : IDisposable
{
    Sim Sim { get; }

    /// <summary>Names of the game's programs without ".exe", to notice that it runs.</summary>
    IReadOnlyList<string> ProcessNames { get; }

    /// <summary>A Windows event the game sets when there is news, 0 when it has none. Never trust it alone: always use a timeout.</summary>
    nint NewsEvent { get; }

    /// <summary>The newest facts about session, track and drivers. A new object with a higher version replaces it after a change.</summary>
    RaceInfo Info { get; }

    /// <summary>The memory it reads, by the names that the game gives it, for whoever writes down what the game hands out. Empty where there is none.</summary>
    IReadOnlyList<(string Name, IGameMemory Memory)> Blocks => [];

    /// <summary>
    /// Fills the frame completely: it starts with <see cref="Frame.Clear"/>, so nothing of an earlier reading is left. A
    /// value the game does not have stays unknown, also when the game writes 0 or -1 in its place.
    /// </summary>
    ReadResult Read(Frame frame);

    /// <summary>What the replay shows that the driver is looking at, as of the last reading. <see cref="ReplayMoment.None"/> where nobody can tell.</summary>
    ReplayMoment Replay => ReplayMoment.None;

    /// <summary>While the game plays a replay from a file. Null otherwise, and where the cars of a replay are not handed out.</summary>
    ReplayPicture? Picture => null;

    /// <summary>
    /// The app was restarted in the middle of this session and knows its earlier part from a recording: from the next frame on
    /// everybody has the car index, the entry and the class number he had there. Nothing to do where the game itself numbers the cars.
    /// </summary>
    /// <param name="places">For every car index of now the one of then, -1 = that car was not there.</param>
    void GoOnFrom(RaceInfo earlier, IReadOnlyList<int> places)
    {
    }

    /// <summary>The game's program has ended: let go of its memory, otherwise it lives on with its last content.</summary>
    void Close();

    /// <summary>A plain-language reason when the game runs but gives no data ("Enable Plugins is off"), or null.</summary>
    string? Problem { get; }
}
