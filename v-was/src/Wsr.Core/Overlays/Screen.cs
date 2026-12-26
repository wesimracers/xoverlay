using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>A monitor as Windows knows it now.</summary>
/// <param name="Id">Windows' device path: it stays the same when the monitors are numbered anew.</param>
/// <param name="Work">Without the task bar.</param>
/// <param name="Scale">1.0 at 100% in the Windows display settings.</param>
/// <param name="Pitch">Real size of one pixel in millimetres, NaN when the monitor does not tell.</param>
public sealed record Screen(nint Handle, string Id, Box Area, Box Work, bool Primary, float Scale, float Pitch)
{
    private const float ArcMinutes = 16, DigitHeight = 0.7f;

    /// <summary>Font size at text size 1: the digits then cover 16 arc minutes for the driver's eyes, whatever the monitor.</summary>
    public float ValuePixels(LookSettings look)
    {
        // Three monitors joined by the graphics card look like one very wide one. The driver gives the size of a single one.
        var width = Area.Width > Area.Height * 4 ? Area.Width / 3 : Area.Width;
        var pitch = look.ScreenInches > 0 ? look.ScreenInches * 25.4f / MathF.Sqrt(((float)width * width) + ((float)Area.Height * Area.Height)) : Pitch;
        return float.IsNaN(pitch) ? 15 * Scale : ValueMillimetres(look) / pitch;
    }

    /// <summary>The same size on the glass.</summary>
    public static float ValueMillimetres(LookSettings look) => MathF.Tan(ArcMinutes / 60 * MathF.PI / 180) * Math.Max(10, look.EyeDistance) * 10 / DigitHeight;
}
