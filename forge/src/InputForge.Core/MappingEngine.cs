namespace InputForge.Core;

public enum InputPhase { Down, Up, Tap }

public readonly record struct InputEvent(InputId Input, InputPhase Phase);

public abstract record OutputCommand;
public sealed record KeyOutput(int Vk, bool Down) : OutputCommand;
/// <summary>For wheel directions only Down=true is emitted (one notch).</summary>
public sealed record MouseOutput(MouseButton Button, bool Down) : OutputCommand;
public sealed record TypeTextOutput(string Text) : OutputCommand;
public sealed record LaunchOutput(string Path, string? Arguments, string? WorkingDirectory) : OutputCommand;
public sealed record ProfileChangedOutput(string Profile) : OutputCommand;
public sealed record EnabledChangedOutput(bool Enabled) : OutputCommand;
public sealed record LayerChangedOutput(int Layer) : OutputCommand;

public readonly record struct EngineResult(bool Suppress, IReadOnlyList<OutputCommand> Commands)
{
    public static readonly EngineResult PassThrough = new(false, Array.Empty<OutputCommand>());
}

/// <summary>
/// Turns physical input events into output commands. Thread-safe; all methods are fast and never block,
/// so it can be called directly from low-level hook callbacks.
/// Rules:
///  - The mapping is resolved when an input goes down and remembered until it goes up, so a release always
///    undoes exactly what the press did (no stuck keys after layer/profile/config changes).
///  - While a shift layer is active, an input uses that layer's mapping if it has one, else its base mapping.
///  - Output keys/mouse buttons are reference-counted across inputs.
/// </summary>
public sealed class MappingEngine
{
    private sealed record Compiled(Mapping Source, InputId Input, IReadOnlyList<int> Keys);

    private sealed class Held
    {
        public required InputId Input;
        public bool Suppressed;
        public Compiled? Mapping;
        public List<int>? KeysDown;
        public MouseButton? MouseDown;
        public bool ShiftHeld;
    }

    private readonly object _gate = new();
    private AppConfig _config = new();
    private Dictionary<string, Compiled>[] _layers = NewLayers();
    private readonly Dictionary<string, Held> _held = new();
    private readonly List<(string Key, int Layer)> _shiftHolds = new();
    private readonly Dictionary<int, int> _keyRefs = new();
    private readonly Dictionary<MouseButton, int> _mouseRefs = new();
    private int _toggledLayer;
    private bool _enabled = true;
    private int _hotkeyVk;
    private int[] _hotkeyModifiers = Array.Empty<int>();
    private List<string> _warnings = new();

    public MappingEngine(AppConfig config)
    {
        LoadConfig(config);
    }

    private static Dictionary<string, Compiled>[] NewLayers() =>
        Enumerable.Range(0, AppConfig.MaxLayer + 1).Select(_ => new Dictionary<string, Compiled>()).ToArray();

    public bool Enabled { get { lock (_gate) return _enabled; } }
    public string ActiveProfile { get { lock (_gate) return _config.ActiveProfile; } }
    public int CurrentLayer { get { lock (_gate) return CurrentLayerUnlocked; } }
    public IReadOnlyList<string> Warnings { get { lock (_gate) return _warnings.ToList(); } }
    /// <summary>Number of inputs currently held down (diagnostics).</summary>
    public int HeldCount { get { lock (_gate) return _held.Count; } }

    private int CurrentLayerUnlocked => _shiftHolds.Count > 0 ? _shiftHolds[^1].Layer : _toggledLayer;

    /// <summary>Replaces the configuration. The engine keeps its own copy. Held inputs keep their resolved actions.</summary>
    public void LoadConfig(AppConfig config)
    {
        var copy = config.Clone();
        copy.Normalize();
        lock (_gate)
        {
            bool profileChanged = !string.Equals(copy.ActiveProfile, _config.ActiveProfile, StringComparison.OrdinalIgnoreCase);
            _config = copy;
            if (profileChanged) _toggledLayer = 0;
            RebuildUnlocked();
        }
    }

    private void RebuildUnlocked()
    {
        var warnings = new List<string>();
        var layers = NewLayers();
        var profile = _config.Active ?? _config.Profiles[0];
        foreach (var m in profile.Mappings)
        {
            if (!m.Enabled) continue;
            var err = MappingValidator.Validate(m, _config);
            if (err is not null)
            {
                warnings.Add($"[{profile.Name}] {m.Input}: {err}");
                continue;
            }
            InputId.TryParse(m.Input, out var id);
            var keys = new List<int>();
            if (m.Action.Type == ActionType.SendKeys) KeyNames.TryParseCombo(m.Action.Keys, out keys, out _);
            var key = id.LookupKey();
            if (!layers[m.Layer].TryAdd(key, new Compiled(m, id, keys)))
                warnings.Add($"[{profile.Name}] {id} is mapped twice on layer {m.Layer}; the first one is used.");
        }
        _layers = layers;

        _hotkeyVk = 0;
        _hotkeyModifiers = Array.Empty<int>();
        if (!string.IsNullOrWhiteSpace(_config.ToggleHotkey))
        {
            if (KeyNames.TryParseCombo(_config.ToggleHotkey, out var hk, out var herr))
            {
                var mains = hk.Where(v => !KeyNames.IsModifier(v)).ToList();
                if (mains.Count == 1)
                {
                    _hotkeyVk = mains[0];
                    _hotkeyModifiers = hk.Where(KeyNames.IsModifier).Select(KeyNames.GenericModifier).Distinct().ToArray();
                }
                else warnings.Add($"Toggle hotkey '{_config.ToggleHotkey}' needs exactly one non-modifier key.");
            }
            else warnings.Add($"Toggle hotkey: {herr}");
        }
        _warnings = warnings;
    }

    private Compiled? Find(int layer, InputId input)
    {
        var dict = _layers[layer];
        if (dict.TryGetValue(input.LookupKey(), out var c)) return c;
        if (input.Kind == InputKind.Joystick && input.Device != InputId.AnyDevice
            && dict.TryGetValue(input.WithAnyDevice().LookupKey(), out c)) return c;
        return null;
    }

    private Compiled? Resolve(InputId input)
    {
        if (!_enabled) return null;
        int layer = CurrentLayerUnlocked;
        if (layer > 0)
        {
            var c = Find(layer, input);
            if (c is not null) return c;
        }
        return Find(0, input);
    }

    public EngineResult Process(InputEvent e)
    {
        lock (_gate)
        {
            return e.Phase switch
            {
                InputPhase.Down => DownUnlocked(e.Input),
                InputPhase.Up => UpUnlocked(e.Input),
                InputPhase.Tap => TapUnlocked(e.Input),
                _ => EngineResult.PassThrough,
            };
        }
    }

    private bool IsHotkey(InputId input)
    {
        if (_hotkeyVk == 0 || input.Kind != InputKind.Keyboard || input.Code != _hotkeyVk) return false;
        foreach (var mod in _hotkeyModifiers)
        {
            bool held = _held.Values.Any(h => h.Input.Kind == InputKind.Keyboard && KeyNames.GenericModifier(h.Input.Code) == mod);
            if (!held) return false;
        }
        return true;
    }

    private EngineResult DownUnlocked(InputId input)
    {
        var key = input.LookupKey();
        if (_held.TryGetValue(key, out var existing))
        {
            // Auto-repeat from a held keyboard key: repeat the non-modifier output keys like a real keyboard would.
            if (existing.Mapping is { Source.Action.Type: ActionType.SendKeys } m && existing.KeysDown is not null && input.Kind == InputKind.Keyboard)
            {
                var repeats = m.Keys.Where(v => !KeyNames.IsModifier(v)).Select(v => (OutputCommand)new KeyOutput(v, true)).ToList();
                return new EngineResult(existing.Suppressed, repeats);
            }
            return new EngineResult(existing.Suppressed, Array.Empty<OutputCommand>());
        }

        var cmds = new List<OutputCommand>();
        if (IsHotkey(input))
        {
            _held[key] = new Held { Input = input, Suppressed = true };
            cmds.AddRange(SetEnabledUnlocked(!_enabled));
            return new EngineResult(true, cmds);
        }

        var compiled = Resolve(input);
        var held = new Held { Input = input, Mapping = compiled, Suppressed = compiled is not null && compiled.Source.Block && input.CanSuppress };
        _held[key] = held;
        if (compiled is not null) Press(held, compiled, cmds);
        return new EngineResult(held.Suppressed, cmds);
    }

    private EngineResult UpUnlocked(InputId input)
    {
        if (!_held.Remove(input.LookupKey(), out var held)) return EngineResult.PassThrough;
        var cmds = new List<OutputCommand>();
        Release(held, cmds);
        return new EngineResult(held.Suppressed, cmds);
    }

    private EngineResult TapUnlocked(InputId input)
    {
        var compiled = Resolve(input);
        if (compiled is null) return EngineResult.PassThrough;
        var cmds = new List<OutputCommand>();
        var held = new Held { Input = input, Mapping = compiled, Suppressed = compiled.Source.Block && input.CanSuppress };
        Press(held, compiled, cmds);
        Release(held, cmds);
        return new EngineResult(held.Suppressed, cmds);
    }

    private void Press(Held held, Compiled c, List<OutputCommand> cmds)
    {
        var a = c.Source.Action;
        switch (a.Type)
        {
            case ActionType.SendKeys:
                held.KeysDown = new List<int>(c.Keys.Count);
                foreach (var vk in c.Keys)
                {
                    if (Inc(_keyRefs, vk) == 1) cmds.Add(new KeyOutput(vk, true));
                    held.KeysDown.Add(vk);
                }
                break;
            case ActionType.TypeText:
                cmds.Add(new TypeTextOutput(a.Text!));
                break;
            case ActionType.Launch:
                cmds.Add(new LaunchOutput(a.Path!.Trim(), string.IsNullOrWhiteSpace(a.Arguments) ? null : a.Arguments,
                    string.IsNullOrWhiteSpace(a.WorkingDirectory) ? null : a.WorkingDirectory));
                break;
            case ActionType.MouseButton:
                var b = a.Button!.Value;
                if (IsWheel(b))
                {
                    cmds.Add(new MouseOutput(b, true));
                }
                else
                {
                    if (Inc(_mouseRefs, b) == 1) cmds.Add(new MouseOutput(b, true));
                    held.MouseDown = b;
                }
                break;
            case ActionType.ShiftHold:
            {
                int before = CurrentLayerUnlocked;
                _shiftHolds.Add((held.Input.LookupKey(), a.Layer!.Value));
                held.ShiftHeld = true;
                if (CurrentLayerUnlocked != before) cmds.Add(new LayerChangedOutput(CurrentLayerUnlocked));
                break;
            }
            case ActionType.ShiftToggle:
            {
                int before = CurrentLayerUnlocked;
                _toggledLayer = _toggledLayer == a.Layer!.Value ? 0 : a.Layer.Value;
                if (CurrentLayerUnlocked != before) cmds.Add(new LayerChangedOutput(CurrentLayerUnlocked));
                break;
            }
            case ActionType.SwitchProfile:
                if (SwitchProfileUnlocked(a.Profile!)) cmds.Add(new ProfileChangedOutput(_config.ActiveProfile));
                break;
            case ActionType.None:
                break;
        }
    }

    private void Release(Held held, List<OutputCommand> cmds)
    {
        if (held.KeysDown is { } keys)
        {
            for (int i = keys.Count - 1; i >= 0; i--)
                if (Dec(_keyRefs, keys[i]) == 0) cmds.Add(new KeyOutput(keys[i], false));
            held.KeysDown = null;
        }
        if (held.MouseDown is { } mb)
        {
            if (Dec(_mouseRefs, mb) == 0) cmds.Add(new MouseOutput(mb, false));
            held.MouseDown = null;
        }
        if (held.ShiftHeld)
        {
            int before = CurrentLayerUnlocked;
            var key = held.Input.LookupKey();
            int idx = _shiftHolds.FindLastIndex(s => s.Key == key);
            if (idx >= 0) _shiftHolds.RemoveAt(idx);
            held.ShiftHeld = false;
            if (CurrentLayerUnlocked != before) cmds.Add(new LayerChangedOutput(CurrentLayerUnlocked));
        }
    }

    private bool SwitchProfileUnlocked(string target)
    {
        var profiles = _config.Profiles;
        int cur = Math.Max(0, profiles.FindIndex(p => string.Equals(p.Name, _config.ActiveProfile, StringComparison.OrdinalIgnoreCase)));
        Profile? next = target switch
        {
            ActionSpec.NextProfile => profiles[(cur + 1) % profiles.Count],
            ActionSpec.PreviousProfile => profiles[(cur - 1 + profiles.Count) % profiles.Count],
            _ => profiles.FirstOrDefault(p => string.Equals(p.Name, target, StringComparison.OrdinalIgnoreCase)),
        };
        if (next is null || ReferenceEquals(next, profiles[cur])) return false;
        _config.ActiveProfile = next.Name;
        _toggledLayer = 0;
        RebuildUnlocked();
        return true;
    }

    /// <summary>Switches profile by name. Returns true if it changed.</summary>
    public bool SwitchProfile(string name)
    {
        lock (_gate) return SwitchProfileUnlocked(name);
    }

    /// <summary>Turns all mappings on/off. Turning off releases every key/button the engine is holding.</summary>
    public IReadOnlyList<OutputCommand> SetEnabled(bool enabled)
    {
        lock (_gate) return SetEnabledUnlocked(enabled);
    }

    private List<OutputCommand> SetEnabledUnlocked(bool enabled)
    {
        var cmds = new List<OutputCommand>();
        if (enabled == _enabled) return cmds;
        if (!enabled)
        {
            // Release outputs but remember suppression so the matching physical "up" events stay consistent.
            foreach (var h in _held.Values)
            {
                Release(h, cmds);
                h.Mapping = null;
            }
            _shiftHolds.Clear();
            _toggledLayer = 0;
        }
        _enabled = enabled;
        cmds.Add(new EnabledChangedOutput(enabled));
        return cmds;
    }

    /// <summary>Simulates release of held inputs that match (e.g. when a controller disconnects).</summary>
    public IReadOnlyList<OutputCommand> ReleaseWhere(Func<InputId, bool> predicate)
    {
        lock (_gate)
        {
            var cmds = new List<OutputCommand>();
            foreach (var key in _held.Where(kv => predicate(kv.Value.Input)).Select(kv => kv.Key).ToList())
            {
                var h = _held[key];
                _held.Remove(key);
                Release(h, cmds);
            }
            return cmds;
        }
    }

    public IReadOnlyList<OutputCommand> ReleaseAll() => ReleaseWhere(_ => true);

    private static bool IsWheel(MouseButton b) => b is MouseButton.WheelUp or MouseButton.WheelDown or MouseButton.WheelLeft or MouseButton.WheelRight;

    private static int Inc<T>(Dictionary<T, int> d, T k) where T : notnull
    {
        d.TryGetValue(k, out int n);
        d[k] = ++n;
        return n;
    }

    private static int Dec<T>(Dictionary<T, int> d, T k) where T : notnull
    {
        if (!d.TryGetValue(k, out int n)) return -1; // already released elsewhere; never emit a stray "up"
        n--;
        if (n <= 0) d.Remove(k);
        else d[k] = n;
        return n;
    }
}
