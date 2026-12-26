using Wsr.Core.Drawing;
using Wsr.Core.Ui;

namespace Wsr.Lab;

/// <summary>Draws the logo as the icon of the program file, for Start menu, task bar and Explorer: src/Wsr.App/app.ico.</summary>
internal static class IconSheet
{
    private static readonly int[] Sizes = [16, 20, 24, 32, 48, 256];

    public static int Run(string output)
    {
        var pictures = Sizes.Select(Picture).ToArray();
        using var file = new BinaryWriter(File.Create(output));
        file.Write([(short)0, (short)1, (short)Sizes.Length]);
        var at = 6 + (16 * Sizes.Length);
        for (var i = 0; i < Sizes.Length; i++)
        {
            // 0 stands for 256.
            file.Write([(byte)Sizes[i], (byte)Sizes[i], (byte)0, (byte)0]);
            file.Write([(short)1, (short)32]);
            file.Write(pictures[i].Length);
            file.Write(at);
            at += pictures[i].Length;
        }
        foreach (var picture in pictures) file.Write(picture);
        return 0;
    }

    private static void Write(this BinaryWriter file, ReadOnlySpan<short> numbers)
    {
        foreach (var number in numbers) file.Write(number);
    }

    /// <summary>The largest one packed, the others as plain pictures: that is how Windows reads them everywhere.</summary>
    private static byte[] Picture(int size)
    {
        var list = new DisplayList();
        list.Begin(size, size, Rgba.Transparent);
        list.Fill(new Box(0, 0, size, size), UiTheme.Side, size * 0.2f);
        Logo.Draw(list, new Box(0, 0, size, size).Inset(size / 8), UiTheme.Text, UiTheme.Accent);
        using var surface = new Surface(size, size);
        Painter.PaintAll(surface, list, new FontSet([], ""));
        var memory = new MemoryStream();
        if (size == 256)
        {
            Png.Write(memory, surface);
            return memory.ToArray();
        }
        using var file = new BinaryWriter(memory);
        // Header, colours from the bottom up, and an empty mask: transparency is in the colours.
        foreach (var number in new[] { 40, size, size * 2, 1 | (32 << 16), 0, 0, 0, 0, 0, 0 }) file.Write(number);
        for (var y = size - 1; y >= 0; y--)
            foreach (var pixel in surface.Row(y))
            {
                var alpha = pixel >> 24;
                file.Write(alpha == 0 ? 0 : (alpha << 24) | (Lift(pixel >> 16, alpha) << 16) | (Lift(pixel >> 8, alpha) << 8) | Lift(pixel, alpha));
            }
        file.Write(new byte[(size + 31) / 32 * 4 * size]);
        return memory.ToArray();

        static uint Lift(uint channel, uint alpha) => Math.Min(255, (channel & 255) * 255 / alpha);
    }
}
