namespace Wsr.Core.Buttons;

public enum InputKind : byte { Key, Mouse, Controller }

/// <summary>One physical button. Text form: "Key:F13", "Key:Ctrl+F5", "Mouse:X1", "Joy:left-box:Button 5", "Joy:*:POV1 Up".</summary>
/// <param name="Code">Key: its number in Windows, plus 256 times the <see cref="KeyMods"/> that must be down with it. Mouse: <see cref="MouseButton"/>. Controller: the button's number from 1, or a direction of a hat from <see cref="FirstHat"/>.</param>
/// <param name="Device">Controllers only: <see cref="InputDevice.Id"/>, or "*" for any.</param>
public readonly record struct InputId(InputKind Kind, int Code, string Device = "")
{
    public const string AnyDevice = "*";
    public const int MostButtons = 512, FirstHat = 1000;
    private static readonly string[] Directions = ["Up", "Right", "Down", "Left"];

    public static InputId Key(int key, KeyMods mods = KeyMods.None) => new(InputKind.Key, key | ((int)mods << 8));

    public static InputId Mouse(MouseButton button) => new(InputKind.Mouse, (int)button);

    /// <summary>Hats and directions count from 0, clockwise from up.</summary>
    public static int HatCode(int hat, int direction) => FirstHat + (hat * 4) + direction;

    public KeyMods Mods => Kind == InputKind.Key ? (KeyMods)(Code >> 8) : KeyMods.None;

    /// <summary>The key alone, whatever is held with it.</summary>
    public InputId Plain => Kind == InputKind.Key ? this with { Code = Code & 0xFF } : this;

    /// <summary>A notch of the mouse wheel: it is over the moment it happens.</summary>
    public bool IsNotch => Kind == InputKind.Mouse && Code >= (int)MouseButton.WheelUp;

    /// <summary>The other direction of the same knob or wheel. The two buttons of a knob are always neighbours.</summary>
    public bool TurnsBack(InputId other) => Kind == other.Kind && Device == other.Device
        && (IsNotch ? Code + other.Code is (int)MouseButton.WheelUp + (int)MouseButton.WheelDown or (int)MouseButton.WheelLeft + (int)MouseButton.WheelRight : Math.Abs(Code - other.Code) == 1 && Code < FirstHat);

    public override string ToString() => Kind switch
    {
        InputKind.Mouse => $"Mouse:{(MouseButton)Code}",
        InputKind.Controller => $"Joy:{Device}:{ControlName}",
        _ => "Key:" + (Mods.HasFlag(KeyMods.Ctrl) ? "Ctrl+" : "") + (Mods.HasFlag(KeyMods.Shift) ? "Shift+" : "") + (Mods.HasFlag(KeyMods.Alt) ? "Alt+" : "") + (Mods.HasFlag(KeyMods.Win) ? "Win+" : "") + Keys.NameOf(Code & 0xFF),
    };

    private string ControlName => Code < FirstHat ? $"Button {Code}" : $"POV{((Code - FirstHat) / 4) + 1} {Directions[(Code - FirstHat) % 4]}";

    public static bool TryParse(string text, out InputId input)
    {
        input = default;
        var split = text.IndexOf(':', StringComparison.Ordinal);
        if (split < 0) return false;
        var (kind, rest) = (text[..split].Trim(), text[(split + 1)..].Trim());
        if (kind.Equals("Key", StringComparison.OrdinalIgnoreCase))
        {
            if (Chord.Parse(rest) is not { } chord || chord.Down.Length - chord.Lead != 1) return false;
            input = Key(chord.Down[^1], chord.Mods);
            return true;
        }
        if (kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase))
        {
            if (char.IsDigit(rest.FirstOrDefault()) || !Enum.TryParse<MouseButton>(rest, ignoreCase: true, out var button)) return false;
            input = Mouse(button);
            return true;
        }
        var last = rest.LastIndexOf(':');
        if (!kind.Equals("Joy", StringComparison.OrdinalIgnoreCase) || last <= 0 || ParseControl(rest[(last + 1)..].Trim()) is not (> 0 and var code)) return false;
        input = new InputId(InputKind.Controller, code, rest[..last].Trim());
        return true;
    }

    private static int ParseControl(string text)
    {
        if (text.StartsWith("Button", StringComparison.OrdinalIgnoreCase)) return int.TryParse(text.AsSpan(6), out var number) && number is > 0 and <= MostButtons ? number : 0;
        if (!text.StartsWith("POV", StringComparison.OrdinalIgnoreCase) || text.Length < 6 || text[3] is < '1' or > '9') return 0;
        var direction = Array.FindIndex(Directions, name => name.AsSpan().Equals(text.AsSpan(4).Trim(), StringComparison.OrdinalIgnoreCase));
        return direction < 0 ? 0 : HatCode(text[3] - '1', direction);
    }
}
