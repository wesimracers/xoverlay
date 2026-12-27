using Wsr.App.Native;
using Wsr.App.Windows;
using Wsr.Core.Drawing;

namespace Wsr.App.Tests;

/// <summary>His words: "a set of overlays that shows only to me but does not show on stream". Asked of Windows itself, with a picture of the screen as a recorder takes it.</summary>
[Collection(Alone.Name)]
public sealed unsafe class OnlyMineTests
{
    private const uint Magenta = 0xFFFF00FF;

    [Theory]
    [InlineData((int)Glass.Solid, false)]
    [InlineData((int)Glass.Solid, true)]
    [InlineData((int)Glass.Layered, true)]
    public void An_overlay_that_he_keeps_to_himself_is_in_no_recording_and_comes_back_when_he_wants(int glass, bool clickThrough)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var overlay = new OverlayWindow("check", new Box(40, 40, 80, 60), (Glass)glass, clickThrough, passive: false);
                for (var i = 0; i < overlay.Surface.Stride * overlay.Surface.Height; i++) overlay.Surface.Pixels[i] = Magenta;
                overlay.Show(true);
                overlay.Present([overlay.Surface.Bounds]);
                Assert.True(Soon(true), "a recorder does not see an ordinary overlay, so this test can prove nothing");
                overlay.KeepToHimself(true);
                User32.GetWindowDisplayAffinity(overlay.Handle, out var affinity);
                Assert.Equal((true, 0x11u), (overlay.IsHidden, affinity));
                Assert.True(Soon(false), "a recorder still sees it");
                // Black would be worse than to show it.
                Assert.NotEqual(0u, Seen() & 0xFFFFFF);
                overlay.KeepToHimself(false);
                Assert.False(overlay.IsHidden);
                Assert.True(Soon(true), "it did not come back");
            }
            catch (Exception error)
            {
                failed = error;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        Assert.True(failed is null, failed?.ToString());
    }

    private static bool Soon(bool isSeen)
    {
        for (var i = 0; i < 50; i++)
        {
            while (User32.PeekMessage(out var message, 0, 0, 0, User32.PM_REMOVE)) User32.DispatchMessage(message);
            if ((Seen() & 0xFFFFFF) == (Magenta & 0xFFFFFF) == isSeen) return true;
            Thread.Sleep(40);
        }
        return false;
    }

    /// <summary>A point in the middle of it, out of a picture of the whole screen.</summary>
    private static uint Seen()
    {
        const uint withSeeThroughWindows = 0x40000000;
        using var picture = new Dib(4, 4);
        var screen = User32.GetDC(0);
        Gdi32.BitBlt(picture.Dc, 0, 0, 4, 4, screen, 80, 70, Gdi32.SRCCOPY | withSeeThroughWindows);
        _ = User32.ReleaseDC(0, screen);
        return picture.Surface.Pixels[0];
    }
}
