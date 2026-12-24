using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>What is known about the track. Taken from the race, or made up to show any other moment of one.</summary>
public readonly ref struct TrackView
{
    public IReadOnlyList<TrackPoint> Outline { get; init; }
    public IReadOnlyList<Corner> Corners { get; init; }
    public ReadOnlySpan<SlipperyStretch> Slippery { get; init; }
    public ReadOnlySpan<TrapPlace> Traps { get; init; }
    /// <summary>Parts of the lap that are still wet, one bit for each of <see cref="FieldScout.Parts"/>.</summary>
    public ulong Damp { get; init; }
    /// <summary>Seconds that a stop costs, null when nobody knows or no race is on.</summary>
    public float? StopLoss { get; init; }

    public static TrackView Of(RaceState race)
    {
        var damp = 0UL;
        for (var part = 0; part < FieldScout.Parts; part++)
            if (race.Weather.IsDamp(part)) damp |= 1UL << part;
        var loss = race.Strategy.PitLoss;
        return new TrackView
        {
            Outline = race.Track.Outline, Corners = race.Track.Corners, Slippery = race.Field.Slippery, Traps = race.Field.Traps, Damp = damp,
            StopLoss = race.Session.Racing && race.Session.IsRace && loss.IsKnown && race.Me >= 0 && !race.Pits[race.Me].InLane ? loss.Value : null,
        };
    }
}

/// <summary>
/// Where everybody is, as a map or as a straight strip. The strip is easier to read and changes far fewer pixels; it also
/// takes the place of the map until the shape of the track is known.
/// </summary>
public sealed class MapOverlay : Overlay
{
    /// <summary>A line of the outline may leave out points that lie no farther from it, in pixels.</summary>
    private const float Straight = 0.35f;
    private static readonly int Diamond = Shapes.Add("M12 1 L23 12 L12 23 L1 12 Z");

    /// <summary>The outline in pixels, and the few of its points that are needed to draw it. Worked out again for another outline or another size.</summary>
    private IReadOnlyList<TrackPoint> _outline = [];
    private (int Width, int Height, string Turned, int Margin) _room;
    private float[] _x = [], _y = [];
    private int[] _bends = [];
    private int _bendCount;
    /// <summary>Turn numbers and where they stand, for these corners.</summary>
    private IReadOnlyList<Corner>? _corners;
    private readonly List<(int Turn, float X, float Y)> _numbers = new(32);

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "map", Title = "Map", Purpose = "Where is everybody, and where is it wet or slippery?", Rate = 2, FreeSize = (240, 170), OtherSize = ("shape", "strip", 440, 62),
        Options =
        [
            new ChoiceOption("shape", "Shape", "A strip is easier to read. It is also used until the map is known, after one lap.", "map", [("map", "Map"), ("strip", "Strip")]),
            new SwitchOption("rivals", "Places of your rivals", "The leader of your class and the cars one place before and behind you carry their place.", true),
            new SwitchOption("stop", "Where a stop would put you", "An open ring: there you would be on the road if you had just lost the time of a stop.", true),
            new SwitchOption("corners", "Turn numbers", "", true),
            new ChoiceOption("turned", "Which way up", "", "fit", [("fit", "Whatever fits best"), ("0", "North"), ("90", "A quarter turn right"), ("180", "South"), ("270", "A quarter turn left")]),
        ],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => Draw(TrackView.Of(context.Race), context, style, list);

    public void Draw(in TrackView track, OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var whole = new Box(0, 0, list.Width, list.Height);
        if (style.Choice("shape") == "strip" || track.Outline.Count < 3)
        {
            if (style.SeeThrough) list.Fill(whole, style.Theme.Glass);
            Strip(track, context, style, list, whole);
            return;
        }
        Fit(track.Outline, whole, style);
        Road(track, context.Race, style, list);
        foreach (var layer in (ReadOnlySpan<Layer>)[Layer.Others, Layer.MyClass, Layer.Marked]) Cars(layer, context, style, list);
        if (AfterStop(track, context.Race, style) is { } back)
        {
            var (x, y) = At(back);
            Ring(style, list, x, y);
        }
        Cars(Layer.Me, context, style, list);
    }

    // ---- the map ----

    /// <summary>Turns and scales the outline into the window and finds the points where it bends.</summary>
    private void Fit(IReadOnlyList<TrackPoint> outline, Box window, OverlayStyle style)
    {
        var room = (window.Width, window.Height, style.Choice("turned"), (int)(style.Value.Size * (style.Switch("corners") ? 1.6f : 0.75f)));
        if (ReferenceEquals(outline, _outline) && room == _room) return;
        (_outline, _room, _corners) = (outline, room, null);
        var count = outline.Count;
        if (_x.Length != count) (_x, _y, _bends) = (new float[count], new float[count], new int[count]);
        var (width, height) = (Math.Max(8f, window.Width - (2 * room.Item4)), Math.Max(8f, window.Height - (2 * room.Item4)));
        var turned = room.Item3 == "fit" ? 0 : int.Parse(room.Item3);
        var scale = Turn(turned, width, height);
        if (room.Item3 == "fit" && Turn(90, width, height) is var other)
        {
            // North stays up unless the other way makes a real difference.
            if (other > scale * 1.15f) scale = other;
            else Turn(0, width, height);
        }
        for (var i = 0; i < count; i++) (_x[i], _y[i]) = ((window.Width / 2f) + (_x[i] * scale), (window.Height / 2f) + (_y[i] * scale));
        _bendCount = 0;
        for (var from = 0; from < count;)
        {
            _bends[_bendCount++] = from;
            var to = from + 1;
            while (to < count && IsStraight(from, to + 1)) to++;
            from = to;
        }
    }

    /// <summary>Writes the outline in metres, turned clockwise and with its middle at 0. Returns the scale at which it fills the room.</summary>
    private float Turn(int degrees, float width, float height)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        float left = float.MaxValue, right = float.MinValue, top = float.MaxValue, bottom = float.MinValue;
        for (var i = 0; i < _x.Length; i++)
        {
            var (x, y) = _outline[i];
            // North is up, and pixels count downwards.
            (_x[i], _y[i]) = ((x * cos) + (y * sin), (x * sin) - (y * cos));
            (left, right, top, bottom) = (Math.Min(left, _x[i]), Math.Max(right, _x[i]), Math.Min(top, _y[i]), Math.Max(bottom, _y[i]));
        }
        for (var i = 0; i < _x.Length; i++) (_x[i], _y[i]) = (_x[i] - ((left + right) / 2), _y[i] - ((top + bottom) / 2));
        return Math.Min(width / Math.Max(1, right - left), height / Math.Max(1, bottom - top));
    }

    private bool IsStraight(int from, int to)
    {
        var count = _x.Length;
        for (var i = from + 1; i < to; i++)
            if (Surface.Distance(_x[i], _y[i], _x[from], _y[from], _x[to % count], _y[to % count]) > Straight) return false;
        return true;
    }

    /// <summary>Where a place of the lap is in the window.</summary>
    private (float X, float Y) At(float fraction)
    {
        var place = (fraction - MathF.Floor(fraction)) * _x.Length;
        var (one, part) = ((int)place % _x.Length, place - MathF.Floor(place));
        var two = (one + 1) % _x.Length;
        return (_x[one] + ((_x[two] - _x[one]) * part), _y[one] + ((_y[two] - _y[one]) * part));
    }

    /// <summary>So many pixels beside the road, to the right of the driving direction.</summary>
    private (float X, float Y) Beside(float fraction, float pixels)
    {
        var ((x0, y0), (x1, y1), (x, y)) = (At(fraction - 0.006f), At(fraction + 0.006f), At(fraction));
        var (dx, dy) = (x1 - x0, y1 - y0);
        var length = MathF.Sqrt((dx * dx) + (dy * dy));
        return length < 0.01f ? (x, y) : (x - (dy / length * pixels), y + (dx / length * pixels));
    }

    /// <summary>A part of the road from one place to another in driving direction.</summary>
    private void Stretch(DisplayList list, float from, float to, float thickness, Rgba color)
    {
        if (to <= from) to += 1;
        var (count, (x, y)) = (_x.Length, At(from));
        for (var lap = 0; lap < 2; lap++)
        {
            for (var i = 0; i < _bendCount; i++)
            {
                var place = lap + (_bends[i] / (float)count);
                if (place <= from || place >= to) continue;
                var (nextX, nextY) = (_x[_bends[i]], _y[_bends[i]]);
                list.Line(x, y, nextX, nextY, thickness, color);
                (x, y) = (nextX, nextY);
            }
        }
        var (lastX, lastY) = At(to);
        list.Line(x, y, lastX, lastY, thickness, color);
    }

    private void Road(in TrackView track, RaceState race, OverlayStyle style, DisplayList list)
    {
        var (theme, size) = (style.Theme, style.Value.Size);
        float bed = Math.Max(4, size * 0.46f), road = Math.Max(1.6f, size * 0.17f);
        Stretch(list, 0, 1, bed, style.SeeThrough ? theme.Panel : theme.Line);
        Stretch(list, 0, 1, road, theme.Label);
        for (var part = 0; part < FieldScout.Parts; part++)
        {
            if (!IsDamp(track, part) || (part > 0 && IsDamp(track, part - 1))) continue;
            var end = part + 1;
            while (end < FieldScout.Parts && IsDamp(track, end)) end++;
            var (from, to) = (part / (float)FieldScout.Parts, end / (float)FieldScout.Parts);
            Stretch(list, from, to, road * 1.6f, theme.Wet);
            Sign(list, style, Shapes.Drop, At((from + to) / 2), theme.Wet);
        }
        foreach (ref readonly var stretch in track.Slippery)
        {
            Stretch(list, stretch.From, stretch.To, road * 1.6f, theme.Caution);
            Sign(list, style, Shapes.TriangleUp, At(stretch.From), theme.Caution);
        }
        foreach (ref readonly var trap in track.Traps) Sign(list, style, Shapes.TriangleUp, At(trap.Fraction), theme.Text);
        var (a, b) = (Beside(0, size * 0.4f), Beside(0, -size * 0.4f));
        list.Line(a.X, a.Y, b.X, b.Y, Math.Max(2, size * 0.14f), theme.Key);
        if (!style.Switch("corners")) return;
        PlaceNumbers(track.Corners, race, size);
        Span<char> buffer = stackalloc char[8];
        foreach (var (turn, x, y) in _numbers) list.Text(Square(x, y, size * 2), Format.Whole(buffer, turn), style.Label, theme.Label, TextAlign.Center);
    }

    /// <summary>Numbers stand on the outside of their turn, or where they cover neither the road nor each other. One that finds no place is left out.</summary>
    private void PlaceNumbers(IReadOnlyList<Corner> corners, RaceState race, int size)
    {
        if (ReferenceEquals(corners, _corners)) return;
        _corners = corners;
        _numbers.Clear();
        for (var i = 0; i < corners.Count; i++)
        {
            if (race.Track.PlaceAt(corners[i].Apex) is not { Turn: > 0 } place) continue;
            foreach (var away in (ReadOnlySpan<float>)[0.95f, -0.95f, 1.4f, -1.4f])
            {
                var (x, y) = Beside(corners[i].Apex, size * (corners[i].Left ? away : -away));
                if (!IsFree(x, y, size)) continue;
                _numbers.Add((place.Turn, x, y));
                break;
            }
        }
    }

    private bool IsFree(float x, float y, int size)
    {
        if (x < size / 2f || y < size / 2f || x > _room.Width - (size / 2f) || y > _room.Height - (size / 2f)) return false;
        for (var i = 0; i < _bendCount; i++)
        {
            var (from, to) = (_bends[i], _bends[(i + 1) % _bendCount]);
            if (Surface.Distance(x, y, _x[from], _y[from], _x[to], _y[to]) < size * 0.7f) return false;
        }
        foreach (var other in _numbers)
            if (Math.Abs(other.X - x) < size && Math.Abs(other.Y - y) < size) return false;
        return true;
    }

    private static bool IsDamp(in TrackView track, int part) => (track.Damp >> part & 1) != 0;

    /// <summary>A small sign on the road, with a dark edge so that it does not melt into it.</summary>
    private static void Sign(DisplayList list, OverlayStyle style, int shape, (float X, float Y) at, Rgba color)
    {
        var box = Square(at.X, at.Y, style.Label.Size);
        list.Shape(box.Inset(-2), shape, style.Theme.Panel);
        list.Shape(box, shape, color);
    }

    // ---- cars ----

    /// <summary>From below to the top: what matters more is never hidden by what matters less.</summary>
    private enum Layer { Others, MyClass, Marked, Me }

    private void Cars(Layer layer, OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        var size = style.Value.Size;
        for (var car = 0; car < race.Frame.CarCount; car++)
        {
            if (!IsOnTheMap(race, car, out var driver) || LayerOf(context, style, car) != layer) continue;
            var (x, y) = At(race.Frame.Cars[car].LapFraction);
            Dot(context, style, list, car, driver, x, y, (int)MathF.Round(size * (layer == Layer.Others ? 0.5f : 0.66f)));
        }
    }

    /// <summary>Who stands in his box is not on the way: thirty cars side by side would only hide the start line.</summary>
    private static bool IsOnTheMap(RaceState race, int car, out DriverEntry driver)
    {
        ref readonly var sample = ref race.Frame.Cars[car];
        driver = race.Info.Driver(car)!;
        return driver is { IsSpectator: false } && sample.InWorld && (car == race.Me || (sample.Spot != TrackSpot.PitStall && race.Status[car] != CarStatus.Gone));
    }

    private static Layer LayerOf(OverlayContext context, OverlayStyle style, int car)
    {
        var race = context.Race;
        if (car == race.Me) return Layer.Me;
        if (IsPointed(context, car) || (style.Switch("rivals") && IsRival(race, car))) return Layer.Marked;
        return race.SameClass(car, race.Me) ? Layer.MyClass : Layer.Others;
    }

    private static bool IsPointed(OverlayContext context, int car) => context.Pointed.Car == car && context.Race.Now < context.Pointed.Until;

    private static bool IsRival(RaceState race, int car)
    {
        if (race.Me < 0 || !race.SameClass(car, race.Me)) return false;
        var (his, mine) = (race.Frame.Cars[car].ClassPosition, race.Frame.PlayerCar.ClassPosition);
        return his == 1 || (his > 0 && mine > 0 && Math.Abs(his - mine) == 1);
    }

    /// <summary>Standing, slow or off the track; and the safety car, which has the same meaning for everybody.</summary>
    private static bool IsInTrouble(RaceState race, int car, DriverEntry driver) => driver.IsPaceCar || race.Status[car] is CarStatus.Stopped or CarStatus.OffTrack or CarStatus.Slow;

    /// <summary>A car: small for other classes, with its place for rivals, with a ring for the driver himself. Its shape tells the class as well as its colour.</summary>
    private static void Dot(OverlayContext context, OverlayStyle style, DisplayList list, int car, DriverEntry driver, float x, float y, int size)
    {
        var (race, theme) = (context.Race, style.Theme);
        var plate = ClassPlates.For(driver, style.Plates, RankOf(race, driver.ClassId));
        if (car == race.Me)
        {
            var ring = Square(x, y, style.Value.Size);
            list.Fill(ring.Inset(-1), theme.Panel, ring.Width);
            list.Fill(ring, theme.Key, ring.Width);
            var hole = Math.Max(2, style.Value.Size / 7);
            list.Fill(ring.Inset(hole), theme.Panel, ring.Width);
            list.Fill(ring.Inset(hole * 2), plate.Plate, ring.Width);
            return;
        }
        if (IsInTrouble(race, car, driver))
        {
            var sign = Square(x, y, (int)(style.Value.Size * 0.9f));
            list.Shape(sign.Inset(-2), Shapes.TriangleUp, theme.Panel);
            list.Shape(sign, Shapes.TriangleUp, theme.Caution);
            return;
        }
        var color = race.Frame.Cars[car].OnPitRoad ? theme.Off : plate.Plate;
        Span<char> buffer = stackalloc char[8];
        if (style.Switch("rivals") && IsRival(race, car))
        {
            var disc = Square(x, y, style.Label.LineHeight + 2);
            if (IsPointed(context, car)) list.Fill(disc.Inset(-3), theme.Key, disc.Width);
            list.Fill(disc.Inset(-1), theme.Panel, disc.Width);
            list.Fill(disc, color, disc.Width);
            list.Text(disc, Format.Whole(buffer, race.Frame.Cars[car].ClassPosition), style.Label, color.ReadableInk, TextAlign.Center);
            return;
        }
        var dot = Square(x, y, size);
        if (IsPointed(context, car)) list.Fill(dot.Inset(-4), theme.Key, dot.Width);
        var edge = dot.Inset(-1);
        switch (plate.Notches)
        {
            case 1:
                list.Fill(edge, theme.Panel, edge.Width);
                list.Fill(dot, color, dot.Width);
                break;
            case 2:
                list.Fill(edge, theme.Panel);
                list.Fill(dot, color);
                break;
            default:
                list.Shape(edge.Inset(-1), plate.Notches == 3 ? Diamond : Shapes.TriangleDown, theme.Panel);
                list.Shape(dot.Inset(-1), plate.Notches == 3 ? Diamond : Shapes.TriangleDown, color);
                break;
        }
    }

    /// <summary>The driver's sign without its middle: he is not there.</summary>
    private static void Ring(OverlayStyle style, DisplayList list, float x, float y)
    {
        var ring = Square(x, y, style.Value.Size);
        var pen = Math.Max(2, style.Value.Size / 7);
        list.Stroke(ring.Inset(-1), style.Theme.Panel, pen + 2, ring.Width);
        list.Stroke(ring, style.Theme.Key, pen, ring.Width);
    }

    /// <summary>The place on the lap that lies as many seconds behind the driver as a stop costs, at his own pace. Null when it is unknown or not wanted.</summary>
    private static float? AfterStop(in TrackView track, RaceState race, OverlayStyle style)
    {
        if (track.StopLoss is not { } loss || !style.Switch("stop") || !race.Frame.PlayerCar.InWorld) return null;
        var here = race.Frame.PlayerCar.LapFraction;
        // On a short track a stop can cost more than a lap.
        loss %= Behind(0.999f);
        var (near, far) = (0f, 1f);
        for (var i = 0; i < 12; i++)
        {
            var middle = (near + far) / 2;
            if (Behind(middle) < loss) near = middle;
            else far = middle;
        }
        return float.IsNaN(loss) ? null : here - near;

        float Behind(float way) => race.Curves.Seconds(race.Me, here - way < 0 ? here - way + 1 : here - way, here).Value;
    }

    private static Box Square(float x, float y, int size) => new((int)MathF.Round(x - (size / 2f)), (int)MathF.Round(y - (size / 2f)), size, size);

    private static int RankOf(RaceState race, int classId)
    {
        var classes = race.Standings.Classes;
        for (var i = 0; i < classes.Length; i++)
            if (classes[i].ClassId == classId) return i + 1;
        return 1;
    }

    // ---- the strip ----

    /// <summary>The lap from left to right: turn numbers, the road with what is special about it, and a lane for every class, the fastest on top.</summary>
    private static void Strip(in TrackView track, OverlayContext context, OverlayStyle style, DisplayList list, Box whole)
    {
        var (race, theme, unit) = (context.Race, style.Theme, style.Unit);
        var lanes = Math.Max(1, race.Standings.Classes.Length);
        var mine = race.Me >= 0 && race.Info.Driver(race.Me) is { } me ? RankOf(race, me.ClassId) - 1 : -1;
        int numbers = style.Switch("corners") ? style.Label.LineHeight : 0, signs = style.Label.Size + 2, tall = style.Label.LineHeight + 4, low = Math.Max(6, (int)(style.Value.Size * 0.56f));
        // Six classes in a low window: the lanes of the others get thinner, then the numbers go, then his own lane gives way.
        while (Height() > whole.Height && low > 4) low--;
        if (Height() > whole.Height) numbers = 0;
        while (Height() > whole.Height && low > 2) low--;
        while (Height() > whole.Height && tall > low) tall--;
        var height = Height();
        var y = Math.Max(0, (whole.Height - height) / 2);
        if (track.Outline.Count < 3 && style.Choice("shape") == "map" && whole.Height > height + (3 * style.RowHeight))
            list.Text(new Box(0, y + height + unit, whole.Width, style.RowHeight), "The map comes after one lap", style.Label, theme.Label, TextAlign.Center);

        var thick = Math.Max(2, unit * 2 / 3);
        var line = new Box(3 * unit, y + numbers + ((signs - thick) / 2), whole.Width - (6 * unit), thick);
        list.Fill(line, theme.Label);
        for (var part = 0; part < FieldScout.Parts; part++)
        {
            if (!IsDamp(track, part) || (part > 0 && IsDamp(track, part - 1))) continue;
            var end = part + 1;
            while (end < FieldScout.Parts && IsDamp(track, end)) end++;
            var wet = Part(line, part / (float)FieldScout.Parts, end / (float)FieldScout.Parts).Inset(0, -1);
            list.Fill(wet, theme.Wet);
            Sign(list, style, Shapes.Drop, (wet.X + (wet.Width / 2f), wet.Y + (wet.Height / 2f)), theme.Wet);
        }
        foreach (ref readonly var stretch in track.Slippery)
        {
            // A stretch across the line is drawn at both ends.
            list.Fill(Part(line, stretch.From, stretch.To < stretch.From ? 1 : stretch.To).Inset(0, -1), theme.Caution);
            if (stretch.To < stretch.From) list.Fill(Part(line, 0, stretch.To).Inset(0, -1), theme.Caution);
            Sign(list, style, Shapes.TriangleUp, (Place(line, stretch.From), line.Y + (thick / 2f)), theme.Caution);
        }
        foreach (ref readonly var trap in track.Traps) Sign(list, style, Shapes.TriangleUp, (Place(line, trap.Fraction), line.Y + (thick / 2f)), theme.Text);
        if (numbers > 0) Turns(track, race, style, list, line, new Box(0, y, whole.Width, numbers));
        list.Fill(new Box(line.X - 1, line.Y - unit, thick, thick + (2 * unit)), theme.Key);

        var top = y + numbers + signs;
        Span<int> tops = stackalloc int[lanes];
        for (var i = 0; i < lanes; i++)
        {
            tops[i] = top;
            if (i == mine) list.Fill(new Box(line.X, top, line.Width, tall), theme.Mine);
            top += i == mine ? tall : low;
        }
        for (var car = 0; car < race.Frame.CarCount; car++)
        {
            if (!IsOnTheMap(race, car, out var driver) || car == race.Me) continue;
            var lane = Math.Min(lanes, RankOf(race, driver.ClassId)) - 1;
            var own = lane == mine;
            var x = Place(line, race.Frame.Cars[car].LapFraction);
            if (LayerOf(context, style, car) == Layer.Marked) Dot(context, style, list, car, driver, x, tops[lane] + ((own ? tall : low) / 2f), low);
            else Tick(race, style, list, car, driver, x, new Box(0, tops[lane], 0, own ? tall : low));
        }
        if (race.Me < 0 || !race.Frame.PlayerCar.InWorld) return;
        if (AfterStop(track, race, style) is { } back) Ring(style, list, Place(line, back < 0 ? back + 1 : back), tops[Math.Max(0, mine)] + (tall / 2f));
        var here = Place(line, race.Frame.PlayerCar.LapFraction);
        list.Fill(new Box((int)here - (thick / 2), line.Y - unit, thick, top - line.Y + unit), theme.Key);
        Dot(context, style, list, race.Me, race.Info.Driver(race.Me)!, here, tops[Math.Max(0, mine)] + (tall / 2f), low);

        int Height() => numbers + signs + (mine < 0 ? lanes * low : tall + ((lanes - 1) * low));
    }

    private static float Place(Box line, float fraction) => line.X + (fraction * line.Width);

    private static Box Part(Box line, float from, float to) => Box.FromEdges((int)Place(line, from), line.Y, (int)Place(line, to), line.Bottom);

    private static void Turns(in TrackView track, RaceState race, OverlayStyle style, DisplayList list, Box line, Box row)
    {
        Span<char> buffer = stackalloc char[8];
        var free = 0f;
        for (var i = 0; i < track.Corners.Count; i++)
        {
            if (race.Track.PlaceAt(track.Corners[i].Apex) is not { Turn: > 0 } place) continue;
            var text = Format.Whole(buffer, place.Turn);
            var width = style.Label.Measure(text) + style.Unit;
            var x = Place(line, track.Corners[i].Apex) - (width / 2);
            if (x < free) continue;
            free = x + width;
            list.Text(new Box((int)x, row.Y, (int)width + 1, row.Height), text, style.Label, style.Theme.Label, TextAlign.Center);
        }
    }

    private static void Tick(RaceState race, OverlayStyle style, DisplayList list, int car, DriverEntry driver, float x, Box lane)
    {
        var width = Math.Max(2, style.Value.Size / 4);
        var trouble = IsInTrouble(race, car, driver);
        var color = trouble ? style.Theme.Caution : race.Frame.Cars[car].OnPitRoad ? style.Theme.Off : ClassPlates.For(driver, style.Plates, 1).Plate;
        var box = new Box((int)MathF.Round(x - (width / 2f)), lane.Y + 1, width, lane.Height - 2);
        if (trouble)
        {
            list.Shape(new Box((int)MathF.Round(x - (box.Height / 2f)), box.Y, box.Height, box.Height), Shapes.TriangleUp, color);
            return;
        }
        // The dark edge keeps the cars of a train apart.
        list.Fill(box with { X = box.X - 1 }, style.Theme.Panel);
        list.Fill(box, color);
    }
}
