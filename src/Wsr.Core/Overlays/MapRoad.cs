using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The road of a map in pixels: a smooth curve through the points of the outline, turned and fitted into the window, and the room beside it for numbers and signs. Worked
/// out again only for another outline, another size or other turns.
/// </summary>
internal sealed class MapRoad
{
    /// <summary>Pixels. Points of the curve that lie no farther from a straight line are left out, and so close it is looked at when something stands beside it.</summary>
    private const float Straight = 0.05f, Dense = 2;
    /// <summary>Pixels that stay free at the edges of the window.</summary>
    private const int Edge = 2;
    /// <summary>Share of the lap: so close to the middle of a turn its number is right, however short the turn is.</summary>
    private const float SamePlace = 0.01f;
    /// <summary>Pixels. A road that lies no farther from the one that is shown looks the same, and one that lies farther than that is no better measured one, but another track.</summary>
    private const float SameRoad = 0.6f, OtherRoad = 15;
    private IReadOnlyList<TrackPoint> _outline = [];
    private (int Width, int Height, string Turned, float Margin) _room;
    /// <summary>The points of the outline, and those of a newer one.</summary>
    private float[] _x = [], _y = [], _newX = [], _newY = [];
    /// <summary>The curve through them: all of it close together, and the few points that are needed to paint it, each with its place on the lap.</summary>
    private float[] _dense = [], _line = [], _places = [], _piece = [];
    private int _denseCount, _count;
    /// <summary>The turns that have a number, where they are on the lap, and where that is in the window.</summary>
    private readonly List<(int Turn, float Place)> _turns = new(32), _before = new(32);
    private readonly List<(float X, float Y)> _apexes = new(32);
    private readonly List<Stand> _beside = new(48);
    /// <summary>The numbers as they stood in this window before, on a road that was measured less well.</summary>
    private readonly List<Stand> _stood = new(32);
    /// <summary>So many of them are numbers, the rest are signs; -1 when all have to find their place anew. The next sign that is asked for.</summary>
    private int _numbers, _next;

    /// <summary>Something that stands beside the road, with half of its size.</summary>
    /// <param name="Turn">Its number, 0 for a sign.</param>
    public readonly record struct Stand(int Turn, float Place, float X, float Y, float HalfWidth, float HalfHeight);

    /// <summary>The numbers that have found their place.</summary>
    public ReadOnlySpan<Stand> Numbers => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_beside)[..Math.Max(0, _numbers)];

    /// <summary>The whole road, closed: x and y in turn.</summary>
    public ReadOnlySpan<float> Line => _line.AsSpan(0, 2 * _count);

    // ---- the curve ----

    /// <summary>
    /// Turns and scales the outline into the window. With every lap it is measured a little better: as long as nobody would see a difference, all stays as it is.
    /// </summary>
    /// <param name="margin">Pixels between the road and the edges.</param>
    public void Fit(IReadOnlyList<TrackPoint> outline, int width, int height, string turned, float margin)
    {
        var room = (width, height, turned, margin);
        if (ReferenceEquals(outline, _outline) && room == _room) return;
        var isRoom = room == _room;
        (_outline, _room) = (outline, room);
        var count = outline.Count;
        if (_newX.Length != count) (_newX, _newY) = (new float[count], new float[count]);
        var (wide, high) = (Math.Max(8f, width - (2 * margin)), Math.Max(8f, height - (2 * margin)));
        var scale = Turn(turned == "fit" ? 0 : int.Parse(turned), wide, high);
        if (turned == "fit" && Turn(90, wide, high) is var other)
        {
            // North stays up unless the other way makes a real difference.
            if (other > scale * 1.15f) scale = other;
            else Turn(0, wide, high);
        }
        for (var i = 0; i < count; i++) (_newX[i], _newY[i]) = ((width / 2f) + (_newX[i] * scale), (height / 2f) + (_newY[i] * scale));
        var moved = isRoom ? Moved() : 0;
        if (isRoom && moved <= SameRoad) return;
        (_x, _y, _newX, _newY) = (_newX, _newY, _x, _y);
        Lay();
        Forget();
        if (!isRoom || moved > OtherRoad) _stood.Clear();
        if (moved > OtherRoad) _turns.Clear();
    }

    /// <summary>The farthest way in pixels from a point of the road that is shown to the same one of the new road.</summary>
    private float Moved()
    {
        var farthest = _x.Length == _newX.Length ? 0 : float.MaxValue;
        for (var i = 0; i < _x.Length && farthest < float.MaxValue; i++) farthest = Math.Max(farthest, Math.Max(Math.Abs(_x[i] - _newX[i]), Math.Abs(_y[i] - _newY[i])));
        return farthest;
    }

    /// <summary>What stood beside the road has to find its place anew.</summary>
    private void Forget()
    {
        if (_numbers > 0)
        {
            _stood.Clear();
            for (var i = 0; i < _numbers; i++) _stood.Add(_beside[i]);
        }
        _beside.Clear();
        (_numbers, _next) = (-1, 0);
    }

    /// <summary>Writes the outline in metres, turned clockwise and with its middle at 0. Returns the scale at which it fills the room.</summary>
    private float Turn(int degrees, float width, float height)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        float left = float.MaxValue, right = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
        for (var i = 0; i < _newX.Length; i++)
        {
            var (x, y) = _outline[i];
            // North is up, and pixels count downwards.
            (_newX[i], _newY[i]) = ((x * cos) + (y * sin), (x * sin) - (y * cos));
            (left, right, top, bottom) = (Math.Min(left, _newX[i]), Math.Max(right, _newX[i]), Math.Min(top, _newY[i]), Math.Max(bottom, _newY[i]));
        }
        for (var i = 0; i < _newX.Length; i++) (_newX[i], _newY[i]) = (_newX[i] - ((left + right) / 2), _newY[i] - ((top + bottom) / 2));
        return Math.Min(width / Math.Max(1, right - left), height / Math.Max(1, bottom - top));
    }

    /// <summary>Lays the curve through the points: dense enough to look round, and without what a straight line says as well.</summary>
    private void Lay()
    {
        const int most = 16;
        var count = _x.Length;
        if (_dense.Length < 2 * ((count * most) + 1)) (_dense, _line, _places) = (new float[2 * ((count * most) + 1)], new float[2 * ((count * most) + 1)], new float[(count * most) + 1]);
        _denseCount = 0;
        for (var i = 0; i < count; i++)
        {
            var next = (i + 1) % count;
            var pieces = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(((_x[next] - _x[i]) * (_x[next] - _x[i])) + ((_y[next] - _y[i]) * (_y[next] - _y[i]))) / Dense), 1, most);
            for (var piece = 0; piece < pieces; piece++)
            {
                var place = (i + (piece / (float)pieces)) / count;
                (_dense[2 * _denseCount], _dense[(2 * _denseCount) + 1]) = At(place);
                _places[_denseCount++] = place;
            }
        }
        (_dense[2 * _denseCount], _dense[(2 * _denseCount) + 1], _places[_denseCount]) = (_dense[0], _dense[1], 1);
        _count = 0;
        for (var from = 0; ; )
        {
            (_line[2 * _count], _line[(2 * _count) + 1], _places[_count]) = (_dense[2 * from], _dense[(2 * from) + 1], _places[from]);
            _count++;
            if (from == _denseCount) break;
            var to = from + 1;
            while (to < _denseCount && IsStraight(from, to + 1)) to++;
            from = to;
        }
    }

    private bool IsStraight(int from, int to)
    {
        for (var i = from + 1; i < to; i++)
            if (Drawing.Surface.Distance(_dense[2 * i], _dense[(2 * i) + 1], _dense[2 * from], _dense[(2 * from) + 1], _dense[2 * to], _dense[(2 * to) + 1]) > Straight) return false;
        return true;
    }

    /// <summary>Where a place of the lap is in the window: on the curve that goes through all points of the outline without a corner.</summary>
    public (float X, float Y) At(float place)
    {
        var count = _x.Length;
        var at = LapPlace.Within(place) * count;
        var (i, t) = ((int)at % count, at - MathF.Floor(at));
        var (before, next, after) = ((i + count - 1) % count, (i + 1) % count, (i + 2) % count);
        return (TrackOutline.Between(_x[before], _x[i], _x[next], _x[after], t), TrackOutline.Between(_y[before], _y[i], _y[next], _y[after], t));
    }

    /// <summary>Which way is to the right of the road here, as seen by who drives on it. A pixel long.</summary>
    public (float X, float Y) Right(float place)
    {
        var ((x0, y0), (x1, y1)) = (At(place - 0.006f), At(place + 0.006f));
        var (dx, dy) = (x1 - x0, y1 - y0);
        var length = MathF.Sqrt((dx * dx) + (dy * dy));
        return length < 0.01f ? (0, 0) : (-dy / length, dx / length);
    }

    /// <summary>A part of the road from one place to another in driving direction: x and y in turn. Good until the next one is asked for.</summary>
    public ReadOnlySpan<float> Part(float from, float to)
    {
        if (to <= from) to += 1;
        if (_piece.Length < (4 * _count) + 4) _piece = new float[(4 * _count) + 4];
        var used = 0;
        Add(At(from));
        for (var lap = 0; lap < 2; lap++)
            for (var i = 0; i < _count - 1; i++)
                if (lap + _places[i] > from && lap + _places[i] < to) Add((_line[2 * i], _line[(2 * i) + 1]));
        Add(At(to));
        return _piece.AsSpan(0, used);

        void Add((float X, float Y) point) => (_piece[used++], _piece[used++]) = point;
    }

    // ---- beside the road ----

    /// <summary>
    /// Every turn gets its number once, on its outside where there is room, or else on its inside. They stay where they are until the turns are really others: with every lap
    /// the corners are measured anew, and nobody wants to see numbers walk.
    /// </summary>
    /// <param name="font">Of the numbers.</param>
    /// <param name="gap">Pixels between the middle of the road and a number: no car that drives past covers it.</param>
    public void PlaceNumbers(IReadOnlyList<Corner> corners, Drawing.SizedFont font, float gap)
    {
        var (count, isSame) = (0, _numbers >= 0);
        for (var i = 0; i < corners.Count && isSame; i++)
        {
            if (!IsMain(corners, i)) continue;
            isSame = count < _turns.Count && _turns[count].Turn == corners[i].Official && Bend(corners, _turns[count]) is not null;
            count++;
        }
        if (isSame && count == _turns.Count) return;
        _before.Clear();
        _before.AddRange(_turns);
        _turns.Clear();
        _apexes.Clear();
        Forget();
        for (var i = 0; i < corners.Count; i++)
        {
            if (!IsMain(corners, i)) continue;
            // Another one has changed: those that are right stay where they are.
            var number = (Turn: corners[i].Official, Place: corners[i].Apex);
            foreach (var before in _before)
                if (before.Turn == number.Turn && Bend(corners, before) is not null) number = before;
            _turns.Add(number);
            _apexes.Add(At(number.Place));
        }
        Span<char> buffer = stackalloc char[8];
        for (var i = 0; i < _turns.Count; i++)
        {
            var (turn, place) = _turns[i];
            TryStand(turn, place, Bend(corners, _turns[i])!.Left, (font.Measure(Format.Whole(buffer, turn)) / 2) + 1, (font.CapHeight / 2f) + 1, gap, _apexes[i], out _);
        }
        _numbers = _beside.Count;
    }

    /// <summary>
    /// The bend of this turn where its number stands, null when none is there any more. The tightest and the slowest place of a long bend can be far from each other: the number is
    /// right anywhere in it, as long as no other turn is nearer.
    /// </summary>
    private static Corner? Bend(IReadOnlyList<Corner> corners, (int Turn, float Place) number)
    {
        Corner? nearest = null;
        for (var i = 0; i < corners.Count; i++)
            if (corners[i].Official > 0 && (nearest is null || LapPlace.Apart(corners[i].Apex, number.Place) < LapPlace.Apart(nearest.Apex, number.Place))) nearest = corners[i];
        return nearest?.Official == number.Turn && (LapPlace.Apart(nearest.Apex, number.Place) < SamePlace || LapPlace.Ahead(nearest.Entry, number.Place) <= LapPlace.Ahead(nearest.Entry, nearest.Exit)) ? nearest : null;
    }

    /// <summary>One turn for everybody can be two or three bends of ours: the largest of them has the number.</summary>
    public static bool IsMain(IReadOnlyList<Corner> corners, int i)
    {
        if (corners[i].Official <= 0) return false;
        for (var other = 0; other < corners.Count; other++)
            if (other != i && corners[other].Official == corners[i].Official && (corners[other].Turn > corners[i].Turn || (corners[other].Turn == corners[i].Turn && other < i))) return false;
        return true;
    }

    /// <summary>From here on the signs are asked for one after the other. As long as they are the same ones they stay where they are.</summary>
    public void BeginSigns() => _next = _numbers;

    /// <summary>Where a sign for this place stands: beside the road, or on it where there is no room.</summary>
    public (float X, float Y) Sign(float place, float half, float gap)
    {
        if (_next < _beside.Count && _beside[_next].Place == place) return (_beside[_next].X, _beside[_next++].Y);
        _beside.RemoveRange(_next, _beside.Count - _next);
        if (!TryStand(0, place, right: true, half, half, gap, of: null, out var at)) _beside.Add(new Stand(0, place, at.X, at.Y, half, half));
        _next++;
        return at;
    }

    /// <summary>
    /// Finds room beside the road where it covers neither the road nor another number, and keeps it: close to its place, straight beside it, on the wanted side, and a number not
    /// nearer to another turn than to its own. One that has stood there before does not hop over to a place that is only a little better.
    /// </summary>
    /// <param name="of">The place in the window of the turn whose number it is.</param>
    private bool TryStand(int turn, float place, bool right, float halfWidth, float halfHeight, float gap, (float X, float Y)? of, out (float X, float Y) at)
    {
        const float step = 0.35f, otherSide = 2.5f, atAnother = 8;
        var (middle, away) = (At(place), Right(place));
        if (!right) away = (-away.X, -away.Y);
        (float X, float Y)? before = null;
        foreach (ref readonly var stood in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stood))
            if (turn > 0 && stood.Turn == turn) before = (stood.X, stood.Y);
        (at, var least) = (middle, float.MaxValue);
        for (var side = 0; side < 2; side++, away = (-away.X, -away.Y))
        {
            for (var farther = 0; farther < 5; farther++)
            {
                for (var angle = -3; angle <= 3; angle++)
                {
                    var cost = (side * otherSide) + farther + (Math.Abs(angle) * 0.5f);
                    if (cost >= least) continue;
                    var (sin, cos) = MathF.SinCos(angle * step);
                    var (x, y) = ((away.X * cos) - (away.Y * sin), (away.X * sin) + (away.Y * cos));
                    // So far from the road that its nearest side keeps the distance.
                    var far = gap + (MathF.Abs(x) * halfWidth) + (MathF.Abs(y) * halfHeight) + (farther * halfHeight * 0.6f);
                    (x, y) = (middle.X + (x * far), middle.Y + (y * far));
                    if (of is { } own && IsAtAnother(x, y, own)) cost += atAnother;
                    if (before is { } old) cost += Math.Min(3, (MathF.Abs(old.X - x) + MathF.Abs(old.Y - y)) / (2 * halfHeight));
                    if (cost >= least || !IsFree(x, y, halfWidth, halfHeight, gap)) continue;
                    (at, least) = ((x, y), cost);
                }
            }
        }
        if (least == float.MaxValue) return false;
        _beside.Add(new Stand(turn, place, at.X, at.Y, halfWidth, halfHeight));
        return true;
    }

    /// <summary>Whoever looks there would take it for the number of another turn.</summary>
    private bool IsAtAnother(float x, float y, (float X, float Y) own)
    {
        var far = Square(own);
        foreach (var apex in _apexes)
            if (apex != own && Square(apex) < far) return true;
        return false;

        float Square((float X, float Y) one) => ((one.X - x) * (one.X - x)) + ((one.Y - y) * (one.Y - y));
    }

    private bool IsFree(float x, float y, float halfWidth, float halfHeight, float gap)
    {
        if (x < halfWidth + Edge || y < halfHeight + Edge || x > _room.Width - halfWidth - Edge || y > _room.Height - halfHeight - Edge) return false;
        foreach (var other in _beside)
            if (Math.Abs(other.X - x) < halfWidth + other.HalfWidth + 1 && Math.Abs(other.Y - y) < halfHeight + other.HalfHeight + 1) return false;
        var near = gap * gap * 0.98f;
        for (var i = 0; i < _denseCount; i++)
        {
            var (dx, dy) = (Math.Max(0, Math.Abs(_dense[2 * i] - x) - halfWidth), Math.Max(0, Math.Abs(_dense[(2 * i) + 1] - y) - halfHeight));
            if ((dx * dx) + (dy * dy) < near) return false;
        }
        return true;
    }
}
