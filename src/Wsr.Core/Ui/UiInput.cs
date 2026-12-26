using Wsr.Core.Drawing;

namespace Wsr.Core.Ui;

public enum UiEventKind : byte { None, Move, Down, Up, DoubleClick, Wheel, Key, Letter, Leave }

/// <summary><see cref="Back"/> is the back button of a mouse or a keyboard.</summary>
public enum UiKey : byte { None, Tab, Enter, Escape, Space, Left, Right, Up, Down, Home, End, PageUp, PageDown, Backspace, Delete, A, C, F, K, V, X, Y, Z, F5, Back }

/// <summary>One thing the user did. The window hands them over one at a time.</summary>
public readonly record struct UiEvent(UiEventKind Kind, int X = 0, int Y = 0, int Wheel = 0, UiKey Key = UiKey.None, char Letter = '\0', bool Shift = false, bool Ctrl = false, bool Alt = false);

public enum UiCursor : byte { Arrow, Hand, Text, Move, SizeColumn }

/// <summary>The text box that has the keyboard.</summary>
/// <param name="Text">What is in it at the moment it is opened.</param>
/// <param name="Place">Room for the text, without the frame.</param>
/// <param name="InSight">The part of it that is not scrolled away.</param>
/// <param name="IsNumber">The click that opens it chooses all of it, so that what is typed takes its place.</param>
public readonly record struct EditBox(int Id, string Text, string Placeholder, Box Place, Box InSight, bool Secret, int Most, bool IsNumber = false);

/// <summary>What the settings screen needs from Windows.</summary>
public interface IUiHost
{
    string ReadClipboard();
    void WriteClipboard(string text);
    /// <summary>A picture for other programs. It is copied: whoever made it disposes it.</summary>
    void WriteClipboard(Surface picture)
    {
    }
    void OpenLink(string address);
    /// <summary>Shows a document of ours: a PDF in the program the user has for it, everything else in the text editor of Windows.</summary>
    void OpenFile(string path)
    {
    }
    /// <summary>Asks for a file to open. Null when cancelled. Filter: "Setups|*.sto;*.svm".</summary>
    string? PickFile(string title, string filter);
    string? PickFolder(string title);
    /// <summary>
    /// Lends the box that has the keyboard a real text field of Windows, with input methods, undo and a menu. Asked on every
    /// drawing as long as the box is open, so the field follows when the page scrolls; when nobody asks any more, it goes.
    /// Returns the text in it. Null = this host has none, and the toolkit edits by itself.
    /// </summary>
    string? Edit(in EditBox box) => null;
    /// <summary>Steady clock in seconds.</summary>
    double Clock { get; }
}
