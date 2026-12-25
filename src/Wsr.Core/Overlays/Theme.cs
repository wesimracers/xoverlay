using Wsr.Core.Drawing;

namespace Wsr.Core.Overlays;

public enum ColorSet : byte
{
    Standard,
    /// <summary>Gains blue, losses orange: for drivers who mix up red and green.</summary>
    ColorBlind,
}

/// <summary>
/// Every colour with a meaning. Quiet by default: grey and white are the normal state, a colour says "different from
/// normal", and no colour ever carries a meaning alone; there is always a sign, a word or a shape as well.
/// </summary>
public sealed class Theme
{
    public static readonly Theme Standard = new(ColorSet.Standard), ColorBlind = new(ColorSet.ColorBlind);

    private Theme(ColorSet set)
    {
        Set = set;
        var blind = set == ColorSet.ColorBlind;
        Gain = Rgba.Rgb(blind ? 0x5CB3FF : 0x4BE3B4);
        Loss = Rgba.Rgb(blind ? 0xFF9F45 : 0xFF6A55);
        LapUp = Rgba.Rgb(blind ? 0xFFB070 : 0xFF8F80);
    }

    public ColorSet Set { get; }

    // Surfaces
    public Rgba Panel { get; } = Rgba.Rgb(0x101317);
    public Rgba PanelAlt { get; } = Rgba.Rgb(0x171B21);
    /// <summary>Behind the player's own row.</summary>
    public Rgba Mine { get; } = Rgba.Rgb(0x253040);
    public Rgba Line { get; } = Rgba.Rgb(0x2B323C);
    /// <summary>Behind see-through overlays, so text stays readable over any picture.</summary>
    public Rgba Glass { get; } = new(0xB0101317);

    // Text
    public Rgba Key { get; } = Rgba.Rgb(0xF2F4F7);
    public Rgba Text { get; } = Rgba.Rgb(0xB8C0CC);
    public Rgba Label { get; } = Rgba.Rgb(0x8C96A5);
    public Rgba LabelOnMine { get; } = Rgba.Rgb(0xA7B0BD);
    /// <summary>Missing or old values only, never real data.</summary>
    public Rgba Off { get; } = Rgba.Rgb(0x5C6572);

    // Meaning
    public Rgba Gain { get; }
    public Rgba Loss { get; }
    /// <summary>Best of everybody. Always with a star.</summary>
    public Rgba Best { get; } = Rgba.Rgb(0xD08CFF);
    public Rgba Caution { get; } = Rgba.Rgb(0xFFC53D);
    /// <summary>Filled block with white text.</summary>
    public Rgba Critical { get; } = Rgba.Rgb(0xD81E3C);
    /// <summary>A car the player has lapped, with a line under the gap.</summary>
    public Rgba LapDown { get; } = Rgba.Rgb(0x7CC0FF);
    /// <summary>A car that laps the player, with a line over the gap.</summary>
    public Rgba LapUp { get; }
    public Rgba Wet { get; } = Rgba.Rgb(0x5CB3FF);
    public Rgba Throttle => Gain;
    public Rgba Brake { get; } = Rgba.Rgb(0xD81E3C);
    /// <summary>The app's own colour: settings screens and logo only, never in an overlay.</summary>
    public Rgba Accent { get; } = Rgba.Rgb(0x19E3C2);

    // Flags keep their real colours in every set
    public Rgba FlagYellow { get; } = Rgba.Rgb(0xFFD60A);
    public Rgba FlagBlue { get; } = Rgba.Rgb(0x2F7DFF);
    public Rgba FlagGreen { get; } = Rgba.Rgb(0x22C55E);
    public Rgba FlagRed { get; } = Rgba.Rgb(0xE5202B);
    public Rgba FlagWhite { get; } = Rgba.White;
    public Rgba Meatball { get; } = Rgba.Rgb(0xFF7A00);

    /// <summary>Colour for a difference in seconds: negative is a gain. Neutral when too small to matter.</summary>
    public Rgba ForDelta(float seconds, float neutral = 0.005f) => float.IsNaN(seconds) ? Off : seconds < -neutral ? Gain : seconds > neutral ? Loss : Text;

    /// <summary>Colour of a value by how far it can be trusted.</summary>
    public Rgba ForTrust(Race.Trust trust, Rgba normal) => trust is Race.Trust.Unknown or Race.Trust.Old ? Off : normal;
}
