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
        FreeSize = (420, 12),
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Rpm);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var theme = style.Theme;
        var player = context.Race.Frame.Player;
        var shift = ShiftPoint(context);
        var share = player.Rpm / shift;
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

    private static float ShiftPoint(OverlayContext context)
    {
        var car = context.Race.Info.PlayerCar;
        if (context.Race.Settings.RedlineByCar.TryGetValue(car.Path, out var chosen) && chosen > 0) return chosen;
        if (context.Race.Frame.Player.ShiftRpm > 0) return context.Race.Frame.Player.ShiftRpm;
        return car.ShiftRpm > 0 ? car.ShiftRpm : car.RedlineRpm > 0 ? car.RedlineRpm : 9000;
    }
}
