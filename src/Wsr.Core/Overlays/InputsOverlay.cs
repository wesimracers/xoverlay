using Wsr.Core.Drawing;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// The pedals of the last seconds. Throttle is a line, brake an area, working ABS a mark along the top: three shapes that stay
/// different without their colours. With a target lap the graph has a "now": left of it his own pedals as lines and under them, as
/// quiet areas, what the target did at the same places; right of it the target's next seconds, which run towards him. Around the
/// middle a line for both tells how quickly the car turns, up = to the left.
/// </summary>
public sealed class InputsOverlay : Overlay
{
    /// <summary>Id of the option that shows the target lap; 0 = off.</summary>
    public const string Ahead = "ahead";
    private const int MostColumns = 4096;
    private TargetLap? _lap;
    private TargetBraking[] _brakings = [];

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "inputs", Title = "Inputs", Purpose = "Throttle and brake of the last seconds, and what your target lap does next.", Rate = 30, FreeSize = (420, 76), HoldsWhenBusy = false,
        Options =
        [
            new NumberOption("seconds", "Seconds shown", "", 12, 4, 40, 1, "s"),
            new NumberOption(Ahead, "Seconds ahead", "With a target lap: its next braking point runs towards you, with the gear for the corner. Behind you the graph shows as many seconds as ahead. 0 = without the target.", 3, 0, 5, 0.5f, "s"),
            new SwitchOption("turns", "Where the target turns", "Yours is the bright line, up = left. Lap files hold no steering wheel, but how quickly the car turns.", true),
        ],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Throttle);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (theme, pedals, target) = (style.Theme, context.Race.Pedals, TargetFor(context, style));
        var plot = new Box(0, 0, Math.Min(list.Width, MostColumns), list.Height).Inset(style.Unit);
        if (plot.IsEmpty) return;
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), theme.Glass);
        var (seconds, ahead) = (style.Number("seconds"), target is null ? 0 : style.Number(Ahead));
        if (target is not null) seconds = Math.Min(seconds, ahead);
        var now = (int)(plot.Width * seconds / (seconds + ahead));
        Span<byte> throttle = stackalloc byte[now], brake = stackalloc byte[now];
        Span<bool> abs = stackalloc bool[now];
        // Every column stands for a fixed piece of time, so a curve keeps its shape while it moves to the left.
        var perColumn = seconds * PedalTrace.PerSecond / now;
        // A braking point that comes closer has to run smoothly. Without one every second picture is enough: more only costs, nobody sees it.
        var taken = target is null ? pedals.Taken & ~1 : pedals.Taken;
        // The last column that is not behind the last sample.
        var newest = (long)((taken - 1) / (double)perColumn);
        var mark = Math.Max(2, style.Unit / 2);
        var past = Box.FromEdges(plot.X, plot.Y + mark + 1, plot.X + now, plot.Bottom);
        var coming = Box.FromEdges(past.Right, past.Y, plot.Right, past.Bottom);
        var turns = target is { Turns.Length: > 0 } && style.Switch("turns");
        // Straight on is the middle.
        Span<byte> turn = stackalloc byte[turns ? now : 0], itsTurn = stackalloc byte[turns ? plot.Width : 0];
        for (var x = 0; x < now; x++)
        {
            var (back, share) = BackTo(x);
            var (older, newer) = (pedals.At(back), pedals.At(back - 1));
            (throttle[x], brake[x], abs[x]) = (Mix(older.Throttle, newer.Throttle, share), Mix(older.Brake, newer.Brake, share), older.Abs);
            if (turns) turn[x] = Mix(128 + older.Turn, 128 + newer.Turn, share);
        }
        // What the target does behind the line begins with this second of its lap.
        var (step, next) = (perColumn / PedalTrace.PerSecond, float.NaN);
        if (target is not null)
        {
            next = (MathF.Floor(Here(context.Race, target) / step) + 1) * step;
            Span<byte> itsThrottle = stackalloc byte[plot.Width], itsBrake = stackalloc byte[plot.Width];
            for (var x = 0; x < now; x++)
            {
                var (back, share) = BackTo(x);
                var (older, newer) = (context.Race.Target.Then(back), context.Race.Target.Then(back - 1));
                (itsThrottle[x], itsBrake[x]) = (Mix(older.Throttle, newer.Throttle, share), Mix(older.Brake, newer.Brake, share));
                if (turns) itsTurn[x] = Mix(128 + older.Turn, 128 + newer.Turn, share);
            }
            for (var x = now; x < plot.Width && !float.IsNaN(next); x++)
            {
                var place = target.PlaceAt(next + ((x - now) * step));
                (itsThrottle[x], itsBrake[x], _) = target.PedalsAt(place);
                if (turns) itsTurn[x] = (byte)(128 + target.TurnAt(place));
            }
            // What is over stays quiet under his own lines. What comes is what he has to see.
            Area(list, past, itsThrottle[..now], Quiet(style, theme.Throttle, 0.12f));
            Area(list, past, itsBrake[..now], Quiet(style, theme.Brake, 0.4f));
            Area(list, coming, itsThrottle[now..], Quiet(style, theme.Throttle, 0.2f));
            Area(list, coming, itsBrake[now..], Quiet(style, theme.Brake, 0.8f));
        }
        list.Fill(plot with { Y = plot.Y + (plot.Height / 2), Height = style.Hair }, theme.Line);
        // His own brake is an area too, unless the target's is there.
        if (target is null) Area(list, past, brake, theme.Brake);
        Edge(list, past, brake, Math.Max(1.5f, style.Unit * 0.5f), theme.Brake.Mix(Rgba.White, 0.35f));
        for (var from = 0; Next(abs, ref from, out var to); from = to) list.Fill(new Box(plot.X + from, plot.Y, to - from, mark), theme.Caution);
        list.Trace(past, throttle, Math.Max(1.5f, style.Unit * 0.6f), theme.Throttle);
        if (target is null) return;
        if (turns)
        {
            list.Trace(past, itsTurn[..now], Math.Max(1, style.Unit * 0.4f), Quiet(style, theme.Label, 0.6f));
            if (!float.IsNaN(next)) list.Trace(coming, itsTurn[now..], Math.Max(1, style.Unit * 0.5f), theme.Label);
            list.Trace(past, turn, Math.Max(1, style.Unit * 0.5f), theme.Key);
        }
        if (!float.IsNaN(next)) Coming(target, style, list, coming with { Y = plot.Y, Height = plot.Height }, next, step);
        list.Fill(new Box(plot.X + now, 0, style.Hair, list.Height), theme.Key);

        // How many samples ago it was, below 0 before the first one, and how far from that one to the next, in parts of 256. Between two of them lies a straight line: on a large graph each is several columns
        // wide, and their steps would be a staircase.
        (int Back, int Share) BackTo(int x) =>
            (newest - now + 1 + x) * (double)perColumn is >= 0 and var place && (long)place is var sample ? ((int)Math.Min(int.MaxValue, pedals.Taken - 1 - sample), (int)((place - sample) * 256)) : (-1, 0);

        static byte Mix(int older, int newer, int share) => (byte)(older + ((((newer - older) * share) + 128) >> 8));
    }

    /// <summary>A lap that was bought is not for viewers.</summary>
    private TargetLap? TargetFor(OverlayContext context, OverlayStyle style)
    {
        if (context.Race.Target.Lap is not { } lap || !(style.Number(Ahead) > 0) || (lap.Bought && context.ForViewers)) return null;
        if (!ReferenceEquals(lap, _lap)) (_lap, _brakings) = (lap, TargetBraking.In(lap));
        return lap;
    }

    /// <summary>Where he is on the target's lap, NaN when that says nothing: in the pits, or out of the car.</summary>
    private static float Here(RaceState race, TargetLap target) => race.Me >= 0 && !race.Frame.PlayerCar.OnPitRoad ? target.SecondsAt(race.Track.Here) : float.NaN;

    /// <summary>Every braking point as a line of full height that runs to the "now", and the gear for its corner until the slowest place.</summary>
    /// <param name="first">Second of the lap at the left edge.</param>
    /// <param name="step">Seconds per column.</param>
    private void Coming(TargetLap target, OverlayStyle style, DisplayList list, Box field, float first, float step)
    {
        Span<char> gear = stackalloc char[4];
        foreach (var braking in _brakings)
        {
            var (begins, slowest) = (Until(braking.From), Until(braking.Slowest));
            // He is on the brakes there already.
            if (slowest < begins) begins = 0;
            else if ((int)(begins / step) is var x && x < field.Width) list.Fill(new Box(field.X + x, field.Y, style.Hair, field.Height), style.Theme.Brake.Mix(Rgba.White, 0.35f));
            var place = new Box(field.X + (int)(begins / step) + (2 * style.Unit), field.Y, (int)style.ValueBold.Measure("0") + 2, style.ValueBold.Size);
            if (place.Right <= field.Right) list.Text(place, Format.Number(gear, braking.Gear), style.ValueBold, style.Theme.Key);
        }

        float Until(float place) => target.SecondsAt(place) - first is var wait && wait < 0 ? wait + target.Time : wait;
    }

    /// <summary>So much of a colour. Mixed beforehand where the ground is known: large areas are painted three times quicker without looking at what is below.</summary>
    internal static Rgba Quiet(OverlayStyle style, Rgba color, float share) => style.SeeThrough ? color.WithAlpha(share) : style.Background.Mix(color, share);

    /// <summary>Filled from the ground up.</summary>
    private static void Area(DisplayList list, Box field, ReadOnlySpan<byte> values, Rgba color) => Edge(list, field, values, 0, color);

    /// <summary>The curve itself, but only where there is something: else it would run along the ground. A column more at both ends, so that it comes from the ground and goes back there.</summary>
    private static void Edge(DisplayList list, Box field, ReadOnlySpan<byte> values, float thickness, Rgba color)
    {
        for (var from = 0; Next(values, ref from, out var to); from = to)
        {
            var (first, end) = (Math.Max(0, from - 1), Math.Min(values.Length, to + 1));
            list.Trace(field with { X = field.X + first, Width = end - first }, values[first..end], thickness, color);
        }
    }

    /// <summary>The next stretch where a pedal is pressed, up to but without <paramref name="to"/>. One column alone would be a dot.</summary>
    private static bool Next(ReadOnlySpan<byte> values, ref int from, out int to)
    {
        const byte nothing = 2;
        for (to = from; ; from = to)
        {
            while (from < values.Length && values[from] <= nothing) from++;
            to = from;
            while (to < values.Length && values[to] > nothing) to++;
            if (to - from != 1) return from < to;
        }
    }

    /// <summary>The next stretch of columns that are on, from <paramref name="from"/> up to but without <paramref name="to"/>.</summary>
    private static bool Next(ReadOnlySpan<bool> columns, ref int from, out int to)
    {
        while (from < columns.Length && !columns[from]) from++;
        to = from;
        while (to < columns.Length && columns[to]) to++;
        return from < to;
    }
}
