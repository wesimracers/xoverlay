using System.Runtime.InteropServices;
using Wsr.App.Native;
using Wsr.Core.Drawing;
using Wsr.Core.Ui;

namespace Wsr.App.Windows;

internal enum TrayLook : byte { Waiting, Connected, Attention }

/// <summary>The icon beside the clock. Its middle bar tells the state: hollow = no game, coloured = connected, amber = needs you.</summary>
internal sealed unsafe class Tray(nint window, uint message) : IDisposable
{
    private const uint Add = 0, Modify = 1, Delete = 2, HasMessage = 1, HasIcon = 2, HasTip = 4, HasBalloon = 16;
    /// <summary>Comes with the message of the icon.</summary>
    public const uint NotificationClicked = 0x405;
    private readonly nint[] _icons = [MakeIcon(TrayLook.Waiting), MakeIcon(TrayLook.Connected), MakeIcon(TrayLook.Attention)];
    private TrayLook _look;
    private string _tip = "wesimracers";

    public nint AppIcon => _icons[(int)TrayLook.Connected];

    /// <summary>Right after Windows has started, the taskbar may not be ready to take it yet.</summary>
    public bool Visible { get; private set; }

    public void Show() => Visible = Send(Add) || Send(Modify);

    /// <summary>Called about once per second.</summary>
    public void Update(TrayLook look, string tip)
    {
        if (look == _look && tip == _tip && Visible) return;
        (_look, _tip) = (look, tip);
        if (Visible) Send(Modify);
        else Show();
    }

    /// <summary>A Windows notification. Only for things the user must know while the window is closed, never during a session.</summary>
    public void Notify(string title, string text)
    {
        var icon = Make();
        icon.Flags |= HasBalloon;
        Copy(title, icon.InfoTitle, 64);
        Copy(text, icon.Info, 256);
        Shell32.NotifyIcon(Modify, icon);
    }

    /// <summary>Shows the menu and returns the number of the chosen entry, 0 when none.</summary>
    public int Menu(ReadOnlySpan<string> entries)
    {
        const uint separator = 0x800, returnCommand = 0x100, noNotify = 0x80;
        var menu = User32.CreatePopupMenu();
        for (var i = 0; i < entries.Length; i++) User32.AppendMenu(menu, entries[i].Length == 0 ? separator : 0, (nuint)(i + 1), entries[i]);
        User32.GetCursorPos(out var at);
        User32.SetForegroundWindow(window);
        var chosen = User32.TrackPopupMenuEx(menu, returnCommand | noNotify, at.X, at.Y, window, 0);
        // Without this the next menu would close at once.
        User32.PostMessage(window, User32.WM_NULL, 0, 0);
        User32.DestroyMenu(menu);
        return chosen;
    }

    private NotifyIcon Make()
    {
        var icon = new NotifyIcon { Size = (uint)sizeof(NotifyIcon), Window = window, Id = 1, Flags = HasMessage | HasIcon | HasTip, CallbackMessage = message, Icon = _icons[(int)_look] };
        Copy(_tip, icon.Tip, 128);
        return icon;
    }

    private bool Send(uint action) => Shell32.NotifyIcon(action, Make());

    private static void Copy(string text, char* target, int size)
    {
        var length = Math.Min(text.Length, size - 1);
        text.AsSpan(0, length).CopyTo(new Span<char>(target, size));
        target[length] = '\0';
    }

    private static nint MakeIcon(TrayLook look)
    {
        const int size = 32;
        using var picture = new Dib(size, size);
        var list = new DisplayList();
        list.Begin(size, size, Rgba.Transparent);
        var middle = look switch { TrayLook.Connected => UiTheme.Accent, TrayLook.Attention => UiTheme.Warn, _ => UiTheme.Off };
        Logo.Draw(list, new Box(0, 0, size, size), UiTheme.Soft, middle);
        Painter.PaintAll(picture.Surface, list, new FontSet([], ""));
        var straight = new uint[size * size];
        for (var i = 0; i < straight.Length; i++)
        {
            var pixel = picture.Surface.Pixels[i];
            var alpha = pixel >> 24;
            straight[i] = alpha == 0 ? 0 : (alpha << 24) | (Lift(pixel >> 16, alpha) << 16) | (Lift(pixel >> 8, alpha) << 8) | Lift(pixel, alpha);
        }
        fixed (uint* pixels = straight)
        {
            var color = Gdi32.CreateBitmap(size, size, 1, 32, (nint)pixels);
            var mask = Gdi32.CreateBitmap(size, size, 1, 1, 0);
            var icon = User32.CreateIconIndirect(new IconInfo { IsIcon = 1, Color = color, Mask = mask });
            Gdi32.DeleteObject(color);
            Gdi32.DeleteObject(mask);
            return icon;
        }

        static uint Lift(uint channel, uint alpha) => Math.Min(255, (channel & 255) * 255 / alpha);
    }

    public void Dispose()
    {
        Send(Delete);
        foreach (var icon in _icons) User32.DestroyIcon(icon);
    }
}
