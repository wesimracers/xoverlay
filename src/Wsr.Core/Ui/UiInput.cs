namespace Wsr.Core.Ui;

public enum UiEventKind : byte { None, Move, Down, Up, DoubleClick, Wheel, Key, Letter, Leave }

public enum UiKey : byte { None, Tab, Enter, Escape, Space, Left, Right, Up, Down, Home, End, PageUp, PageDown, Backspace, Delete, A, C, F, K, V, X, Y, Z, F5 }

/// <summary>One thing the user did. The window hands them over one at a time.</summary>
public readonly record struct UiEvent(UiEventKind Kind, int X = 0, int Y = 0, int Wheel = 0, UiKey Key = UiKey.None, char Letter = '\0', bool Shift = false, bool Ctrl = false, bool Alt = false);

public enum UiCursor : byte { Arrow, Hand, Text, Move, SizeColumn }

/// <summary>What the settings screen needs from Windows.</summary>
public interface IUiHost
{
    string ReadClipboard();
    void WriteClipboard(string text);
    void OpenLink(string address);
    /// <summary>Asks for a file to open. Null when cancelled. Filter: "Setups|*.sto;*.svm".</summary>
    string? PickFile(string title, string filter);
    string? PickFolder(string title);
    /// <summary>Steady clock in seconds.</summary>
    double Clock { get; }
}
