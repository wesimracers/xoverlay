using System.Runtime.InteropServices;
using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.Core.Drawing;
using Wsr.Core.Util;

namespace Wsr.App.Windows;

/// <summary>Clipboard and links of Windows. Only for the window thread.</summary>
internal static unsafe class WindowsDesktop
{
    private const uint UnicodeText = 13, Picture = 8;

    /// <summary>Win + V shows what was copied before. Emptying the clipboard does not empty that list.</summary>
    public static bool KeepsClipboardHistory => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Clipboard", "EnableClipboardHistory", 0) is 1;

    /// <summary>Empty when there is no text, or when another program does not let go of the clipboard.</summary>
    public static string ReadClipboard(nint owner)
    {
        const int mostLetters = 100_000;
        if (!OpenClipboard(owner)) return "";
        try
        {
            var memory = User32.GetClipboardData(UnicodeText);
            var text = memory == 0 ? 0 : Kernel32.GlobalLock(memory);
            if (text == 0) return "";
            // Its real size, because other programs may forget the zero at the end.
            var all = new ReadOnlySpan<char>((void*)text, (int)Math.Min(Kernel32.GlobalSize(memory) / sizeof(char), mostLetters));
            var end = all.IndexOf('\0');
            var found = new string(end < 0 ? all : all[..end]);
            Kernel32.GlobalUnlock(memory);
            return found;
        }
        finally
        {
            User32.CloseClipboard();
        }
    }

    /// <summary>Empty text only clears it. False when Windows refused; the clipboard is then empty or as before.</summary>
    public static bool WriteClipboard(nint owner, string text) =>
        Put(owner, UnicodeText, text.Length == 0 ? 0 : (text.Length + 1) * sizeof(char), memory => text.CopyTo(MemoryMarshal.Cast<byte, char>(memory)));

    /// <summary>In the oldest form there is, the last row first: from it Windows makes every other one that a program may ask for.</summary>
    public static bool WriteClipboard(nint owner, Surface picture)
    {
        var row = picture.Width * sizeof(uint);
        return Put(owner, Picture, sizeof(BitmapHeader) + (row * picture.Height), memory =>
        {
            MemoryMarshal.Write(memory, new BitmapHeader { Size = (uint)sizeof(BitmapHeader), Width = picture.Width, Height = picture.Height, Planes = 1, BitCount = 32 });
            var rest = memory[sizeof(BitmapHeader)..];
            for (var y = 0; y < picture.Height; y++) MemoryMarshal.AsBytes(picture.Row(picture.Height - 1 - y)).CopyTo(rest[(y * row)..]);
        });
    }

    /// <param name="bytes">0 only clears it.</param>
    /// <param name="fill">Gets memory full of zeros.</param>
    private static bool Put(nint owner, uint format, int bytes, Action<Span<byte>> fill)
    {
        if (!OpenClipboard(owner)) return false;
        try
        {
            if (!User32.EmptyClipboard()) return false;
            if (bytes == 0) return true;
            const uint movable = 2, zeroed = 0x40;
            var memory = Kernel32.GlobalAlloc(movable | zeroed, (nuint)bytes);
            var target = memory == 0 ? 0 : Kernel32.GlobalLock(memory);
            if (target != 0)
            {
                fill(new Span<byte>((void*)target, bytes));
                Kernel32.GlobalUnlock(memory);
                // From here on it belongs to Windows.
                if (User32.SetClipboardData(format, memory) != 0) return true;
            }
            Kernel32.GlobalFree(memory);
            return false;
        }
        finally
        {
            User32.CloseClipboard();
        }
    }

    /// <summary>Clipboard managers and remote desktops hold it for a moment after every change.</summary>
    private static bool OpenClipboard(nint owner)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (User32.OpenClipboard(owner)) return true;
            Thread.Sleep(10);
        }
        return false;
    }

    /// <summary>Opens a web page, a folder or a page of the Windows settings. Nothing else: programs are started by the button actions only.</summary>
    public static void OpenLink(string address)
    {
        var web = Uri.TryCreate(address, UriKind.Absolute, out var link) && link.Scheme is "https" or "http" or "ms-settings";
        if (web || Directory.Exists(address)) Open(address);
    }

    /// <summary>
    /// Never by the ending alone: a file of the user could be a program. Only a PDF and a film go to whatever Windows has for them, the rest is text.
    /// Without its folder the editor would first be looked for where the app was started, often among the downloads.
    /// </summary>
    public static void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        // if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) Open(path);  // 261226-110601 CLA
        if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) Open(path);  // 261226-110601 CLA
        else Open("notepad.exe", $"\"{path}\"", Environment.SystemDirectory);
    }

    private static void Open(string what, string? parameters = null, string? folder = null)
    {
        const nint lastError = 32;
        var answer = Shell32.ShellExecute(0, "open", what, parameters, folder, 1);
        if (answer <= lastError) Log.Warn($"Windows did not open it, error {answer}");
    }
}
