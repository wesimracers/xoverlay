using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace InputForge.UI;

/// <summary>Draws the tray/window icon at runtime (green = enabled, grey = paused).</summary>
internal static class AppIcon
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint hIcon);

    public static Icon Create(bool enabled, int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            var rect = new RectangleF(1, 1, size - 2, size - 2);
            using var path = RoundedRect(rect, size / 4f);
            var top = enabled ? Color.FromArgb(46, 204, 113) : Color.FromArgb(150, 150, 150);
            var bottom = enabled ? Color.FromArgb(22, 128, 70) : Color.FromArgb(90, 90, 90);
            using var brush = new LinearGradientBrush(rect, top, bottom, 90f);
            g.FillPath(brush, path);
            // A stylised key cap with an arrow: input -> output.
            using var pen = new Pen(Color.White, Math.Max(2f, size / 12f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float m = size / 2f, a = size * 0.26f;
            g.DrawLine(pen, m - a, m, m + a, m);
            g.DrawLine(pen, m + a * 0.35f, m - a * 0.6f, m + a, m);
            g.DrawLine(pen, m + a * 0.35f, m + a * 0.6f, m + a, m);
        }
        nint h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
