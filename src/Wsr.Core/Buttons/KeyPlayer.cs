namespace Wsr.Core.Buttons;

/// <summary>
/// Turns presses into key movements that games notice. A game looks at the keyboard once per picture: a key that is down
/// for a shorter time was never there, and a modifier that comes together with its key may come too late. So every key
/// stays down for a minimum time, rests before it goes down again, and modifiers go first. Strokes with different
/// modifiers wait for each other: Ctrl+1 and Alt+2 at the same moment would arrive as Ctrl+Alt+1 and Ctrl+Alt+2.
/// </summary>
internal sealed class KeyPlayer(Queue<Output> outputs)
{
    private const double LeadSeconds = 0.02, TextSeconds = 0.05, RestShare = 0.6;
    /// <summary>A knob that is turned faster than the game can follow must not go on for seconds after the hand has stopped.</summary>
    private const int MostWaiting = 5;
    /// <summary>Seconds. A knob gives pulses shorter than any finger can press; whoever is down for longer than a finger needs is no knob.</summary>
    private const double Pulse = 0.04, Finger = 0.1;
    private static readonly Chord Enter = Chord.Parse("Enter")!, Nothing = Chord.Of([]);
    private readonly List<Stroke> _strokes = [];
    /// <summary>Buttons that are directions of a knob, as far as their pulses tell.</summary>
    private readonly HashSet<InputId> _knobs = [];
    private readonly int[] _holders = new int[256];
    private readonly double[] _restsUntil = new double[256];
    private double _now;
    private Line? _last;

    internal enum Stage : byte { Waiting, Leading, Down, Over }

    /// <summary>One press on its way through the keyboard.</summary>
    internal sealed class Stroke(Line line, Chord chord, bool isText, bool letGo)
    {
        public readonly Line Line = line;
        public readonly Chord Chord = chord;
        public readonly bool IsText = isText;
        /// <summary>The driver no longer holds the button, or it is only a tap.</summary>
        public bool LetGo = letGo;
        /// <summary>It came while another press of the same line was on its way. No finger is so fast: this is a step of a knob.</summary>
        public bool IsStep;
        public Stage Stage;
        /// <summary>When the next step may happen: main key down, or up again at the earliest.</summary>
        public double Due;
    }

    public double HoldSeconds { get; set; } = 0.06;

    /// <summary>When <see cref="Tick"/> wants to be called, infinity = nothing to do.</summary>
    public double NextDue
    {
        get
        {
            var next = double.PositiveInfinity;
            var somebodyWaits = _strokes.Exists(stroke => stroke.Stage == Stage.Waiting);
            foreach (var stroke in _strokes)
                if (stroke.Stage == Stage.Leading || (stroke.Stage == Stage.Down && (stroke.LetGo || (somebodyWaits && stroke.Due > _now)))) next = Math.Min(next, stroke.Due);
            return next;
        }
    }

    /// <summary>Null when it is done already: too many presses of this line are waiting, or it has taken one back.</summary>
    public Stroke? Press(Line line, Chord chord, bool tap, double now) => TakesBack(line, now) ? null : Add(new Stroke(line, chord, isText: false, tap), now);

    /// <summary>A button was down for so many seconds.</summary>
    public void Saw(Line line, double seconds)
    {
        if (seconds is > 0 and < Pulse) _knobs.Add(line.Input);
        else if (seconds > Finger) _knobs.Remove(line.Input);
    }

    /// <summary>A knob is turned back while its last step still waits: up, up, down is one step up. Not for a button beside the knob: its press must never get lost.</summary>
    private bool TakesBack(Line line, double now)
    {
        if (!line.Input.IsNotch && !_knobs.Contains(line.Input)) return false;
        if (_strokes.FindLast(stroke => stroke.Line.Input.TurnsBack(line.Input)) is not { IsStep: true, Stage: Stage.Waiting or Stage.Leading } step) return false;
        Drop(stroke => stroke == step, now);
        Tick(now);
        return true;
    }

    public void Type(Line line, double now)
    {
        if (Add(new Stroke(line, Nothing, isText: true, letGo: true), now) is not null && line.Action.Enter) Add(new Stroke(line, Enter, isText: false, letGo: true), now);
    }

    public void Release(Stroke stroke, double now)
    {
        stroke.LetGo = true;
        Tick(now);
    }

    /// <summary>The keyboard repeats a held key, so the key it stands for repeats too.</summary>
    public void Repeat(Stroke stroke)
    {
        if (stroke.Stage != Stage.Down || stroke.LetGo) return;
        foreach (var key in stroke.Chord.Down.AsSpan(stroke.Chord.Lead)) outputs.Enqueue(Output.Key(key, true));
    }

    /// <summary>Up at once, without the minimum time.</summary>
    public void Drop(Predicate<Stroke> which, double now)
    {
        _now = now;
        foreach (var stroke in _strokes)
            if (which(stroke)) End(stroke);
        _strokes.RemoveAll(stroke => stroke.Stage == Stage.Over);
    }

    public void Tick(double now)
    {
        _now = now;
        for (var i = 0; i < _strokes.Count; i++)
        {
            var stroke = _strokes[i];
            if (stroke.Stage == Stage.Leading && now >= stroke.Due) PressMain(stroke);
            if (stroke.Stage != Stage.Down || !stroke.LetGo || now < stroke.Due) continue;
            End(stroke);
            _strokes.RemoveAt(i--);
        }
        // Another button goes before the next step of a knob.
        foreach (var sameAsLast in (ReadOnlySpan<bool>)[false, true])
            for (var i = 0; i < _strokes.Count; i++)
                if (_strokes[i].Stage == Stage.Waiting && _strokes[i].Line == _last == sameAsLast && MayStart(i)) Start(_strokes[i]);
    }

    private Stroke? Add(Stroke stroke, double now)
    {
        if (_strokes.Count(other => other.Stage == Stage.Waiting && other.Line == stroke.Line) >= MostWaiting) return null;
        stroke.IsStep = stroke.Line.Chord is not null && _strokes.Exists(other => other.Line == stroke.Line);
        _strokes.Add(stroke);
        Tick(now);
        return stroke;
    }

    private bool MayStart(int index)
    {
        var stroke = _strokes[index];
        for (var i = 0; i < _strokes.Count; i++)
        {
            var other = _strokes[i];
            if (i == index) continue;
            if (other.Stage == Stage.Waiting)
            {
                if (i < index && other.Line == stroke.Line) return false;
                continue;
            }
            if ((other.Stage == Stage.Leading || _now < other.Due) && Clash(stroke, other)) return false;
            // The same key must be seen going up first, otherwise two turns of a knob look like one.
            if (other.LetGo && Shares(stroke.Chord, other.Chord)) return false;
        }
        return true;
    }

    private static bool Clash(Stroke a, Stroke b) => a.IsText || b.IsText || (!a.Chord.IsModifier && !b.Chord.IsModifier && a.Chord.Mods != b.Chord.Mods);

    private static bool Shares(Chord a, Chord b) => a.Down.AsSpan(a.Lead).IndexOfAny(b.Down.AsSpan(b.Lead)) >= 0;

    private void Start(Stroke stroke)
    {
        _last = stroke.Line;
        // The modifiers of the pressed combination are still under the driver's fingers and would change our keys.
        if ((stroke.Line.Input.Mods & ~stroke.Chord.Mods) is var foreign and not KeyMods.None) outputs.Enqueue(Output.Lift(foreign));
        if (stroke.IsText)
        {
            outputs.Enqueue(new Output(OutputKind.Text, Action: stroke.Line.Action));
            (stroke.Stage, stroke.Due) = (Stage.Down, _now + TextSeconds);
            return;
        }
        var start = _now;
        foreach (var key in stroke.Chord.Down.AsSpan(0, stroke.Chord.Lead))
            if (Hold(key)) start = _now + LeadSeconds;
        foreach (var key in stroke.Chord.Down.AsSpan(stroke.Chord.Lead)) start = Math.Max(start, _restsUntil[key]);
        (stroke.Stage, stroke.Due) = (Stage.Leading, start);
        if (_now >= start) PressMain(stroke);
    }

    private void PressMain(Stroke stroke)
    {
        foreach (var key in stroke.Chord.Down.AsSpan(stroke.Chord.Lead)) Hold(key);
        (stroke.Stage, stroke.Due) = (Stage.Down, _now + HoldSeconds);
    }

    private void End(Stroke stroke)
    {
        var keys = stroke.Chord.Down;
        if (stroke.Stage == Stage.Down)
            for (var i = keys.Length - 1; i >= stroke.Chord.Lead; i--) LetGo(keys[i]);
        if (stroke.Stage != Stage.Waiting)
            for (var i = stroke.Chord.Lead - 1; i >= 0; i--) LetGo(keys[i]);
        stroke.Stage = Stage.Over;
    }

    /// <summary>True when the key was up. Several strokes may hold the same key; it stays down until the last one lets go.</summary>
    private bool Hold(byte key)
    {
        if (_holders[key]++ > 0) return false;
        outputs.Enqueue(Output.Key(key, true));
        return true;
    }

    private void LetGo(byte key)
    {
        if (--_holders[key] > 0) return;
        _restsUntil[key] = _now + (HoldSeconds * RestShare);
        outputs.Enqueue(Output.Key(key, false));
    }
}
