using System.Diagnostics;
using System.Text;
using Wsr.App.Windows;
using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>Names of strangers in every alphabet, through the letters of the real Windows.</summary>
public sealed class TemporaryLettersTests
{
    private sealed class Sink : IOutlineSink
    {
        public int Points;
        public bool Odd;
        private void See(params ReadOnlySpan<float> at)
        {
            Points++;
            foreach (var one in at) Odd |= !float.IsFinite(one) || Math.Abs(one) > 100_000;
        }
        public void MoveTo(float x, float y) => See(x, y);
        public void LineTo(float x, float y) => See(x, y);
        public void QuadTo(float cx, float cy, float x, float y) => See(cx, cy, x, y);
        public void CubicTo(float ax, float ay, float bx, float by, float x, float y) => See(ax, ay, bx, by, x, y);
        public void Close() { }
    }

    [Fact]
    public void Every_letter_there_is()
    {
        var lines = new List<string>();
        using var system = new GdiFontSource();
        foreach (var family in new[] { "", "Segoe UI", "Arial", "Consolas" })
        {
            var watch = Stopwatch.StartNew();
            if (system.Find(family, 500) is not { } face)
            {
                lines.Add($"{family}: not here");
                continue;
            }
            var (known, odd, longest, first) = (0, 0, 0.0, watch.Elapsed.TotalMilliseconds);
            var slow = new List<string>();
            for (var code = 0; code <= 0x10FFFF; code += code < 0x10000 ? 1 : 97)
            {
                var one = Stopwatch.StartNew();
                var glyph = face.GlyphIndex(code);
                if (glyph != 0) known++;
                var (wide, sink) = (face.Advance(glyph), new Sink());
                face.Outline(glyph, sink);
                if (sink.Odd || !float.IsFinite(wide) || wide < 0 || wide > 20 * face.UnitsPerEm) odd++;
                var ms = one.Elapsed.TotalMilliseconds;
                longest = Math.Max(longest, ms);
                if (ms > 8 && slow.Count < 12) slow.Add($"U+{code:X4} {ms:F0} ms");
            }
            lines.Add($"\"{family}\": opened in {first:F1} ms, {known} letters known, {odd} odd ones, all in {watch.Elapsed.TotalSeconds:F1} s, longest {longest:F0} ms: {string.Join(", ", slow)}");
        }

        // Overlays of a race whose drivers have names that nobody expects.
        var random = new Random(3);
        var truth = new RaceSimulator(DemoScript.Busy);
        var fonts = new FontSet([new BuiltInFonts(), system], BuiltInFonts.Family);
        var worst = 0.0;
        for (var round = 0; round < 25; round++)
        {
            string Name() => string.Concat(Enumerable.Range(0, random.Next(1, 40)).Select(_ => random.Next(6) switch
            {
                0 => "\u0301\u0301\u0301", 1 => "\u202e", 2 => char.ConvertFromUtf32(0x1F300 + random.Next(600)), 3 => ((char)random.Next(0xD800, 0xE000)).ToString(), 4 => ((char)random.Next(0x20, 0xFFFF)).ToString(), _ => ((char)random.Next('A', 'z')).ToString(),
            }));
            var info = truth.Info with { Drivers = [.. truth.Info.Drivers.Select(driver => driver is null ? null : driver with { Name = Name(), TeamName = Name(), CarNumber = Name()[..1], CarName = Name(), ClassName = driver.ClassName })] };
            var (race, frame) = (new RaceState(Wsr.Core.Knowledge.NoKnowledge.Instance), new Frame());
            new RaceSimulator(DemoScript.Busy).RunUntil(200, 1, frame, now => race.Update(now, info with { SessionId = now.SessionId }));
            var context = new OverlayContext(race);
            foreach (var overlay in AllOverlays.Create())
            {
                var watch = Stopwatch.StartNew();
                var style = new OverlayStyle(overlay.Spec, new OverlaySettings(), new LookSettings { Font = round % 2 == 0 ? "" : "Arial" }, info, fonts, 19);
                var (width, height) = overlay.Measure(context, style);
                var list = new DisplayList();
                list.Begin(width, height, style.Background);
                overlay.Compose(context, style, list);
                using var picture = new Dib(Math.Max(8, width), Math.Max(4, height));
                Painter.Paint(picture.Surface, list, fonts, [new Box(0, 0, width, height)]);
                worst = Math.Max(worst, watch.Elapsed.TotalMilliseconds);
            }
        }
        lines.Add($"overlays with such names: worst {worst:F0} ms");
        File.WriteAllLines(Environment.GetEnvironmentVariable("REPORT")!, lines);
    }
}
