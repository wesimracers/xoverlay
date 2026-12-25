using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>The driver's pulse. The heart does not beat: that would repaint the screen three times a second and tell nothing.</summary>
public sealed class HeartOverlay : Overlay
{
    public const string Id = "heart";
    private const double TooOld = 30;
    private const float High = 0.8f, VeryHigh = 0.9f;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = Id, Title = "Heart rate", Purpose = "Your pulse, from a watch or a chest strap.", Rate = 2, HundredPercent = 1.2f, SeeThrough = true,
        Options = [new NumberOption("highest", "Your highest pulse", "The number changes its colour at 80 and 90 percent of it. 0 = never.", 0, 0, 230, 1, "bpm")],
    };

    /// <summary>An even height, so that the two round halves of the background meet without a seam.</summary>
    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) =>
        ((5 * style.Unit) + HeartSize(style) + (int)MathF.Ceiling(style.Hero.Measure("000")), (style.Hero.CapHeight + (4 * style.Unit) + 1) / 2 * 2);

    private static int HeartSize(OverlayStyle style) => (int)(style.Hero.CapHeight * 1.15f);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var theme = style.Theme;
        var whole = new Box(0, 0, list.Width, list.Height);
        if (style.SeeThrough) list.Fill(whole, theme.Glass, list.Height / 2f);
        var heart = context.Heart;
        // When the game stands still its clock does too. The sender takes an old value away by itself; this is the second lock.
        var known = heart.Beats > 0 && context.Race.Now - heart.Clock < TooOld;
        var share = heart.Beats / style.Number("highest");
        var color = !known ? theme.Off : float.IsInfinity(share) || share < High ? theme.Key : share < VeryHigh ? theme.Caution : theme.Loss;
        var size = HeartSize(style);
        list.Shape(new Box(2 * style.Unit, (list.Height - size) / 2, size, size), Shapes.Heart, known ? theme.Loss : theme.Off);
        Span<char> buffer = stackalloc char[8];
        list.Text(Box.FromEdges((3 * style.Unit) + size, 0, list.Width - style.Unit, list.Height), known ? Format.Whole(buffer, heart.Beats) : Format.Missing, style.Hero, color, TextAlign.Center);
    }
}
