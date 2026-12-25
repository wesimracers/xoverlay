using Wsr.Core.Drawing;

namespace Wsr.Core.Overlays;

/// <summary>
/// The frame and the name around an overlay while the driver moves it. Both stand outside, in a window of their own: on the
/// overlay itself the name would cover a heading and the frame the ends of numbers.
/// </summary>
/// <param name="Name">Empty when every side is taken. What an overlay shows says well enough which one it is.</param>
/// <param name="Window">All of it, as far as the screen goes.</param>
public readonly record struct MoveSign(Box Overlay, Box Name, Box Window, SizedFont Font)
{
    private const int Line = 2;

    /// <param name="fonts">The first one in which the name finds a free place.</param>
    /// <param name="taken">Where other overlays and their names stand.</param>
    public static MoveSign Around(Box overlay, string name, ReadOnlySpan<SizedFont> fonts, Box screen, List<Box> taken)
    {
        var frame = overlay.Inset(-Line);
        foreach (var font in fonts)
        {
            var (width, height) = ((int)MathF.Ceiling(font.Measure(name)) + font.Size, font.CapHeight + Math.Max(6, font.Size / 2));
            int left = Math.Max(frame.X, screen.X), right = Math.Min(frame.Right, screen.Right) - width, top = Math.Max(frame.Y, screen.Y), foot = Math.Min(frame.Bottom, screen.Bottom) - height;
            foreach (var (x, y) in (ReadOnlySpan<(int, int)>)[(left, frame.Y - height), (right, frame.Y - height), (left, frame.Bottom), (right, frame.Bottom), (frame.Right, top), (frame.Right, foot), (frame.X - width, top), (frame.X - width, foot)])
            {
                var place = new Box(x, y, width, height);
                if (place.Intersect(screen) == place && !taken.Exists(other => other.Overlaps(place))) return new MoveSign(overlay, place, frame.Union(place).Intersect(screen), font);
            }
        }
        return new MoveSign(overlay, default, frame.Intersect(screen), fonts[0]);
    }

    /// <summary>The same picture, wherever on the screen it stands.</summary>
    public bool LooksLike(in MoveSign other) => (Inside(Overlay), Inside(Name), Window.Width, Window.Height, Font) == (other.Inside(other.Overlay), other.Inside(other.Name), other.Window.Width, other.Window.Height, other.Font);

    public void Compose(DisplayList list, string name, Theme theme)
    {
        list.Begin(Window.Width, Window.Height, Rgba.Transparent);
        list.Stroke(Inside(Overlay.Inset(-Line)), theme.Caution, Line);
        if (Name.IsEmpty) return;
        list.Fill(Inside(Name), theme.Caution);
        list.Text(Inside(Name), name, Font, theme.Panel, TextAlign.Center);
    }

    /// <summary>In pixels of the window.</summary>
    private Box Inside(Box box) => box.IsEmpty ? default : box.Offset(-Window.X, -Window.Y);
}
