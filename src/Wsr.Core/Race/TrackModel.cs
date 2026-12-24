namespace Wsr.Core.Race;

public enum TrackZone : byte { Unknown, Straight, Braking, Corner, Exit, PitLane }

public enum CornerSpeed : byte { Slow, Medium, Fast }

/// <summary>A corner found from the driver's own laps. Positions are lap fractions.</summary>
public sealed record Corner
{
    /// <summary>From 1 in driving order.</summary>
    public int Number { get; init; }
    /// <summary>Empty when no name is known or the driver has not given one.</summary>
    public string Name { get; init; } = "";
    public float BrakingStart { get; init; }
    public float Entry { get; init; }
    /// <summary>The slowest point.</summary>
    public float Apex { get; init; }
    /// <summary>Where the car is straight again and at full throttle.</summary>
    public float Exit { get; init; }
    public bool Left { get; init; }
    /// <summary>Total turn in degrees.</summary>
    public float Turn { get; init; }
    /// <summary>Speed at the slowest point in m/s on a normal lap.</summary>
    public float ApexSpeed { get; init; }

    public CornerSpeed Speed => ApexSpeed < 30.5f ? CornerSpeed.Slow : ApexSpeed < 47.2f ? CornerSpeed.Medium : CornerSpeed.Fast;
}

public enum PlaceKind : byte { Unknown, Turn, StraightAfterTurn, Share }

/// <summary>A place on the lap without any language: each language makes its own words from it.</summary>
/// <param name="Turn">Official turn number, 0 when the corners we found are not as many as <see cref="Model.TrackInfo.TurnCount"/>: then a number would be wrong.</param>
/// <param name="Name">The driver's own name for it, or empty.</param>
public readonly record struct Place(PlaceKind Kind, int Turn, string Name, float Fraction);

/// <summary>A stretch where speech disturbs least: load 0 or 1, after a corner, ending 1.5 s before the driver brakes.</summary>
/// <param name="StartsIn">Seconds until it begins, 0 when already in it.</param>
/// <param name="Seconds">How long it lasts from its start, or from now when already in it.</param>
public readonly record struct QuietStretch(float StartsIn, float Seconds)
{
    public static readonly QuietStretch Unknown = new(float.NaN, float.NaN);
}

/// <summary>A point of the track outline, metres from the first point; x to the east, y to the north.</summary>
public readonly record struct TrackPoint(float X, float Y);

/// <summary>
/// The track as the driver experiences it: corners, straights and shape, learned from clean laps and kept for next time.
/// It answers "where on the lap is this" and "is this a good moment to talk".
/// </summary>
public sealed class TrackModel(RaceState race) : RaceModule(race)
{
    /// <summary>Corners are known, from this session or an earlier one.</summary>
    public bool Ready { get; private set; }
    public IReadOnlyList<Corner> Corners { get; private set; } = [];
    /// <summary>The outline at 400 equal steps of the lap, empty until known.</summary>
    public IReadOnlyList<TrackPoint> Outline { get; private set; } = [];
    /// <summary>Track length in metres, NaN when unknown.</summary>
    public float Length => Info.Track.LengthMetres;

    /// <summary>What the player is doing now.</summary>
    public TrackZone Zone { get; private set; }
    /// <summary>Seconds until the player brakes for the next corner at the current speed; NaN when unknown.</summary>
    public float SecondsToBraking { get; private set; } = float.NaN;
    /// <summary>Seconds since the car was straight and at full throttle after the last corner; NaN in a corner.</summary>
    public float SecondsSinceExit { get; private set; } = float.NaN;
    /// <summary>
    /// 0 straight and steady, 1 flat out in a bend, 2 part throttle or turning, 3 braking, sliding or steering hard. Rises at
    /// once, falls after 0.3 s.
    /// </summary>
    public byte Load { get; private set; }
    /// <summary>Overlays keep still.</summary>
    public bool Busy => Load >= 2;

    /// <summary>The next stretch, on this lap or the next, in which speech of this length fits. Learned from clean laps.</summary>
    public QuietStretch NextQuiet(float seconds) => QuietStretch.Unknown;

    /// <summary>Lap fractions where cars leave the track for the pit lane and come back, seen from any car; NaN until then.</summary>
    public float PitEntry { get; private set; } = float.NaN;
    public float PitExit { get; private set; } = float.NaN;

    /// <summary>The corner this place belongs to (from its braking zone to its exit), or null on a straight.</summary>
    public Corner? CornerAt(float fraction) => null;

    /// <summary>The corner a time loss at this place belongs to: a slow exit costs on the following straight.</summary>
    public Corner? CornerBefore(float fraction) => null;

    /// <summary>What to call this place: a turn, the straight after it, or a share of the lap.</summary>
    public Place PlaceAt(float fraction) => new(PlaceKind.Unknown, 0, "", fraction);

    /// <summary>Gives a corner the driver's own name for it.</summary>
    public void Rename(int cornerNumber, string name)
    {
    }

    public override void Reset()
    {
    }

    public override void Update()
    {
    }
}
