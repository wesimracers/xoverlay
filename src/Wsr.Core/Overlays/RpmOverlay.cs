using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.Core.Overlays;

/// <summary>
/// Revolutions as 24 blocks that wake up near the shift point. Blocks change only a few times per second, a sliding bar
/// would change sixty times and cost more smoothness than all tables together. In the pit lane it watches the speed instead.
/// </summary>
public sealed class RpmOverlay : Overlay
{
    private const int Blocks = 24;
    private const float WakesAt = 0.70f, CautionFrom = 0.60f, RedFrom = 0.88f;
    /// <summary>Revs that swing around a border would make a block flicker: it goes out only when they are this far below, in blocks; the shift light in shares of the shift point.</summary>
    private const float Play = 0.4f, ShiftPlay = 0.03f;
    /// <summary>Without a shift point from the game: a bit before the engine is cut off.</summary>
    private const float ShareOfLimiter = 0.97f;
    /// <summary>m/s over the limit of the pit lane that a limiter needs to settle.</summary>
    private const float Tolerance = 0.4f;
    /// <summary>Seconds of red, and as many without it, from the shift point on.</summary>
    private const double Flash = 0.1;
    private int _lit;
    private bool _shift;
    private double _shiftsSince;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = "rpm", Title = "RPM", Purpose = "When to shift, seen from the corner of your eye.", Rate = 30, OnByDefault = true, HoldsWhenBusy = false,
        // FreeSize = (420, 12), Least = (0.5f, 0.7f),  // 261226-201731 CLA
        FreeSize = (420, 12), Least = (0.5f, 0.7f), DrawsPanel = true, Options = [BarThickness.Own],  // 261226-201731 CLA
    };

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => style.Size;

    public override bool HasData(OverlayContext context) => !float.IsNaN(context.Race.Frame.Player.Rpm);

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, theme) = (context.Race, style.Theme);
        var player = race.Frame.Player;
        var whole = new Box(0, 0, list.Width, list.Height);
        // if (style.SeeThrough) list.Fill(whole, theme.Glass);  // 261226-160929 CLA
        // removed  261226-201731 CLA
        var inLane = race.Me >= 0 && race.Pits[race.Me].InLane;
        // if (inLane || player.PitLimiter)  // 261226-201731 CLA
        var isLimited = inLane || player.PitLimiter;  // 261226-201731 CLA
        // The words for the pit lane need all of the window, however thin the bar is.
        var bar = isLimited ? whole : BarThickness.Of(style, whole);
        var ground = BarThickness.Ground(bar, whole);
        if (isLimited)
        {
            if (!style.IsGuest) list.Fill(ground, style.Panel);
            Limit(style, list, whole, race.Info.Track.PitSpeedLimit, inLane, player.Speed);
            return;
        }
        var share = player.Rpm / ShiftPoint(context);
        // _shift = share >= (_shift ? 1 - ShiftPlay : 1);  // 261226-174142 CLA
        var shifts = share >= (_shift ? 1 - ShiftPlay : 1);  // 261226-174142 CLA
        if (shifts && !_shift) _shiftsSince = race.Now;
        _shift = shifts;
        if (_shift)
        {
            // Higher than the blocks, and it flashes: a change of the whole shape is seen without looking, one more red block is not.
            // list.Fill(whole, theme.LapDown);  // 261226-174142 CLA
            // removed  261226-174142 CLA
            list.Fill(ground, (int)((race.Now - _shiftsSince) / Flash) % 2 == 0 ? theme.Critical : theme.PanelAlt);
            return;
        }
        if (!style.IsGuest) list.Fill(ground, style.Panel);
        var level = (share - WakesAt) / (1 - WakesAt) * Blocks;
        if (!(level <= _lit) || level < _lit - 1 - Play) _lit = Math.Clamp((int)MathF.Ceiling(level), 0, Blocks);
        // Close to the limit all of them are red: nothing green tells him that there is time.
        var isRed = _lit > RedFrom * Blocks;
        var gap = Math.Max(1, style.Unit * 2 / 3);
        var air = bar == whole ? list.Height / 7 : 0;
        var (top, bottom) = (bar.Y + air, bar.Bottom - air);
        // Inside of another overlay it goes from edge to edge.
        // var (top, bottom) = (list.Height / 7, list.Height - (list.Height / 7));  // 261226-201731 CLA
        var (edge, room) = style.IsGuest ? (0, list.Width + gap) : (1, list.Width - 2);  // 261226-201731 CLA
        for (var i = 0; i < Blocks; i++)
        {
            // var left = 1 + (i * (list.Width - 2) / Blocks);  // 261226-160929 CLA
            var left = edge + (i * room / Blocks);  // 261226-160929 CLA
            // var right = 1 + ((i + 1) * (list.Width - 2) / Blocks) - gap;  // 261226-160929 CLA
            var right = edge + ((i + 1) * room / Blocks) - gap;  // 261226-160929 CLA
            var place = i / (float)Blocks;
            // var color = i >= _lit ? theme.PanelAlt : place >= RedFrom ? theme.Critical : place >= CautionFrom ? theme.Caution : theme.Gain;  // 261226-174142 CLA
            var color = i >= _lit ? theme.PanelAlt : isRed ? theme.Critical : place >= CautionFrom ? theme.Caution : theme.Gain;  // 261226-174142 CLA
            list.Fill(Box.FromEdges(left, top, right, bottom), color);
        }
    }

    /// <summary>Amber with the limit; red when the car is too fast for it, because that costs a penalty. Also red-hot news: a limiter that is still on outside of the lane.</summary>
    private static void Limit(OverlayStyle style, DisplayList list, Box whole, float limit, bool inLane, float speed)
    {
        var theme = style.Theme;
        var tooFast = inLane && speed > limit + Tolerance;
        list.Fill(whole.Inset(1), tooFast ? theme.Critical : theme.Caution);
        // It grows with a bar that he has pulled higher.
        var font = style.Sized(Math.Max(style.Label.Size, Math.Min(whole.Height * 0.72f, whole.Width * 0.09f)));
        if (font.CapHeight + 2 > whole.Height) return;
        Span<char> buffer = stackalloc char[24];
        var text = !inLane ? "LIMITER ON" : limit > 0 ? Format.Line(buffer, $"{(tooFast ? "TOO FAST, MAX" : "PIT")} {(int)MathF.Round(style.Units.Speed(limit))}") : "PIT";
        list.Text(whole, text, font, tooFast ? Rgba.White : theme.Panel, TextAlign.Center);
    }

    private static float ShiftPoint(OverlayContext context)
    {
        var car = context.Race.Info.PlayerCar;
        if (context.Race.Settings.RedlineByCar.TryGetValue(car.Path, out var chosen) && chosen > 0) return chosen;
        if (context.Race.Frame.Player.ShiftRpm > 0) return context.Race.Frame.Player.ShiftRpm;
        return car.ShiftRpm > 0 ? car.ShiftRpm : car.RedlineRpm > 0 ? car.RedlineRpm * ShareOfLimiter : 9000;
    }
}
