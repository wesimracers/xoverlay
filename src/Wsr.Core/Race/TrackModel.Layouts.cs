using Wsr.Core.Model;

namespace Wsr.Core.Race;

/// <summary>
/// Some games have one name for several layouts of a circuit. All of them are kept: the length that the game tells finds the right one at the start, and among those of the same length the way that the driver
/// goes does. A map that does not fit to where the car points goes at once, and the one that fits comes, or the road is learned anew.
/// </summary>
public sealed partial class TrackModel
{
    /// <summary>Two metres more or less: another layout under the same name.</summary>
    private const float SameLength = 2;
    /// <summary>Of the points of a road so many may lead elsewhere than on another one, which is the same road all the same: a wall of tyres was moved, or a slow corner was measured badly.</summary>
    private const float MostOthers = 0.12f;
    /// <summary>45 degrees: nobody points so far off his road without a slide.</summary>
    private const float Elsewhere = MathF.PI / 4;
    /// <summary>Points of the road, a tenth of the lap, that he has passed lately. When a good part of them leads elsewhere it is another road.</summary>
    private const int Lately = TrackOutline.Points / 10;
    private const int TooMany = Lately * 2 / 5, MostLayouts = 12;
    /// <summary>The road of an earlier evening, null when there was none. What was learned tonight is this road, whatever anybody thinks.</summary>
    private IReadOnlyList<TrackPoint>? _kept;
    /// <summary>Where he was when his direction was taken the last time, in the games that tell it.</summary>
    private (float X, float Y) _was = (float.NaN, float.NaN);
    /// <summary>Where the car has gone at every point that he has passed on this evening, NaN where he was not yet.</summary>
    private readonly float[] _pointed = new float[TrackOutline.Points];
    private readonly bool[] _off = new bool[Lately];
    private int _passed, _lastPoint = -1;

    /// <summary>Goes up when the road that was shown was not this one: nobody may go on showing it.</summary>
    internal int Mistaken { get; private set; }

    private void ForgetWay()
    {
        Array.Fill(_pointed, float.NaN);
        Array.Clear(_off);
        (_passed, _lastPoint, _kept, _was) = (0, -1, null, (float.NaN, float.NaN));
    }

    /// <summary>Compares where the car goes with the road that is shown. Costs nothing between two points of it.</summary>
    private void Watch(PlayerSample player, in CarSample me)
    {
        const float slides = 0.25f;
        var point = (int)(Here * TrackOutline.Points) % TrackOutline.Points;
        if (point == _lastPoint) return;
        var isNext = _lastPoint >= 0 && (point - _lastPoint + TrackOutline.Points) % TrackOutline.Points <= 8;
        _lastPoint = point;
        var way = WayOf(player, me);
        if (!isNext || me.OnPitRoad || me.Spot != TrackSpot.OnTrack || !(player.Speed > Walking) || float.IsNaN(way) || Race.Driving.Sliding || MathF.Abs(player.SideSpeed) > slides * player.Speed) return;
        _pointed[point] = way;
        if (Outline.Count == 0 || !ReferenceEquals(Outline, _kept)) return;
        _off[_passed++ % Lately] = IsOff(way, _outline.DirectionAt(point / (float)TrackOutline.Points));
        if (_passed < Lately || _off.Count(static off => off) < TooMany) return;
        TakeOther();
    }

    /// <summary>
    /// Radians clockwise from north. The road is drawn from the places of the cars where a game tells them, and then his way between two of them is the only thing that surely fits to it. Elsewhere it is drawn from
    /// where he points. NaN when he has hardly moved since last time.
    /// </summary>
    private float WayOf(PlayerSample player, in CarSample me)
    {
        const float least = 3, farthest = 200;
        if (float.IsNaN(me.X)) return player.Heading;
        var (x, y) = (me.X - _was.X, me.Z - _was.Y);
        var far = MathF.Sqrt((x * x) + (y * y));
        if (far < least) return float.NaN;
        _was = (me.X, me.Z);
        return far < farthest ? MathF.Atan2(x, y) : float.NaN;
    }

    private static bool IsOff(float one, float other)
    {
        var apart = (one - other) / MathF.Tau;
        return MathF.Abs(apart - MathF.Round(apart)) * MathF.Tau > Elsewhere;
    }

    /// <summary>What is shown is another road. Everything that rests on it goes, and one that fits to all that he has driven tonight comes in its place.</summary>
    private void TakeOther()
    {
        var fits = Layouts().Find(known => Fits(known.Length) && FitsToWay(known));
        Wsr.Core.Util.Log.Info($"map: this is another layout of {Info.Track.Key} than the one that was kept, {(fits is null ? "so it is learned anew" : "and that one is known too")}");
        _outline.Reset();
        _lane.Reset();
        _dryRoad.Clear();
        _wetRoad.Clear();
        _laps.Clear();
        (_bends, _found, _fromLastTime, Corners, _kinks, _withKinks, _kinksOf, _read) = ([], [], [], [], [], [], default, []);
        (_restsOn, Ready, _recalled, _isRead) = (0, false, false, false);
        Array.Clear(_off);
        (_passed, _kept) = (0, null);
        Mistaken++;
        Version++;
        if (fits is not null) Recall(fits);
        NameAndTime();
    }

    private bool Fits(float length) => MathF.Abs(length - Length) < SameLength;

    /// <summary>Hardly any point that he has passed leads elsewhere on it.</summary>
    private bool FitsToWay(TrackDocument known)
    {
        var directions = DirectionsOf(known);
        if (directions.Length == 0) return false;
        var (seen, off) = (0, 0);
        for (var i = 0; i < _pointed.Length; i++)
        {
            if (float.IsNaN(_pointed[i])) continue;
            seen++;
            if (IsOff(_pointed[i], directions[i])) off++;
        }
        return seen >= Lately / 2 && off <= seen * MostOthers;
    }

    private static float[] DirectionsOf(TrackDocument known)
    {
        if (known.Shape is not { Count: 2 * TrackOutline.Points } shape) return [];
        var road = new TrackOutline();
        road.Take([.. Enumerable.Range(0, TrackOutline.Points).Select(i => new TrackPoint(shape[i], shape[TrackOutline.Points + i]))]);
        return [.. Enumerable.Range(0, TrackOutline.Points).Select(i => road.DirectionAt(i / (float)TrackOutline.Points))];
    }

    /// <summary>One layout, whichever of the two was measured better.</summary>
    private static bool AreSame(TrackDocument one, TrackDocument other)
    {
        if (!(MathF.Abs(one.Length - other.Length) < SameLength)) return false;
        float[] first = DirectionsOf(one), second = DirectionsOf(other);
        // Of one of them nobody knows more than its length.
        if (first.Length == 0 || second.Length == 0) return true;
        return first.Zip(second).Count(static pair => IsOff(pair.First, pair.Second)) <= TrackOutline.Points * MostOthers;
    }

    private static bool IsWhole(TrackDocument? known) => known is { Corners: not null, Shape: not null, PitLines: not null };

    /// <summary>All that is kept under this name, the one of last time first.</summary>
    private List<TrackDocument> Layouts()
    {
        var all = new List<TrackDocument>();
        if (Race.Knowledge.Load(KeyOf("track"), TrackJson.Default.TrackDocument) is { } last && IsWhole(last)) all.Add(last);
        all.AddRange((Race.Knowledge.Load(KeyOf("layouts"), TrackJson.Default.LayoutsDocument)?.Others ?? []).Where(IsWhole));
        return all;
    }

    /// <summary>The one that is stored now takes the place of the one of last time. When that was another layout it goes to the others instead of being lost.</summary>
    private void KeepOthers(TrackDocument now)
    {
        var kept = Race.Knowledge.Load(KeyOf("layouts"), TrackJson.Default.LayoutsDocument)?.Others ?? [];
        List<TrackDocument> others = [];
        foreach (var known in Layouts())
            if (!AreSame(known, now) && !others.Exists(other => AreSame(other, known))) others.Add(known);
        if (others.Count > MostLayouts) others.RemoveRange(MostLayouts, others.Count - MostLayouts);
        if (others.Count == kept.Count && others.Zip(kept).All(static pair => pair.First.Length == pair.Second.Length && pair.First.Laps == pair.Second.Laps && pair.First.Shape.SequenceEqual(pair.Second.Shape))) return;
        Race.Knowledge.Save(KeyOf("layouts"), new LayoutsDocument(others) { GameBuild = Info.GameBuild }, TrackJson.Default.LayoutsDocument);
    }
}
