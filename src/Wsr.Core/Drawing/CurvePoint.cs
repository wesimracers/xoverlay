using System.Runtime.InteropServices;

namespace Wsr.Core.Drawing;

/// <summary>
/// A point of a curve, see <see cref="DisplayList.Trace(Box, ReadOnlySpan{CurvePoint}, float, Rgba)"/>. It stands wherever it belongs and not in the middle of a pixel: so a curve that glides keeps its shape, and a
/// short peak its height. It may lie a little beside the box, because a thick pen reaches in from there.
/// </summary>
/// <param name="Place">Sixteenths of a pixel from <see cref="Beside"/> pixels left of the box.</param>
/// <param name="Height">0 at the bottom of the box, 65535 at its top. So fine that nobody sees a step in it, however large it is.</param>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct CurvePoint(ushort Place, ushort Height)
{
    /// <summary>Pixels.</summary>
    public const int Beside = 16, Widest = (ushort.MaxValue / Parts) - (2 * Beside);
    private const int Parts = 16;

    /// <param name="x">Pixels from the left edge of the box.</param>
    /// <param name="height">0 to 1.</param>
    public CurvePoint(float x, float height) : this((ushort)Math.Clamp(((x + Beside) * Parts) + 0.5f, 0, ushort.MaxValue), (ushort)((Math.Clamp(height, 0, 1) * ushort.MaxValue) + 0.5f))
    {
    }

    public float X => (Place / (float)Parts) - Beside;
    public float Y => Height / (float)ushort.MaxValue;
}
