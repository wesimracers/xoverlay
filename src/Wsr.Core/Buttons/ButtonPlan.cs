using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

/// <summary>A mapping that works, taken apart for quick use.</summary>
/// <param name="everywhere">From the Always list: may press keys in any program, whatever the profile.</param>
internal sealed class Line(Mapping mapping, InputId input, bool everywhere)
{
    public readonly InputId Input = input;
    public readonly ButtonAction Action = mapping.Action;
    public readonly bool Blocks = mapping.Block;
    public readonly AppCommand Command = mapping.Action.Kind == ActionKind.App ? AppCommand.Parse(mapping.Action.Command) : default;

    /// <summary>The keys, or the mouse button by its key number. Null for everything else.</summary>
    public readonly Chord? Chord = mapping.Action switch
    {
        { Kind: ActionKind.SendKeys } keys => Chord.Parse(keys.Keys),
        { Kind: ActionKind.MouseButton, Button: < MouseButton.WheelUp } click => Chord.Of([click.Button switch { MouseButton.Left => 1, MouseButton.Right => 2, MouseButton.Middle => 4, MouseButton.X1 => 5, _ => 6 }]),
        _ => null,
    };

    /// <summary>It presses keys or mouse buttons.</summary>
    public bool Sends => Action.Kind is ActionKind.SendKeys or ActionKind.TypeText or ActionKind.MouseButton;

    /// <summary>What it sends goes to the program in front, whatever that is.</summary>
    public bool Types => Sends && Chord is not { IsForWindows: true };

    /// <summary>See <see cref="ButtonPlan"/> for "may type".</summary>
    public bool IsAllowed(bool mayType) => mayType || everywhere || !Types;
}

/// <summary>Everything one button does in one layer.</summary>
internal readonly record struct Lines(Line? Press, Line? Long, Line? Double, Line? Release)
{
    public bool IsEmpty => Press is null && Long is null && Double is null && Release is null;
    public bool Blocks => Press is { Blocks: true } || Long is { Blocks: true } || Double is { Blocks: true } || Release is { Blocks: true };
    /// <summary>What a press means shows only later.</summary>
    public bool Waits => Long is not null || Double is not null;

    /// <summary>Without the lines that have to rest now.</summary>
    public Lines Allowed(bool mayType)
    {
        return new Lines(Check(Press), Check(Long), Check(Double), Check(Release));

        Line? Check(Line? line) => line is not null && line.IsAllowed(mayType) ? line : null;
    }
}

/// <summary>
/// The button table of one profile, ready for quick questions. Never changes: other settings or another profile give a
/// new plan. "May type" is false while the wrong program is in front: this app itself, or for a profile that belongs to a
/// game any other than that game. Then its lines that press keys rest, so nothing is written into a chat or browser, and
/// keys it would block work as usual.
/// </summary>
public sealed class ButtonPlan
{
    /// <summary>What the hook does with a key: tell the engine, keep it from other programs.</summary>
    public const byte Tell = 1, Block = 2;

    public static readonly ButtonPlan Empty = new(new ButtonSettings { Always = [] }, null);
    private readonly Dictionary<InputId, Lines>[] _layers = [[], [], [], []];
    private readonly Dictionary<InputId, Lines> _always = [];
    private readonly HashSet<InputId> _hotKeys = [];
    private readonly byte[]?[] _keyAnswers = new byte[8][], _mouseAnswers = new byte[8][];

    /// <param name="profile">Null = mappings are off or no profile fits: only the Always list works.</param>
    public ButtonPlan(ButtonSettings settings, ButtonProfile? profile)
    {
        Profile = profile;
        HoldSeconds = Math.Clamp(settings.TapMilliseconds, 20, 500) / 1000.0;
        LongSeconds = Math.Clamp(settings.LongPressMilliseconds, 200, 2000) / 1000.0;
        foreach (var mapping in profile?.Mappings ?? []) Add(settings, mapping, always: false);
        foreach (var mapping in settings.Always) Add(settings, mapping, always: true);
        // A single key of the profile is the hook's work: reserving it would take it from other programs for good.
        foreach (var (input, lines) in _layers.SelectMany(layer => layer))
            if (input.Mods != KeyMods.None && CanBeReserved(input, lines)) _hotKeys.Add(input);
        foreach (var (input, lines) in _always)
            if (!IsMapped(input) && CanBeReserved(input, lines)) _hotKeys.Add(input);
    }

    private static bool CanBeReserved(InputId input, Lines lines) => input.Kind == InputKind.Key && lines.Blocks && Keys.ModOf(input.Plain.Code) == KeyMods.None;

    public ButtonProfile? Profile { get; }
    public double HoldSeconds { get; }
    /// <summary>A press is a long one after this time.</summary>
    public double LongSeconds { get; }

    /// <summary>The profile belongs to a game: it types only while that game is in front.</summary>
    public bool NeedsGame => Profile is not null && !ProfileChooser.IsManual(Profile);

    private void Add(ButtonSettings settings, Mapping mapping, bool always)
    {
        if (!mapping.On || ButtonCheck.Problem(mapping, settings, always) is not null || !InputId.TryParse(mapping.Input, out var input)) return;
        if (input.Kind == InputKind.Controller && settings.Devices.Find(device => device.Id.Equals(input.Device, StringComparison.OrdinalIgnoreCase)) is { } device) input = input with { Device = device.Id };
        var lines = always ? _always : _layers[mapping.Layer];
        // The keyboard only ever reports the left or the right one.
        foreach (var each in input.Code switch { 0x10 when input.Kind == InputKind.Key => (ReadOnlySpan<int>)[0xA0, 0xA1], 0x11 when input.Kind == InputKind.Key => [0xA2, 0xA3], 0x12 when input.Kind == InputKind.Key => [0xA4, 0xA5], _ => [input.Code] })
        {
            var key = input with { Code = each };
            var line = new Line(mapping, key, always);
            var before = lines.GetValueOrDefault(key);
            lines[key] = mapping.When switch
            {
                Trigger.LongPress => before with { Long = before.Long ?? line },
                Trigger.DoublePress => before with { Double = before.Double ?? line },
                Trigger.Release => before with { Release = before.Release ?? line },
                _ => before with { Press = before.Press ?? line },
            };
        }
    }

    private bool IsMapped(InputId input) => Array.Exists(_layers, layer => layer.ContainsKey(input));

    /// <summary>The layer first, then the normal one, then the Always list; a certain controller before "any"; a combination before its key alone.</summary>
    internal Lines Find(InputId input, int layer, bool mayType)
    {
        var exact = input.Mods == KeyMods.None ? default : Look(input, layer, mayType);
        return exact.IsEmpty ? Look(input.Plain, layer, mayType) : exact;
    }

    private Lines Look(InputId input, int layer, bool mayType)
    {
        var found = layer > 0 ? In(_layers[layer], input).Allowed(mayType) : default;
        if (found.IsEmpty) found = In(_layers[0], input).Allowed(mayType);
        return found.IsEmpty ? In(_always, input) : found;
    }

    private static Lines In(Dictionary<InputId, Lines> lines, InputId input)
    {
        var found = lines.GetValueOrDefault(input);
        return found.IsEmpty && input.Kind == InputKind.Controller ? lines.GetValueOrDefault(input with { Device = InputId.AnyDevice }) : found;
    }

    /// <summary>
    /// Combinations, and the keys of the Always list, are reserved at Windows itself. That works also with a program of
    /// higher rights in front, and Windows cannot take it away from us as it can a hook.
    /// </summary>
    public IEnumerable<InputId> HotKeys(bool mayType) => _hotKeys.Where(input => Enumerable.Range(0, _layers.Length).Any(layer => !Find(input, layer, mayType).IsEmpty));

    /// <summary>What a reserved key of the Always list asks of the app, None when it does something else. This needs no engine, so it works even when nothing else does.</summary>
    public AppCommand DirectCommand(InputId hotKey) =>
        _hotKeys.Contains(hotKey) && !IsMapped(hotKey) && _always[hotKey] is { Press: { Action.Kind: ActionKind.App } press, Waits: false, Release: null } ? press.Command : default;

    /// <summary>False when nothing but <see cref="DirectCommand"/>s is left: then no thread, no hook and no controller is needed.</summary>
    public static bool NeedsEngine(ButtonSettings settings)
    {
        if (settings.On && settings.Profiles.Exists(profile => profile.Mappings.Exists(mapping => mapping.On))) return true;
        var always = new ButtonPlan(settings, null);
        return always._always.Keys.Any(input => always.DirectCommand(input).Kind == CommandKind.None);
    }

    /// <summary>For every key times 16 plus the modifiers held with it: <see cref="Tell"/> and <see cref="Block"/>. Null = no single key does anything.</summary>
    public byte[]? KeyAnswers(int layer, bool mayType)
    {
        if (!Uses(InputKind.Key, mayType)) return null;
        ref var answers = ref _keyAnswers[(layer * 2) + (mayType ? 1 : 0)];
        if (answers is not null) return answers;
        answers = new byte[256 * 16];
        for (var key = Keys.First; key <= Keys.Last; key++)
            for (var mods = 0; mods < 16; mods++) answers[(key * 16) + mods] = Answer(InputId.Key(key, (KeyMods)mods), layer, mayType);
        return answers;
    }

    /// <summary>For every <see cref="MouseButton"/>. Null = no mouse button does anything.</summary>
    public byte[]? MouseAnswers(int layer, bool mayType)
    {
        if (!Uses(InputKind.Mouse, mayType)) return null;
        ref var answers = ref _mouseAnswers[(layer * 2) + (mayType ? 1 : 0)];
        return answers ??= [.. Enum.GetValues<MouseButton>().Select(button => Answer(InputId.Mouse(button), layer, mayType))];
    }

    private byte Answer(InputId input, int layer, bool mayType)
    {
        if (_hotKeys.Contains(input) || _hotKeys.Contains(input.Plain)) return 0;
        var lines = Find(input, layer, mayType);
        return lines.IsEmpty ? (byte)0 : lines.Blocks ? (byte)(Tell | Block) : Tell;
    }

    public bool Uses(InputKind kind, bool mayType) => Any(kind, mayType, _ => true);

    /// <summary>Blocking needs a hook, and a mouse hook costs something with every move of the mouse. Watching does not.</summary>
    public bool Blocks(InputKind kind, bool mayType) => Any(kind, mayType, lines => lines.Blocks);

    private bool Any(InputKind kind, bool mayType, Func<Lines, bool> condition) =>
        Everything.Any(entry => entry.Key.Kind == kind && !_hotKeys.Contains(entry.Key) && entry.Value.Allowed(mayType) is { IsEmpty: false } allowed && condition(allowed));

    /// <summary>At least one line presses keys, so it matters whether they arrive.</summary>
    public bool Sends => Everything.Any(entry => entry.Value is { Press.Sends: true } or { Long.Sends: true } or { Double.Sends: true } or { Release.Sends: true });

    /// <summary>Every key and mouse button that these lines press, by key number.</summary>
    public IEnumerable<int> SentKeys => Everything.SelectMany(entry => new[] { entry.Value.Press, entry.Value.Long, entry.Value.Double, entry.Value.Release }).SelectMany(line => line?.Chord?.Down ?? []).Select(key => (int)key).Distinct();

    /// <summary>The controllers these lines need, "*" = all.</summary>
    public IEnumerable<string> Devices => Everything.Select(entry => entry.Key).Where(input => input.Kind == InputKind.Controller).Select(input => input.Device).Distinct();

    private IEnumerable<KeyValuePair<InputId, Lines>> Everything => _layers.SelectMany(layer => layer).Concat(_always);
}
