using Wsr.Core.Util;

namespace Wsr.Core.Buttons;

public enum OutputKind : byte
{
    /// <summary>A key or mouse button goes down or up. <see cref="Output.Code"/> is its key number.</summary>
    Key,
    /// <summary>Let these <see cref="KeyMods"/> of the real keyboard go up first: they belong to the combination that was pressed.</summary>
    Lift,
    /// <summary>One notch in the direction of <see cref="Output.Code"/>, a <see cref="MouseButton"/>.</summary>
    Wheel,
    Text,
    Launch,
    Command,
    /// <summary>The driver chose another profile: <see cref="ButtonAction.Profile"/>.</summary>
    Profile,
}

/// <summary>One thing to do now.</summary>
public readonly record struct Output(OutputKind Kind, int Code = 0, bool Down = false, ButtonAction? Action = null, AppCommand Command = default)
{
    public static Output Key(int key, bool down) => new(OutputKind.Key, key, down);
    public static Output Lift(KeyMods mods) => new(OutputKind.Lift, (int)mods);
}

/// <summary>
/// Decides what a button does. Buttons go in, things to do come out, the time comes from outside: no Windows, no threads,
/// no waiting. What a press does is fixed when the button goes down, so letting go undoes exactly that, whatever has
/// changed in between. Belongs to one thread.
/// </summary>
public sealed class ButtonEngine
{
    /// <summary>The second press of two comes so soon after the first one was let go.</summary>
    private const double DoublePressSeconds = 0.25;
    /// <summary>The slowest keyboard repeats a held key after one second, then twice a second. Silence for longer means that its release got lost.</summary>
    private const double KeyStillHeldSeconds = 1.5;
    private readonly Dictionary<InputId, Held> _held = [];
    private readonly List<Held> _shifts = [];
    private readonly KeyPlayer _player;
    /// <summary>A short press of a button that does something else when it is pressed twice. It waits for the second press or for any other button.</summary>
    private (InputId Key, Lines Lines, double Until) _once = NoPress;
    private int _switched;

    private static (InputId, Lines, double) NoPress => (default, default, double.PositiveInfinity);

    /// <param name="isKnob">See <see cref="ContactFilter.IsKnob"/>.</param>
    public ButtonEngine(Func<InputId, bool> isKnob) => _player = new KeyPlayer(Outputs, isKnob);

    /// <summary>Take everything out after every call.</summary>
    public Queue<Output> Outputs { get; } = new();
    public ButtonPlan Plan { get; private set; } = ButtonPlan.Empty;
    /// <summary>See <see cref="ButtonPlan"/>.</summary>
    public bool MayType { get; private set; } = true;
    /// <summary>The button held last wins; without one the layer that was switched on.</summary>
    public int Layer => _shifts.Count > 0 ? _shifts[^1].Layer : _switched;

    /// <summary>When <see cref="Tick"/> wants to be called. Infinity = never.</summary>
    public double NextDue
    {
        get
        {
            var next = Math.Min(_player.NextDue, _once.Until);
            foreach (var held in _held.Values) next = Math.Min(next, held.LongAt);
            return next;
        }
    }

    private sealed class Held(Lines lines, double now)
    {
        public readonly Lines Lines = lines;
        public readonly double At = now;
        public double Seen = now, LongAt = double.PositiveInfinity;
        /// <summary>What it does right now and what must be undone.</summary>
        public Line? Line;
        public KeyPlayer.Stroke? Stroke;
        /// <summary>For a shift button: the layer it brings, and whether another button was pressed meanwhile.</summary>
        public int Layer;
        public bool Used;
        /// <summary>Let go by force. The finger may still be on it, so it must come up before it counts again.</summary>
        public bool Dead;
        /// <summary>See <see cref="InputChange.Unclear"/>.</summary>
        public bool Unclear;
    }

    /// <summary>Other settings or another profile. Everything is let go first.</summary>
    public void Use(ButtonPlan plan, double now)
    {
        KeysUp(now);
        LetGo(_ => true, now);
        (_switched, Plan, _player.HoldSeconds) = (0, plan, plan.HoldSeconds);
        // A toggle switch stays on for hours: when it goes off, that belongs to the new plan.
        foreach (var input in _held.Keys.Where(input => input.Kind == InputKind.Controller).ToArray()) WasDown(input, now);
    }

    /// <summary>Another program has come to the front, see <see cref="ButtonPlan"/>.</summary>
    public void AllowTyping(bool allowed, double now)
    {
        if (MayType == allowed) return;
        MayType = allowed;
        if (allowed) return;
        _player.Drop(stroke => !stroke.Line.IsAllowed(mayType: false), now);
        _player.Tick(now);
    }

    public void Press(InputId input, double now)
    {
        var key = input.Plain;
        if (_held.TryGetValue(key, out var held))
        {
            var repeated = key.Kind == InputKind.Key && now - held.Seen < KeyStillHeldSeconds;
            held.Seen = now;
            if (repeated)
            {
                if (held.Stroke is { } stroke) _player.Repeat(stroke);
                return;
            }
            Release(input, now);
        }
        foreach (var shift in _shifts) (shift.Used, shift.LongAt) = (true, double.PositiveInfinity);
        var twice = _once.Key == key && now < _once.Until ? _once.Lines.Double : null;
        if (twice is not null) _once = NoPress;
        EndWaiting(now);
        held = _held[key] = new Held((twice is not null ? new Lines(twice, null, null, null) : Plan.Find(input, Layer, MayType)) with { Release = ReleaseOf(input) }, now);
        // Whoever holds a button for longer than a quick press does not press it twice.
        if (held.Lines.Waits) held.LongAt = now + (held.Lines.Long is null ? DoublePressSeconds : Plan.LongSeconds);
        if (held.Lines.Press is { } press && (!held.Lines.Waits || press.Action.Kind == ActionKind.ShiftHold)) Start(held, press, now, tap: false);
    }

    /// <summary>No second press will come: the first one counts for itself.</summary>
    private void EndWaiting(double now)
    {
        var press = _once.Lines.Press;
        _once = NoPress;
        if (press is not null) Tap(press, now);
    }

    public void Release(InputId input, double now)
    {
        if (!_held.Remove(input.Plain, out var held) || held.Dead) return;
        var wasShift = held.Layer > 0;
        var wasShort = now - held.At < Plan.LongSeconds;
        if (held.Unclear)
        {
            // Nobody flips a switch on and off that quickly: it was a press after all.
            if ((wasShort ? held.Lines.Press : held.Lines.Release) is { } job) Tap(job, now);
            return;
        }
        Stop(held, now, force: false);
        if (!double.IsInfinity(held.LongAt))
        {
            EndWaiting(now);
            if (held.Lines.Double is not null) _once = (input.Plain, held.Lines, now + DoublePressSeconds);
            else if (held.Lines.Press is { } press) Tap(press, now);
        }
        // A shift button with a job of its own does it only when it was not used as one.
        if (held.Lines.Release is { } release && (!wasShift || (wasShort && !held.Used))) Tap(release, now);
    }

    /// <summary>A switch that was already on when its controller was found. It does nothing now, but its release counts.</summary>
    public void WasDown(InputId input, double now) => _held[input] = new Held(new Lines(null, null, null, ReleaseOf(input)), now);

    /// <summary>For <see cref="InputChange.Unclear"/>: let go soon, it counts as pressed.</summary>
    public void MayBeDown(InputId input, double now) => _held[input] = new Held(Plan.Find(input, Layer, MayType) with { Release = ReleaseOf(input) }, now) { Unclear = true };

    /// <summary>A switch may be set on the desktop and go off in the game, so whether its line may press keys is asked only then.</summary>
    private Line? ReleaseOf(InputId input) => Plan.Find(input, Layer, mayType: true).Release;

    /// <summary>This press was meant for somebody else, for example for the question "press a key now". It does nothing until it has come up.</summary>
    public void Ignore(InputId input, double now) => _held[input.Plain] = new Held(default, now) { Dead = true };

    /// <summary>
    /// Undoes what these buttons do without starting anything new: their release may never arrive (Ctrl+Alt+Del, lock
    /// screen, a program with higher rights in front, a pulled plug).
    /// </summary>
    public void LetGo(Func<InputId, bool> which, double now)
    {
        foreach (var (input, held) in _held)
        {
            if (held.Dead || !which(input)) continue;
            Stop(held, now, force: true);
            (held.Dead, held.Seen, held.LongAt) = (true, now, double.PositiveInfinity);
        }
        if (which(_once.Key)) _once = NoPress;
        // Another button may have waited for these.
        _player.Tick(now);
    }

    /// <summary>The controller is gone: its buttons are up, and when it comes back it tells which ones are on.</summary>
    public void Lost(string device, double now)
    {
        LetGo(input => input.Device == device, now);
        foreach (var input in _held.Keys.Where(input => input.Device == device).ToArray()) _held.Remove(input);
    }

    /// <summary>Every key we hold goes up, and presses that wait are forgotten.</summary>
    public void KeysUp(double now)
    {
        _once = NoPress;
        _player.Drop(_ => true, now);
    }

    public void Tick(double now)
    {
        foreach (var held in _held.Values)
        {
            if (now < held.LongAt) continue;
            held.LongAt = double.PositiveInfinity;
            if ((held.Lines.Long ?? (held.Line is null ? held.Lines.Press : null)) is { } job) Start(held, job, now, tap: false);
        }
        if (now >= _once.Until) EndWaiting(now);
        _player.Tick(now);
    }

    private void Tap(Line line, double now)
    {
        var moment = new Held(default, now);
        Start(moment, line, now, tap: true);
        Stop(moment, now, force: false);
    }

    private void Start(Held held, Line line, double now, bool tap)
    {
        if (!line.IsAllowed(MayType)) return;
        held.Line = line;
        var action = line.Action;
        switch (action.Kind)
        {
            case ActionKind.SendKeys or ActionKind.MouseButton when line.Chord is { } chord: held.Stroke = _player.Press(line, chord, tap || action.Tap, now); break;
            case ActionKind.MouseButton: Outputs.Enqueue(new Output(OutputKind.Wheel, (int)action.Button)); break;
            case ActionKind.TypeText: _player.Type(line, now); break;
            case ActionKind.Launch: Outputs.Enqueue(new Output(OutputKind.Launch, Action: action)); break;
            case ActionKind.ShiftHold: held.Layer = action.Layer; _shifts.Add(held); break;
            case ActionKind.ShiftToggle: _switched = _switched == action.Layer ? 0 : action.Layer; break;
            case ActionKind.SwitchProfile: Outputs.Enqueue(new Output(OutputKind.Profile, Action: action)); break;
            case ActionKind.App: Outputs.Enqueue(new Output(OutputKind.Command, Command: line.Command)); break;
        }
    }

    private void Stop(Held held, double now, bool force)
    {
        if (held.Stroke is { } stroke)
        {
            if (force) _player.Drop(each => each == stroke, now);
            else _player.Release(stroke, now);
        }
        if (held.Line is { Command: { Holds: true } command }) Outputs.Enqueue(new Output(OutputKind.Command, Command: command with { Released = true }));
        _shifts.RemoveAll(shift => shift == held);
        (held.Line, held.Stroke) = (null, null);
    }
}
