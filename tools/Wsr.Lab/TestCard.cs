using Wsr.Core.Drawing;
using Wsr.Core.Overlays;

namespace Wsr.Lab;

/// <summary>Everything a display list can hold, in one picture: to compare the browser with our own painter.</summary>
internal sealed class TestCard : Overlay
{
    private static readonly string[] Names =
    [
        "José García-Žukov", "Ødegård Ærø ßÞð", "Жуков Ελλάδα", "山田 太郎", "محمد العربي 12", "דוד כהן", "สมชาย ใจดี", "김민준 🏁👨‍👩‍👧", "Z̶̢̛a̷̧͝l̵̡̕g̸̢͘o̶", "A very long name that never fits", "<b>bold</b> &amp;", "\ud83c cut in half",
    ];

    public override OverlaySpec Spec { get; } = new() { Id = "card", Title = "Test card", Purpose = "Compares painters.", Rate = 30, WorksWithoutGame = true };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => (560, 420);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var theme = style.Theme;
        for (var i = 0; i < Shapes.Count; i++)
        {
            var place = new Box(8 + (i % 18 * 30), 8 + (i / 18 * 30), 26, 26);
            list.Stroke(place, theme.Line);
            list.Shape(place.Inset(2), i, i % 2 == 0 ? theme.Gain : theme.Key, i < 18 ? 0 : i * 0.3f);
        }
        for (var i = 0; i < 6; i++)
        {
            list.Fill(new Box(8 + (i * 44), 104, 40, 24), theme.Caution.WithAlpha(1 - (i * 0.16f)), i * 2.4f);
            list.Stroke(new Box(280 + (i * 44), 104, 40, 24), theme.Wet, 1 + (i / 2), i * 2.4f);
            list.Line(12 + (i * 44), 140, 44 + (i * 40), 164 - (i * 4), 1 + (i * 0.8f), theme.Loss);
        }
        // Span<byte> wave = stackalloc byte[256];  // 261226-134130 CLA
        Span<CurvePoint> wave = stackalloc CurvePoint[257];  // 261226-153942 CLA
        // for (var i = 0; i < wave.Length; i++) wave[i] = (byte)(127.5f + (127.5f * MathF.Sin(i * i * 0.0009f)));  // 261226-134130 CLA
        for (var i = 0; i < wave.Length; i++) wave[i] = new CurvePoint(i, 0.5f + (0.5f * MathF.Sin(i * i * 0.0009f)));  // 261226-153942 CLA
        list.Fill(new Box(288, 134, 256, 36), theme.PanelAlt);
        list.Trace(new Box(288, 134, 256, 36), wave, 2, theme.Gain);
        for (var i = 0; i < Names.Length; i++)
        {
            var row = new Box(8 + (i % 2 * 276), 178 + (i / 2 * 30), 268, 28);
            list.Fill(row, theme.Mine);
            list.Text(row with { Width = 150 }, Names[i], style.Value, theme.Key);
            list.Text(row with { X = row.X + 152, Width = 56 }, "1:42.318", style.ValueBold, theme.Best, TextAlign.Center);
            list.Text(row with { X = row.X + 208, Width = 58 }, "+0.847", style.Key, theme.Loss, TextAlign.Right);
        }
        var whole = list.Clip;
        list.Clip = new Box(8, 364, 200, 30);
        list.Fill(new Box(0, 370, 240, 60), theme.Critical, 12);
        list.Text(new Box(20, 364, 240, 46), "Cut off at the edge", style.Hero, theme.Key);
        list.Clip = whole;
        list.Text(new Box(220, 364, 332, 46), "0123456789 12:34", style.Hero, theme.LapDown, TextAlign.Right);
    }
}
