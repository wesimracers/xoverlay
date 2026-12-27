using System.Globalization;

namespace InputForge.Core;

public enum InputKind { Keyboard, Mouse, Joystick }

public enum MouseButton { Left, Right, Middle, X1, X2, WheelUp, WheelDown, WheelLeft, WheelRight }

public enum PovDirection { Up = 0, Right = 1, Down = 2, Left = 3 }

/// <summary>
/// Identifies one physical input.
/// Text forms: "Key:F13", "Mouse:X1", "Joy:Simucube 2 Sport:Button 5", "Joy:*:POV1 Up" ("*" = any controller).
/// Joystick codes: 1..128 = buttons, 200 + pov*4 + dir = POV hat directions (pov 0..3).
/// </summary>
public readonly record struct InputId(InputKind Kind, int Code, string Device = "")
{
    public const string AnyDevice = "*";
    public const int MaxButtons = 128;
    private const int PovBase = 200;

    public static InputId Key(int vk) => new(InputKind.Keyboard, vk);
    public static InputId Mouse(MouseButton b) => new(InputKind.Mouse, (int)b);
    public static InputId JoyButton(string device, int button1Based) => new(InputKind.Joystick, button1Based, device);
    public static InputId JoyPov(string device, int pov0Based, PovDirection dir) => new(InputKind.Joystick, PovBase + pov0Based * 4 + (int)dir, device);

    public bool IsJoyButton => Kind == InputKind.Joystick && Code is >= 1 and <= MaxButtons;
    public bool IsJoyPov => Kind == InputKind.Joystick && Code is >= PovBase and < PovBase + 16;

    /// <summary>Mouse wheel notches have no "release": they are momentary taps.</summary>
    public bool IsTap => Kind == InputKind.Mouse && (MouseButton)Code is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;

    /// <summary>Only keyboard and mouse events can be blocked from reaching other apps.</summary>
    public bool CanSuppress => Kind != InputKind.Joystick;

    public InputId WithAnyDevice() => Kind == InputKind.Joystick ? this with { Device = AnyDevice } : this;

    /// <summary>Case-insensitive lookup key.</summary>
    public string LookupKey() => ToString().ToUpperInvariant();

    public override string ToString() => Kind switch
    {
        InputKind.Keyboard => "Key:" + KeyNames.GetName(Code),
        InputKind.Mouse => "Mouse:" + ((MouseButton)Code),
        InputKind.Joystick => "Joy:" + Device + ":" + JoyControlName(Code),
        _ => "?",
    };

    public static string JoyControlName(int code)
    {
        if (code is >= 1 and <= MaxButtons) return "Button " + code.ToString(CultureInfo.InvariantCulture);
        if (code is >= PovBase and < PovBase + 16)
        {
            int pov = (code - PovBase) / 4, dir = (code - PovBase) % 4;
            return "POV" + (pov + 1).ToString(CultureInfo.InvariantCulture) + " " + (PovDirection)dir;
        }
        return "Code " + code.ToString(CultureInfo.InvariantCulture);
    }

    public static bool TryParse(string? text, out InputId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        int colon = t.IndexOf(':');
        if (colon <= 0) return false;
        var kind = t[..colon].Trim();
        var rest = t[(colon + 1)..].Trim();

        if (kind.Equals("Key", StringComparison.OrdinalIgnoreCase))
        {
            if (!KeyNames.TryParseKey(rest, out int vk)) return false;
            id = Key(vk);
            return true;
        }
        if (kind.Equals("Mouse", StringComparison.OrdinalIgnoreCase))
        {
            if (!Enum.TryParse(rest.Replace(" ", ""), true, out MouseButton b) || !Enum.IsDefined(b) || int.TryParse(rest, out _)) return false;
            id = Mouse(b);
            return true;
        }
        if (kind.Equals("Joy", StringComparison.OrdinalIgnoreCase))
        {
            // Device names may contain ':' so split on the LAST colon.
            int last = rest.LastIndexOf(':');
            if (last <= 0) return false;
            var device = rest[..last].Trim();
            var control = rest[(last + 1)..].Trim();
            if (device.Length == 0) return false;
            if (!TryParseJoyControl(control, out int code)) return false;
            id = new InputId(InputKind.Joystick, code, device);
            return true;
        }
        return false;
    }

    private static bool TryParseJoyControl(string control, out int code)
    {
        code = 0;
        var c = control.Trim();
        if (c.StartsWith("Button", StringComparison.OrdinalIgnoreCase))
        {
            var n = c[6..].Trim();
            if (int.TryParse(n, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b) && b is >= 1 and <= MaxButtons)
            {
                code = b;
                return true;
            }
            return false;
        }
        if (c.StartsWith("POV", StringComparison.OrdinalIgnoreCase))
        {
            var parts = c[3..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) return false;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pov) || pov is < 1 or > 4) return false;
            if (!Enum.TryParse(parts[1], true, out PovDirection dir) || !Enum.IsDefined(dir) || int.TryParse(parts[1], out _)) return false;
            code = PovBase + (pov - 1) * 4 + (int)dir;
            return true;
        }
        return false;
    }

    /// <summary>
    /// Converts a DirectInput POV value (hundredths of a degree, or -1/65535 when centered)
    /// into the set of pressed directions. Diagonals press two directions.
    /// </summary>
    public static IEnumerable<PovDirection> PovToDirections(int value)
    {
        if (value < 0 || (value & 0xFFFF) == 0xFFFF || value >= 36000) yield break;
        // Sectors of 45 degrees centered on each of the 8 directions.
        int sector = ((value + 2250) % 36000) / 4500; // 0=N,1=NE,2=E,3=SE,4=S,5=SW,6=W,7=NW
        switch (sector)
        {
            case 0: yield return PovDirection.Up; break;
            case 1: yield return PovDirection.Up; yield return PovDirection.Right; break;
            case 2: yield return PovDirection.Right; break;
            case 3: yield return PovDirection.Right; yield return PovDirection.Down; break;
            case 4: yield return PovDirection.Down; break;
            case 5: yield return PovDirection.Down; yield return PovDirection.Left; break;
            case 6: yield return PovDirection.Left; break;
            case 7: yield return PovDirection.Left; yield return PovDirection.Up; break;
        }
    }
}
