using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>The part of an overlay that the driver holds with the mouse. A corner is two of them, None is its middle.</summary>
[Flags]
public enum Edges : byte { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

/// <summary>
/// Where overlays stand: a monitor, one of its six anchor points and a distance from it. A layout therefore survives
/// another resolution, another main monitor and other text sizes.
/// </summary>
public static class Placement
{
    private const int Edge = 12, SnapDistance = 10;

    /// <summary>Start positions as shares of a 16:9 picture: the middle stays free, everything sits at the edges.</summary>
    private static readonly Dictionary<string, (Anchor Anchor, float X, float Y)> Start = new()
    {
        ["now"] = (Anchor.Bottom, 0, 0.16f),
        ["strategy"] = (Anchor.BottomLeft, 0.01f, 0.18f),
        ["map"] = (Anchor.TopRight, 0.01f, 0.52f),
        ["engineer"] = (Anchor.TopLeft, 0.185f, 0.034f),
        ["chat"] = (Anchor.TopLeft, 0.01f, 0.36f),
        ["radar"] = (Anchor.Bottom, 0, 0.30f),
        ["relative"] = (Anchor.BottomLeft, 0.01f, 0.02f),
        ["standings"] = (Anchor.TopRight, 0.01f, 0.03f),
        ["fuel"] = (Anchor.BottomLeft, 0.285f, 0.02f),
        ["info"] = (Anchor.TopLeft, 0.01f, 0.03f),
        ["weather"] = (Anchor.TopLeft, 0.01f, 0.08f),
        ["sectors"] = (Anchor.TopLeft, 0.01f, 0.14f),
        ["splits"] = (Anchor.TopLeft, 0.235f, 0.33f),
        ["damage"] = (Anchor.BottomRight, 0.225f, 0.12f),
        ["rpm"] = (Anchor.Top, 0, 0.02f),
        ["delta"] = (Anchor.Top, 0, 0.05f),
        ["alerts"] = (Anchor.Top, 0, 0.10f),
        ["inputs"] = (Anchor.BottomRight, 0.30f, 0.02f),
        ["tyres"] = (Anchor.BottomRight, 0.01f, 0.02f),
        ["heart"] = (Anchor.BottomRight, 0.15f, 0.02f),
        ["wind"] = (Anchor.BottomRight, 0.207f, 0.02f),
    };

    public static void PlaceNew(string id, OverlaySettings settings, Box screen, int order)
    {
        var (anchor, x, y) = Start.TryGetValue(id, out var known) ? known : (Anchor.TopLeft, 0.30f + (order % 4 * 0.05f), 0.20f + (order % 5 * 0.06f));
        // On an ultra-wide or triple screen the edges are far outside of what the driver looks at.
        var width = Math.Min(screen.Width, screen.Height * 16 / 9);
        var outside = anchor is Anchor.Top or Anchor.Bottom ? 0 : (screen.Width - width) / 2;
        settings.Monitor = "";
        settings.Anchor = anchor;
        settings.X = outside + (int)(width * x);
        settings.Y = (int)(screen.Height * y);
        settings.Placed = true;
    }

    /// <param name="screen">The monitor the overlay belongs to.</param>
    public static Box Resolve(OverlaySettings settings, Box screen, int width, int height)
    {
        var x = settings.Anchor switch
        {
            Anchor.TopLeft or Anchor.BottomLeft => screen.X + settings.X,
            Anchor.TopRight or Anchor.BottomRight => screen.Right - settings.X - width,
            _ => screen.X + ((screen.Width - width) / 2) + settings.X,
        };
        var y = settings.Anchor >= Anchor.BottomLeft ? screen.Bottom - settings.Y - height : screen.Y + settings.Y;
        return KeepInside(new Box(x, y, width, height), screen);
    }

    /// <summary>Stores a new place and picks the anchor nearest to it.</summary>
    /// <param name="growsDown">See <see cref="OverlaySpec.GrowsDown"/>.</param>
    // public static void Store(OverlaySettings settings, Box place, Box screen, string monitor)  // 261231-193552 CLA
    public static void Store(OverlaySettings settings, Box place, Box screen, string monitor, bool growsDown = false)  // 261231-193552 CLA
    {
        var fromMiddle = place.X + (place.Width / 2) - screen.X - (screen.Width / 2);
        // var bottom = place.Y + (place.Height / 2) > screen.Y + (screen.Height / 2);  // 261231-193552 CLA
        var bottom = !growsDown && place.Y + (place.Height / 2) > screen.Y + (screen.Height / 2);  // 261231-193552 CLA
        settings.Monitor = monitor;
        settings.Y = bottom ? screen.Bottom - place.Bottom : place.Y - screen.Y;
        if (Math.Abs(fromMiddle) < screen.Width / 12)
        {
            settings.Anchor = bottom ? Anchor.Bottom : Anchor.Top;
            settings.X = place.X - screen.X - ((screen.Width - place.Width) / 2);
        }
        else if (fromMiddle > 0)
        {
            settings.Anchor = bottom ? Anchor.BottomRight : Anchor.TopRight;
            settings.X = screen.Right - place.Right;
        }
        else
        {
            settings.Anchor = bottom ? Anchor.BottomLeft : Anchor.TopLeft;
            settings.X = place.X - screen.X;
        }
        settings.Placed = true;
    }

    /// <summary>The monitor an overlay belongs to; the one with the game when its own is not connected or none was chosen.</summary>
    public static Screen Home(OverlaySettings settings, IReadOnlyList<Screen> screens, Screen game)
    {
        if (settings.Monitor.Length > 0)
            foreach (var screen in screens)
                if (screen.Id == settings.Monitor) return screen;
        return game;
    }

    /// <summary>What he holds when the mouse is there: an edge, a corner, or all of it.</summary>
    /// <param name="reach">So far from its edges, in pixels. Of a thin bar a third stays to move it by.</param>
    public static Edges EdgesAt(Box overlay, int x, int y, int reach)
    {
        var (across, down) = (Math.Min(reach, overlay.Width / 3), Math.Min(reach, overlay.Height / 3));
        int left = x - overlay.X, top = y - overlay.Y, right = overlay.Right - 1 - x, bottom = overlay.Bottom - 1 - y;
        // Near a corner an edge is the corner: that is easier to hit.
        var isSide = left < across || right < across;
        var isEnd = top < down || bottom < down;
        if (!isSide && !isEnd) return Edges.None;
        var (wide, high) = (isEnd ? 2 * across : across, isSide ? 2 * down : down);
        return (left < wide ? Edges.Left : right < wide ? Edges.Right : Edges.None) | (top < high ? Edges.Top : bottom < high ? Edges.Bottom : Edges.None);
    }

    /// <summary>
    /// The room that an overlay gets when he pulls it so far. An edge stops at that of the screen, and snaps to that of another overlay. A corner goes along the diagonal, however crooked he pulls, so that the
    /// overlay keeps its shape.
    /// </summary>
    public static (int Width, int Height) Pull(Box overlay, Edges held, int dx, int dy, Box screen, ReadOnlySpan<Box> others)
    {
        int left = overlay.X, top = overlay.Y, right = overlay.Right, bottom = overlay.Bottom;
        if (held.HasFlag(Edges.Left)) left = Math.Max(screen.X, left + dx);
        if (held.HasFlag(Edges.Right)) right = Math.Min(screen.Right, right + dx);
        if (held.HasFlag(Edges.Top)) top = Math.Max(screen.Y, top + dy);
        if (held.HasFlag(Edges.Bottom)) bottom = Math.Min(screen.Bottom, bottom + dy);
        switch (held)
        {
            case Edges.Left: left = Nearest(left, screen.X + Edge, others, static other => (other.X, other.Right + 4)); break;
            case Edges.Right: right = Nearest(right, screen.Right - Edge, others, static other => (other.Right, other.X - 4)); break;
            case Edges.Top: top = Nearest(top, screen.Y + Edge, others, static other => (other.Y, other.Bottom + 4)); break;
            case Edges.Bottom: bottom = Nearest(bottom, screen.Bottom - Edge, others, static other => (other.Bottom, other.Y - 4)); break;
        }
        var (width, height) = (Math.Max(1, right - left), Math.Max(1, bottom - top));
        if (held is Edges.Left or Edges.Right or Edges.Top or Edges.Bottom) return (width, height);
        var times = (((float)width * overlay.Width) + ((float)height * overlay.Height)) / (((float)overlay.Width * overlay.Width) + ((float)overlay.Height * overlay.Height));
        var (most, highest) = (held.HasFlag(Edges.Left) ? overlay.Right - screen.X : screen.Right - overlay.X, held.HasFlag(Edges.Top) ? overlay.Bottom - screen.Y : screen.Bottom - overlay.Y);
        times = Math.Min(times, Math.Min((float)most / overlay.Width, (float)highest / overlay.Height));
        return (Math.Max(1, (int)MathF.Round(overlay.Width * times)), Math.Max(1, (int)MathF.Round(overlay.Height * times)));

        static int Nearest(int line, int ofScreen, ReadOnlySpan<Box> others, Func<Box, (int, int)> lines)
        {
            var best = ofScreen;
            foreach (var other in others)
            {
                var (one, two) = lines(other);
                if (Math.Abs(one - line) < Math.Abs(best - line)) best = one;
                if (Math.Abs(two - line) < Math.Abs(best - line)) best = two;
            }
            return Math.Abs(best - line) <= SnapDistance ? best : line;
        }
    }

    /// <summary>In another size, with the sides that he does not hold where they were. A round one that gets wider although he pulls it down moves away from the edge of the screen.</summary>
    public static Box Resized(Box overlay, Edges held, int width, int height, Box screen) =>
        KeepInside(new Box(held.HasFlag(Edges.Left) ? overlay.Right - width : overlay.X, held.HasFlag(Edges.Top) ? overlay.Bottom - height : overlay.Y, width, height), screen);

    private static Box KeepInside(Box place, Box screen) => place with
    {
        X = Math.Clamp(place.X, screen.X, Math.Max(screen.X, screen.Right - place.Width)),
        Y = Math.Clamp(place.Y, screen.Y, Math.Max(screen.Y, screen.Bottom - place.Height)),
    };

    /// <summary>Pulls a dragged overlay to screen edges, the middle, and the edges of other overlays.</summary>
    public static Box Snap(Box place, Box screen, ReadOnlySpan<Box> others)
    {
        int moveX = SnapDistance + 1, moveY = SnapDistance + 1;
        TryX(screen.X + Edge - place.X);
        TryX(screen.Right - Edge - place.Right);
        TryX(screen.X + (screen.Width / 2) - place.X - (place.Width / 2));
        TryY(screen.Y + Edge - place.Y);
        TryY(screen.Bottom - Edge - place.Bottom);
        foreach (var other in others)
        {
            TryX(other.X - place.X);
            TryX(other.Right - place.Right);
            TryX(other.Right + 4 - place.X);
            TryX(other.X - 4 - place.Right);
            TryY(other.Y - place.Y);
            TryY(other.Bottom - place.Bottom);
            TryY(other.Bottom + 4 - place.Y);
            TryY(other.Y - 4 - place.Bottom);
        }
        return place.Offset(Math.Abs(moveX) <= SnapDistance ? moveX : 0, Math.Abs(moveY) <= SnapDistance ? moveY : 0);

        void TryX(int distance)
        {
            if (Math.Abs(distance) < Math.Abs(moveX)) moveX = distance;
        }

        void TryY(int distance)
        {
            if (Math.Abs(distance) < Math.Abs(moveY)) moveY = distance;
        }
    }
}
