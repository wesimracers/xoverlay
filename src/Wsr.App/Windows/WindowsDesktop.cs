using System.Runtime.InteropServices;
using Wsr.App.Native;

namespace Wsr.App.Windows;

/// <summary>Clipboard, links and file dialogs of Windows.</summary>
internal static unsafe class WindowsDesktop
{
    private const uint UnicodeText = 13;

    public static string ReadClipboard(nint owner)
    {
        if (!User32.OpenClipboard(owner)) return "";
        try
        {
            var memory = User32.GetClipboardData(UnicodeText);
            if (memory == 0) return "";
            var text = Kernel32.GlobalLock(memory);
            try
            {
                return text == 0 ? "" : Marshal.PtrToStringUni(text) ?? "";
            }
            finally
            {
                Kernel32.GlobalUnlock(memory);
            }
        }
        finally
        {
            User32.CloseClipboard();
        }
    }

    public static void WriteClipboard(nint owner, string text)
    {
        if (!User32.OpenClipboard(owner)) return;
        const uint movable = 2;
        User32.EmptyClipboard();
        var memory = Kernel32.GlobalAlloc(movable, (nuint)((text.Length + 1) * sizeof(char)));
        var target = (char*)Kernel32.GlobalLock(memory);
        text.CopyTo(new Span<char>(target, text.Length));
        target[text.Length] = '\0';
        Kernel32.GlobalUnlock(memory);
        User32.SetClipboardData(UnicodeText, memory);
        User32.CloseClipboard();
    }

    /// <summary>Opens a web page, a folder or a page of the Windows settings. Nothing else: programs are started by the button actions only.</summary>
    public static void OpenLink(string address)
    {
        var web = Uri.TryCreate(address, UriKind.Absolute, out var link) && link.Scheme is "https" or "http" or "ms-settings";
        if (web || Directory.Exists(address)) Shell32.ShellExecute(0, "open", address, null, null, 1);
    }

    /// <param name="filter">"Setups|*.sto;*.svm"</param>
    public static string? PickFile(nint owner, string title, string filter)
    {
        const uint mustExist = 0x1000 | 0x800, explorer = 0x80000, keepFolder = 8;
        var buffer = stackalloc char[1024];
        buffer[0] = '\0';
        fixed (char* titleText = title, filterText = filter.Replace('|', '\0') + "\0\0")
        {
            var file = new OpenFileName { Size = (uint)sizeof(OpenFileName), Owner = owner, Title = titleText, Filter = filterText, File = buffer, MaxFile = 1024, Flags = mustExist | explorer | keepFolder };
            return Shell32.GetOpenFileName(ref file) ? new string(buffer) : null;
        }
    }

    public static string? PickFolder(nint owner, string title)
    {
        const uint foldersOnly = 1, modern = 0x40;
        var buffer = stackalloc char[1024];
        fixed (char* titleText = title)
        {
            var list = Shell32.BrowseForFolder(new BrowseInfo { Owner = owner, DisplayName = buffer, Title = titleText, Flags = foldersOnly | modern });
            if (list == 0) return null;
            var found = Shell32.GetPathFromIdList(list, buffer);
            Shell32.CoTaskMemFree(list);
            return found ? new string(buffer) : null;
        }
    }
}
