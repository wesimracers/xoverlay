using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Wsr.Strangers;

/// <summary>
/// Plays other programs in tests on a real Windows desktop. Copied under another name it is a "game" that fills the
/// screen, or a rude "popup" that opens a window over it and takes the keyboard.
/// Under the name "claude" it plays Claude Code, see <see cref="PretendClaude"/>.
/// Usage: game [seconds] [program to start after 1.5 s] | popup [seconds] [seconds until it opens] | starter program [its arguments]
/// </summary>
internal static unsafe partial class Program
{
    private const uint Visible = 0x10000000, Popup = 0x80000000, Ordinary = 0x00CF0000;

    private static int Main(string[] args)
    {
        if (args is ["nap", var seconds])
        {
            Thread.Sleep(int.Parse(seconds) * 1000);
            return 0;
        }
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "claude") return PretendClaude.Run(args);
        if (args is ["starter", var program, .. var others])
        {
            Process.Start(program, others);
            return 0;
        }
        var game = args is ["game", ..];
        if (!game && args.Length > 2) Thread.Sleep(int.Parse(args[2]) * 1000);
        var end = Environment.TickCount64 + (args.Length > 1 ? long.Parse(args[1]) * 1000 : 10000);
        var window = game
            ? CreateWindowEx(0, "Static", "game", Popup | Visible, 0, 0, GetSystemMetrics(0), GetSystemMetrics(1), 0, 0, 0, 0)
            : CreateWindowEx(0, "Static", "Please read this now", Ordinary | Visible, 200, 200, 500, 300, 0, 0, 0, 0);
        if (game) ClickedByTheDriver();
        SetForegroundWindow(window);
        var start = game && args.Length > 2 ? Environment.TickCount64 + 1500 : long.MaxValue;
        while (Environment.TickCount64 < end)
        {
            while (PeekMessage(out var message, 0, 0, 0, 1)) DispatchMessage(message);
            if (Environment.TickCount64 > start)
            {
                start = long.MaxValue;
                // Started by the program in front, so Windows lets it take the front: the worst case.
                Process.Start(args[2], "popup 30");
            }
            Thread.Sleep(10);
        }
        return 0;
    }

    /// <summary>A game comes to the front because somebody has clicked on it. Windows believes that only of a program that has just got a key.</summary>
    private static void ClickedByTheDriver()
    {
        const byte alt = 0x12;
        KeyEvent(alt, 0, 0, 0);
        KeyEvent(alt, 0, 2, 0);
    }

    [LibraryImport("user32", EntryPoint = "keybd_event")]
    private static partial void KeyEvent(byte key, byte scan, uint flags, nuint extra);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nuint W; public nint L; public uint Time; public int X, Y; public uint Private; }

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint extended, string type, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);

    [LibraryImport("user32")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32")]
    private static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [LibraryImport("user32", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(in Message message);
}
