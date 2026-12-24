namespace Wsr.Core.Buttons;

[Flags]
public enum KeyMods : byte { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

/// <summary>
/// The keys of Windows by number, name and scan code. The numbers 1, 2, 4, 5 and 6 are mouse buttons: Windows counts them
/// in the same row. The scan code is what games read; 0xE0 in front marks keys that the first PC keyboard did not have.
/// 0 = ask Windows, because it depends on the keyboard language, or because the key only works by its number.
/// </summary>
public static class Keys
{
    public const int First = 7, Last = 254;

    /// <summary>Number, scan code, name for people, names in files (the first one is written, all are read).</summary>
    private static readonly (byte Key, ushort Scan, string Title, string Names)[] Special =
    [
        (0x08, 0x0E, "Backspace", "Backspace Back BS"), (0x09, 0x0F, "Tab", "Tab"), (0x0C, 0x4C, "Clear", "Clear"), (0x0D, 0x1C, "Enter", "Enter Return"),
        (0x10, 0x2A, "Shift", "Shift"), (0x11, 0x1D, "Ctrl", "Ctrl Control"), (0x12, 0x38, "Alt", "Alt"), (0x13, 0, "Pause", "Pause Break"),
        (0x14, 0x3A, "Caps lock", "CapsLock Caps"), (0x1B, 0x01, "Esc", "Esc Escape"), (0x20, 0x39, "Space", "Space Spacebar"),
        (0x21, 0xE049, "Page up", "PageUp PgUp Prior"), (0x22, 0xE051, "Page down", "PageDown PgDn Next"), (0x23, 0xE04F, "End", "End"), (0x24, 0xE047, "Home", "Home"),
        (0x25, 0xE04B, "Arrow left", "Left ArrowLeft"), (0x26, 0xE048, "Arrow up", "Up ArrowUp"), (0x27, 0xE04D, "Arrow right", "Right ArrowRight"), (0x28, 0xE050, "Arrow down", "Down ArrowDown"),
        (0x2C, 0xE037, "Print screen", "PrintScreen PrtSc PrintScr Snapshot"), (0x2D, 0xE052, "Insert", "Insert Ins"), (0x2E, 0xE053, "Delete", "Delete Del"),
        (0x5B, 0xE05B, "Win", "Win LWin Windows Super Meta"), (0x5C, 0xE05C, "Right Win", "RWin"), (0x5D, 0xE05D, "Menu key", "Apps ContextMenu"), (0x5F, 0, "Sleep", "Sleep"),
        (0x6A, 0x37, "Num *", "NumMultiply Multiply"), (0x6B, 0x4E, "Num +", "NumAdd Add"), (0x6C, 0, "Num separator", "NumSeparator Separator"),
        (0x6D, 0x4A, "Num -", "NumSubtract Subtract"), (0x6E, 0x53, "Num .", "NumDecimal Decimal"), (0x6F, 0xE035, "Num /", "NumDivide Divide"),
        (0x90, 0, "Num lock", "NumLock"), (0x91, 0x46, "Scroll lock", "ScrollLock Scroll"),
        (0xA0, 0x2A, "Left Shift", "LShift LeftShift"), (0xA1, 0x36, "Right Shift", "RShift RightShift"), (0xA2, 0x1D, "Left Ctrl", "LCtrl LeftCtrl LControl"),
        (0xA3, 0xE01D, "Right Ctrl", "RCtrl RightCtrl RControl"), (0xA4, 0x38, "Left Alt", "LAlt LeftAlt"), (0xA5, 0xE038, "Right Alt", "RAlt RightAlt AltGr"),
        (0xA6, 0, "Browser back", "BrowserBack"), (0xA7, 0, "Browser forward", "BrowserForward"), (0xA8, 0, "Browser refresh", "BrowserRefresh"), (0xA9, 0, "Browser stop", "BrowserStop"),
        (0xAA, 0, "Browser search", "BrowserSearch"), (0xAB, 0, "Browser favourites", "BrowserFavorites"), (0xAC, 0, "Browser home", "BrowserHome"),
        (0xAD, 0, "Mute", "VolumeMute Mute"), (0xAE, 0, "Volume down", "VolumeDown"), (0xAF, 0, "Volume up", "VolumeUp"),
        (0xB0, 0, "Next track", "MediaNext NextTrack"), (0xB1, 0, "Previous track", "MediaPrevious MediaPrev PrevTrack PreviousTrack"),
        (0xB2, 0, "Stop music", "MediaStop"), (0xB3, 0, "Play or pause", "MediaPlayPause PlayPause"),
        (0xB4, 0, "Mail", "LaunchMail Mail"), (0xB5, 0, "Media player", "LaunchMediaSelect"), (0xB6, 0, "This PC", "LaunchApp1 MyComputer"), (0xB7, 0, "Calculator", "LaunchApp2 Calculator"),
        (0xBA, 0, ";", "Semicolon ;"), (0xBB, 0, "=", "Equals = OemPlus"), (0xBC, 0, ",", "Comma ,"), (0xBD, 0, "-", "Minus - Dash"), (0xBE, 0, ".", "Period . Dot"), (0xBF, 0, "/", "Slash /"),
        (0xC0, 0, "`", "Backtick ` Grave Tilde"), (0xDB, 0, "[", "LBracket ["), (0xDC, 0, "\\", "Backslash \\"), (0xDD, 0, "]", "RBracket ]"), (0xDE, 0, "'", "Quote ' Apostrophe"),
        (0xE2, 0, "<", "Oem102 IsoBackslash"),
    ];

    private static readonly byte[] NumpadScans = [0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49];
    private static readonly string?[] Names = new string?[256], Titles = new string?[256];
    private static readonly ushort[] Scans = new ushort[256];
    private static readonly Dictionary<string, byte> Numbers = new(StringComparer.OrdinalIgnoreCase);

    static Keys()
    {
        foreach (var (key, scan, title, names) in Special) Add(key, scan, title, names);
        for (var i = 0; i < 10; i++)
        {
            Add((byte)('0' + i), 0, $"{i}", $"{i} D{i}");
            Add((byte)(0x60 + i), NumpadScans[i], $"Num {i}", $"Num{i} Numpad{i}");
        }
        for (var letter = 'A'; letter <= 'Z'; letter++) Add((byte)letter, 0, $"{letter}", $"{letter}");
        for (var i = 1; i <= 24; i++) Add((byte)(0x6F + i), (ushort)(i switch { <= 10 => 0x3A + i, <= 12 => 0x4C + i, <= 23 => 0x57 + i, _ => 0x76 }), $"F{i}", $"F{i}");
    }

    private static void Add(byte key, ushort scan, string title, string names)
    {
        var all = names.Split(' ');
        (Names[key], Titles[key], Scans[key]) = (all[0], title, scan);
        foreach (var name in all) Numbers[name] = key;
    }

    /// <summary>Every key that can be chosen from a list, in a useful order.</summary>
    public static IEnumerable<byte> ForChoosing()
    {
        for (var i = 0x7C; i <= 0x87; i++) yield return (byte)i;
        for (var i = 0x70; i <= 0x7B; i++) yield return (byte)i;
        for (var i = 'A'; i <= 'Z'; i++) yield return (byte)i;
        for (var i = '0'; i <= '9'; i++) yield return (byte)i;
        for (var i = 0x60; i <= 0x69; i++) yield return (byte)i;
        foreach (var (key, _, _, _) in Special)
            if (key is not (0x0C or 0x10 or 0x11 or 0x12 or 0x6C or 0x5F)) yield return key;
    }

    /// <summary>"F13", "PageUp". Keys without a name of their own are written as "VK0xE8".</summary>
    public static string NameOf(int key) => Names[key] ?? $"VK0x{key:X2}";

    /// <summary>For people: "Page up".</summary>
    public static string TitleOf(int key) => Titles[key] ?? $"Key {key}";

    /// <summary>The signs on the keys differ between countries: the key that is "`" here says "\u00D1" in Spain. Windows is asked once, at the start.</summary>
    public static void Retitle(int key, string title) => Titles[key] = title;

    /// <summary>What games read, 0 = ask Windows.</summary>
    public static ushort ScanOf(int key) => Scans[key];

    /// <summary>0 when nobody knows this name.</summary>
    public static byte Parse(string text)
    {
        var name = text.Trim();
        if (name.Length > 1) name = name.Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        if (Numbers.TryGetValue(name, out var key)) return key;
        if (!name.StartsWith("VK", StringComparison.OrdinalIgnoreCase)) return 0;
        var hex = name.StartsWith("VK0x", StringComparison.OrdinalIgnoreCase);
        return byte.TryParse(name.AsSpan(hex ? 4 : 2), hex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.None, null, out key) && key is >= First and <= Last ? key : (byte)0;
    }

    /// <summary>The modifier this key stands for, None for ordinary keys. Left and right count the same.</summary>
    public static KeyMods ModOf(int key) => key switch
    {
        0x11 or 0xA2 or 0xA3 => KeyMods.Ctrl,
        0x10 or 0xA0 or 0xA1 => KeyMods.Shift,
        0x12 or 0xA4 or 0xA5 => KeyMods.Alt,
        0x5B or 0x5C => KeyMods.Win,
        _ => KeyMods.None,
    };
}

/// <summary>Keys that are pressed together, modifiers first: "Ctrl+Shift+Esc".</summary>
public sealed class Chord
{
    private const int Most = 8;

    private Chord(byte[] keys)
    {
        Down = keys;
        while (Lead < keys.Length && Keys.ModOf(keys[Lead]) is var mod and not KeyMods.None) (Lead, Mods) = (Lead + 1, Mods | mod);
        if (Lead == keys.Length) (Lead, Mods, IsModifier) = (0, KeyMods.None, true);
    }

    /// <summary>In the order in which they go down.</summary>
    public byte[] Down { get; }
    /// <summary>How many of them only change the meaning of the rest.</summary>
    public int Lead { get; }
    public KeyMods Mods { get; }
    /// <summary>Nothing but modifiers, for example a button that is a second Ctrl key.</summary>
    public bool IsModifier { get; }
    /// <summary>Volume, music and everything with the Windows key: Windows takes these itself, whatever program is in front.</summary>
    public bool IsForWindows => Array.Exists(Down, key => Keys.ModOf(key) == KeyMods.Win) || Array.TrueForAll(Down, key => key is >= 0xAD and <= 0xB7);

    public static Chord Of(IEnumerable<byte> keys) => new([.. keys.Distinct().OrderBy(key => Keys.ModOf(key) switch { KeyMods.Ctrl => 0, KeyMods.Shift => 1, KeyMods.Alt => 2, KeyMods.Win => 3, _ => 4 })]);

    /// <summary>Null when a name is unknown, nothing is written or it is too much for two hands.</summary>
    public static Chord? Parse(string text)
    {
        var keys = new List<byte>();
        foreach (var part in text.Split('+'))
        {
            if (Keys.Parse(part) is not (> 0 and var key)) return null;
            keys.Add(key);
        }
        return keys.Count > Most ? null : Of(keys);
    }

    public override string ToString() => string.Join('+', Down.Select(key => Keys.NameOf(key)));
}
