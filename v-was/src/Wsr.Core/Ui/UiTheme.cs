using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

/// <summary>Colours of the settings screens. The accent colour lives here and in the logo only.</summary>
public static class UiTheme
{
    public static readonly Rgba
        Window = Rgba.Rgb(0x0E1116), Side = Rgba.Rgb(0x12161C), Card = Rgba.Rgb(0x1A1F27), Hover = Rgba.Rgb(0x222934), Pressed = Rgba.Rgb(0x2A323F),
        Border = Rgba.Rgb(0x2B323C), InputBorder = Rgba.Rgb(0x6F7989), Input = Rgba.Rgb(0x12161C),
        Strong = Rgba.Rgb(0xF2F4F7), Text = Rgba.Rgb(0xC6CDD8), Soft = Rgba.Rgb(0x929CAB), Off = Rgba.Rgb(0x5C6572),
        Accent = Rgba.Rgb(0x19E3C2), OnAccent = Rgba.Rgb(0x0A0C0F), Good = Rgba.Rgb(0x35C759), Warn = Rgba.Rgb(0xFFC53D), Bad = Rgba.Rgb(0xFF6A55),
        BadFill = Rgba.Rgb(0xB3182F), Selection = Rgba.Rgb(0x1F4C4A);
}
