using System.Globalization;
using System.Text;
using Wsr.Core.Race;

namespace Wsr.Engineer.Facts;

/// <summary>What kind of number it is. The sentence check compares only numbers of the same kind.</summary>
public enum FactKind : byte
{
    Seconds, SecondsPerLap, LapTime, Laps, LapNumber, Position, Places, Litres, LitresPerLap, Percent, Degrees, Celsius, KilometresPerHour, Metres,
    Points, Count, CarNumber, ClockTime, Beats,
}

/// <param name="Subject">Who or what it is about: "me", "car 12", "rear left tyre", "turn 5". Two facts of the same kind stay apart by it.</param>
public readonly record struct Fact(string Name, float Value, FactKind Kind, string Subject, Trust Trust);

/// <summary>
/// The only way numbers reach an AI. It writes a compact text and remembers every number in it, so that a sentence can
/// be checked against exactly what the model was told. Unknown values are left out, estimates and old values are marked.
/// Text that came from other people is quoted and cleaned.
/// </summary>
public sealed class FactSheet
{
    private readonly StringBuilder _text = new(2048);
    private readonly List<Fact> _facts = [];
    private string _subject = "me";

    public IReadOnlyList<Fact> Facts => _facts;

    public override string ToString() => _text.ToString();

    /// <summary>Starts a new line about something. Everything after it belongs to this subject.</summary>
    public FactSheet About(string subject, string label = "")
    {
        if (_text.Length > 0) _text.Append('\n');
        _text.Append(label.Length > 0 ? label : subject).Append(':');
        _subject = subject;
        return this;
    }

    public FactSheet Add(string name, float value, FactKind kind, int decimals = 0, Trust trust = Trust.Measured)
    {
        if (float.IsNaN(value) || trust == Trust.Unknown) return this;
        Separate(name);
        if (trust == Trust.Estimated) _text.Append('~');
        _text.Append(kind == FactKind.LapTime ? LapTime(value) : value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)).Append(Unit(kind));
        if (trust == Trust.Old) _text.Append(" (old)");
        _facts.Add(new Fact(name, value, kind, _subject, trust));
        return this;
    }

    public FactSheet Add(string name, Reading reading, FactKind kind, int decimals = 0) => Add(name, reading.Value, kind, decimals, reading.Trust);

    /// <summary>A word of our own, for example "wet" or "in the pits".</summary>
    public FactSheet Word(string name, string word)
    {
        if (word.Length == 0) return this;
        Separate(name);
        _text.Append(word);
        return this;
    }

    /// <summary>Text from outside (names, chat). Quoted, shortened and without anything that could look like markup.</summary>
    public FactSheet Quote(string name, string text)
    {
        if (text.Length == 0) return this;
        Separate(name);
        _text.Append('"');
        foreach (var letter in text.AsSpan(0, Math.Min(text.Length, 48)))
            if (!char.IsControl(letter) && letter is not ('"' or '<' or '>' or '{' or '}' or '[' or ']' or '`' or '\\')) _text.Append(letter);
        _text.Append('"');
        return this;
    }

    private void Separate(string name)
    {
        if (_text.Length > 0 && _text[^1] is not ('\n' or ':')) _text.Append(',');
        if (_text.Length > 0 && _text[^1] != '\n') _text.Append(' ');
        if (name.Length > 0) _text.Append(name).Append(' ');
    }

    private static string LapTime(float seconds) => $"{(int)seconds / 60}:{(seconds % 60).ToString("00.000", CultureInfo.InvariantCulture)}";

    private static string Unit(FactKind kind) => kind switch
    {
        FactKind.Seconds => " s",
        FactKind.SecondsPerLap => " s/lap",
        FactKind.Laps => " laps",
        FactKind.Litres => " L",
        FactKind.LitresPerLap => " L/lap",
        FactKind.Percent => "%",
        FactKind.Degrees => " deg",
        FactKind.Celsius => " C",
        FactKind.KilometresPerHour => " km/h",
        FactKind.Metres => " m",
        FactKind.Points => " points",
        FactKind.Beats => " bpm",
        _ => "",
    };
}
