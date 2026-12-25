using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>What is known about the track. Taken from the race, or made up to show any other moment of one.</summary>
public readonly ref struct TrackView
{
    /// <summary>A stop so many laps away is near: before that nobody needs to know where it would put him.</summary>
    private const int Near = 3;

    public IReadOnlyList<TrackPoint> Outline { get; init; }
    public IReadOnlyList<Corner> Corners { get; init; }
    public ReadOnlySpan<SlipperyStretch> Slippery { get; init; }
    public ReadOnlySpan<TrapPlace> Traps { get; init; }
    /// <summary>Parts of the lap that are still wet, one bit for each of <see cref="FieldScout.Parts"/>.</summary>
    public ulong Damp { get; init; }
    /// <summary>Seconds that the next stop costs, null when nobody knows or none is near.</summary>
    public float? StopLoss { get; init; }

    public static TrackView Of(RaceState race)
    {
        var damp = 0UL;
        for (var part = 0; part < FieldScout.Parts; part++)
            if (race.Weather.IsDamp(part)) damp |= 1UL << part;
        return new TrackView { Outline = race.Track.Outline, Corners = race.Track.Corners, Slippery = race.Field.Slippery, Traps = race.Field.Traps, Damp = damp, StopLoss = IsStopNear(race) && race.Strategy.PitLoss is { IsKnown: true } loss ? loss.Value : null };
    }

    private static bool IsStopNear(RaceState race)
    {
        if (race.Me < 0 || !race.Session.IsRace || !race.Session.Racing || race.Pits[race.Me].IsIn || race.Strategy.Plan?.Stops is not [var next, ..]) return false;
        var (first, _) = race.Strategy.Window;
        return (first > 0 ? Math.Min(first, next.Lap) : next.Lap) - race.Frame.PlayerCar.Lap <= Near;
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
    private const int MostLanes = 8;
    private static readonly int Diamond = Shapes.Add("M12 1 L23 12 L12 23 L1 12 Z");

    /// <summary>The outline in pixels, and the few of its points that are needed to draw it. Worked out again for another outline or another size.</summary>
    private IReadOnlyList<TrackPoint> _outline = [];
    private (int Width, int Height, string Turned, int Margin) _room;
    private float[] _x = [], _y = [];
    private int[] _bends = [];
    private int _bendCount;
    /// <summary>What stands beside the road: first the numbers of the turns, for these corners, then the signs of this picture.</summary>
    private readonly List<(int Turn, float X, float Y)> _beside = new(48);
    private IReadOnlyList<Corner>? _corners;
    private int _numbers;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "map", Title = "Map", Purpose = "Where is everybody, and where is it wet or slippery?", Rate = 2, HundredPercent = 1.6f, Least = (0.8f, 0.8f), FreeSize = (240, 170), OtherSize = ("shape", "strip", 440, 62),
        Options =
        [
            new ChoiceOption("shape", "Shape", "A strip is easier to read. It is also used until the map is known, after one lap.", "map", [("map", "Map"), ("strip", "Strip")]),
            new SwitchOption("rivals", "Places of your rivals", "The leader of your class and the cars one place before and behind you carry their place.", true),
            new SwitchOption("stop", "Where a stop would put you", "Shortly before a stop a small ring shows where you would be if you had just lost the time it costs.", true),
            new SwitchOption("corners", "Turn numbers", "", true),
            new ChoiceOption("turned", "Which way up", "", "fit", [("fit", "Whatever fits best"), ("0", "North"), ("90", "A quarter turn right"), ("180", "South"), ("270", "A quarter turn left")]),
        ],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list) => Draw(TrackView.Of(context.Race), context, style, list);

    public void Draw(in TrackView track, OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, whole) = (context.Race, new Box(0, 0, list.Width, list.Height));
        if (style.Choice("shape") == "strip" || track.Outline.Count < 3)
        {
            if (style.SeeThrough) list.Fill(whole, style.Theme.Glass);
            Strip(track, context, style, list, whole);
            return;
        }
        Fit(track.Outline, whole, style);
        Road(track, style, list);
        Span<(float X, float Y)> places = stackalloc (float, float)[race.Frame.CarCount];
        for (var car = 0; car < places.Length; car++) places[car] = IsOnTheMap(race, car) ? At(race.Frame.Cars[car].LapFraction) : (float.NaN, float.NaN);
        Cars(places, AfterStop(track, context, style) is { } back ? At(back) : null, context, style, list, lanes: default);
    }

    // ---- the map ----

    /// <summary>Turns and scales the outline into the window and finds the points where it bends.</summary>
    private void Fit(IReadOnlyList<TrackPoint> outline, Box window, OverlayStyle style)
    {
        var (turned, margin) = (style.Choice("turned"), (int)(style.Value.Size * (style.Switch("corners") ? 1.6f : 0.75f)));
        var room = (window.Width, window.Height, turned, margin);
        if (ReferenceEquals(outline, _outline) && room == _room) return;
        (_outline, _room, _corners) = (outline, room, null);
        var count = outline.Count;
        if (_x.Length != count) (_x, _y, _bends) = (new float[count], new float[count], new int[count]);
        var (width, height) = (Math.Max(8f, window.Width - (2 * margin)), Math.Max(8f, window.Height - (2 * margin)));
        var scale = Turn(turned == "fit" ? 0 : int.Parse(turned), width, height);
        if (turned == "fit" && Turn(90, width, height) is var other)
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
        var place = LapPlace.Within(fraction) * _x.Length;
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

    /// <summary>Finds room for a number or a sign beside the road, where it covers neither the road nor another one, and keeps it. On the right of the road first, or on the left.</summary>
    private bool TryStand(int turn, float fraction, bool right, int size, out (float X, float Y) place)
    {
        for (var i = 0; i < 4; i++)
        {
            var away = i < 2 ? 0.95f : 1.4f;
            place = Beside(fraction, size * (right == (i % 2 == 0) ? away : -away));
            if (!IsFree(place.X, place.Y, size)) continue;
            _beside.Add((turn, place.X, place.Y));
            return true;
        }
        place = At(fraction);
        return false;
    }

    private bool IsFree(float x, float y, int size)
    {
        if (x < size / 2f || y < size / 2f || x > _room.Width - (size / 2f) || y > _room.Height - (size / 2f)) return false;
        for (var i = 0; i < _bendCount; i++)
        {
            var (from, to) = (_bends[i], _bends[(i + 1) % _bendCount]);
            if (Surface.Distance(x, y, _x[from], _y[from], _x[to], _y[to]) < size * 0.7f) return false;
        }
        foreach (var other in _beside)
            if (Math.Abs(other.X - x) < size && Math.Abs(other.Y - y) < size) return false;
        return true;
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

    private void Road(in TrackView track, OverlayStyle style, DisplayList list)
    {
        var (theme, size) = (style.Theme, style.Value.Size);
        float bed = Math.Max(4, size * 0.46f), road = Math.Max(1.6f, size * 0.17f);
        Stretch(list, 0, 1, bed, style.SeeThrough ? theme.Panel : theme.Line);
        Stretch(list, 0, 1, road, theme.Label);
        for (var part = 0; IsDampAhead(track.Damp, ref part, out var from, out var to);) Stretch(list, from, to, road * 1.6f, theme.Wet);
        foreach (ref readonly var stretch in track.Slippery) Stretch(list, stretch.From, stretch.To, road * 1.6f, theme.Caution);
        var (a, b) = (Beside(0, size * 0.4f), Beside(0, -size * 0.4f));
        list.Line(a.X, a.Y, b.X, b.Y, Math.Max(2, size * 0.14f), theme.Key);

        // Beside the road: there no car drives over them.
        PlaceNumbers(style.Switch("corners") ? track.Corners : [], size);
        Span<char> buffer = stackalloc char[8];
        for (var i = 0; i < _numbers; i++)
        {
            var box = Square((_beside[i].X, _beside[i].Y), size);
            if (style.SeeThrough) list.Fill(box, theme.Glass, size);
            list.Text(box, Format.Whole(buffer, _beside[i].Turn), style.Label, style.SeeThrough ? theme.Key : theme.Label, TextAlign.Center);
        }
        foreach (ref readonly var stretch in track.Slippery) Stand(stretch.From, Shapes.TriangleUp, theme.Caution);
        for (var part = 0; IsDampAhead(track.Damp, ref part, out var from, out var to);) Stand((from + to) / 2, Shapes.Drop, theme.Wet);
        foreach (ref readonly var trap in track.Traps) Stand(trap.Fraction, Shapes.TriangleUp, theme.Text);

        void Stand(float fraction, int shape, Rgba color)
        {
            TryStand(0, fraction, right: true, size, out var place);
            Sign(list, style, shape, place, color);
        }
    }

    /// <summary>Every turn has its number once, on its outside or where there is room. One that finds no place is left out.</summary>
    private void PlaceNumbers(IReadOnlyList<Corner> corners, int size)
    {
        if (ReferenceEquals(corners, _corners))
        {
            _beside.RemoveRange(_numbers, _beside.Count - _numbers);
            return;
        }
        (_corners, _numbers) = (corners, 0);
        _beside.Clear();
        for (var i = 0; i < corners.Count; i++)
            if (IsNewTurn(corners, i) && TryStand(corners[i].Official, corners[i].Apex, corners[i].Left, size, out _)) _numbers++;
    }

    /// <summary>Our own laps find two or three bends where everybody counts one turn: the first of them has the number.</summary>
    private static bool IsNewTurn(IReadOnlyList<Corner> corners, int i)
    {
        for (var before = 0; before < i; before++)
            if (corners[before].Official == corners[i].Official) return false;
        return corners[i].Official > 0;
    }

    /// <summary>The next unbroken piece of road that is still wet. <paramref name="part"/> moves on behind it.</summary>
    private static bool IsDampAhead(ulong damp, ref int part, out float from, out float to)
    {
        while (part < FieldScout.Parts && (damp >> part & 1) == 0) part++;
        from = part / (float)FieldScout.Parts;
        while (part < FieldScout.Parts && (damp >> part & 1) != 0) part++;
        to = part / (float)FieldScout.Parts;
        return to > from;
    }

    /// <summary>A small sign with a dark edge, so that it does not melt into what lies below it.</summary>
    private static void Sign(DisplayList list, OverlayStyle style, int shape, (float X, float Y) at, Rgba color)
    {
        var box = Square(at, style.Label.Size);
        list.Shape(box.Inset(-2), shape, style.Theme.Panel);
        list.Shape(box, shape, color);
    }

    // ---- cars, on the map and on the strip ----

    /// <summary>From below to the top: what matters more is never hidden by what matters less.</summary>
    private enum Layer { OtherClasses, MyClass, Trouble, WithPlace }

    /// <summary>Who stands in his box is not on the way: thirty cars side by side would only hide the start line. The safety car waits in the pit lane for half of the race.</summary>
    private static bool IsOnTheMap(RaceState race, int car)
    {
        ref readonly var sample = ref race.Frame.Cars[car];
        if (!sample.InWorld || race.Info.Driver(car) is not { IsSpectator: false } driver) return false;
        return car == race.Me || (driver.IsPaceCar ? !sample.OnPitRoad : sample.Spot != TrackSpot.PitStall && race.Status[car] != CarStatus.Gone);
    }

    /// <param name="places">Where every car is drawn, NaN for those that are not.</param>
    /// <param name="ghost">Where a stop would put the driver.</param>
    /// <param name="lanes">On the strip: how high the lane of his class is, and those of the others.</param>
    private static void Cars(ReadOnlySpan<(float X, float Y)> places, (float X, float Y)? ghost, OverlayContext context, OverlayStyle style, DisplayList list, (int Own, int Other) lanes)
    {
        var race = context.Race;
        Span<int> rivals = stackalloc int[3];
        rivals = style.Switch("rivals") ? rivals[..Rivals(places, race, style.Label.LineHeight + 2, rivals)] : default;
        for (var layer = Layer.OtherClasses; layer <= Layer.WithPlace; layer++)
        {
            for (var car = 0; car < places.Length; car++)
            {
                if (float.IsNaN(places[car].X) || car == race.Me) continue;
                var (mine, pointed) = (race.SameClass(car, race.Me), context.Pointed.Car == car && race.Now < context.Pointed.Until);
                if (race.Info.Driver(car)!.IsPaceCar)
                {
                    if (layer == Layer.OtherClasses) SafetyCar(style, list, places[car]);
                    continue;
                }
                var isTrouble = race.Status.IsInTrouble(car);
                if (layer != (rivals.Contains(car) ? Layer.WithPlace : isTrouble || pointed ? Layer.Trouble : mine ? Layer.MyClass : Layer.OtherClasses)) continue;
                var plate = PlateOf(race, style, car);
                if (layer == Layer.WithPlace) WithPlace(race.Standings.PlaceOf(car), plate, style, list, places[car], pointed);
                else if (isTrouble) Trouble(style, list, places[car], pointed);
                else if (lanes == default) Dot(plate, style, list, places[car], (int)MathF.Round(style.Value.Size * (mine ? 0.66f : 0.5f)), pointed);
                else Tick(plate, style, list, places[car], mine ? lanes.Own : lanes.Other, pointed);
            }
        }
        if (ghost is { } back) Ghost(style, list, back);
        if (race.Me >= 0 && !float.IsNaN(places[race.Me].X)) Me(PlateOf(race, style, race.Me), style, list, places[race.Me]);
    }

    /// <summary>The cars that carry their place: one before and one behind the driver, and the leader. Not where the driver or another one would cover the number: half a number says less than none.</summary>
    private static int Rivals(ReadOnlySpan<(float X, float Y)> places, RaceState race, int size, Span<int> rivals)
    {
        if (race.Me < 0) return 0;
        var (mine, count) = (race.Standings.PlaceOf(race.Me), 0);
        foreach (var place in (ReadOnlySpan<int>)[mine - 1, mine + 1, 1])
        {
            for (var car = 0; car < places.Length && place > 0; car++)
            {
                if (car == race.Me || race.Standings.PlaceOf(car) != place || !race.SameClass(car, race.Me)) continue;
                var free = !float.IsNaN(places[car].X) && !race.Status.IsInTrouble(car) && !Touch(places[car], places[race.Me], size);
                for (var i = 0; i < count; i++) free &= !Touch(places[car], places[rivals[i]], size);
                if (free) rivals[count++] = car;
                break;
            }
        }
        return count;

        static bool Touch((float X, float Y) one, (float X, float Y) other, int size) => Math.Abs(one.X - other.X) < size && Math.Abs(one.Y - other.Y) < size;
    }

    /// <summary>The colours of his class, grey in the pit lane.</summary>
    private static ClassPlate PlateOf(RaceState race, OverlayStyle style, int car)
    {
        var driver = race.Info.Driver(car)!;
        var plate = ClassPlates.For(driver, style.Plates, TableParts.ClassRank(race, driver.ClassId));
        return race.Frame.Cars[car].OnPitRoad ? plate with { Plate = style.Theme.Off, Ink = style.Theme.Off.ReadableInk } : plate;
    }

    /// <summary>His shape tells the class as well as his colour.</summary>
    private static void Dot(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, int size, bool pointed)
    {
        var (theme, dot) = (style.Theme, Square(at, size));
        if (pointed) list.Fill(dot.Inset(-4), theme.Key, dot.Width);
        if (plate.Notches <= 2)
        {
            var radius = plate.Notches == 1 ? size : 0;
            list.Fill(dot.Inset(-1), theme.Panel, radius);
            list.Fill(dot, plate.Plate, radius);
            return;
        }
        var shape = plate.Notches == 3 ? Diamond : Shapes.TriangleDown;
        list.Shape(dot.Inset(-2), shape, theme.Panel);
        list.Shape(dot.Inset(-1), shape, plate.Plate);
    }

    private static void Tick(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, int height, bool pointed)
    {
        var width = Math.Max(2, style.Value.Size / 4);
        var box = new Box((int)MathF.Round(at.X - (width / 2f)), (int)MathF.Round(at.Y - (height / 2f)) + 1, width, height - 2);
        // The dark edge keeps the cars of a train apart.
        list.Fill(pointed ? box.Inset(-2) : box with { X = box.X - 1 }, pointed ? style.Theme.Key : style.Theme.Panel);
        list.Fill(box, plate.Plate);
    }

    private static void WithPlace(int place, in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, bool pointed)
    {
        var disc = Square(at, style.Label.LineHeight + 2);
        list.Fill(disc.Inset(pointed ? -3 : -1), pointed ? style.Theme.Key : style.Theme.Panel, disc.Width);
        list.Fill(disc, plate.Plate, disc.Width);
        Span<char> buffer = stackalloc char[8];
        list.Text(disc, Format.Whole(buffer, place), style.Label, plate.Ink, TextAlign.Center);
    }

    /// <summary>Nobody's rival and no danger: it has its name where others have a place or a warning.</summary>
    private static void SafetyCar(OverlayStyle style, DisplayList list, (float X, float Y) at)
    {
        var plate = Square(at, style.Label.LineHeight + 2).Inset(-style.Unit, 0);
        list.Fill(plate.Inset(-1), style.Theme.Panel, plate.Height);
        list.Fill(plate, style.Theme.Text, plate.Height);
        list.Text(plate, "SC", style.Label, style.Theme.Panel, TextAlign.Center);
    }

    /// <summary>Standing, slow or off the track.</summary>
    private static void Trouble(OverlayStyle style, DisplayList list, (float X, float Y) at, bool pointed)
    {
        var sign = Square(at, (int)(style.Value.Size * 0.9f));
        list.Shape(sign.Inset(pointed ? -4 : -2), Shapes.TriangleUp, pointed ? style.Theme.Key : style.Theme.Panel);
        list.Shape(sign, Shapes.TriangleUp, style.Theme.Caution);
    }

    /// <summary>The driver himself: the only ring with a full middle, also when he is off the track, so that he always finds himself.</summary>
    private static void Me(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at)
    {
        var (ring, pen) = (Square(at, style.Value.Size), Math.Max(2, style.Value.Size / 7));
        list.Fill(ring.Inset(-1), style.Theme.Panel, ring.Width);
        list.Fill(ring, style.Theme.Key, ring.Width);
        list.Fill(ring.Inset(pen), style.Theme.Panel, ring.Width);
        list.Fill(ring.Inset(pen * 2), plate.Plate, ring.Width);
    }

    /// <summary>Small, thin and empty: he is not there.</summary>
    private static void Ghost(OverlayStyle style, DisplayList list, (float X, float Y) at)
    {
        var (ring, pen) = (Square(at, style.Label.Size), Math.Max(1, style.Value.Size / 10));
        list.Stroke(ring.Inset(-1), style.Theme.Panel, pen + 2, ring.Width);
        list.Stroke(ring, style.Theme.Key, pen, ring.Width);
    }

    /// <summary>The place on the lap that lies as many seconds behind the driver as a stop costs, at his own pace. Null when it is unknown or not wanted.</summary>
    private static float? AfterStop(in TrackView track, OverlayContext context, OverlayStyle style)
    {
        var race = context.Race;
        if (track.StopLoss is not { } loss || race.Me < 0 || !race.Frame.PlayerCar.InWorld || context.HidesPlans || !style.Switch("stop")) return null;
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

    private static Box Square((float X, float Y) middle, int size) => new((int)MathF.Round(middle.X - (size / 2f)), (int)MathF.Round(middle.Y - (size / 2f)), size, size);

    // ---- the strip ----

    /// <summary>The lap from left to right: turn numbers, the road with what is special about it, and a lane for every class, the fastest on top.</summary>
    private static void Strip(in TrackView track, OverlayContext context, OverlayStyle style, DisplayList list, Box whole)
    {
        var (race, theme, unit) = (context.Race, style.Theme, style.Unit);
        // Of more classes than that the slowest share the last lane.
        var lanes = Math.Clamp(race.Standings.Classes.Length, 1, MostLanes);
        var mine = race.Me >= 0 && race.Info.Driver(race.Me) is { } me ? Math.Min(lanes, TableParts.ClassRank(race, me.ClassId)) - 1 : -1;
        int numbers = style.Switch("corners") ? style.Label.LineHeight : 0, signs = style.Label.Size + 2, tall = style.Label.LineHeight + 4, low = Math.Max(6, (int)(style.Value.Size * 0.56f));
        // Six classes in a low window: the lanes of the others get thinner, then the numbers go, then his own lane gives way.
        while (Height() > whole.Height && low > 4) low--;
        if (Height() > whole.Height) numbers = 0;
        while (Height() > whole.Height && low > 2) low--;
        while (Height() > whole.Height && tall > low) tall--;
        var y = Math.Max(0, (whole.Height - Height()) / 2);
        if (track.Outline.Count < 3 && style.Choice("shape") == "map" && whole.Height > Height() + (3 * style.RowHeight))
            list.Text(new Box(0, y + Height() + unit, whole.Width, style.RowHeight), "The map comes after one lap", style.Label, theme.Label, TextAlign.Center);

        var thick = Math.Max(2, unit * 2 / 3);
        var line = new Box(3 * unit, y + numbers + ((signs - thick) / 2), whole.Width - (6 * unit), thick);
        var level = line.Y + (thick / 2f);
        list.Fill(line, theme.Label);
        for (var part = 0; IsDampAhead(track.Damp, ref part, out var from, out var to);)
        {
            list.Fill(Part(line, from, to), theme.Wet);
            Sign(list, style, Shapes.Drop, (X(line, (from + to) / 2), level), theme.Wet);
        }
        foreach (ref readonly var stretch in track.Slippery)
        {
            // A stretch across the line is drawn at both ends.
            list.Fill(Part(line, stretch.From, stretch.To < stretch.From ? 1 : stretch.To), theme.Caution);
            if (stretch.To < stretch.From) list.Fill(Part(line, 0, stretch.To), theme.Caution);
            Sign(list, style, Shapes.TriangleUp, (X(line, stretch.From), level), theme.Caution);
        }
        foreach (ref readonly var trap in track.Traps) Sign(list, style, Shapes.TriangleUp, (X(line, trap.Fraction), level), theme.Text);
        if (numbers > 0) Turns(track.Corners, style, list, line, new Box(0, y, whole.Width, numbers));
        list.Fill(new Box(line.X - 1, line.Y - unit, thick, thick + (2 * unit)), theme.Key);

        var top = y + numbers + signs;
        Span<float> middles = stackalloc float[lanes];
        for (var i = 0; i < lanes; i++)
        {
            var height = i == mine ? tall : low;
            if (i == mine) list.Fill(new Box(line.X, top, line.Width, height), theme.Mine);
            middles[i] = top + (height / 2f);
            top += height;
        }
        Span<(float X, float Y)> places = stackalloc (float, float)[race.Frame.CarCount];
        for (var car = 0; car < places.Length; car++)
            places[car] = IsOnTheMap(race, car) ? (X(line, race.Frame.Cars[car].LapFraction), middles[Math.Min(lanes, TableParts.ClassRank(race, race.Info.Driver(car)!.ClassId)) - 1]) : (float.NaN, float.NaN);
        // His place in the lap, through all lanes.
        if (mine >= 0 && places[race.Me] is { X: not float.NaN and var here }) list.Fill(new Box((int)here - (thick / 2), line.Y - unit, thick, top - line.Y + unit), theme.Key);
        Cars(places, AfterStop(track, context, style) is { } back ? (X(line, back < 0 ? back + 1 : back), middles[mine]) : null, context, style, list, (tall, low));

        int Height() => numbers + signs + (mine < 0 ? lanes * low : tall + ((lanes - 1) * low));
    }

    private static float X(Box line, float fraction) => line.X + (fraction * line.Width);

    private static Box Part(Box line, float from, float to) => Box.FromEdges((int)X(line, from), line.Y - 1, (int)X(line, to), line.Bottom + 1);

    private static void Turns(IReadOnlyList<Corner> corners, OverlayStyle style, DisplayList list, Box line, Box row)
    {
        Span<char> buffer = stackalloc char[8];
        var free = 0f;
        for (var i = 0; i < corners.Count; i++)
        {
            if (!IsNewTurn(corners, i)) continue;
            var text = Format.Whole(buffer, corners[i].Official);
            var width = style.Label.Measure(text) + style.Unit;
            var x = X(line, corners[i].Apex) - (width / 2);
            if (x < free) continue;
            free = x + width;
            list.Text(new Box((int)x, row.Y, (int)width + 1, row.Height), text, style.Label, style.Theme.Label, TextAlign.Center);
        }
    }
}
