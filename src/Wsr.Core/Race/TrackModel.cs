using Wsr.Core.Model;
using Wsr.Core.Util;

namespace Wsr.Core.Race;

public enum TrackZone : byte { Unknown, Straight, Braking, Corner, Exit, PitLane }

public enum CornerSpeed : byte { Slow, Medium, Fast }

/// <summary>A corner found from the driver's own laps. Positions are lap fractions.</summary>
public sealed record Corner
{
    /// <summary>From 1 in driving order. Our own count: to show or say it use <see cref="Official"/> or <see cref="TrackModel.PlaceAt"/>.</summary>
    public int Number { get; init; }
    /// <summary>
    /// The number to show and to say, the same everywhere in the app. It comes from our list of circuits; for a track that is not on it from counting, and then it can differ from
    /// what others say. 0 only for a bend that the circuit itself, or the count of the game, leaves out. The two halves of one turn have the same.
    /// </summary>
    public int Official { get; init; }
    /// <summary>Empty when no name is known.</summary>
    public string Name { get; init; } = "";
    /// <summary>What the driver calls it himself, exactly as he has written it. It comes before number and name; empty when he has given none.</summary>
    public string Own { get; init; } = "";
    /// <summary>The name to say instead of a number, empty when it has only that or nothing at all.</summary>
    public string Called => Own.Length > 0 && OwnText.TurnIn(Own) == 0 ? Own : Official > 0 ? "" : Name;
    /// <summary>Where the driver brakes, or lifts when he does not brake; the entry when he does neither.</summary>
    public float BrakingStart { get; init; }
    public float Entry { get; init; }
    /// <summary>The slowest point; where the driver does not slow down, the tightest.</summary>
    public float Apex { get; init; }
    /// <summary>Where the car is straight again and at full throttle.</summary>
    public float Exit { get; init; }
    public bool Left { get; init; }
    /// <summary>Total turn in degrees.</summary>
    public float Turn { get; init; }
    /// <summary>Speed at the slowest point in m/s on a normal lap.</summary>
    public float ApexSpeed { get; init; }
    /// <summary>The driver brakes or lifts for it; false = flat out.</summary>
    public bool Slows { get; init; }

    public CornerSpeed Speed => SpeedOf(ApexSpeed);

    internal static CornerSpeed SpeedOf(float metresPerSecond) => metresPerSecond < 30.5f ? CornerSpeed.Slow : metresPerSecond < 47.2f ? CornerSpeed.Medium : CornerSpeed.Fast;
}

public enum PlaceKind : byte { Unknown, Turn, StraightAfterTurn, Share, FirstCorner, LastCorner }

/// <summary>A place on the lap without any language: each language makes its own words from it.</summary>
/// <param name="Turn">Official turn number, 0 when none is certain: then it has a name, or the place is only a share of the lap.</param>
/// <param name="Name">What the driver calls it himself, or without a number the name everybody uses. Empty when there is neither.</param>
public readonly record struct Place(PlaceKind Kind, int Turn, string Name, float Fraction)
{
    /// <summary>It has a number or a name, or everybody knows which one it is. "At sixty percent of the lap" helps nobody at the wheel.</summary>
    public bool HasName() => Kind is not (PlaceKind.Unknown or PlaceKind.Share);
}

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
/// It answers "where on the lap is this" and "is this a good moment to talk". On a track nobody has seen yet the first lap
/// gives a draft; after two clean laps the corners are fixed, and nothing moves any more while the driver is in the car.
/// </summary>
public sealed partial class TrackModel(RaceState race) : RaceModule(race)
{
    /// <summary>From this load on the driver is busy.</summary>
    internal const byte BusyFrom = 2;
    /// <summary>m/s. A slower car is not driving round the track.</summary>
    private const float Walking = 10;
    private readonly TrackOutline _outline = new();
    private readonly TrackPitLane _lane = new();
    private readonly TrackEffort _effort = new();
    private bool _wet;

    /// <summary>Corners are known, from this session or an earlier one. Until then <see cref="Corners"/> is empty, or a draft: from the shape of the road, or from the first lap.</summary>
    public bool Ready { get; private set; }
    public IReadOnlyList<Corner> Corners { get; private set; } = [];
    /// <summary>The same, and the kinks that the circuit counts as well although nobody lifts for them: whoever knows the track misses their numbers on a map.</summary>
    public IReadOnlyList<Corner> Turns => _kinks.Length > 0 ? _withKinks : Corners;
    /// <summary>The outline at 400 equal steps of the lap, empty until known.</summary>
    public IReadOnlyList<TrackPoint> Outline => _outline.Shape;
    /// <summary>Track length in metres, NaN when unknown.</summary>
    public float Length => Info.Track.LengthMetres;
    /// <summary>The same, with a usual length as long as nobody knows it: good enough to tell near from far.</summary>
    internal float AboutLength => Length > 0 ? Length : 5000;

    /// <summary>What the player is doing now.</summary>
    public TrackZone Zone => _effort.Zone;
    /// <summary>Seconds until the player brakes for the next corner at the current speed, 0 where he should be braking; NaN when unknown.</summary>
    public float SecondsToBraking { get; private set; } = float.NaN;
    /// <summary>Seconds since the car was straight and at full throttle after the last corner; NaN in a corner.</summary>
    public float SecondsSinceExit => _effort.SecondsSinceExit;
    /// <summary>
    /// 0 straight and steady, 1 flat out in a bend, 2 part throttle or turning, 3 braking, sliding or steering hard. Rises at
    /// once, falls after 0.3 s.
    /// </summary>
    public byte Load => _effort.Load;
    /// <summary>Overlays keep still.</summary>
    public bool Busy => Load >= BusyFrom;

    /// <summary>The player's own car over the last lap and more.</summary>
    internal TrackTrace Trace { get; } = new();
    /// <summary>Lap fraction of the player at this very moment, also between two measurements of the game. NaN when he does not drive.</summary>
    internal float Here { get; private set; } = float.NaN;
    /// <summary>Goes up when the corners are not the same ones any more.</summary>
    internal int Version { get; private set; }
    /// <summary>A normal lap of the driver in this car and this weather, null until he has driven one.</summary>
    internal TrackPace? Pace => RoadNow.Pace;
    /// <summary>The hardest side force of a normal lap in m/s2.</summary>
    internal float HardestForce => _effort.HardestForce;

    /// <summary>The next stretch, on this lap or the next, in which speech of this length fits. Learned from clean laps.</summary>
    public QuietStretch NextQuiet(float seconds) => LooksAhead(out var pace, out var slower, out var earlier) ? pace.NextCalm(Here, seconds, Busy, slower, earlier) : QuietStretch.Unknown;

    /// <summary>The stretch right before this place, when speech of this length fits in it, see <see cref="NextQuiet"/>.</summary>
    public QuietStretch LastQuiet(float before, float seconds) => LooksAhead(out var pace, out var slower, out var earlier) ? pace.LastCalm(Here, before, seconds, Busy, slower, earlier) : QuietStretch.Unknown;

    /// <summary>Lap fractions where cars leave the track for the pit lane and come back, seen from any car; NaN until then.</summary>
    public float PitEntry => _lane.Entry;
    public float PitExit => _lane.Exit;

    /// <summary>
    /// Share of the lap from the driver to the pit entry, below 0 when it is behind him. Until the first car has shown where it is, some way before
    /// the line: a call that comes early costs nothing, one that comes late a lap.
    /// </summary>
    public float WayToPits => (PitEntry is >= 0 and var seen ? seen : 0.9f) - Frame.PlayerCar.LapFraction;

    /// <summary>Which way the track goes here, radians clockwise from north: for wind and sun. NaN until the outline is known.</summary>
    public float DirectionAt(float fraction) => _outline.DirectionAt(fraction);

    /// <summary>The corner this place belongs to (from its braking zone to its exit), or null on a straight.</summary>
    public Corner? CornerAt(float fraction) => At(Corners, fraction);

    private static Corner? At(IReadOnlyList<Corner> corners, float fraction)
    {
        for (var i = 0; i < corners.Count; i++)
            if (LapPlace.Ahead(corners[i].BrakingStart, fraction) <= LapPlace.Ahead(corners[i].BrakingStart, corners[i].Exit)) return corners[i];
        return null;
    }

    /// <summary>The corner a time loss at this place belongs to: a slow exit costs on the following straight.</summary>
    public Corner? CornerBefore(float fraction) => Before(Corners, fraction);

    private static Corner? Before(IReadOnlyList<Corner> corners, float fraction)
    {
        if (At(corners, fraction) is { } here) return here;
        Corner? last = null;
        for (var i = 0; i < corners.Count; i++)
            if (last is null || LapPlace.Ahead(corners[i].Exit, fraction) < LapPlace.Ahead(last.Exit, fraction)) last = corners[i];
        return last;
    }

    /// <summary>What to call this place: a turn, the straight after it, or a share of the lap.</summary>
    public Place PlaceAt(float fraction)
    {
        if (float.IsNaN(fraction)) return new Place(PlaceKind.Unknown, 0, "", fraction);
        var corner = Before(Turns, fraction);
        // A bend without a number lies behind one that has one: "after turn four" says where it is.
        for (var i = 0; i < Turns.Count && corner is { Official: 0, Own: "" }; i++) corner = Before(Turns, corner.BrakingStart - 0.0001f);
        if (corner is null or { Official: 0, Own: "" }) return new Place(PlaceKind.Share, 0, "", fraction);
        return new Place(ReferenceEquals(corner, At(Turns, fraction)) ? PlaceKind.Turn : PlaceKind.StraightAfterTurn, corner.Official, corner.Called, fraction);
    }

    /// <summary>Where an order counts, see <see cref="OrderWhen.AtTurn"/>.</summary>
    public Place PlaceOf(Order order) => order.Value < 1 ? PlaceAt(order.Value) : PlaceOf((int)order.Value);

    /// <summary>The place of the corner with this official number. Without such a corner it is the number alone.</summary>
    public Place PlaceOf(int turn) => CornerWith(turn) is { } corner ? PlaceAt(corner.Apex) : new Place(PlaceKind.Turn, turn, "", float.NaN);

    /// <summary>The corner with this official number, null when there is none. One long turn can be two corners of ours: then the first of them.</summary>
    public Corner? CornerWith(int turn)
    {
        // Asked on every frame: "foreach" over a list that is only known as one would cost memory.
        for (var i = 0; i < Turns.Count; i++)
            if (Turns[i].Official == turn) return Turns[i];
        return null;
    }

    /// <summary>
    /// What to call this corner of our own count. Without number and name it can still be the first or the last one of the lap: when no bend at all lies between it and the line, and
    /// most of the corners were found.
    /// </summary>
    public Place PlaceOfCorner(int number)
    {
        // Metres from the braking to the slowest point: longer, and several corners were taken for one.
        const float one = 400;
        for (var i = 0; i < Corners.Count; i++)
        {
            if (Corners[i] is not { } corner || corner.Number != number) continue;
            var place = PlaceAt(corner.Apex);
            if (place.HasName() || !corner.Slows || !(LapPlace.Ahead(corner.BrakingStart, corner.Apex) * Length < one) || !KnowsMost()) return place;
            return i == Corners.Count - 1 ? place with { Kind = PlaceKind.LastCorner } : i == 0 ? place with { Kind = PlaceKind.FirstCorner } : place;
        }
        return default;
    }

    /// <summary>
    /// Of the turns that the game counts, or that stand on our list of this circuit. A recording with few readings shows only the slowest ones: there the last one that was found can
    /// lie in the middle of the lap, and what he loses "in a corner" may be lost in one of those behind it.
    /// </summary>
    public bool KnowsMost()
    {
        const float most = 2 / 3f;
        var listed = 0;
        foreach (var turn in _turns) if (!turn.Easy) listed++;
        return Corners.Count >= Math.Max(Info.Track.TurnCount, listed) * most;
    }

    public override void Forget(int car)
    {
        _lane.Forget(car);
        _outline.Forget(car);
    }

    public override void Update()
    {
        WatchField();
        TakeLaps();
        var player = Frame.Player;
        if (Race.Me < 0 || !player.Driving || !Frame.PlayerCar.InWorld)
        {
            if (!float.IsNaN(Here)) Trace.Break();
            _effort.Rest();
            (Here, SecondsToBraking) = (float.NaN, float.NaN);
            return;
        }
        ref readonly var me = ref Frame.PlayerCar;
        // LMU and rFactor 2 may measure the place five times a second, the speed much more often.
        var late = Length > 0 ? (float)Math.Clamp(Frame.SessionTime - me.SeenAt, 0, 1) * player.Speed / Length : 0;
        Here = LapPlace.Within(me.LapFraction + (late > 0 ? late : 0));
        var rolls = Race.Session.Neutralised || Race.OnlyRolls;
        _effort.Feel(player, Race.Now, me.OnPitRoad, me.OnPitRoad || rolls, Race.Driving.Sliding);
        if (IsWet != _wet)
        {
            _wet = !_wet;
            NameAndTime();
        }
        if (Length > 0)
        {
            Watch(player, me);
        // if (Length > 0) Record(player, me, rolls);  // 261229-190633 CLA
            Record(player, me, rolls);  // 261229-190633 CLA
        }
        SecondsToBraking = !LooksAhead(out var pace, out var slower, out var earlier) ? float.NaN : Zone == TrackZone.Braking ? 0 : Math.Max(0, (pace.ToBraking(Here) * slower) - earlier);
    }

    internal bool IsWet => Wet(Frame.Weather.Wetness, Race.Me >= 0 ? Frame.PlayerCar.Tyre : TyreMark.Unknown);

    /// <summary>A wet track or wet tyres: the driver brakes elsewhere then, and the tyres grip otherwise.</summary>
    internal static bool Wet(int wetness, char tyre) => wetness >= WeatherSample.WetFrom || TyreMark.KindOf(tyre) == TyreKind.Wet;

    private void WatchField()
    {
        for (var car = 0; car < Frame.CarCount; car++)
        {
            ref readonly var sample = ref Frame.Cars[car];
            if (!sample.InWorld || !(Length > 0)) continue;
            _lane.Note(car, sample, Length);
            _outline.Note(car, sample);
        }
        _outline.Look(Race.Now);
        if (!ReferenceEquals(_read, Outline) && (_bends.Count == 0 || _isRead) && Length > 0) ReadShape();
    }

    /// <summary>What a normal lap says about the next seconds. Not in the pit lane and not for a car that stands: there the normal lap means nothing.</summary>
    /// <param name="slower">How much more slowly the car goes at this moment than on the normal lap at the same place.</param>
    /// <param name="earlier">Seconds to be careful: a normal lap in the dry says little about where he brakes in the rain.</param>
    private bool LooksAhead(out TrackPace pace, out float slower, out float earlier)
    {
        pace = (RoadNow.Pace ?? (_wet ? _dryRoad : _wetRoad).Pace)!;
        (slower, earlier) = (1, RoadNow.Pace is null ? 1 : 0);
        if (pace is null || float.IsNaN(Here) || Frame.PlayerCar.OnPitRoad || !(Frame.Player.Speed > Walking)) return false;
        slower = Math.Clamp(pace.SpeedAt(Here) / Frame.Player.Speed, 0.8f, 3);
        return true;
    }
}
