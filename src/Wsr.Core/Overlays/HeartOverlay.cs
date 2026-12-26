using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>The driver's pulse. The heart does not beat: that would repaint the screen three times a second and tell nothing.</summary>
public sealed class HeartOverlay : Overlay
{
    public const string Id = "heart";
    private const double TooOld = 30;
    private const float High = 0.8f, VeryHigh = 0.9f, Line = 1.2f;
    /// <summary>100 % of the box is as large as 100 % of the box of the wind: they may stand side by side.</summary>
    private const float Box100 = OverlaySpec.Ordinary / Line;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = Id, Title = "Heart rate", Purpose = "Your pulse, from a watch or a chest strap.", Rate = 2, HundredPercent = Line, SeeThrough = true,
        Options =
        [
            new ChoiceOption("look", "Look", "The box looks like the one of the widget Wind.", "line", [("line", "In a line"), ("box", "In a box")]),
            new NumberOption("highest", "Your highest pulse", "The number changes its colour at 80 and 90 percent of it. 0 = never.", 0, 0, 230, 1, "bpm"),
        ],
    };

    private static bool IsBox(OverlayStyle style) => style.Choice("look") == "box";

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style)
    {
        if (IsBox(style))
        {
            style = style.Scaled(Box100);
            var (width, height, _) = WindOverlay.TwinOf(style);
            return (Math.Max(width, (int)MathF.Ceiling(style.Hero.Measure("000")) + (4 * style.Unit)), height);
        }
        // An even height, so that the two round halves of the background meet without a seam.
        return ((5 * style.Unit) + HeartSize(style) + (int)MathF.Ceiling(style.Hero.Measure("000")), (style.Hero.CapHeight + (4 * style.Unit) + 1) / 2 * 2);
    }

    private static int HeartSize(OverlayStyle style) => (int)(style.Hero.CapHeight * 1.15f);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var theme = style.Theme;
        var isBox = IsBox(style);
        if (isBox) style = style.Scaled(Box100);
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), theme.Glass, isBox ? 3 * style.Unit : list.Height / 2f);
        var heart = context.Heart;
        // When the game stands still its clock does too. The sender takes an old value away by itself; this is the second lock.
        var known = heart.Beats > 0 && context.Race.Now - heart.Clock < TooOld;
        var share = heart.Beats / style.Number("highest");
        var color = !known ? theme.Off : float.IsInfinity(share) || share < High ? theme.Key : share < VeryHigh ? theme.Caution : theme.Loss;
        Span<char> buffer = stackalloc char[8];
        var number = known ? Format.Whole(buffer, heart.Beats) : Format.Missing;
        if (isBox)
        {
            // The heart above, the number in the middle, and what it is where the box of the wind has its speed.
            var line = WindOverlay.TwinOf(style).Line with { Width = list.Width };
            var (high, large) = (line.Y - (style.Hero.CapHeight + (3 * style.Unit)), style.Hero.CapHeight);
            var side = Math.Max(large * 3 / 4, high - (3 * style.Unit));
            list.Shape(new Box((list.Width - side) / 2, 2 * style.Unit, side, side), Shapes.Heart, known ? theme.Loss : theme.Off);
            list.Text(new Box(0, line.Y - large - style.Unit, list.Width, large), number, style.Hero, color, TextAlign.Center);
            list.Text(line, "bpm", style.Label, theme.Label, TextAlign.Center);
            return;
        }
        var size = HeartSize(style);
        list.Shape(new Box(2 * style.Unit, (list.Height - size) / 2, size, size), Shapes.Heart, known ? theme.Loss : theme.Off);
        list.Text(Box.FromEdges((3 * style.Unit) + size, 0, list.Width - style.Unit, list.Height), number, style.Hero, color, TextAlign.Center);
    }
}
