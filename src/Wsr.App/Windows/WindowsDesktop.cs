using Microsoft.Win32;
using Wsr.App.Native;
using Wsr.Core.Util;

namespace Wsr.App.Windows;

/// <summary>Clipboard and links of Windows. Only for the window thread.</summary>
internal static unsafe class WindowsDesktop
{
    private const uint UnicodeText = 13;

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
    public static bool WriteClipboard(nint owner, string text)
    {
        if (!OpenClipboard(owner)) return false;
        try
        {
            if (!User32.EmptyClipboard()) return false;
            if (text.Length == 0) return true;
            const uint movable = 2;
            var memory = Kernel32.GlobalAlloc(movable, (nuint)((text.Length + 1) * sizeof(char)));
            var target = memory == 0 ? 0 : Kernel32.GlobalLock(memory);
            if (target != 0)
            {
                text.CopyTo(new Span<char>((void*)target, text.Length));
                ((char*)target)[text.Length] = '\0';
                Kernel32.GlobalUnlock(memory);
                // From here on it belongs to Windows.
                if (User32.SetClipboardData(UnicodeText, memory) != 0) return true;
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
        if (web || Directory.Exists(address)) Shell32.ShellExecute(0, "open", address, null, null, 1);
    }

    /// <summary>Never by the ending alone: a file of the user could be a program. Only a PDF goes to whatever Windows has for it, the rest is text.</summary>
    public static void OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) Shell32.ShellExecute(0, "open", path, null, null, 1);
        else Shell32.ShellExecute(0, "open", "notepad.exe", $"\"{path}\"", null, 1);
    }
}
