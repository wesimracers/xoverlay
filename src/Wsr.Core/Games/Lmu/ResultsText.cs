using System.Buffers.Text;
using Wsr.Core.Games.RFactor2;
using Wsr.Core.Model;

namespace Wsr.Core.Games.Lmu;

/// <summary>
/// LMU tells what happens in lines of text: contacts, cut corners, penalties, damage, for every car. Each line stands in the
/// memory for a fifth of a second only. Names in them are text from strangers and are used for nothing but finding the car;
/// chat lines are not even looked at.
/// </summary>
internal sealed class ResultsText
{
    /// <summary>Both cars report the same contact, and scraping along gives many: within this time they count as one.</summary>
    private const double OneContact = 1;
    private readonly byte[] _before = new byte[65_536];
    private readonly (GameReportKind Kind, int Car, int Other, double At)[] _said = new (GameReportKind, int, int, double)[32];
    private readonly Grid _grid;
    private readonly Action<GameReport> _report;
    private int _length, _next;

    public ResultsText(Grid grid, Action<GameReport> report)
    {
        (_grid, _report) = (grid, report);
        Forget();
    }

    public void Forget()
    {
        _length = 0;
        Array.Fill(_said, (default, -1, -1, double.NaN));
    }

    /// <summary>The text of one update. When it still is the one of the last update, or has only become longer, the old part is not said again.</summary>
    public void Read(ReadOnlySpan<byte> text)
    {
        var known = text.StartsWith(_before.AsSpan(0, _length)) ? _length : 0;
        foreach (var range in text[known..].Split((byte)'\n')) ReadLine(text[known..][range].Trim("\r \0"u8));
        // A line without its end is read again when the rest of it is there.
        var last = text.LastIndexOf((byte)'\n') + 1;
        _length = text[last..].IndexOf("</"u8) >= 0 ? text.Length : last;
        text[.._length].CopyTo(_before);
    }

    private void ReadLine(ReadOnlySpan<byte> line)
    {
        var body = Body(line);
        if (line.StartsWith("<Incident"u8)) ReadContact(line, body);
        else if (line.StartsWith("<TrackLimits"u8)) ReadLimits(line, body);
        else if (line.StartsWith("<Penalty"u8)) ReadPenalty(line, body);
        else if (line.StartsWith("<Sector"u8)) ReadDamage(line, body);
    }

    /// <summary>"Name(4) reported contact (115.48) with another vehicle Name(17)" or "... with Immovable".</summary>
    private void ReadContact(ReadOnlySpan<byte> line, ReadOnlySpan<byte> body)
    {
        var told = body.IndexOf(" reported contact ("u8);
        if (told < 0 || CarAtEnd(body[..told]) is not (>= 0 and var car)) return;
        var rest = body[(told + 19)..];
        var strength = Utf8Parser.TryParse(rest, out float value, out var used) ? value : float.NaN;
        var other = rest[used..].IndexOf("with another vehicle"u8) >= 0 ? CarAtEnd(rest) : -1;
        // Whoever cannot be named any more has left: better no report than "he hit the wall".
        if (other < 0 && rest[used..].IndexOf("with another vehicle"u8) >= 0) return;
        Say(new GameReport(GameReportKind.Contact, car, other, strength), line, OneContact);
    }

    /// <summary>Every line comes twice. Nearly nine of ten end in "No Further Action".</summary>
    private void ReadLimits(ReadOnlySpan<byte> line, ReadOnlySpan<byte> body)
    {
        if (Raw.Says(body, "No Further Action"u8) || CarById(line) is not (>= 0 and var car)) return;
        Say(new GameReport(GameReportKind.TrackLimits, car, Value: Number(Attribute(line, " WarningPoints="u8)), Cause: IncidentCause.OffTrack), line, 0);
    }

    private void ReadPenalty(ReadOnlySpan<byte> line, ReadOnlySpan<byte> body)
    {
        if (body.IndexOf(" served "u8) is >= 0 and var served)
        {
            Say(new GameReport(GameReportKind.PenaltyServed, CarByName(body[..served]), Penalty: KindOf(body[served..])), line, 0);
            return;
        }
        // "Name finished before serving penalty, added 30 seconds"
        if (body.IndexOf(" finished before serving"u8) is >= 0 and var finished)
        {
            var added = body.IndexOf(", added "u8) is >= 0 and var at ? Number(body[(at + 8)..]) : float.NaN;
            Say(new GameReport(GameReportKind.PenaltyGiven, CarByName(body[..finished]), Value: added, Penalty: PenaltyKind.TimeAdded), line, 0);
            return;
        }
        // Newer versions put everything into attributes, older ones only into the sentence:
        // "Name received Stop/Go penalty, 10s, 0laps for Speeding In Pitlane. Result: ..."
        var kind = Attribute(line, " Penalty="u8);
        var seconds = Attribute(line, " Time="u8);
        var reason = Attribute(line, " Reason="u8);
        var car = CarById(line);
        var received = body.IndexOf(" received "u8);
        if (car < 0 && received >= 0) car = CarByName(body[..received]);
        if (kind.IsEmpty && received >= 0 && body.IndexOf(" penalty, "u8) is var end && end > received)
        {
            kind = body[(received + 10)..end];
            seconds = body[(end + 10)..];
        }
        if (reason.IsEmpty && body.IndexOf(" for "u8) is >= 0 and var why) reason = body[(why + 5)..];
        if (!kind.IsEmpty) Say(new GameReport(GameReportKind.PenaltyGiven, car, Value: Number(seconds), Penalty: KindOf(kind), Reason: ReasonOf(reason)), line, 0);
    }

    /// <summary>"Name(0) reports new front wing damage". Other lines of this kind are sector records.</summary>
    private void ReadDamage(ReadOnlySpan<byte> line, ReadOnlySpan<byte> body)
    {
        if (body.IndexOf(" reports new "u8) is >= 0 and var told && body[told..].IndexOf("damage"u8) >= 0) Say(new GameReport(GameReportKind.Damage, CarAtEnd(body[..told])), line, 0);
    }

    private void Say(in GameReport said, ReadOnlySpan<byte> line, double sameWithin)
    {
        if (said.Car < 0) return;
        var at = Number(Attribute(line, " et="u8));
        // A contact is the same one whoever tells it.
        var (one, two) = (Math.Max(said.Car, said.Other), Math.Min(said.Car, said.Other));
        foreach (var (kind, first, second, when) in _said)
            if (kind == said.Kind && first == one && second == two && Math.Abs(when - at) <= sameWithin + 0.001) return;
        _said[_next++ % _said.Length] = (said.Kind, one, two, at);
        _report(said);
    }

    private static PenaltyKind KindOf(ReadOnlySpan<byte> text)
    {
        if (Raw.Says(text, "Drive"u8)) return PenaltyKind.DriveThrough;
        if (Raw.Says(text, "Stop"u8)) return PenaltyKind.StopAndGo;
        return Raw.Says(text, "Disq"u8) ? PenaltyKind.Disqualified : Raw.Says(text, "Time"u8) ? PenaltyKind.TimeAdded : PenaltyKind.Unknown;
    }

    /// <summary>Some reasons come in the language of the server: those are "other".</summary>
    private static PenaltyReason ReasonOf(ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty) return PenaltyReason.Unknown;
        if (Raw.Says(text, "Speeding"u8)) return PenaltyReason.PitSpeeding;
        if (Raw.Says(text, "Track Limit"u8) || Raw.Says(text, "Cut"u8)) return PenaltyReason.TrackLimits;
        if (Raw.Says(text, "Energy"u8)) return PenaltyReason.Energy;
        if (Raw.Says(text, "False Start"u8) || Raw.Says(text, "Jump"u8)) return PenaltyReason.JumpStart;
        return Raw.Says(text, "Contact"u8) || Raw.Says(text, "Collision"u8) ? PenaltyReason.Contact : PenaltyReason.Other;
    }

    private static ReadOnlySpan<byte> Body(ReadOnlySpan<byte> line)
    {
        var start = line.IndexOf((byte)'>') + 1;
        var end = line.LastIndexOf("</"u8);
        return start > 0 && end >= start ? line[start..end].Trim((byte)' ') : default;
    }

    /// <summary>The value between the quotation marks behind a name like " ID=".</summary>
    private static ReadOnlySpan<byte> Attribute(ReadOnlySpan<byte> line, ReadOnlySpan<byte> name)
    {
        var head = line[..Math.Max(0, line.IndexOf((byte)'>'))];
        var at = head.IndexOf(name);
        if (at < 0 || at + name.Length >= head.Length) return default;
        var value = head[(at + name.Length + 1)..];
        return value.IndexOf((byte)'"') is >= 0 and var end ? value[..end] : default;
    }

    private static float Number(ReadOnlySpan<byte> text) => Utf8Parser.TryParse(text, out float value, out _) ? value : float.NaN;

    /// <summary>The slot in the last pair of brackets: a name can have brackets of its own.</summary>
    private int CarAtEnd(ReadOnlySpan<byte> text)
    {
        var (open, close) = (text.LastIndexOf((byte)'('), text.LastIndexOf((byte)')'));
        return open >= 0 && close > open && Utf8Parser.TryParse(text[(open + 1)..close], out int slot, out var used) && used == close - open - 1 ? _grid.InSlot(slot) : -1;
    }

    private int CarById(ReadOnlySpan<byte> line) => Utf8Parser.TryParse(Attribute(line, " ID="u8), out int slot, out _) ? _grid.InSlot(slot) : -1;

    /// <summary>Some lines only have the name. With two of the same name nobody knows who is meant.</summary>
    private int CarByName(ReadOnlySpan<byte> name)
    {
        if (name.Length > 200) return -1;
        Span<byte> plain = stackalloc byte[name.Length];
        plain = plain[..Unescape(name, plain)];
        var found = -1;
        for (var car = 0; car < _grid.Count; car++)
        {
            if (!_grid.IsHere(car) || !_grid[car].Driver.Is(plain)) continue;
            if (found >= 0) return -1;
            found = car;
        }
        return found;
    }

    /// <summary>In these lines an apostrophe can be written "&amp;apos;". Returns the length of the plain text.</summary>
    private static int Unescape(ReadOnlySpan<byte> text, Span<byte> plain)
    {
        var length = 0;
        while (!text.IsEmpty)
        {
            var (letter, used) = text.StartsWith("&apos;"u8) ? ('\'', 6) : text.StartsWith("&quot;"u8) ? ('"', 6) : text.StartsWith("&amp;"u8) ? ('&', 5)
                : text.StartsWith("&lt;"u8) ? ('<', 4) : text.StartsWith("&gt;"u8) ? ('>', 4) : ((char)text[0], 1);
            plain[length++] = (byte)letter;
            text = text[used..];
        }
        return length;
    }
}
