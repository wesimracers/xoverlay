using Wsr.Core.Drawing;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Overlays;

/// <summary>
/// The car from above and nothing else: in its normal colour, and a side that was hit is yellow for a light hit and red for a hard one. His words: "only the car, nothing else".
/// </summary>
public sealed class DamageOverlay : Overlay
{
    public const string Id = "damage";
    /// <summary>In the order of <see cref="CarSide"/>. The car stands in a field of 24 x 24 and is 13 wide.</summary>
    private static readonly int[] Panels =
    [
        Shapes.Add("M9.8 1 L14.2 1 L14.2 5.2 L9.8 5.2 Z"), Shapes.Add("M14.6 1.1 Q17.2 1.5 17.5 4.2 L17.5 7.4 L14.6 5.6 Z"), Shapes.Add("M17.5 7.9 L15.6 8.8 L15.6 15.4 L17.5 16.3 Z"),
        Shapes.Add("M17.5 16.8 L14.6 18.6 L14.6 22.9 L16.4 22.9 Q17.5 22.6 17.5 21.2 Z"), Shapes.Add("M9.8 18.9 L14.2 18.9 L14.2 23 L9.8 23 Z"), Shapes.Add("M6.5 16.8 L9.4 18.6 L9.4 22.9 L7.6 22.9 Q6.5 22.6 6.5 21.2 Z"),
        Shapes.Add("M6.5 7.9 L8.4 8.8 L8.4 15.4 L6.5 16.3 Z"), Shapes.Add("M9.4 1.1 Q6.8 1.5 6.5 4.2 L6.5 7.4 L9.4 5.6 Z"),
    ];
    private static readonly int Middle = Shapes.Add("M9 7.6 Q12 6 15 7.6 L15 16.4 Q12 18 9 16.4 Z"), Glass = Shapes.Add("M9.6 8.9 Q12 7.6 14.4 8.9 L13.9 11 Q12 10.3 10.1 11 Z");
    private static readonly int[] Wheels = [Shapes.Add("M4.6 3.6 L6 3.6 L6 7.8 L4.6 7.8 Z"), Shapes.Add("M18 3.6 L19.4 3.6 L19.4 7.8 L18 7.8 Z"), Shapes.Add("M4.6 16.4 L6 16.4 L6 20.6 L4.6 20.6 Z"), Shapes.Add("M18 16.4 L19.4 16.4 L19.4 20.6 L18 20.6 Z")];
    /// <summary>How often the size of ordinary text the car is high, and shares of its field of 24 that are only air at its left and right.</summary>
    private const float Times = 7;
    private const float Air = 3.6f / 24;

    public override OverlaySpec Spec { get; } = new()
    {
        Id = Id, Title = "Damage", Purpose = "Where was your car hit? Yellow is a light hit, red a hard one. No game says which part is broken, so the side is measured from the hit.", Rate = 4, SeeThrough = true, InGarageByDefault = true, Audience = Audience.NotRivals,
        Options = [new SwitchOption("only-hurt", "Only after a hit", "A sound car is not shown.", false)],
    };

    public override bool HasData(OverlayContext context) => !context.Race.IsFilm;

    private static int CarSize(OverlayStyle style) => (int)(Times * style.Value.Size);

    public override (int Width, int Height) Measure(OverlayContext context, OverlayStyle style) => ((int)(CarSize(style) * (1 - (2 * Air))) + (2 * style.Unit), CarSize(style) + (2 * style.Unit));

    public override void Compose(OverlayContext context, OverlayStyle style, DisplayList list)
    {
        var (race, theme) = (context.Race, style.Theme);
        var (damage, player) = (race.Damage, race.Frame.Player);
        var isExample = context.Example && !damage.WasHit;
        var isBroken = damage.Body is BodyState.Damaged or BodyState.Heavy;
        if (!isExample && !damage.WasHit && !isBroken && (player.Trouble & CarTrouble.FlatTyre) == 0 && !damage.IsBent && style.Switch("only-hurt")) return;
        if (style.SeeThrough) list.Fill(new Box(0, 0, list.Width, list.Height), theme.Glass, 3 * style.Unit);
        else if (!style.IsGuest) list.Fill(new Box(0, 0, list.Width, list.Height), style.Panel);

        var size = Math.Min(list.Height - (2 * style.Unit), (int)((list.Width - (2 * style.Unit)) / (1 - (2 * Air))));
        var car = new Box((list.Width - size) / 2, (list.Height - size) / 2, size, size);
        // The game says that the car is damaged, but nobody has felt where: we came later, or it was too light. Then the middle says it.
        list.Shape(car, Middle, isBroken && !damage.WasHit ? damage.Body == BodyState.Heavy ? theme.Critical : theme.Caution : theme.Line);
        list.Shape(car, Glass, theme.Off);
        for (var side = 0; side < Panels.Length; side++)
        {
            var hit = isExample ? side == (int)CarSide.FrontRight ? HitStrength.Hard : side == (int)CarSide.Right ? HitStrength.Light : HitStrength.None : damage[(CarSide)side];
            list.Shape(car, Panels[side], hit switch { HitStrength.Hard => theme.Critical, HitStrength.Light => theme.Caution, _ => theme.Label });
        }
        for (var wheel = 0; wheel < Wheels.Length; wheel++)
        {
            var isLost = ((int)player.Trouble & (((int)CarTrouble.FlatLeftFront | (int)CarTrouble.GoneLeftFront) << wheel)) != 0;
            list.Shape(car, Wheels[wheel], (isLost ? HitStrength.Hard : damage.Bent(wheel)) switch { HitStrength.Hard => theme.Critical, HitStrength.Light => theme.Caution, _ => theme.Off });
        }
    }
}
