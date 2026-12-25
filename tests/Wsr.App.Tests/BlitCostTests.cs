using System.Diagnostics;
using Wsr.App.Host;
using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;

namespace Wsr.App.Tests;

public sealed class BlitCostTests
{
    [Fact]
    public void Tell()
    {
        var lines = new List<string>();
        foreach (var (width, height) in new[] { (384, 272), (800, 560) })
            foreach (var glass in new[] { Glass.Solid, Glass.Layered, Glass.Bitmap })
                foreach (var through in new[] { false, true })
                {
                    using var window = new OverlayWindow("cost", new Box(50, 50, width, height), glass, through, passive: false);
                    window.Surface.Erase(window.Surface.Bounds, Rgba.Rgb(0x203040));
                    window.Show(true);
                    foreach (var (name, boxes) in new (string, Box[])[]
                    {
                        ("whole", [new Box(0, 0, width, height)]),
                        ("half", [new Box(0, 0, width, height / 2)]),
                        ("4 of 48", [.. Enumerable.Range(0, 4).Select(i => new Box(i * 60, i * 40, 48, 48))]),
                        ("12 of 48", [.. Enumerable.Range(0, 12).Select(i => new Box(i % 6 * 60, i / 6 * 90, 48, 48))]),
                        ("40 of 16", [.. Enumerable.Range(0, 40).Select(i => new Box(i % 10 * 30, i / 10 * 60, 16, 16))]),
                        ("9 bands", [.. Enumerable.Range(0, 9).Select(i => new Box(20, i * height / 9, width - 40, height / 9))]),
                    })
                    {
                        const int rounds = 600;
                        var (worked, began) = (Usage.Worked, Stopwatch.GetTimestamp());
                        for (var i = 0; i < rounds; i++)
                        {
                            window.Present(boxes);
                            if (i % 20 == 19) Thread.Sleep(1);
                            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
                        }
                        lines.Add($"{width} x {height} {glass} through {through} {name}: {(Usage.Worked - worked).TotalMicroseconds / rounds:F1} us of the processor");
                    }
                }
        var folder = Path.Combine(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE")!, "out"); Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, "blit.txt"), lines);
    }
}
