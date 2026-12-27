using System.Globalization;

namespace InputForge.Core;

/// <summary>Windows virtual-key names and key-combo parsing ("Ctrl+Shift+Esc").</summary>
public static class KeyNames
{
    // Canonical name -> VK. First name registered for a VK is used for display.
    private static readonly Dictionary<string, int> NameToVk = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> VkToName = new();

    public const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12;
    public const int VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    public const int VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1, VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4, VK_RMENU = 0xA5;

    /// <summary>Keys offered in the UI picker, in a friendly order.</summary>
    public static IReadOnlyList<string> PickerNames { get; }

    /// <summary>Keys offered in the UI picker, grouped for menus.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<string> Keys)> PickerGroups { get; }

    static KeyNames()
    {
        void Add(int vk, params string[] names)
        {
            foreach (var n in names)
                NameToVk[Normalize(n)] = vk;
            VkToName.TryAdd(vk, names[0]);
        }

        Add(0x08, "Backspace", "Back", "BS");
        Add(0x09, "Tab");
        Add(0x0C, "Clear");
        Add(0x0D, "Enter", "Return");
        Add(VK_SHIFT, "Shift");
        Add(VK_CONTROL, "Ctrl", "Control");
        Add(VK_MENU, "Alt");
        Add(0x13, "Pause", "Break");
        Add(0x14, "CapsLock", "Caps");
        Add(0x1B, "Esc", "Escape");
        Add(0x20, "Space", "Spacebar");
        Add(0x21, "PageUp", "PgUp", "Prior");
        Add(0x22, "PageDown", "PgDn", "Next");
        Add(0x23, "End");
        Add(0x24, "Home");
        Add(0x25, "Left", "ArrowLeft");
        Add(0x26, "Up", "ArrowUp");
        Add(0x27, "Right", "ArrowRight");
        Add(0x28, "Down", "ArrowDown");
        Add(0x2C, "PrintScreen", "PrtSc", "PrintScr", "Snapshot");
        Add(0x2D, "Insert", "Ins");
        Add(0x2E, "Delete", "Del");
        for (int i = 0; i <= 9; i++) Add(0x30 + i, i.ToString(CultureInfo.InvariantCulture), "D" + i);
        for (char c = 'A'; c <= 'Z'; c++) Add(c, c.ToString());
        Add(VK_LWIN, "Win", "LWin", "Windows", "Super", "Meta");
        Add(VK_RWIN, "RWin");
        Add(0x5D, "Apps", "ContextMenu");
        Add(0x5F, "Sleep");
        for (int i = 0; i <= 9; i++) Add(0x60 + i, "Num" + i, "Numpad" + i);
        Add(0x6A, "NumMultiply", "Multiply");
        Add(0x6B, "NumAdd", "Add");
        Add(0x6C, "NumSeparator", "Separator");
        Add(0x6D, "NumSubtract", "Subtract");
        Add(0x6E, "NumDecimal", "Decimal");
        Add(0x6F, "NumDivide", "Divide");
        for (int i = 1; i <= 24; i++) Add(0x6F + i, "F" + i);
        Add(0x90, "NumLock");
        Add(0x91, "ScrollLock", "Scroll");
        Add(VK_LSHIFT, "LShift", "LeftShift");
        Add(VK_RSHIFT, "RShift", "RightShift");
        Add(VK_LCONTROL, "LCtrl", "LeftCtrl", "LControl");
        Add(VK_RCONTROL, "RCtrl", "RightCtrl", "RControl");
        Add(VK_LMENU, "LAlt", "LeftAlt");
        Add(VK_RMENU, "RAlt", "RightAlt", "AltGr");
        Add(0xA6, "BrowserBack");
        Add(0xA7, "BrowserForward");
        Add(0xA8, "BrowserRefresh");
        Add(0xA9, "BrowserStop");
        Add(0xAA, "BrowserSearch");
        Add(0xAB, "BrowserFavorites");
        Add(0xAC, "BrowserHome");
        Add(0xAD, "VolumeMute", "Mute");
        Add(0xAE, "VolumeDown");
        Add(0xAF, "VolumeUp");
        Add(0xB0, "MediaNext", "NextTrack");
        Add(0xB1, "MediaPrevious", "MediaPrev", "PrevTrack", "PreviousTrack");
        Add(0xB2, "MediaStop");
        Add(0xB3, "MediaPlayPause", "PlayPause");
        Add(0xB4, "LaunchMail", "Mail");
        Add(0xB5, "LaunchMediaSelect");
        Add(0xB6, "LaunchApp1", "MyComputer");
        Add(0xB7, "LaunchApp2", "Calculator");
        Add(0xBA, "Semicolon", ";");
        Add(0xBB, "Equals", "=", "OemPlus");
        Add(0xBC, "Comma", ",");
        Add(0xBD, "Minus", "-", "Dash");
        Add(0xBE, "Period", ".", "Dot");
        Add(0xBF, "Slash", "/");
        Add(0xC0, "Backtick", "`", "Grave", "Tilde");
        Add(0xDB, "LBracket", "[");
        Add(0xDC, "Backslash", "\\");
        Add(0xDD, "RBracket", "]");
        Add(0xDE, "Quote", "'", "Apostrophe");
        Add(0xE2, "Oem102", "IsoBackslash");

        var picker = new List<string>
        {
            "Enter", "Esc", "Space", "Tab", "Backspace", "Delete", "Insert", "Home", "End", "PageUp", "PageDown",
            "Up", "Down", "Left", "Right",
            "MediaPlayPause", "MediaNext", "MediaPrevious", "MediaStop", "VolumeUp", "VolumeDown", "VolumeMute",
            "BrowserBack", "BrowserForward", "BrowserRefresh", "BrowserHome",
            "PrintScreen", "Pause", "CapsLock", "NumLock", "ScrollLock", "Apps",
            "Ctrl", "Shift", "Alt", "Win", "LCtrl", "RCtrl", "LShift", "RShift", "LAlt", "RAlt", "RWin",
        };
        for (int i = 1; i <= 24; i++) picker.Add("F" + i);
        for (char c = 'A'; c <= 'Z'; c++) picker.Add(c.ToString());
        for (int i = 0; i <= 9; i++) picker.Add(i.ToString(CultureInfo.InvariantCulture));
        for (int i = 0; i <= 9; i++) picker.Add("Num" + i);
        picker.AddRange(new[] { "NumAdd", "NumSubtract", "NumMultiply", "NumDivide", "NumDecimal",
            "Semicolon", "Equals", "Comma", "Minus", "Period", "Slash", "Backtick", "LBracket", "Backslash", "RBracket", "Quote" });
        PickerNames = picker;

        static IReadOnlyList<string> Range(string prefix, int from, int to) =>
            Enumerable.Range(from, to - from + 1).Select(i => prefix + i.ToString(CultureInfo.InvariantCulture)).ToList();
        PickerGroups = new List<(string, IReadOnlyList<string>)>
        {
            ("Common", new[] { "Enter", "Esc", "Space", "Tab", "Backspace", "Delete", "Insert", "Home", "End", "PageUp", "PageDown", "PrintScreen", "Pause", "CapsLock", "NumLock", "ScrollLock", "Apps" }),
            ("Arrows", new[] { "Up", "Down", "Left", "Right" }),
            ("Media / volume / browser", new[] { "MediaPlayPause", "MediaNext", "MediaPrevious", "MediaStop", "VolumeUp", "VolumeDown", "VolumeMute", "BrowserBack", "BrowserForward", "BrowserRefresh", "BrowserHome", "BrowserSearch" }),
            ("Modifiers", new[] { "Ctrl", "Shift", "Alt", "Win", "LCtrl", "RCtrl", "LShift", "RShift", "LAlt", "RAlt", "RWin" }),
            ("F1 - F24", Range("F", 1, 24)),
            ("Letters A - Z", Enumerable.Range('A', 26).Select(c => ((char)c).ToString()).ToList()),
            ("Digits 0 - 9", Range("", 0, 9)),
            ("Numpad", Range("Num", 0, 9).Concat(new[] { "NumAdd", "NumSubtract", "NumMultiply", "NumDivide", "NumDecimal" }).ToList()),
            ("Symbols", new[] { "Semicolon", "Equals", "Comma", "Minus", "Period", "Slash", "Backtick", "LBracket", "Backslash", "RBracket", "Quote" }),
        };
    }

    private static string Normalize(string name)
    {
        // Single punctuation characters are names themselves; otherwise drop spaces/hyphens/underscores.
        if (name.Length == 1) return name;
        var trimmed = name.Trim();
        if (trimmed.Length == 1) return trimmed;
        return trimmed.Replace(" ", "").Replace("_", "").Replace("-", "");
    }

    public static bool TryParseKey(string name, out int vk)
    {
        vk = 0;
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (NameToVk.TryGetValue(Normalize(name), out vk)) return true;

        // Raw virtual-key code: "VK0x7C" or "VK124"
        var t = name.Trim();
        if (t.StartsWith("VK", StringComparison.OrdinalIgnoreCase))
        {
            var num = t[2..];
            bool ok = num.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.TryParse(num[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vk)
                : int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out vk);
            return ok && vk is > 0 and < 0xFF;
        }
        return false;
    }

    public static string GetName(int vk) =>
        VkToName.TryGetValue(vk, out var n) ? n : "VK0x" + vk.ToString("X2", CultureInfo.InvariantCulture);

    public static bool IsModifier(int vk) => vk is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN
        or VK_LSHIFT or VK_RSHIFT or VK_LCONTROL or VK_RCONTROL or VK_LMENU or VK_RMENU;

    /// <summary>Maps left/right modifier VKs to the generic one (LCtrl -> Ctrl). Win keys map to LWin.</summary>
    public static int GenericModifier(int vk) => vk switch
    {
        VK_LSHIFT or VK_RSHIFT => VK_SHIFT,
        VK_LCONTROL or VK_RCONTROL => VK_CONTROL,
        VK_LMENU or VK_RMENU => VK_MENU,
        VK_RWIN => VK_LWIN,
        _ => vk,
    };

    /// <summary>Parses "Ctrl+Shift+Esc" into VK codes in press order. Returns false with an error message on failure.</summary>
    public static bool TryParseCombo(string? combo, out List<int> keys, out string? error)
    {
        keys = new List<int>();
        error = null;
        if (string.IsNullOrWhiteSpace(combo))
        {
            error = "No keys given.";
            return false;
        }
        foreach (var raw in combo.Split('+'))
        {
            var part = raw.Trim();
            if (part.Length == 0)
            {
                error = "Empty key in combo (use 'Equals' or 'NumAdd' for the + key).";
                return false;
            }
            if (!TryParseKey(part, out int vk))
            {
                error = $"Unknown key '{part}'.";
                return false;
            }
            if (!keys.Contains(vk)) keys.Add(vk);
        }
        if (keys.Count > 8)
        {
            error = "Too many keys in one combo (max 8).";
            return false;
        }
        return true;
    }

    public static string FormatCombo(IEnumerable<int> keys)
    {
        // Modifiers first (Ctrl, Shift, Alt, Win order), then the rest in given order.
        var list = keys.ToList();
        int Rank(int vk) => GenericModifier(vk) switch
        {
            VK_CONTROL => 0,
            VK_SHIFT => 1,
            VK_MENU => 2,
            VK_LWIN => 3,
            _ => 10,
        };
        return string.Join("+", list.Select((vk, i) => (vk, i)).OrderBy(t => Rank(t.vk)).ThenBy(t => t.i).Select(t => GetName(t.vk)));
    }
}
