using Wsr.App.Native;
using Wsr.Core.Drawing;

namespace Wsr.App.Windows;

/// <summary>A picture in ordinary memory that both our drawing code and Windows' copy command can use.</summary>
internal sealed unsafe class Dib : IDisposable
{
    private readonly nint _bitmap, _previous;

    public Dib(int width, int height)
    {
        Dc = Gdi32.CreateCompatibleDC(0);
        var header = new BitmapHeader { Size = (uint)sizeof(BitmapHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        _bitmap = Gdi32.CreateDIBSection(Dc, header, 0, out var bits, 0, 0);
        if (_bitmap == 0) throw new InvalidOperationException($"Windows gave no memory for a {width} x {height} picture.");
        _previous = Gdi32.SelectObject(Dc, _bitmap);
        Surface = new Surface((uint*)bits, width, height, width);
    }

    public nint Dc { get; }
    public Surface Surface { get; }

    public void Dispose()
    {
        Surface.Dispose();
        Gdi32.SelectObject(Dc, _previous);
        Gdi32.DeleteObject(_bitmap);
        Gdi32.DeleteDC(Dc);
    }
}
