using Wsr.Core.Drawing;
using Wsr.Core.Race;

namespace Wsr.Core.Overlays;

/// <summary>
/// The pedals of the last seconds. Throttle is a line, brake an area, working ABS a mark along the top: three shapes that stay
/// different without their colours. Repainted half as often as it could be: more only costs smoothness, nobody sees it.
/// </summary>
public sealed class InputsOverlay : Overlay
{
    private const int MostColumns = 4096;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "inputs", Title = "Inputs", Purpose = "Throttle and brake of the last seconds.", Rate = 15, FreeSize = (420, 76), HoldsWhenBusy = false,
        Options = [new NumberOption("seconds", "Seconds shown", "", 12, 4, 40, 1, "s")],
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Throttle);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (theme, pedals) = (style.Theme, context.Race.Pedals);
        var plot = new Box(0, 0, Math.Min(list.Width, MostColumns), list.Height).Inset(style.Unit);
        if (plot.IsEmpty) return;
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), theme.Glass);
        list.Fill(plot with { Y = plot.Y + (plot.Height / 2), Height = 1 }, theme.Line);
        Span<byte> throttle = stackalloc byte[plot.Width], brake = stackalloc byte[plot.Width];
        Span<bool> abs = stackalloc bool[plot.Width];
        // Every column stands for a fixed piece of time, so a curve keeps its shape while it moves to the left.
        var perColumn = style.Number("seconds") * PedalTrace.PerSecond / plot.Width;
        var newest = (long)(pedals.Taken / (double)perColumn) - 1;
        for (var x = 0; x < plot.Width; x++)
        {
            var sample = (long)((newest - plot.Width + 1 + x) * (double)perColumn);
            (throttle[x], brake[x], abs[x]) = sample < 0 ? default : pedals.At((int)Math.Min(int.MaxValue, pedals.Taken - 1 - sample));
        }
        var mark = Math.Max(2, style.Unit / 2);
        var field = Box.FromEdges(plot.X, plot.Y + mark + 1, plot.Right, plot.Bottom);
        Brakes(style, list, field, brake);
        for (var from = 0; Next(abs, ref from, out var to); from = to) list.Fill(new Box(plot.X + from, plot.Y, to - from, mark), theme.Caution);
        list.Trace(field, throttle, Math.Max(1.5f, style.Unit * 0.6f), theme.Throttle);
    }

    /// <summary>Filled from the ground up, with a brighter edge. Only where he brakes, or a red line would run along the ground.</summary>
    private static void Brakes(OverlayStyle style, DisplayList list, Box field, ReadOnlySpan<byte> brake)
    {
        var theme = style.Theme;
        Span<byte> comb = stackalloc byte[brake.Length];
        Span<bool> on = stackalloc bool[brake.Length];
        for (var x = 0; x < brake.Length; x++) (comb[x], on[x]) = (x % 2 == 0 ? brake[x] : (byte)0, brake[x] > 2);
        for (var from = 0; Next(on, ref from, out var to); from = to)
        {
            // One column alone would be a dot.
            if (to - from < 2) continue;
            var box = field with { X = field.X + from, Width = to - from };
            // A line that goes down to the ground and up again at every pixel fills everything below it.
            list.Trace(box, comb[from..to], 1, theme.Brake);
            list.Trace(box, brake[from..to], Math.Max(1.5f, style.Unit * 0.5f), theme.Brake.Mix(Rgba.White, 0.35f));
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
