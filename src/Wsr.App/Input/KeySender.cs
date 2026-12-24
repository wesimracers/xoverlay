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
    private readonly HashSet<int> _down = [];
    private readonly HashSet<int> _owed = [];

    /// <summary>There are keys that should be up but whose release did not arrive.</summary>
    public bool Owes => _owed.Count > 0;

    public void Press(int key, bool down)
    {
        if (down) _down.Add(key);
        else _down.Remove(key);
        // While the lock screen or an administrator question is up nothing arrives: remember what must still come up.
        if (Send(key < Keys.First ? Click(key, down) : Key(key, down))) _owed.Remove(key);
        else if (!down) _owed.Add(key);
    }

    /// <summary>Sends the releases that did not arrive before. Called when the normal desktop is back.</summary>
    public void PayDebts()
    {
        foreach (var key in _owed.ToArray())
            if (!_down.Contains(key)) Press(key, false);
    }

    public void AllUp()
    {
        foreach (var key in _down.ToArray()) Press(key, false);
    }

    /// <summary>Lets modifiers go that the driver holds with the fingers.</summary>
    public void Lift(KeyMods mods)
    {
        foreach (var key in (ReadOnlySpan<int>)[0xA2, 0xA3, 0xA0, 0xA1, 0xA4, 0xA5, 0x5B, 0x5C])
            if ((mods & Keys.ModOf(key)) != 0 && User32.GetAsyncKeyState(key) < 0) Send(Key(key, false));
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
            if (letter is '\n' or '\t')
            {
                var key = letter == '\n' ? 0x0D : 0x09;
                inputs.AddRange([Key(key, true), Key(key, false)]);
                continue;
            }
            var one = new SentInput { Type = KeyInput, Scan = letter, KeyFlags = Unicode, KeyExtra = InputApi.Ours };
            inputs.AddRange([one, one with { KeyFlags = Unicode | Up }]);
        }
        fixed (SentInput* first = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(inputs))
            if (inputs.Count > 0) InputApi.SendInput((uint)inputs.Count, first, sizeof(SentInput));
    }

    /// <summary>False when nothing was sent. True says nothing about a game with higher rights: Windows swallows the key and reports success.</summary>
    private static bool Send(SentInput input) => InputApi.SendInput(1, &input, sizeof(SentInput)) == 1;

    private static SentInput Key(int key, bool down)
    {
        const uint keyToScan = 4;
        uint scan = Keys.ScanOf(key);
        // Letters and signs: where the key sits depends on the keyboard language of the program in front.
        if (scan == 0 && key is < 0xA6 or > 0xB7) scan = InputApi.MapVirtualKeyEx((uint)key, keyToScan, InputApi.GetKeyboardLayout(InputApi.GetWindowThreadProcessId(User32.GetForegroundWindow(), out _)));
        var byNumber = scan == 0 || scan >> 8 == 0xE1 || key == 0x90;
        return new SentInput
        {
            Type = KeyInput, Key = byNumber ? (ushort)key : (ushort)0, Scan = (byte)scan, KeyExtra = InputApi.Ours,
            KeyFlags = (down ? 0 : Up) | (byNumber ? 0 : ScanCode) | (scan >> 8 == 0xE0 ? Extended : 0),
        };
    }

    /// <summary>Mouse buttons by their key number: 1 left, 2 right, 4 middle, 5 and 6 at the side.</summary>
    private static SentInput Click(int key, bool down)
    {
        var (flag, side) = key switch { 1 => (2u, 0u), 2 => (8u, 0u), 4 => (0x20u, 0u), 5 => (0x80u, 1u), _ => (0x80u, 2u) };
        return new SentInput { Type = MouseInput, MouseFlags = down ? flag : flag * 2, MouseData = side, MouseExtra = InputApi.Ours };
    }
}
