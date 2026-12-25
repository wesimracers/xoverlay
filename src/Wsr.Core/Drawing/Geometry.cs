namespace Wsr.Core.Drawing;

/// <summary>A colour as 0xAARRGGBB with straight (not premultiplied) alpha.</summary>
public readonly record struct Rgba(uint Value)
{
    public static readonly Rgba Transparent = new(0);
    public static readonly Rgba Black = new(0xFF000000);
    public static readonly Rgba White = new(0xFFFFFFFF);

    public byte A => (byte)(Value >> 24);
    public byte R => (byte)(Value >> 16);
    public byte G => (byte)(Value >> 8);
    public byte B => (byte)Value;

    /// <summary>The one that comes with a record asks <see cref="ReadableInk"/> for its text too, and that one its own, without end.</summary>
    public override string ToString() => $"#{Value:X8}";

    /// <summary>An opaque colour from 0xRRGGBB.</summary>
    public static Rgba Rgb(int rgb) => new(0xFF000000 | ((uint)rgb & 0xFFFFFF));

    public static Rgba Rgb(byte r, byte g, byte b) => new(0xFF000000 | (uint)(r << 16) | (uint)(g << 8) | b);

    /// <summary>Reads "#RRGGBB".</summary>
    public static bool TryParse(string text, out Rgba color)
    {
        color = default;
        if (text.Length != 7 || text[0] != '#' || !int.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var rgb)) return false;
        color = Rgb(rgb);
        return true;
    }

    public Rgba WithAlpha(float alpha) => new(((uint)Math.Clamp((int)(alpha * 255f + 0.5f), 0, 255) << 24) | (Value & 0xFFFFFF));

    /// <summary>Straight mix of two colours; 0 gives this one, 1 gives the other.</summary>
    public Rgba Mix(Rgba other, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return new(((uint)Lerp(A, other.A, amount) << 24) | ((uint)Lerp(R, other.R, amount) << 16)
            | ((uint)Lerp(G, other.G, amount) << 8) | (uint)Lerp(B, other.B, amount));
    }

    /// <summary>How bright the eye sees the colour, 0..1.</summary>
    public float Luminance => (0.2126f * Linear(R)) + (0.7152f * Linear(G)) + (0.0722f * Linear(B));

    /// <summary>Black or white, whichever is easier to read on this colour.</summary>
    public Rgba ReadableInk => Luminance > 0.30f ? new(0xFF0B0E13) : White;

    private static int Lerp(byte a, byte b, float t) => (int)(a + ((b - a) * t) + 0.5f);

    private static float Linear(byte channel)
    {
        var c = channel / 255f;
        return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    }
}

/// <summary>A rectangle in whole pixels.</summary>
public readonly record struct Box(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;

    public static Box FromEdges(int left, int top, int right, int bottom) => new(left, top, right - left, bottom - top);

    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;

    public bool Overlaps(Box other) => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom && !IsEmpty && !other.IsEmpty;

    public Box Intersect(Box other)
    {
        var left = Math.Max(X, other.X);
        var top = Math.Max(Y, other.Y);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? default : FromEdges(left, top, right, bottom);
    }

    public Box Union(Box other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return FromEdges(Math.Min(X, other.X), Math.Min(Y, other.Y), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    }

    public Box Inset(int by) => Inset(by, by);

    public Box Inset(int horizontal, int vertical) => new(X + horizontal, Y + vertical, Width - (2 * horizontal), Height - (2 * vertical));

    public Box Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);
}

public enum TextAlign : byte { Left, Center, Right }
