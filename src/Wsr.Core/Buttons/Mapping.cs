using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

public enum ActionKind : byte
{
    /// <summary>Press a key or combination, held as long as the button is held.</summary>
    SendKeys,
    /// <summary>Type a text.</summary>
    TypeText,
    /// <summary>Start a program, open a file, folder or web address.</summary>
    Launch,
    /// <summary>Press a mouse button or scroll.</summary>
    MouseButton,
    /// <summary>While held, buttons use the given layer.</summary>
    ShiftHold,
    /// <summary>Each press switches the given layer on or off.</summary>
    ShiftToggle,
    /// <summary>Another profile by name, or "&lt;next&gt;" and "&lt;previous&gt;".</summary>
    SwitchProfile,
    /// <summary>Something inside this app.</summary>
    App,
    /// <summary>Nothing; together with Block it switches a key off.</summary>
    None,
}

public enum MouseButton : byte { Left, Right, Middle, X1, X2, WheelUp, WheelDown, WheelLeft, WheelRight }

/// <summary>What a button does. Only the fields of its kind matter.</summary>
public sealed class ButtonAction
{
    public const string NextProfile = "<next>", PreviousProfile = "<previous>";

    public ActionKind Kind;
    public string Keys = "";
    public string Text = "";
    /// <summary>Press Enter after the text, for example to send a chat message in the game.</summary>
    public bool Enter;
    public string Path = "";
    public string Arguments = "";
    public string Folder = "";
    public MouseButton Button;
    public int Layer = 1;
    public string Profile = "";
    /// <summary>Text form of an <see cref="AppCommand"/>.</summary>
    public string Command = "";
}

/// <summary>One line of the button table: this input, in this layer, does that.</summary>
public sealed class Mapping
{
    /// <summary>"Key:F13", "Mouse:X1", "Joy:Device name:Button 5", "Joy:*:POV1 Up".</summary>
    public string Input = "";
    /// <summary>0 = the normal layer, 1 to 3 = shift layers.</summary>
    public int Layer;
    public ButtonAction Action = new();
    /// <summary>Keep the original key or click from other programs. Has no effect on wheels and controllers.</summary>
    public bool Block = true;
    public bool On = true;
    public string Note = "";
}

public sealed class ButtonProfile
{
    public string Name = "Default";
    public List<Mapping> Mappings = [];
    /// <summary>Switches to this profile by itself when one of these car paths or class codes is driven. Empty = never.</summary>
    public List<string> ForCars = [];
}
