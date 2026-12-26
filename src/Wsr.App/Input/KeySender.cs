using Wsr.App.Guard;
using Wsr.App.Native;
using Wsr.Core.Buttons;

namespace Wsr.App.Input;

/// <summary>
/// Presses keys and mouse buttons as if a hand did it. Keys go out as scan codes, because that is what games read. Knows
/// every key it holds, so that nothing stays down.
/// </summary>
internal sealed unsafe class KeySender
{
    private const uint Extended = 1, Up = 2, Unicode = 4, ScanCode = 8, KeyInput = 1, MouseInput = 0;
    /// <summary>What went down, by key number, and what should be up but did not arrive.</summary>
    private readonly Dictionary<int, SentInput> _down = [], _owed = [];
    private static KeySender? _current;

    public KeySender() => _current = this;

    /// <summary>Gives the keys for signs the names that are printed on this keyboard.</summary>
    public static void ReadTitles()
    {
        const int first = 0xBA, last = 0xE2;
        const uint keyToLetter = 2;
        for (var key = first; key <= last; key++)
            if ((char)InputApi.MapVirtualKeyEx((uint)key, keyToLetter, InputApi.GetKeyboardLayout(0)) is > ' ' and var letter) Keys.Retitle(key, char.ToUpperInvariant(letter).ToString());
    }

    /// <summary>There are keys that should be up but whose release did not arrive.</summary>
    public bool Owes => _owed.Count > 0;

    public bool Holds(int key) => _down.ContainsKey(key);

    public void Press(int key, bool down)
    {
        if (!_down.TryGetValue(key, out var input)) input = key < Keys.First ? Click(key) : Key(key);
        if (down)
        {
            _down[key] = input;
            if (Send(input)) _owed.Remove(key);
            return;
        }
        // It goes up exactly as it went down: a window with another keyboard language may have come to the front since.
        _down.Remove(key);
        _owed[key] = Released(input);
        PayDebts();
    }

    /// <summary>Sends the releases that did not arrive before: while the lock screen or an administrator question is up, nothing does.</summary>
    public void PayDebts()
    {
        foreach (var (key, input) in _owed)
            if (!_down.ContainsKey(key) && Send(input)) _owed.Remove(key);
    }

    public void AllUp()
    {
        foreach (var key in _down.Keys.ToArray()) Press(key, false);
    }

    /// <summary>The app is falling over. On whatever thread that happens, so it takes what it can get.</summary>
    public static void LastWords()
    {
        try
        {
            foreach (var input in _current?._down.Values.ToArray() ?? []) Send(Released(input));
        }
        catch (Exception)
        {
            // The input thread was at work just now. The next start lifts the rest.
        }
    }

    /// <summary>
    /// Keys that a run of the app which was cut off has left behind, down for Windows and for the game. At every start, because nobody can be
    /// sure that such an end was noted somewhere. Whoever holds one of them with a finger at this moment presses it again.
    /// </summary>
    public void LiftGhosts(IEnumerable<int> keys)
    {
        foreach (var key in keys.Distinct())
            if (User32.GetAsyncKeyState(key) < 0) Press(key, false);
    }

    /// <summary>Lets modifiers go that the driver holds with the fingers.</summary>
    public void Lift(KeyMods mods)
    {
        foreach (var key in (ReadOnlySpan<int>)[0xA2, 0xA3, 0xA0, 0xA1, 0xA4, 0xA5, 0x5B, 0x5C])
            if ((mods & Keys.ModOf(key)) != 0 && User32.GetAsyncKeyState(key) < 0) Send(Released(Key(key)));
    }

    public void Scroll(MouseButton direction)
    {
        const uint wheel = 0x800, sideways = 0x1000;
        const int notch = 120;
        Send(new SentInput
        {
            Type = MouseInput, MouseExtra = InputApi.Ours, MouseFlags = direction is MouseButton.WheelUp or MouseButton.WheelDown ? wheel : sideways,
            MouseData = (uint)(direction is MouseButton.WheelUp or MouseButton.WheelRight ? notch : -notch),
        });
    }

    /// <summary>One block that no other key can come between.</summary>
    public void Type(string text)
    {
        var inputs = new List<SentInput>(text.Length * 2);
        foreach (var letter in text.ReplaceLineEndings("\n"))
        {
            var press = letter switch { '\n' => Key(0x0D), '\t' => Key(0x09), _ => new SentInput { Type = KeyInput, Scan = letter, KeyFlags = Unicode, KeyExtra = InputApi.Ours } };
            inputs.AddRange([press, Released(press)]);
        }
        fixed (SentInput* first = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(inputs))
            if (inputs.Count > 0) InputApi.SendInput((uint)inputs.Count, first, sizeof(SentInput));
        NoteOwnKeys();
    }

    /// <summary>Windows takes these keys for the hand of the user, and he would seem to have opened every window that comes now.</summary>
    private static void NoteOwnKeys() => QuietRace.OwnKeysAt = (uint)Environment.TickCount;

    /// <summary>False when nothing was sent. True says nothing about a game with higher rights: Windows swallows the key and reports success.</summary>
    private static bool Send(SentInput input)
    {
        var sent = InputApi.SendInput(1, &input, sizeof(SentInput)) == 1;
        NoteOwnKeys();
        return sent;
    }

    private static SentInput Released(SentInput press)
    {
        if (press.Type == KeyInput) press.KeyFlags |= Up;
        else press.MouseFlags *= 2;     // for every button "up" is the flag behind "down"
        return press;
    }

    private static SentInput Key(int key)
    {
        const uint keyToScan = 4;
        uint scan = Keys.ScanOf(key);
        // Letters and signs: where the key sits depends on the keyboard language of the program in front.
        if (scan == 0 && key is < 0xA6 or > 0xB7) scan = InputApi.MapVirtualKeyEx((uint)key, keyToScan, InputApi.GetKeyboardLayout(InputApi.GetWindowThreadProcessId(User32.GetForegroundWindow(), out _)));
        var byNumber = scan == 0 || scan >> 8 == 0xE1 || key == 0x90;
        return new SentInput
        {
            Type = KeyInput, Key = byNumber ? (ushort)key : (ushort)0, Scan = (byte)scan, KeyExtra = InputApi.Ours,
            KeyFlags = (byNumber ? 0 : ScanCode) | (scan >> 8 == 0xE0 ? Extended : 0),
        };
    }

    /// <summary>Mouse buttons by their key number: 1 left, 2 right, 4 middle, 5 and 6 at the side.</summary>
    private static SentInput Click(int key)
    {
        var (flag, side) = key switch { 1 => (2u, 0u), 2 => (8u, 0u), 4 => (0x20u, 0u), 5 => (0x80u, 1u), _ => (0x80u, 2u) };
        return new SentInput { Type = MouseInput, MouseFlags = flag, MouseData = side, MouseExtra = InputApi.Ours };
    }
}
