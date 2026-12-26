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
    /// <summary>So often the numbers look for room all together. Nearly always once is enough.</summary>
    private const int Rounds = 5;
    /// <summary>How bad is a place where a number would be taken for that of another turn, and how bad is none at all?</summary>
    private const float AtAnother = 8, Nowhere = 25;
    private IReadOnlyList<TrackPoint> _outline = [];
    private (int Width, int Height, string Turned, float Margin) _room;
    /// <summary>The points of the outline, and those of a newer one.</summary>
    private float[] _x = [], _y = [], _newX = [], _newY = [];
    /// <summary>The curve through them: all of it close together, each point with its place on the lap and the turn whose number stands beside it, -1 for none.</summary>
    private (float X, float Y, float Place, int Turn)[] _dense = [];
    /// <summary>The few points that are needed to paint it, and their places on the lap.</summary>
    private float[] _line = [], _places = [], _piece = [];
    private int _denseCount, _count;
    private readonly List<Numbered> _turns = new(32), _before = new(32);
    /// <summary>Whose numbers stand there.</summary>
    private IReadOnlyList<Corner>? _corners;
    /// <summary>In which order they look for room. / The piece of road around the place that is looked at.</summary>
    private readonly List<int> _order = new(32);
    private readonly List<(float X, float Y, float Place, int Turn)> _near = new(256);
    private readonly List<Stand> _beside = new(48), _best = new(48);
    /// <summary>The numbers as they stood in this window before, on a road that was measured less well.</summary>
    private readonly List<Stand> _stood = new(32);
    /// <summary>So many of them are numbers, the rest are signs; -1 when all have to find their place anew. The next sign that is asked for.</summary>
    private int _numbers, _next;

    /// <summary>A turn that has a number.</summary>
    /// <param name="Place">On the lap: there the number belongs.</param>
    /// <param name="Middle">The point of the road at this place, and how many before and behind it are the road of this turn.</param>
    private readonly record struct Numbered(int Turn, float Place, Corner Bend, int Middle = 0, int Back = 0, int On = 0);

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
        if (_dense.Length < (count * most) + 1) (_dense, _line, _places) = (new (float, float, float, int)[(count * most) + 1], new float[2 * ((count * most) + 1)], new float[(count * most) + 1]);
        _denseCount = 0;
        for (var i = 0; i < count; i++)
        {
            var next = (i + 1) % count;
            var pieces = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(((_x[next] - _x[i]) * (_x[next] - _x[i])) + ((_y[next] - _y[i]) * (_y[next] - _y[i]))) / Dense), 1, most);
            for (var piece = 0; piece < pieces; piece++)
            {
                var place = (i + (piece / (float)pieces)) / count;
                var (x, y) = At(place);
                _dense[_denseCount++] = (x, y, place, -1);
            }
        }
        _dense[_denseCount] = _dense[0] with { Place = 1 };
        _count = 0;
        for (var from = 0; ; )
        {
            (_line[2 * _count], _line[(2 * _count) + 1], _places[_count]) = (_dense[from].X, _dense[from].Y, _dense[from].Place);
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
            if (Drawing.Surface.Distance(_dense[i].X, _dense[i].Y, _dense[from].X, _dense[from].Y, _dense[to].X, _dense[to].Y) > Straight) return false;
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
    /// <param name="close">The same where two pieces of road leave no more room: only who carries his place touches it for a moment.</param>
    public void PlaceNumbers(IReadOnlyList<Corner> corners, Drawing.SizedFont font, float gap, float close)
    {
        if (ReferenceEquals(corners, _corners) && _numbers >= 0) return;
        _corners = corners;
        var (count, every, isSame) = (0, Every(corners), _numbers >= 0);
        for (var i = 0; i < corners.Count && isSame; i++)
        {
            if (!HasNumber(corners, i, every)) continue;
            isSame = count < _turns.Count && _turns[count].Turn == corners[i].Official && Bend(corners, _turns[count].Turn, _turns[count].Place) is not null;
            count++;
        }
        if (isSame && count == _turns.Count) return;
        _before.Clear();
        _before.AddRange(_turns);
        _turns.Clear();
        _order.Clear();
        Forget();
        for (var i = 0; i < corners.Count; i++)
        {
            if (!HasNumber(corners, i, every)) continue;
            var number = new Numbered(corners[i].Official, corners[i].Apex, corners[i]);
            // Another one has changed: those that are right stay where they are.
            foreach (var before in _before)
                if (before.Turn == number.Turn && Bend(corners, before.Turn, before.Place) is { } bend) number = new Numbered(before.Turn, before.Place, bend);
            _order.Add(_turns.Count);
            _turns.Add(number);
        }
        Share(2.5f * gap);
        Span<char> buffer = stackalloc char[8];
        var (best, late) = (float.MaxValue, 1);
        // Whoever finds no good place beside those who came before him chooses before them the next time.
        for (var round = 0; round < Rounds && late > 0; round++)
        {
            (var sum, late) = (0f, 0);
            _beside.Clear();
            for (var i = 0; i < _order.Count; i++)
            {
                var (next, turn) = (_order[i], _turns[_order[i]]);
                var cost = Place(next, turn.Place, turn.Bend.Left, (font.Measure(Format.Whole(buffer, turn.Turn)) / 2) + 1, (font.CapHeight / 2f) + 1, gap, close, out _);
                sum += cost;
                if (cost < AtAnother) continue;
                _order.RemoveAt(i);
                _order.Insert(late++, next);
            }
            if (sum >= best) break;
            best = sum;
            _best.Clear();
            _best.AddRange(_beside);
        }
        _beside.Clear();
        _beside.AddRange(_best);
        _numbers = _beside.Count;
    }

    /// <summary>
    /// Whose road is it beside a number? Around the middle of a turn it is the road of that turn: a number that is nearer to the road of another one would be taken for that one's.
    /// </summary>
    /// <param name="reach">Pixels of road to each side, but never more than the bend has.</param>
    private void Share(float reach)
    {
        for (var i = 0; i < _denseCount; i++) _dense[i].Turn = -1;
        for (var turn = 0; turn < _turns.Count; turn++)
        {
            var (place, bend, middle) = (_turns[turn].Place, _turns[turn].Bend, 0);
            while (middle < _denseCount - 1 && _dense[middle].Place < place) middle++;
            _turns[turn] = _turns[turn] with { Middle = middle, Back = Go(-1), On = Go(1) };

            // So many points in this direction are road of this turn.
            int Go(int way)
            {
                var (last, left) = (_dense[middle], reach);
                for (var steps = 0; ; steps++)
                {
                    ref var point = ref _dense[(middle + (steps * way) + _denseCount) % _denseCount];
                    left -= MathF.Sqrt(((point.X - last.X) * (point.X - last.X)) + ((point.Y - last.Y) * (point.Y - last.Y)));
                    if (left < 0 || steps > _denseCount / 4 || (steps > 2 && LapPlace.Ahead(bend.Entry, point.Place) > LapPlace.Ahead(bend.Entry, bend.Exit))) return steps - 1;
                    if (point.Turn < 0 || LapPlace.Apart(point.Place, place) < LapPlace.Apart(point.Place, _turns[point.Turn].Place)) point.Turn = turn;
                    last = point;
                }
            }
        }
    }

    /// <summary>
    /// The bend of this turn where its number stands, null when none is there any more. The tightest and the slowest place of a long bend can be far from each other: the number is
    /// right anywhere in it, as long as no other turn is nearer.
    /// </summary>
    private static Corner? Bend(IReadOnlyList<Corner> corners, int turn, float place)
    {
        Corner? nearest = null;
        for (var i = 0; i < corners.Count; i++)
            if (corners[i].Official > 0 && (nearest is null || LapPlace.Apart(corners[i].Apex, place) < LapPlace.Apart(nearest.Apex, place))) nearest = corners[i];
        return nearest?.Official == turn && (LapPlace.Apart(nearest.Apex, place) < SamePlace || LapPlace.Ahead(nearest.Entry, place) <= LapPlace.Ahead(nearest.Entry, nearest.Exit)) ? nearest : null;
    }

    /// <summary>A hundred numbers around one road, as at the Nordschleife, nobody can read: there every fifth turn has its own, and the others are counted from it.</summary>
    public static int Every(IReadOnlyList<Corner> corners)
    {
        const int many = 40;
        var most = 0;
        for (var i = 0; i < corners.Count; i++) most = Math.Max(most, corners[i].Official);
        return most > many ? 5 : 1;
    }

    /// <summary>One turn for everybody can be two or three bends of ours: the largest of them has the number.</summary>
    /// <param name="every">See <see cref="Every"/>.</param>
    public static bool HasNumber(IReadOnlyList<Corner> corners, int i, int every)
    {
        if (corners[i].Official <= 0 || corners[i].Official % every != 0) return false;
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
        if (Place(-1, place, right: true, half, half, gap, gap, out var at) == Nowhere) _beside.Add(new Stand(0, place, at.X, at.Y, half, half));
        _next++;
        return at;
    }

    /// <summary>
    /// Finds room beside the road where it covers neither the road nor another number, and keeps it: close to its place, straight beside it, on the wanted side, and a number not
    /// nearer to another turn than to its own. One that has stood there before does not hop over to a place that is only a little better.
    /// </summary>
    /// <param name="turn">Which of <see cref="_turns"/>, -1 for a sign.</param>
    /// <returns>How far from ideal it is, <see cref="Nowhere"/> when there is no room.</returns>
    private float Place(int turn, float place, bool right, float halfWidth, float halfHeight, float gap, float close, out (float X, float Y) at)
    {
        const float step = 0.35f, otherSide = 2.5f;
        var (own, middle) = (turn < 0 ? default : _turns[turn], At(place));
        (float X, float Y)? before = null;
        foreach (ref readonly var stood in System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_stood))
            if (turn >= 0 && stood.Turn == own.Turn) before = (stood.X, stood.Y);
        // Only the road that a number can come close to is looked at for every place.
        var reach = (3 * gap) + (2 * halfWidth) + (4 * halfHeight);
        _near.Clear();
        foreach (ref readonly var point in _dense.AsSpan(0, _denseCount))
            if (Math.Abs(point.X - middle.X) < reach && Math.Abs(point.Y - middle.Y) < reach) _near.Add(point);
        (at, var least) = (middle, Nowhere);
        // Beside the middle of the turn, or else beside another part of it.
        foreach (var part in own.Back + own.On < 4 ? (ReadOnlySpan<int>)[0] : [0, -1, 1, -2, 2])
        {
            var from = part == 0 ? place : _dense[(own.Middle + (part * (part < 0 ? own.Back : own.On) / 2) + _denseCount) % _denseCount].Place;
            var (foot, away) = (At(from), Right(from));
            if (!right) away = (-away.X, -away.Y);
            for (var side = 0; side < 2; side++, away = (-away.X, -away.Y))
            {
                for (var farther = close < gap ? -1 : 0; farther < 5; farther++)
                {
                    for (var angle = -3; angle <= 3; angle++)
                    {
                        var cost = Math.Abs(part) + (side * otherSide) + Math.Max(0, farther) + (Math.Abs(angle) * 0.5f);
                        if (cost >= least) continue;
                        var (sin, cos) = MathF.SinCos(angle * step);
                        var (x, y) = ((away.X * cos) - (away.Y * sin), (away.X * sin) + (away.Y * cos));
                        // So far from the road that its nearest side keeps the distance.
                        var far = (farther < 0 ? close : gap) + (MathF.Abs(x) * halfWidth) + (MathF.Abs(y) * halfHeight) + (Math.Max(0, farther) * halfHeight * 0.6f);
                        (x, y) = (foot.X + (x * far), foot.Y + (y * far));
                        if (before is { } old) cost += Math.Min(3, (MathF.Abs(old.X - x) + MathF.Abs(old.Y - y)) / (2 * halfHeight));
                        cost += Among(x, y, halfWidth, halfHeight);
                        if (cost >= least) continue;
                        cost += Beside(x, y, halfWidth, halfHeight, turn, gap, close, least - cost);
                        if (cost < least) (at, least) = ((x, y), cost);
                    }
                }
            }
        }
        if (least < Nowhere) _beside.Add(new Stand(own.Turn, place, at.X, at.Y, halfWidth, halfHeight));
        return least;
    }

    /// <summary>What somebody finds who looks from there to the road: how near it is, and whether it is the road of the turn that is meant. <see cref="Nowhere"/> when it is too near or another road lies in between.</summary>
    /// <param name="most">Anything worse does not matter any more.</param>
    private float Beside(float x, float y, float halfWidth, float halfHeight, int turn, float gap, float close, float most)
    {
        const float narrow = 3;
        var points = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_near);
        var (road, own, other, end) = (float.MaxValue, float.MaxValue, float.MaxValue, (X: x, Y: y));
        foreach (ref readonly var point in points)
        {
            var (dx, dy) = (Math.Max(0, Math.Abs(point.X - x) - halfWidth), Math.Max(0, Math.Abs(point.Y - y) - halfHeight));
            var far = (dx * dx) + (dy * dy);
            if (far < close * close * 0.98f) return Nowhere;
            road = Math.Min(road, far);
            if (point.Turn < 0 || turn < 0) continue;
            if (point.Turn != turn) other = Math.Min(other, far);
            else if (far < own) (own, end) = (far, (point.X, point.Y));
        }
        var cost = (road < gap * gap * 0.98f ? narrow : 0) + (other < own ? AtAnother : 0);
        if (cost >= most || turn < 0) return cost;
        var (left, right, top, bottom) = (Math.Min(x, end.X) - Dense, Math.Max(x, end.X) + Dense, Math.Min(y, end.Y) - Dense, Math.Max(y, end.Y) + Dense);
        foreach (ref readonly var point in points)
        {
            // The road goes on beside the piece that belongs to the turn: that is no other one.
            if (point.X < left || point.X > right || point.Y < top || point.Y > bottom || point.Turn == turn || Math.Abs(point.X - end.X) + Math.Abs(point.Y - end.Y) <= 3 * Dense) continue;
            if (Drawing.Surface.Distance(point.X, point.Y, x, y, end.X, end.Y) < Dense) return Nowhere;
        }
        return cost;
    }

    /// <summary>What somebody finds who looks at what stands around it: <see cref="Nowhere"/> at the edge of the window and where something else stands, and a little more than nothing where two numbers form a column.</summary>
    private float Among(float x, float y, float halfWidth, float halfHeight)
    {
        const float crowded = 3;
        if (x < halfWidth + Edge || y < halfHeight + Edge || x > _room.Width - halfWidth - Edge || y > _room.Height - halfHeight - Edge) return Nowhere;
        var cost = 0f;
        foreach (var other in _beside)
        {
            var (across, down) = (Math.Abs(other.X - x) - halfWidth - other.HalfWidth, Math.Abs(other.Y - y) - halfHeight - other.HalfHeight);
            // Two numbers beside each other would be read as one.
            if (across < halfHeight && down < 1) return Nowhere;
            if (across < 2 * halfHeight && down < 2 * halfHeight) cost = crowded;
        }
        return cost;
    }
}
