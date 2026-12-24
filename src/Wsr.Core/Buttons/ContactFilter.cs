namespace Wsr.Core.Buttons;

/// <summary>
/// The contact of a worn button opens for a moment while the finger is still on it, and one press looks like two. This one
/// makes a single press of it again. A press is never late: only the release waits a few milliseconds until it is certain.
/// The pulses of a knob are quick too, but regular and longer, so they go through untouched.
/// </summary>
/// <param name="moved">Gets what the finger really did: true = pressed, false = let go.</param>
public sealed class ContactFilter(Action<InputId, bool> moved)
{
    /// <summary>Seconds. No knob holds its button for so long, and no finger that did is back on it so soon.</summary>
    private const double Finger = 0.07, Back = 0.03;
    /// <summary>A contact that opens again so soon has not closed properly yet: the shortest pulse of a knob is longer.</summary>
    private const double Touch = 0.006;
    private readonly Dictionary<InputId, Contact> _down = [];

    /// <param name="since">When the finger came.</param>
    private sealed class Contact(double since)
    {
        public readonly double Since = since;
        /// <summary>When the contact closed for the last time.</summary>
        public double Closed = since;
        /// <summary>The contact is open. If it stays open until then, the finger has gone.</summary>
        public double GoneAt = double.PositiveInfinity;
    }

    /// <summary>When <see cref="Tick"/> wants to be called. Infinity = never.</summary>
    public double NextDue
    {
        get
        {
            var next = double.PositiveInfinity;
            foreach (var contact in _down.Values) next = Math.Min(next, contact.GoneAt);
            return next;
        }
    }

    /// <summary>It was on already when we began to look: a switch, or a finger that was faster.</summary>
    public void WasDown(InputId input) => _down[input.Plain] = new Contact(double.NegativeInfinity);

    public void Press(InputId input, double now)
    {
        Tick(now);
        if (!_down.TryGetValue(input.Plain, out var contact)) _down[input.Plain] = new Contact(now);
        else if (!double.IsInfinity(contact.GoneAt))
        {
            (contact.Closed, contact.GoneAt) = (now, double.PositiveInfinity);
            return;
        }
        moved(input, true);
    }

    public void Release(InputId input, double now)
    {
        if (_down.TryGetValue(input.Plain, out var contact))
        {
            if (!double.IsInfinity(contact.GoneAt)) return;
            // When the PC was busy, several changes arrive at the same moment. Nobody knows how long each took, so all of them count.
            var patience = now - contact.Since >= Finger ? Back : now - contact.Closed is > 0 and < Touch ? Touch : 0;
            if (patience > 0)
            {
                contact.GoneAt = now + patience;
                return;
            }
            _down.Remove(input.Plain);
        }
        moved(input, false);
    }

    /// <summary>Lets go what has stayed open for long enough.</summary>
    public void Tick(double now)
    {
        if (now < NextDue) return;
        foreach (var (input, contact) in _down)
        {
            if (now < contact.GoneAt) continue;
            _down.Remove(input);
            moved(input, false);
        }
    }
}
