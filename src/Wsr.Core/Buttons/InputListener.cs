namespace Wsr.Core.Buttons;

public enum ListenFor : byte
{
    Nothing,
    /// <summary>The next button, key or combination of keys.</summary>
    Input,
    /// <summary>Keys pressed together, complete when the last one is up again.</summary>
    Keys,
    /// <summary>A button of a controller, to learn which box it is.</summary>
    Controller,
}

/// <summary>Finds out what the driver presses while the page asks for it. The left mouse button never counts: it is needed for "Cancel".</summary>
public sealed class InputListener(ListenFor what)
{
    private readonly List<byte> _keys = [], _down = [];

    public ListenFor What => what;

    /// <summary>"Key:F13", "Joy:wheel:Button 5", or for <see cref="ListenFor.Keys"/> "Ctrl+1". Empty until it is complete.</summary>
    public string Answer { get; private set; } = "";

    /// <summary>The keys so far, to show them while they are being pressed.</summary>
    public string SoFar => _keys.Count == 0 ? "" : Together().ToString();

    public void Hear(InputId input, bool down)
    {
        if (Answer.Length > 0) return;
        if (input.Kind == InputKind.Key) HearKey((byte)(input.Code & 0xFF), down);
        else if (down && (what == ListenFor.Controller ? input.Kind == InputKind.Controller : what == ListenFor.Input) && input != InputId.Mouse(MouseButton.Left)) Answer = input.ToString();
    }

    private void HearKey(byte key, bool down)
    {
        if (what == ListenFor.Controller) return;
        if (down)
        {
            if (!_down.Contains(key)) _down.Add(key);
            if (!_keys.Contains(key)) _keys.Add(key);
        }
        else if (!_down.Remove(key)) return;    // was already down before we listened
        var complete = what == ListenFor.Keys ? _down.Count == 0 : !down || Keys.ModOf(key) == KeyMods.None;
        if (!complete) return;
        if (what == ListenFor.Keys) Answer = SoFar;
        else if (InputId.TryParse($"Key:{SoFar}", out var input)) Answer = input.ToString();
        else _keys.Clear();     // two modifiers and nothing else
    }

    /// <summary>"Left Ctrl" alone is that key; together with others it is any Ctrl.</summary>
    private Chord Together() => _keys.Count == 1 ? Chord.Of(_keys)
        : Chord.Of(_keys.Select(key => Keys.ModOf(key) switch { KeyMods.Ctrl => (byte)0x11, KeyMods.Shift => (byte)0x10, KeyMods.Alt => (byte)0x12, KeyMods.Win => (byte)0x5B, _ => key }));
}
