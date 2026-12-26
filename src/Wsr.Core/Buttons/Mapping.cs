using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

public enum ActionKind : byte
{
    /// <summary>Press a key or combination, held as long as the button is held.</summary>
    SendKeys,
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
    /// <summary>Only a short press, however long the button stays down: for toggle switches and knobs that keep a button pressed.</summary>
    public bool Tap;
    public string Text = "";
    /// <summary>Press Enter after the text, for example to send a chat message in the game.</summary>
    public bool Enter;
    public string Path = "";
    public string Arguments = "";
    public string Folder = "";
    /// <summary>It could start something, see <see cref="ButtonCheck.CanStart"/>, and came with a backup: it waits until the driver has said yes on this PC.</summary>
    public bool Asks;
    public MouseButton Button;
    public int Layer = 1;
    public string Profile = "";
    /// <summary>Text form of an <see cref="AppCommand"/>.</summary>
    public string Command = "";
}

/// <summary>When a mapping acts. Release makes the "off" side of a toggle switch usable. A press waits only when the same button has a long or a double one too.</summary>
public enum Trigger : byte { Press, LongPress, Release, DoublePress }

/// <summary>A controller the driver uses. Mappings name it by <see cref="Id"/>, so another USB port, a second equal box or a new wheel changes only this entry.</summary>
public sealed class InputDevice
{
    /// <summary>Ours, short, never changes: "Joy:left-box:Button 5".</summary>
    public string Id = "";
    /// <summary>The driver's name for it.</summary>
    public string Name = "";
    /// <summary>The maker's name for it, as Windows shows it. The only thing known about a device from an import until it is plugged in.</summary>
    public string Model = "";
    public ushort Vendor, Product;
    /// <summary>Some wheel bases appear as several devices with the same name: which part of it this is.</summary>
    public byte Collection;
    public string Serial = "";
    /// <summary>Windows' path with the USB port, for equal devices without a serial number.</summary>
    public string Path = "";
}

/// <summary>One line of the button table: this input, in this layer, does that.</summary>
public sealed class Mapping
{
    /// <summary>"Key:F13", "Mouse:X1", "Joy:Device name:Button 5", "Joy:*:POV1 Up".</summary>
    public string Input = "";
    /// <summary>0 = the normal layer, 1 to 3 = shift layers.</summary>
    public int Layer;
    public ButtonAction Action = new();
    public Trigger When;
    /// <summary>Keep the original key or click from other programs. Has no effect on wheels and controllers.</summary>
    public bool Block = true;
    public bool On = true;
    public string Note = "";
}

public sealed class ButtonProfile
{
    public string Name = "Default";
    public List<Mapping> Mappings = [];
    /// <summary>When it switches on by itself. A profile bound to a game sends keys only while that game is in front.</summary>
    public Settings.UseWhen When = new();
}
