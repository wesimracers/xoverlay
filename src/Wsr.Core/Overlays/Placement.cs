using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>Where overlays stand. An overlay hangs on one of its corners and grows away from it, so it never leaves the screen.</summary>
public static class Placement
{
    private const int Edge = 12, SnapDistance = 10;

    /// <summary>Start positions, as shares of the screen: the middle of the picture stays free, everything sits at the edges.</summary>
    private static readonly Dictionary<string, (Corner4 Anchor, float X, float Y)> Start = new()
    {
        ["relative"] = (Corner4.BottomLeft, 0.01f, 0.98f),
        ["standings"] = (Corner4.TopRight, 0.99f, 0.03f),
        ["fuel"] = (Corner4.BottomLeft, 0.32f, 0.98f),
        ["info"] = (Corner4.TopLeft, 0.01f, 0.03f),
        ["weather"] = (Corner4.TopLeft, 0.01f, 0.08f),
        ["sectors"] = (Corner4.TopLeft, 0.01f, 0.14f),
        ["rpm"] = (Corner4.TopLeft, 0.35f, 0.02f),
        ["alerts"] = (Corner4.TopLeft, 0.39f, 0.09f),
        ["inputs"] = (Corner4.BottomRight, 0.70f, 0.98f),
        ["tyres"] = (Corner4.BottomRight, 0.99f, 0.98f),
        ["heart"] = (Corner4.BottomRight, 0.86f, 0.98f),
        ["wind"] = (Corner4.BottomRight, 0.80f, 0.98f),
    };

    public static void PlaceNew(string id, OverlaySettings settings, Box screen, int order)
    {
        var (anchor, x, y) = Start.TryGetValue(id, out var known) ? known : (Corner4.TopLeft, 0.30f + (order % 4 * 0.05f), 0.20f + (order % 5 * 0.06f));
        settings.Anchor = anchor;
        settings.X = screen.X + (int)(screen.Width * x);
        settings.Y = screen.Y + (int)(screen.Height * y);
        settings.Placed = true;
    }

    public static Box Resolve(OverlaySettings settings, int width, int height)
    {
        var x = settings.Anchor is Corner4.TopRight or Corner4.BottomRight ? settings.X - width : settings.X;
        var y = settings.Anchor is Corner4.BottomLeft or Corner4.BottomRight ? settings.Y - height : settings.Y;
        return new Box(x, y, width, height);
    }

    /// <summary>Stores a new place and picks the corner nearest to the edge of the screen.</summary>
    public static void Store(OverlaySettings settings, Box place, Box screen)
    {
        var right = place.X + (place.Width / 2) > screen.X + (screen.Width / 2);
        var bottom = place.Y + (place.Height / 2) > screen.Y + (screen.Height / 2);
        settings.Anchor = (right, bottom) switch { (false, false) => Corner4.TopLeft, (true, false) => Corner4.TopRight, (false, true) => Corner4.BottomLeft, _ => Corner4.BottomRight };
        settings.X = right ? place.Right : place.X;
        settings.Y = bottom ? place.Bottom : place.Y;
        settings.Placed = true;
    }

    /// <summary>Brings an overlay back when its monitor is gone.</summary>
    public static Box KeepVisible(Box place, IReadOnlyList<Box> screens)
    {
        if (screens.Count == 0) return place;
        var best = screens[0];
        foreach (var screen in screens)
        {
            if (screen.Intersect(place).Area * 2 >= place.Area) return place;
            if (screen.Intersect(place).Area > best.Intersect(place).Area) best = screen;
        }
        return place with
        {
            X = Math.Clamp(place.X, best.X, Math.Max(best.X, best.Right - place.Width)),
            Y = Math.Clamp(place.Y, best.Y, Math.Max(best.Y, best.Bottom - place.Height)),
        };
    }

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
