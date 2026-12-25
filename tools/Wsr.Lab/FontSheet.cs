using Wsr.Core.Drawing;

namespace Wsr.Lab;

/// <summary>Draws the same table in several fonts, to choose one by eye.</summary>
internal static class FontSheet
{
    public static int Run(string folder, string output)
    {
        var files = Directory.GetFiles(folder, "*.ttf").Order().ToArray();
        var source = new Files(files);
        var fonts = new FontSet([source], Path.GetFileNameWithoutExtension(files[0]));
        const int width = 1180, block = 150;
        var list = new DisplayList();
        list.Begin(width, block * files.Length, Rgba.Rgb(0x0F1217));
        for (var i = 0; i < files.Length; i++)
        {
            var name = Path.GetFileNameWithoutExtension(files[i]);
            var y = i * block;
            var x = 10;
            foreach (var size in (int[])[12, 14, 16])
            {
                var font = fonts.Get(name, 500, size);
                list.Text(new Box(x, y + 6, 360, 20), $"{name} {size}px", font, Rgba.Rgb(0x7D8794));
                string[] rows = ["P12  #827  Ã. Conceição  1:42.318  +0.847", "P 3  #11   Müller-Žukov  1:41.997  -13.206", "  8  Lap 87/104  FUEL 38.4 L  27.8°C  69%", "Box this lap: fuel only, 41 litres. AWMTWV"];
                for (var r = 0; r < rows.Length; r++)
                    list.Text(new Box(x, y + 30 + (r * (size + 11)), 380, size + 8), rows[r], font, r == 1 ? Rgba.Rgb(0x36D399) : Rgba.Rgb(0xE8ECF1));
                x += 330 + (size * 4);
            }
        }
        using var surface = new Surface(list.Width, list.Height);
        Painter.PaintAll(surface, list, fonts);
        Png.Save(output, surface);
        return 0;
    }

    private sealed class Files(string[] paths) : IFontSource
    {
        private readonly Dictionary<string, IFontFace> _faces = paths.ToDictionary(p => Path.GetFileNameWithoutExtension(p), IFontFace (p) => new TrueTypeFont(File.ReadAllBytes(p), Path.GetFileNameWithoutExtension(p), 500));

        public IFontFace? Find(string family, int weight) => _faces.GetValueOrDefault(family);
    }
}
