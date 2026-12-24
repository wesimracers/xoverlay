using Wsr.Core.Drawing;
using Wsr.Core.Settings;

namespace Wsr.Core.Overlays;

/// <summary>
/// Revolutions as 24 blocks that wake up near the shift point. Blocks change only a few times per second, a sliding bar
/// would change sixty times and cost more smoothness than all tables together.
/// </summary>
public sealed class RpmOverlay : Overlay
{
    private const int Blocks = 24;
    private const float WakesAt = 0.70f, CautionFrom = 0.60f, RedFrom = 0.88f;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "rpm", Title = "RPM", Purpose = "Tells you when to shift from the corner of your eye.", Rate = 30, OnByDefault = true, HoldsWhenBusy = false,
        Options =
        [
            new NumberOption("width", "Width", "In pixels at normal text size.", 420, 120, 1600, 10, "px"),
            new NumberOption("height", "Height", "", 12, 6, 60, 1, "px"),
            new NumberOption("redline", "Shift point", "Revolutions per minute. 0 takes the value of the car.", 0, 0, 20000, 50, "rpm"),
        ],
    };

    public override (int Width, int Height) Measure(OverlayStyle style) => ((int)style.Number("width"), (int)style.Number("height"));

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Rpm);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var theme = style.Theme;
        var player = context.Race.Frame.Player;
        var shift = ShiftPoint(context, style);
        var share = context.Editing ? 0.93f : player.Rpm / shift;
        var whole = new Box(0, 0, list.Width, list.Height);
        if (player.PitLimiter)
        {
            list.Fill(whole.Inset(1), theme.Caution);
            return;
        }
        if (share >= 1)
        {
            list.Fill(whole, theme.LapDown);
            return;
        }
        var lit = (int)MathF.Ceiling((share - WakesAt) / (1 - WakesAt) * Blocks);
        const int gap = 2;
        for (var i = 0; i < Blocks; i++)
        {
            var left = 1 + (i * (list.Width - 2) / Blocks);
            var right = 1 + ((i + 1) * (list.Width - 2) / Blocks) - gap;
            var place = i / (float)Blocks;
            var color = i >= lit ? theme.PanelAlt : place >= RedFrom ? theme.Critical : place >= CautionFrom ? theme.Caution : theme.Gain;
            list.Fill(Box.FromEdges(left, 1, right, list.Height - 1), color);
        }
    }

    private static float ShiftPoint(OverlayContext context, OverlayStyle style)
    {
        var chosen = style.Number("redline");
        if (chosen > 0) return chosen;
        var car = context.Race.Info.PlayerCar;
        return car.ShiftRpm > 0 ? car.ShiftRpm : car.RedlineRpm > 0 ? car.RedlineRpm : 9000;
    }
}
