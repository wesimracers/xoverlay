namespace Wsr.Core.Buttons;

/// <summary>
/// The contact of a worn button opens for a moment while the finger is still on it, and one press looks like two. This one
/// makes a single press of it again. A press is never late: only the release waits until it is certain.
/// A knob closes its contact again just as quickly. But its pulses are shorter than any press of a finger, or one is as long
/// as the other, so all of them count, and once a knob is known nothing waits any more.
/// </summary>
/// <param name="moved">Gets what the finger really did: true = pressed, false = let go.</param>
public sealed class ContactFilter(Action<InputId, bool> moved)
{
    /// <summary>Seconds. No finger presses for a shorter time, and none is back on its button so soon.</summary>
    private const double Finger = 0.03;
    /// <summary>No knob gives such a short pulse: the contact has only just begun to close.</summary>
    private const double Touch = 0.006;
    /// <summary>A worn contact that opens and closes does it quicker.</summary>
    private const double Chatter = 0.015;
    /// <summary>The pulses of a knob differ by less, as far as we can see: a wheel that talks all the time is looked at every few milliseconds.</summary>
    private const double Same = 0.006;
    private readonly Dictionary<InputId, Contact> _contacts = [];

    private sealed class Contact
    {
        public bool IsDown;
        /// <summary>When the finger came, and when the contact closed for the last time.</summary>
        public double Since, Closed;
        /// <summary>The contact is open. If it stays open until then, the finger has gone.</summary>
        public double GoneAt = double.PositiveInfinity;
        /// <summary>For how long it was closed the time before, while the same finger was on it.</summary>
        public double Before;
        /// <summary>For how long this knob closes it with every step. 0 = it belongs to no knob, as far as we know.</summary>
        public double Pulse;
    }

    /// <summary>When <see cref="Tick"/> wants to be called. Infinity = never.</summary>
    public double NextDue
    {
        get
        {
            var next = double.PositiveInfinity;
            foreach (var contact in _contacts.Values) next = Math.Min(next, contact.GoneAt);
            return next;
        }
    }

    /// <summary>The last thing it did was a step of a knob.</summary>
    public bool IsKnob(InputId input) => input.IsNotch || _contacts.GetValueOrDefault(input.Plain) is { Pulse: > 0 };

    /// <summary>It was on already when we began to look.</summary>
    /// <param name="since">Minus infinity = nobody knows.</param>
    public void WasDown(InputId input, double since) => _contacts[input.Plain] = new Contact { IsDown = true, Since = since, Closed = since };

    public void Press(InputId input, double now)
    {
        Tick(now);
        if (!_contacts.TryGetValue(input.Plain, out var contact)) _contacts[input.Plain] = contact = new Contact();
        if (!double.IsInfinity(contact.GoneAt))
        {
            (contact.Closed, contact.GoneAt) = (now, double.PositiveInfinity);
            return;
        }
        // A keyboard repeats a key that is held.
        if (!contact.IsDown) (contact.IsDown, contact.Since, contact.Closed) = (true, now, now);
        moved(input, true);
    }

    public void Release(InputId input, double now)
    {
        if (!_contacts.TryGetValue(input.Plain, out var contact) || !contact.IsDown)
        {
            moved(input, false);
            return;
        }
        if (!double.IsInfinity(contact.GoneAt)) return;
        var (closed, isFirst) = (now - contact.Closed, contact.Closed == contact.Since);
        var isStep = closed >= Touch && (Fits(contact.Pulse) || (isFirst ? closed < Finger : closed >= Chatter && Fits(contact.Before)));
        contact.Before = closed;
        if (!isStep)
        {
            contact.GoneAt = now + (now - contact.Since < Finger ? Touch : Finger);
            return;
        }
        if (!isFirst)
        {
            // It was taken for the same press until now.
            moved(input, false);
            moved(input, true);
        }
        contact.Pulse = closed;
        LetGo(input, contact);

        bool Fits(double other) => Math.Abs(closed - other) < Same;
    }

    /// <summary>Lets go what has stayed open for long enough.</summary>
    public void Tick(double now)
    {
        foreach (var (input, contact) in _contacts)
        {
            if (now < contact.GoneAt) continue;
            contact.Pulse = 0;
            LetGo(input, contact);
        }
    }

    private void LetGo(InputId input, Contact contact)
    {
        (contact.IsDown, contact.GoneAt) = (false, double.PositiveInfinity);
        moved(input, false);
    }
}
