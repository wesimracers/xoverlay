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
    /// <summary>Those that have a number, see <see cref="TrackModel.Turns"/>.</summary>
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
        return new TrackView { Outline = race.Track.Outline, Corners = race.Track.Turns, Slippery = race.Field.Slippery, Traps = race.Field.Traps, Damp = damp, StopLoss = IsStopNear(race) && race.Strategy.PitLoss is { IsKnown: true } loss ? loss.Value : null };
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
/// takes the place of the map until the shape of the track is known. The cars glide; everything else stands still and is painted once.
/// </summary>
public sealed class MapOverlay : Overlay
{
    private const int MostLanes = 8;
    private static readonly (int Width, int Height) Usual = (384, 272), UsualStrip = (700, 100);
    internal static readonly int
        // The dot of a round pen as wide as the field: short, because the phone page gets it with every car.
        Disc = Shapes.Add("M12 12 H12.01", 24),
        Ring = Shapes.Add("M12 0 C18.63 0 24 5.37 24 12 C24 18.63 18.63 24 12 24 C5.37 24 0 18.63 0 12 C0 5.37 5.37 0 12 0 Z M12 2.4 C6.7 2.4 2.4 6.7 2.4 12 C2.4 17.3 6.7 21.6 12 21.6 C17.3 21.6 21.6 17.3 21.6 12 C21.6 6.7 17.3 2.4 12 2.4 Z"),
        Diamond = Shapes.Add("M12 1 L23 12 L12 23 L1 12 Z");

    /// <summary>Of all colours the one that is seen first, on a dark road and over any picture.</summary>
    private static readonly Rgba Bright = Rgba.Rgb(0xFFF000);
    private readonly MapRoad _road = new();
    private readonly CarGlide _glide = new();
    // private readonly bool[] _carries = new bool[Frame.MaxCars];  // 261231-201156 CLA
    // removed  261231-201156 CLA
    /// <summary>The colours of everybody, and for whom they were looked up.</summary>
    private readonly ClassPlate[] _plates = new ClassPlate[Frame.MaxCars];
    private (RaceInfo? Info, OverlayStyle? Style, int Classes) _platesOf;
    /// <summary>The road that was shown last, and of which track. After a restart the race state knows nothing for some seconds, but the road is still the same.</summary>
    // private (string Track, IReadOnlyList<TrackPoint> Outline, IReadOnlyList<Corner> Corners) _last = ("", [], []);  // 261229-190633 CLA
    private (string Track, int Mistaken, IReadOnlyList<TrackPoint> Outline, IReadOnlyList<Corner> Corners) _last = ("", 0, [], []);  // 261229-190633 CLA

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "map", Title = "Map", Purpose = "Where is everybody, and where is it wet or slippery?", Rate = 30, HoldsWhenBusy = false, HundredPercent = 1.6f, Least = (0.8f, 0.8f),
        // At 100 % these are the usual sizes from above.
        FreeSize = (240, 170), OtherSize = ("shape", "strip", 438, 63),
        Options =
        [
            new ChoiceOption("shape", "Shape", "A strip is easier to read. It is also used until the map is known, after one lap.", "map", [("map", "Map"), ("strip", "Strip")]),
            new ChoiceOption("cars", "Colour of the cars", "In their own colours you can tell the classes apart.", "bright", [("bright", "Bright yellow"), ("class", "By class")]),
            // new SwitchOption("rivals", "Places of your rivals", "The leader of your class and the cars one place before and behind you carry their place.", true),  // 261231-193552 CLA
            new SwitchOption("rivals", "Places of you and your rivals", "You and the cars one place before and behind you carry their place. All others are only a dot.", true),  // 261231-193552 CLA
            new SwitchOption("stop", "Where a stop would put you", "Shortly before a stop a small ring shows where you would be if you had just lost the time it costs.", true),
            new SwitchOption("corners", "Turn numbers", "", true),
            new ChoiceOption("turned", "Which way up", "", "fit", [("fit", "Whatever fits best"), ("0", "North"), ("90", "A quarter turn right"), ("180", "South"), ("270", "A quarter turn left")]),
        ],
    };

    /// <summary>
    /// How large things are in a window of this size. On a map they grow with it, but less than it does: a large map does not need giant cars, and on a small one they must still be seen. A strip is nothing but
    /// them, so there they grow as it does, or half of it would be empty.
    /// </summary>
    private readonly struct Sizes(OverlayStyle style, DisplayList list, bool isStrip = false)
    {
        /// <summary>1 on an ordinary monitor at the start size.</summary>
        public readonly float Unit = style.Density * TimesOf(list.Width / style.Density, list.Height / style.Density, isStrip);

        private static float TimesOf(float width, float height, bool isStrip)
        {
            var times = isStrip ? Math.Min(1.5f * width / UsualStrip.Width, height / UsualStrip.Height) : Math.Min(width / Usual.Width, height / Usual.Height);
            return isStrip && times > 1 ? Math.Min(times, 4) : Math.Clamp(MathF.Pow(times, 0.55f), 0.6f, 2.5f);
        }

        public float Bed => 7.5f * Unit;
        public float Road => 2.8f * Unit;
        public int Me => Whole(15);
        public int Mine => Whole(10);
        public int Other => Whole(8);
        /// <summary>A car that carries its place.</summary>
        public int Plate => Whole(17);
        public int Sign => Whole(13);
        /// <summary>From the middle of the widest thing on the road to its edge.</summary>
        public int Widest => (Plate / 2) + 5;
        public SizedFont Number => style.Sized(11.5f * Unit);

        private int Whole(float pixels) => Math.Max(4, (int)MathF.Round(pixels * Unit));
    }

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var track = TrackView.Of(context.Race);
        // var name = context.Race.Info.Track.Key;  // 261229-190633 CLA
        var (name, mistaken) = (context.Race.Info.Track.Key, context.Race.Track.Mistaken);  // 261229-190633 CLA
        // if (track.Outline.Count > 0) _last = (name, track.Outline, track.Corners);  // 261229-190633 CLA
        if (track.Outline.Count > 0) _last = (name, mistaken, track.Outline, track.Corners);  // 261229-190633 CLA
        // Draw(track.Outline.Count == 0 && name.Length > 0 && name == _last.Track ? track with { Outline = _last.Outline, Corners = _last.Corners } : track, context, style, list);  // 261229-190633 CLA
        Draw(track.Outline.Count == 0 && name.Length > 0 && (name, mistaken) == (_last.Track, _last.Mistaken) ? track with { Outline = _last.Outline, Corners = _last.Corners } : track, context, style, list);  // 261229-190633 CLA
    }

    public void Draw(in TrackView track, OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var race = context.Race;
        _glide.Follow(race, race.Now + context.Late);
        if (style.Choice("shape") == "strip" || track.Outline.Count < 3)
        {
            Strip(track, context, style, list);
            return;
        }
        var sizes = new Sizes(style, list);
        Road(track, style, list, sizes);
        list.StandStill();
        Span<(float X, float Y)> places = stackalloc (float, float)[race.Frame.CarCount];
        for (var car = 0; car < places.Length; car++) places[car] = IsOnTheMap(race, car) ? _road.At(_glide[car]) : (float.NaN, float.NaN);
        Cars(places, AfterStop(track, context, style) is { } back ? _road.At(back) : null, context, style, list, sizes, lanes: default);
    }

    // ---- the map ----

    private void Road(in TrackView track, OverlayStyle style, DisplayList list, in Sizes sizes)
    {
        var (theme, font, line) = (style.Theme, sizes.Number, sizes.Road * 1.6f);
        // No car, and none that carries its place, comes closer to a number than this.
        var gap = (sizes.Plate / 2f) + (1.5f * sizes.Unit);
        var hasNumbers = style.Switch("corners");
        _road.Fit(track.Outline, list.Width, list.Height, style.Choice("turned"), hasNumbers ? gap + (font.Measure("00") / 2) + (font.CapHeight / 2f) + 2 : sizes.Widest);
        list.Path(_road.Line, sizes.Bed, style.SeeThrough ? theme.Panel : theme.Line);
        list.Path(_road.Line, sizes.Road, theme.Label);
        for (var part = 0; IsDampAhead(track.Damp, ref part, out var from, out var to);) list.Path(_road.Part(from, to), line, theme.Wet);
        foreach (ref readonly var stretch in track.Slippery) list.Path(_road.Part(stretch.From, stretch.To), line, theme.Caution);
        var ((x, y), (dx, dy), half) = (_road.At(0), _road.Right(0), 6 * sizes.Unit);
        list.Line(x - (dx * half), y - (dy * half), x + (dx * half), y + (dy * half), 2 * sizes.Unit, theme.Key);

        // Beside the road: there no car drives over them.
        _road.PlaceNumbers(hasNumbers ? track.Corners : [], font, gap, (sizes.Mine / 2f) + (1.5f * sizes.Unit));
        Span<char> buffer = stackalloc char[8];
        foreach (ref readonly var number in _road.Numbers)
        {
            // What stands still stands on whole pixels, that is sharper.
            var box = Box.FromEdges((int)MathF.Round(number.X - number.HalfWidth), (int)MathF.Round(number.Y - number.HalfHeight), (int)MathF.Round(number.X + number.HalfWidth), (int)MathF.Round(number.Y + number.HalfHeight));
            if (style.SeeThrough) list.Fill(box.Inset(-2), theme.Glass, 4 * sizes.Unit);
            list.Text(box, Format.Whole(buffer, number.Turn), font, style.SeeThrough ? theme.Key : theme.Text, TextAlign.Center);
        }
        _road.BeginSigns();
        foreach (ref readonly var stretch in track.Slippery) Stand(stretch.From, Shapes.TriangleUp, theme.Caution, sizes);
        for (var part = 0; IsDampAhead(track.Damp, ref part, out var from, out var to);) Stand((from + to) / 2, Shapes.Drop, theme.Wet, sizes);
        foreach (ref readonly var trap in track.Traps) Stand(trap.Fraction, Shapes.TriangleUp, theme.Text, sizes);

        void Stand(float place, int shape, Rgba color, in Sizes sizes) => Sign(list, style, shape, _road.Sign(place, sizes.Sign / 2f, sizes.Bed), color, sizes.Sign);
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
    private static void Sign(DisplayList list, OverlayStyle style, int shape, (float X, float Y) at, Rgba color, int size)
    {
        var box = Around(list, at, size, size);
        list.Shape(box.Inset(-2), shape, style.Theme.Panel);
        list.Shape(box, shape, color);
    }

    // ---- cars, on the map and on the strip ----

    /// <summary>From below to the top: what matters more is never hidden by what matters less.</summary>
    private enum Layer : byte { None, OtherClasses, MyClass, Trouble, WithPlace }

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
    private void Cars(ReadOnlySpan<(float X, float Y)> places, (float X, float Y)? ghost, OverlayContext context, OverlayStyle style, DisplayList list, in Sizes sizes, (int Own, int Other) lanes)
    {
        var race = context.Race;
        LookUpPlates(race, style);
        // Span<int> rivals = stackalloc int[3];  // 261231-193552 CLA
        Span<int> rivals = stackalloc int[2];  // 261231-193552 CLA
        Span<(float X, float Y)> badges = stackalloc (float, float)[2];
        // rivals = style.Switch("rivals") ? rivals[..Rivals(places, ghost, race, sizes.Plate, rivals)] : default;  // 261231-201156 CLA
        rivals = style.Switch("rivals") ? rivals[..Rivals(places, ghost, race, style, list, sizes, isStrip: lanes != default, rivals, badges)] : default;  // 261231-201156 CLA
        Span<Layer> layers = stackalloc Layer[places.Length];
        for (var car = 0; car < places.Length; car++)
        {
            layers[car] = float.IsNaN(places[car].X) || car == race.Me ? Layer.None : rivals.Contains(car) ? Layer.WithPlace
                // The field is right behind the safety car.
                : race.Info.Driver(car)!.IsPaceCar || race.Status.IsInTrouble(car) || IsPointed(car) ? Layer.Trouble : race.SameClass(car, race.Me) ? Layer.MyClass : Layer.OtherClasses;
        }
        for (var i = 0; i < rivals.Length; i++) Lead(PlateOf(race, style, rivals[i]), style, list, places[rivals[i]], badges[i], sizes);
        for (var layer = Layer.OtherClasses; layer <= Layer.WithPlace; layer++)
        {
            for (var car = 0; car < places.Length; car++)
            {
                if (layers[car] != layer) continue;
                var (plate, mine, pointed) = (PlateOf(race, style, car), race.SameClass(car, race.Me), IsPointed(car));
                // if (layer == Layer.WithPlace) WithPlace(race.Standings.PlaceOf(car), plate, style, list, places[car], sizes, pointed);  // 261231-201156 CLA
                if (layer == Layer.WithPlace) WithPlace(race.Standings.PlaceOf(car), plate, style, list, badges[rivals.IndexOf(car)], sizes, pointed);  // 261231-201156 CLA
                else if (race.Info.Driver(car)!.IsPaceCar) SafetyCar(style, list, places[car], sizes);
                // else if (race.Status.IsInTrouble(car)) Trouble(style, list, places[car], sizes, pointed);  // 261231-201156 CLA
                else if (race.Status.IsInTrouble(car)) Trouble(style, list, places[car], sizes, pointed, style.Choice("cars") == "bright" ? style.Theme.Meatball : style.Theme.Caution);  // 261231-201156 CLA
                else if (lanes == default) Dot(plate, style, list, places[car], mine ? sizes.Mine : sizes.Other, pointed);
                else Tick(plate, style, list, places[car], mine ? lanes.Own : lanes.Other, sizes, pointed);
            }
        }
        if (ghost is { } back) Ghost(style, list, back, sizes);
        // if (race.Me >= 0 && !float.IsNaN(places[race.Me].X)) Me(PlateOf(race, style, race.Me), style, list, places[race.Me], sizes);  // 261231-193552 CLA
        if (race.Me >= 0 && !float.IsNaN(places[race.Me].X)) Me(PlateOf(race, style, race.Me), style, list, places[race.Me], sizes, style.Switch("rivals") ? race.Standings.PlaceOf(race.Me) : 0);  // 261231-193552 CLA

        bool IsPointed(int car) => context.Pointed.Car == car && race.Now < context.Pointed.Until;
    }

    /// <summary>
    /// The cars that carry their place: one before and one behind the driver. In a fight they are where he is: then their number steps aside, the one before to the right and the one behind to the left, just as
    /// far as it needs, so that all three can always be read.
    /// </summary>
    /// <param name="badges">Where their numbers stand.</param>
    // private int Rivals(ReadOnlySpan<(float X, float Y)> places, (float X, float Y)? ghost, RaceState race, int size, Span<int> rivals)  // 261231-201156 CLA
    private int Rivals(ReadOnlySpan<(float X, float Y)> places, (float X, float Y)? ghost, RaceState race, OverlayStyle style, DisplayList list, in Sizes sizes, bool isStrip, Span<int> rivals, Span<(float X, float Y)> badges)  // 261231-201156 CLA
    {
        var count = 0;
        var mine = race.Me < 0 ? 0 : race.Standings.PlaceOf(race.Me);
        if (mine <= 0 || float.IsNaN(places[race.Me].X)) return 0;
        // From the middle of a number to its edge, and how far two of them have to be from each other.
        var half = BadgeSize(PlateOf(race, style, race.Me).Notches, sizes.Plate) / 2f;
        var apart = (2 * half) + (sizes.Plate / 9f) + 5;
        Span<(float X, float Y)> taken = stackalloc (float, float)[4];
        taken[0] = places[race.Me];
        var others = 1;
        if (ghost is { } back) taken[others++] = back;
        // foreach (var place in race.Me < 0 ? default : (ReadOnlySpan<int>)[mine - 1, mine + 1, 1])  // 261231-193552 CLA
        foreach (var (place, side) in (ReadOnlySpan<(int, int)>)[(mine - 1, 1), (mine + 1, -1)])  // 261231-201156 CLA
        {
            for (var car = 0; car < places.Length && place > 0; car++)
            {
                if (car == race.Me || race.Standings.PlaceOf(car) != place || !race.SameClass(car, race.Me)) continue;
                // var room = _carries[car] ? size : size + 3;  // 261231-201156 CLA
                // removed  261231-201156 CLA
                // var free = !float.IsNaN(places[car].X) && !race.Status.IsInTrouble(car) && !Touch(places[car], places[race.Me], room) && !(ghost is { } back && Touch(places[car], back, room));  // 261231-201156 CLA
                // removed  261231-201156 CLA
                // for (var i = 0; i < count; i++) free &= !Touch(places[car], places[rivals[i]], room);  // 261231-201156 CLA
                // removed  261231-201156 CLA
                // if (free) rivals[count++] = car;  // 261231-201156 CLA
                // removed  261231-201156 CLA
                if (float.IsNaN(places[car].X) || race.Status.IsInTrouble(car)) break;
                // On the strip there is no room above and below: there the one before goes ahead, and the other one back.
                var (dx, dy) = isStrip ? (1f, 0f) : _road.Right(_glide[car]);
                if ((Aside(places[car], dx * side, dy * side, taken[..others]) ?? Aside(places[car], -dx * side, -dy * side, taken[..others])) is { } badge)
                {
                    (rivals[count], badges[count]) = (car, badge);
                    count++;
                    taken[others++] = badge;
                }
                break;
            }
        }
        // Array.Clear(_carries);  // 261231-201156 CLA
        // removed  261231-201156 CLA
        // foreach (var car in rivals[..count]) _carries[car] = true;  // 261231-201156 CLA
        // removed  261231-201156 CLA
        return count;

        // static bool Touch((float X, float Y) one, (float X, float Y) other, int size) => Math.Abs(one.X - other.X) < size && Math.Abs(one.Y - other.Y) < size;  // 261231-201156 CLA
        // removed  261231-201156 CLA
        // The first place on this way that touches none of the others. Null when that is outside of the window.
        (float X, float Y)? Aside((float X, float Y) from, float dx, float dy, ReadOnlySpan<(float X, float Y)> others)
        {
            var way = 0f;
            // The one that it goes round may lead it to the next one.
            for (var again = 0; again < 3; again++)
                foreach (var (x, y) in others)
                {
                    var (toX, toY) = (x - from.X, y - from.Y);
                    var (along, across) = ((toX * dx) + (toY * dy), (toX * dy) - (toY * dx));
                    if (MathF.Abs(across) >= apart) continue;
                    var reach = MathF.Sqrt((apart * apart) - (across * across));
                    if (way > along - reach && way < along + reach) way = along + reach;
                }
            var at = (X: from.X + (dx * way), Y: from.Y + (dy * way));
            return way > 0 && (at.X < half + 1 || at.Y < half + 1 || at.X > list.Width - half - 1 || at.Y > list.Height - half - 1) ? null : at;
        }
    }

    private void LookUpPlates(RaceState race, OverlayStyle style)
    {
        var now = (race.Info, style, race.Standings.Classes.Length);
        if (_platesOf == now) return;
        _platesOf = now;
        for (var car = 0; car < _plates.Length; car++)
            if (race.Info.Driver(car) is { } driver) _plates[car] = ClassPlates.For(driver, style.Plates, TableParts.ClassRank(race, driver.ClassId));
        // Their shape still tells the class.
        if (style.Choice("cars") == "bright")
            for (var car = 0; car < _plates.Length; car++) _plates[car] = _plates[car] with { Plate = Bright, Ink = Bright.ReadableInk };
    }

    /// <summary>The colours of his class, grey in the pit lane.</summary>
    private ClassPlate PlateOf(RaceState race, OverlayStyle style, int car) =>
        race.Frame.Cars[car].OnPitRoad ? _plates[car] with { Plate = style.Theme.Off, Ink = style.Theme.Off.ReadableInk } : _plates[car];

    /// <summary>His shape tells the class as well as his colour.</summary>
    private static void Dot(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, int size, bool pointed)
    {
        var (theme, dot) = (style.Theme, Around(list, at, size, size));
        if (pointed) list.Shape(dot.Inset(-4), Disc, theme.Key);
        if (plate.Notches == 2)
        {
            list.Fill(dot.Inset(-1), theme.Panel);
            list.Fill(dot, plate.Plate);
            return;
        }
        // Pointed ones look smaller than a disc of the same width.
        // var (shape, more) = plate.Notches switch { 1 => (Disc, 0), 3 => (Diamond, 1), _ => (Shapes.TriangleDown, 3) };  // 261231-201156 CLA
        var (shape, more) = plate.Notches switch { 1 => (Disc, 0), 3 => (Shapes.TriangleDown, 4), _ => (Diamond, 1) };  // 261231-201156 CLA
        list.Shape(dot.Inset(-more - 1), shape, theme.Panel);
        list.Shape(dot.Inset(-more), shape, plate.Plate);
    }

    private static void Tick(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, int height, in Sizes sizes, bool pointed)
    {
        var box = Around(list, (at.X, MathF.Round(at.Y)), Math.Max(2, (int)MathF.Round(4 * sizes.Unit)), height - 2);
        // The dark edge keeps the cars of a train apart.
        list.Fill(pointed ? box.Inset(-2) : box with { X = box.X - 1 }, pointed ? style.Theme.Key : style.Theme.Panel);
        list.Fill(box, plate.Plate);
    }

    /// <summary>How large the shape of a class has to be, so that a number fits into it.</summary>
    private static int BadgeSize(int notches, int plate) => notches switch { 3 => plate * 2, 4 => plate * 3 / 2, _ => plate };

    /// <summary>A number in the shape of his class, with an edge around it. Where that shape has no room, as in a low strip or close to the edge of the window, the number stands on a disc.</summary>
    // private static void WithPlace(int place, in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes, bool pointed)  // 261231-201156 CLA
    private static void Badge(int notches, int place, Rgba color, Rgba ink, Rgba edge, int wide, OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes)  // 261231-201156 CLA
    {
        var room = Math.Min(Math.Min(at.X, list.Width - at.X), Math.Min(at.Y, list.Height - at.Y)) - 1;
        if ((BadgeSize(notches, sizes.Plate) / 2f) + (notches == 3 ? 3 * wide : wide) > room) notches = 1;
        var size = BadgeSize(notches, sizes.Plate);
        // var disc = Around(list, at, sizes.Plate, sizes.Plate);  // 261231-201156 CLA
        var box = Around(list, at, size, size);  // 261231-201156 CLA
        // list.Shape(disc.Inset(pointed ? -3 : -1), Disc, pointed ? style.Theme.Key : style.Theme.Panel);  // 261231-201156 CLA
        // removed  261231-201156 CLA
        // list.Shape(disc, Disc, plate.Plate);  // 261231-201156 CLA
        // removed  261231-201156 CLA
        Span<char> buffer = stackalloc char[8];
        var number = Format.Whole(buffer, place);
        if (notches == 2)
        {
            list.Fill(box.Inset(-wide), edge);
            list.Fill(box, color);
        // list.Text(disc, Format.Whole(buffer, place), sizes.Number, plate.Ink, TextAlign.Center);  // 261231-201156 CLA
            list.Text(box, number, sizes.Number, ink, TextAlign.Center);  // 261231-201156 CLA
            return;
        }
        var shape = notches switch { 3 => Shapes.TriangleDown, 4 => Diamond, _ => Disc };
        list.Shape(box.Inset(notches == 3 ? -3 * wide : -wide), shape, edge);
        list.Shape(box, shape, color);
        // A triangle is wide at its upper edge.
        list.Text(notches == 3 ? box.Offset(0, -size / 12) : box, number, sizes.Number, ink, TextAlign.Center);
    }

    /// <summary>From where he is to his number, when that stands aside.</summary>
    private static void Lead(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, (float X, float Y) badge, in Sizes sizes)
    {
        if (MathF.Abs(badge.X - at.X) + MathF.Abs(badge.Y - at.Y) < 2) return;
        list.Line(at.X, at.Y, badge.X, badge.Y, (2 * sizes.Unit) + 2, style.Theme.Panel);
        list.Line(at.X, at.Y, badge.X, badge.Y, 2 * sizes.Unit, plate.Plate);
    }

    private static void WithPlace(int place, in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) badge, in Sizes sizes, bool pointed) =>
        Badge(plate.Notches, place, plate.Plate, plate.Ink, pointed ? style.Theme.Key : style.Theme.Panel, pointed ? 3 : 1, style, list, badge, sizes);

    /// <summary>Nobody's rival and no danger: it has its name where others have a place or a warning.</summary>
    private static void SafetyCar(OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes)
    {
        var plate = Around(list, at, sizes.Plate + (int)(6 * sizes.Unit), sizes.Plate);
        var (x, y, half) = (plate.X + list.Shift.X, plate.Y + list.Shift.Y + (plate.Height / 2f), plate.Height / 2f);
        list.Line(x + half, y, x + plate.Width - half, y, plate.Height + 2, style.Theme.Panel);
        list.Line(x + half, y, x + plate.Width - half, y, plate.Height, style.Theme.Text);
        list.Text(plate, "SC", sizes.Number, style.Theme.Panel, TextAlign.Center);
    }

    /// <summary>Standing, slow or off the track.</summary>
    // private static void Trouble(OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes, bool pointed)  // 261231-201156 CLA
    private static void Trouble(OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes, bool pointed, Rgba color)  // 261231-201156 CLA
    {
        var sign = Around(list, at, sizes.Me, sizes.Me);
        list.Shape(sign.Inset(pointed ? -4 : -2), Shapes.TriangleUp, pointed ? style.Theme.Key : style.Theme.Panel);
        // list.Shape(sign, Shapes.TriangleUp, style.Theme.Caution);  // 261231-201156 CLA
        list.Shape(sign, Shapes.TriangleUp, color);  // 261231-201156 CLA
    }

    /// <summary>The driver himself: the only ring with a full middle, also when he is off the track, so that he always finds himself. With his place in it he is white, and larger than the others.</summary>
    // private static void Me(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes)  // 261231-193552 CLA
    private static void Me(in ClassPlate plate, OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes, int place)  // 261231-193552 CLA
    {
        // In a very low strip there is no room for a number.
        if (place > 0 && at.Y - (sizes.Plate / 2f) - 5 >= 0 && at.Y + (sizes.Plate / 2f) + 5 <= list.Height)
        {
            Badge(plate.Notches, place, style.Theme.Key, style.Theme.Panel, style.Theme.Key, Math.Max(2, sizes.Plate / 9), style, list, at, sizes);
            return;
        }
        var (ring, pen) = (Around(list, at, sizes.Me, sizes.Me), Math.Max(2, sizes.Me / 7));
        list.Shape(ring.Inset(-1), Disc, style.Theme.Panel);
        list.Shape(ring, Disc, style.Theme.Key);
        list.Shape(ring.Inset(pen), Disc, style.Theme.Panel);
        list.Shape(ring.Inset(pen * 2), Disc, plate.Plate);
    }

    /// <summary>Small, thin and empty: he is not there.</summary>
    private static void Ghost(OverlayStyle style, DisplayList list, (float X, float Y) at, in Sizes sizes)
    {
        var ring = Around(list, at, sizes.Sign, sizes.Sign);
        list.Shape(ring.Inset(-1), Ring, style.Theme.Panel);
        list.Shape(ring, Ring, style.Theme.Key);
    }

    /// <summary>The place on the lap that lies as many seconds behind the driver as a stop costs, at his own pace. Null when it is unknown or not wanted.</summary>
    private float? AfterStop(in TrackView track, OverlayContext context, OverlayStyle style)
    {
        var race = context.Race;
        if (track.StopLoss is not { } loss || race.Me < 0 || !race.Frame.PlayerCar.InWorld || context.HidesPlans || !style.Switch("stop")) return null;
        var here = _glide[race.Me];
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

    /// <summary>The box of something so large in the middle of a place. What glides is moved by quarters of a pixel.</summary>
    private static Box Around(DisplayList list, (float X, float Y) middle, int width, int height)
    {
        var (x, y) = ((MathF.Round(middle.X * 4) / 4) - (width / 2f), (MathF.Round(middle.Y * 4) / 4) - (height / 2f));
        var (left, top) = (MathF.Floor(x), MathF.Floor(y));
        list.Shift = (x - left, y - top);
        return new Box((int)left, (int)top, width, height);
    }

    // ---- the strip ----

    /// <summary>The lap from left to right: turn numbers, the road with what is special about it, and a lane for every class, the fastest on top.</summary>
    private void Strip(in TrackView track, OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, theme, whole) = (context.Race, style.Theme, new Box(0, 0, list.Width, list.Height));
        // Where it only waits for the map it has the size of that.
        var isMap = style.Choice("shape") == "map";
        var sizes = new Sizes(style, list, isStrip: !isMap);
        var (font, unit) = (sizes.Number, Math.Max(2, (int)MathF.Round(3 * sizes.Unit)));
        if (style.SeeThrough) list.Fill(whole, theme.Glass);
        // Of more classes than that the slowest share the last lane.
        var lanes = Math.Clamp(race.Standings.Classes.Length, 1, MostLanes);
        var mine = race.Me >= 0 && race.Info.Driver(race.Me) is { } me ? Math.Min(lanes, TableParts.ClassRank(race, me.ClassId)) - 1 : -1;
        int numbers = style.Switch("corners") ? font.LineHeight : 0, signs = sizes.Sign + 2, tall = sizes.Plate + 4, low = Math.Max(6, (int)(9 * sizes.Unit));
        // Six classes in a low window: the lanes of the others get thinner, then the numbers go, then his own lane gives way.
        while (Height() > whole.Height && low > 4) low--;
        if (Height() > whole.Height) numbers = 0;
        while (Height() > whole.Height && low > 2) low--;
        while (Height() > whole.Height && tall > low) tall--;
        // A window that he has pulled high gives its room to the lanes.
        if (!isMap && whole.Height - Height() - (int)(21 * sizes.Unit) is > 0 and var more)
        {
            var times = 1 + (more / (float)(Height() - numbers - signs));
            (tall, low) = ((int)(tall * times), (int)(low * times));
        }
        var y = Math.Max(0, (whole.Height - Height()) / 2);
        if (isMap && whole.Height > Height() + (5 * font.LineHeight))
            list.Text(new Box(0, y + Height() + unit, whole.Width, 2 * font.LineHeight), "The map comes after one lap", font, theme.Label, TextAlign.Center);

        var thick = Math.Max(2, unit * 2 / 3);
        var line = new Box(sizes.Widest, y + numbers + ((signs - thick) / 2), whole.Width - (2 * sizes.Widest), thick);
        var level = line.Y + (thick / 2f);
        list.Fill(line, theme.Label);
        for (var part = 0; IsDampAhead(track.Damp, ref part, out var from, out var to);)
        {
            list.Fill(Part(line, from, to), theme.Wet);
            Sign(list, style, Shapes.Drop, (X(line, (from + to) / 2), level), theme.Wet, sizes.Sign);
            list.Shift = default;
        }
        foreach (ref readonly var stretch in track.Slippery)
        {
            // A stretch across the line is drawn at both ends.
            list.Fill(Part(line, stretch.From, stretch.To < stretch.From ? 1 : stretch.To), theme.Caution);
            if (stretch.To < stretch.From) list.Fill(Part(line, 0, stretch.To), theme.Caution);
            Sign(list, style, Shapes.TriangleUp, (X(line, stretch.From), level), theme.Caution, sizes.Sign);
            list.Shift = default;
        }
        foreach (ref readonly var trap in track.Traps) Sign(list, style, Shapes.TriangleUp, (X(line, trap.Fraction), level), theme.Text, sizes.Sign);
        list.Shift = default;
        if (numbers > 0) Turns(track.Corners, font, theme, list, line, new Box(0, y, whole.Width, numbers));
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
        list.StandStill();
        Span<(float X, float Y)> places = stackalloc (float, float)[race.Frame.CarCount];
        for (var car = 0; car < places.Length; car++)
            places[car] = IsOnTheMap(race, car) ? (X(line, _glide[car]), middles[Math.Min(lanes, TableParts.ClassRank(race, race.Info.Driver(car)!.ClassId)) - 1]) : (float.NaN, float.NaN);
        // His place in the lap, through all lanes.
        if (mine >= 0 && places[race.Me] is { X: not float.NaN and var here }) list.Fill(Around(list, (here, line.Y - unit + ((top - line.Y + unit) / 2f)), thick, top - line.Y + unit), theme.Key);
        Cars(places, AfterStop(track, context, style) is { } back ? (X(line, back < 0 ? back + 1 : back), middles[mine]) : null, context, style, list, sizes, (tall, low));

        int Height() => numbers + signs + (mine < 0 ? lanes * low : tall + ((lanes - 1) * low));
    }

    private static float X(Box line, float place) => line.X + (place * line.Width);

    private static Box Part(Box line, float from, float to) => Box.FromEdges((int)X(line, from), line.Y - 1, (int)X(line, to), line.Bottom + 1);

    private static void Turns(IReadOnlyList<Corner> corners, SizedFont font, Theme theme, DisplayList list, Box line, Box row)
    {
        Span<char> buffer = stackalloc char[8];
        var (free, every) = (0f, MapRoad.Every(corners));
        for (var i = 0; i < corners.Count; i++)
        {
            if (!MapRoad.HasNumber(corners, i, every)) continue;
            var text = Format.Whole(buffer, corners[i].Official);
            var width = font.Measure(text) + 3;
            var x = X(line, corners[i].Apex) - (width / 2);
            if (x < free) continue;
            free = x + width;
            list.Text(new Box((int)x, row.Y, (int)width + 1, row.Height), text, font, theme.Text, TextAlign.Center);
        }
    }
}
