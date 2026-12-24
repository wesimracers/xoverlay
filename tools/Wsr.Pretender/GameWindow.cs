using System.Runtime.InteropServices;
using Wsr.Core.Drawing;
using Wsr.Core.Ui;

namespace Wsr.Pretender;

/// <summary>A window that fills the main screen like a game does and shows a road. Escape closes it.</summary>
internal sealed unsafe partial class GameWindow : IDisposable
{
    private const uint Popup = 0x80000000, Visible = 0x10000000, Paint = 0x0F, KeyDown = 0x100, Close = 0x10, Destroy = 0x02;
    private static GameWindow? _only;
    private readonly IPretendGame _game;
    private readonly Thread _thread;
    private Surface? _picture;
    private nint _window;

    public GameWindow(string title, IPretendGame game)
    {
        (_game, _only) = (game, this);
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(title, ready)) { IsBackground = true };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
    }

    public bool Closed { get; private set; }

    private void Run(string title, ManualResetEventSlim ready)
    {
        const nint perMonitor = -4;
        SetThreadDpiAwarenessContext(perMonitor);
        var (width, height) = (GetSystemMetrics(0), GetSystemMetrics(1));
        _picture = new Surface(width, height);
        var list = new DisplayList();
        list.Begin(width, height, Rgba.Black);
        Preview.Scenery(list, new Box(0, 0, width, height));
        Painter.PaintAll(_picture, list, new FontSet([new BuiltInFonts()], BuiltInFonts.Family));
        fixed (char* name = "Wsr.Pretender")
        {
            var kind = new WindowKind { Size = (uint)sizeof(WindowKind), Procedure = &Receive, Name = name };
            RegisterClassEx(&kind);
        }
        _window = CreateWindowEx(0, "Wsr.Pretender", title, Popup | Visible, 0, 0, width, height, 0, 0, 0, 0);
        SetForegroundWindow(_window);
        ready.Set();
        while (GetMessage(out var message, 0, 0, 0) > 0) DispatchMessage(message);
        Closed = true;
    }

    [UnmanagedCallersOnly]
    private static nint Receive(nint window, uint message, nuint w, nint l)
    {
        const nuint escape = 27;
        if (_only is not { } self) return DefWindowProc(window, message, w, l);
        switch (message)
        {
            case Paint:
                var dc = BeginPaint(window, out var paint);
                var picture = self._picture!;
                var form = new Picture { Size = 40, Width = picture.Width, Height = -picture.Height, Planes = 1, Bits = 32 };
                SetDIBitsToDevice(dc, 0, 0, (uint)picture.Width, (uint)picture.Height, 0, 0, 0, (uint)picture.Height, picture.Pixels, &form, 0);
                EndPaint(window, paint);
                return 0;
            case KeyDown when w == escape:
            case Close:
                DestroyWindow(window);
                return 0;
            case Destroy:
                PostQuitMessage(0);
                return 0;
            case >= 0xC000:
                self._game.Receive(message, (uint)w, (int)l);
                break;
        }
        return DefWindowProc(window, message, w, l);
    }

    public void Dispose()
    {
        PostMessage(_window, Close, 0, 0);
        _thread.Join(2000);
        _picture?.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowKind
    {
        public uint Size, Style;
        public delegate* unmanaged<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* Menu, Name;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Picture { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int XDensity, YDensity; public uint Colors, Important; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintWork { public nint Dc; public int Erase, Left, Top, Right, Bottom, Restore, Update; public fixed byte Reserved[32]; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private; }

    [LibraryImport("user32")]
    private static partial nint SetThreadDpiAwarenessContext(nint context);

    [LibraryImport("user32")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32", EntryPoint = "RegisterClassExW")]
    private static partial ushort RegisterClassEx(WindowKind* kind);

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint extended, string kind, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);

    [LibraryImport("user32")]
    private static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, nint window, uint first, uint last);

    [LibraryImport("user32", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);

    [LibraryImport("user32", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nuint w, nint l);

    [LibraryImport("user32")]
    private static partial void PostQuitMessage(int code);

    [LibraryImport("user32", EntryPoint = "DefWindowProcW")]
    private static partial nint DefWindowProc(nint window, uint message, nuint w, nint l);

    [LibraryImport("user32")]
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32")]
    private static partial nint BeginPaint(nint window, out PaintWork work);

    [LibraryImport("user32")]
    private static partial int EndPaint(nint window, in PaintWork work);

    [LibraryImport("gdi32")]
    private static partial int SetDIBitsToDevice(nint dc, int x, int y, uint width, uint height, int fromX, int fromY, uint firstLine, uint lines, void* pixels, Picture* form, uint colors);
}
