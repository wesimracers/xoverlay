using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Facts;

/// <summary>What a value is. The kind also says in which unit of the race model it comes in; only the sheet converts.</summary>
public enum FactKind : byte
{
    Seconds, SecondsPerLap, LapTime, Laps, LapNumber, Place, Places, Litres, LitresPerLap, Celsius, Metres, Millimetres, Points, Count, Corner, Sector, Gear, Percent,
    /// <summary>In: 0..1. Out: percent.</summary>
    Share,
    /// <summary>In: m/s. Out: km/h or mph.</summary>
    Speed,
    /// <summary>In: radians. Out: degrees.</summary>
    Angle,
    /// <summary>In: seconds. Out: minutes.</summary>
    Minutes,
    /// <summary>Text only: a word of ours, a name from outside, a value from the garage screen, something the game does not tell.</summary>
    Word, Name, Setting, NotReported,
    /// <summary>A place on the lap, see <see cref="Fact.Where"/>.</summary>
    Where,
    /// <summary>A setting of the garage by its id, "front-bar", or what to do with it, "front-bar: soften". The driver hears it in his language.</summary>
    Change,
}

/// <param name="Path">Its name in the JSON with the unit, "fuel.left_l". The AI writes {fuel.left_l}, we speak the value in the driver's language.</param>
/// <param name="Value">Exactly as told: converted and rounded. NaN for text.</param>
/// <param name="AgeSeconds">How old an <see cref="Trust.Old"/> value is, 0 when nobody knows.</param>
public readonly record struct Fact(string Path, FactKind Kind, float Value, string Text, Trust Trust, float AgeSeconds = 0, Place Where = default);

/// <summary>
/// The numbers the AI gets, and at the same time the list against which every spoken number is checked. Values come in as
/// the race model has them; the sheet converts, rounds and puts the unit into the name, so nobody can mix them up.
/// </summary>
public sealed class FactSheet(Units units, bool sendNames)
{
    private readonly List<Fact> _facts = [];
    private string _block = "";

    public IReadOnlyList<Fact> Facts => _facts;

    /// <summary>Names and numbers of everybody in this session, for the check alone: a car that is not among them does not exist.</summary>
    public IReadOnlyCollection<string> Field { get; private set; } = [];

    /// <summary>What the corners of this track are called, with their numbers. For the check alone: he shall hear the number.</summary>
    public IReadOnlyList<(string Name, int Turn)> Corners { get; private set; } = [];

    public FactSheet Among(IReadOnlyCollection<string> field, IReadOnlyList<(string Name, int Turn)> corners)
    {
        (Field, Corners) = (field, corners);
        return this;
    }

    /// <summary>Something in it may not leave this PC. Only our own sentences are made from it, only Windows reads them out, and no brain gets to know them.</summary>
    public bool StaysHere { get; private set; }

    public FactSheet KeepHere()
    {
        StaysHere = true;
        return this;
    }

    /// <summary>Everything after it is about this: "ahead", "fuel".</summary>
    public FactSheet Block(string name)
    {
        _block = name + ".";
        return this;
    }

    /// <summary>Never a negative number: say the direction as a word beside it ("closing", "slower").</summary>
    public FactSheet Add(string key, float value, FactKind kind, int decimals = 0, Trust trust = Trust.Measured, float ageSeconds = 0)
    {
        if (!float.IsFinite(value) || trust == Trust.Unknown) return Keep(key, FactKind.NotReported, float.NaN, "");
        value = kind switch
        {
            FactKind.Share => value * 100,
            FactKind.Speed => units.Speed(value),
            // What he fills in is the same number for the ear as on the overlays.
            FactKind.Litres when key is "add" or "fill_to" => units.Refill(value),
            FactKind.Litres or FactKind.LitresPerLap => units.Volume(value),
            FactKind.Celsius => units.Temperature(value),
            FactKind.Angle => value * (180 / MathF.PI),
            FactKind.Minutes => value / 60,
            _ => value,
        };
        // "Fill in 18 gallons" instead of 18.5 would be half a lap too little.
        if (kind == FactKind.LapTime || (kind == FactKind.Litres && !units.Metric)) decimals = Math.Max(decimals, 1);
        return Keep(key + UnitOf(kind), kind, MathF.Round(value, decimals, MidpointRounding.AwayFromZero), "", trust, ageSeconds);
    }

    /// <summary>A place on the lap. The AI reads "turn 5", or the driver's own name for it; the driver hears it in his language.</summary>
    public FactSheet Where(string key, Place place)
    {
        var own = Clean(place.Name ?? "", 24);
        var name = place.Kind switch { PlaceKind.FirstCorner => "first corner", PlaceKind.LastCorner => "last corner", _ => own.Length > 0 ? own : place.Turn > 0 ? $"turn {place.Turn}" : "" };
        var text = (place.Kind, name.Length) switch
        {
            (PlaceKind.Unknown, _) => "",
            (PlaceKind.Share, _) or (_, 0) => $"{place.Fraction * 100:F0}% of the lap",
            (PlaceKind.StraightAfterTurn, _) => "straight after " + name,
            _ => name,
        };
        // A name in letters that our voices do not know is for the eye. He hears the number then, or the place.
        var isSpoken = own.Any(letter => char.IsAsciiLetterOrDigit(letter) || letter is >= '\u00C0' and <= '\u024F');
        return Keep(key, text.Length > 0 ? FactKind.Where : FactKind.NotReported, float.NaN, text, where: place with { Name = isSpoken ? own : "" });
    }

    /// <summary>Remembered too, so that a wrong direction or a wrong call is caught.</summary>
    public FactSheet Word(string key, string word) => Keep(key, FactKind.Word, float.NaN, word);

    public FactSheet Setting(string key, string value) => Keep(key, FactKind.Setting, float.NaN, value);

    /// <param name="setting">See <see cref="Core.Setup.SettingFacts.Id"/>.</param>
    /// <param name="way">One of the list "way" in Words/Data: "soften". Empty = only its name.</param>
    public FactSheet Change(string key, string setting, string way) => Keep(key, FactKind.Change, float.NaN, way.Length > 0 ? $"{setting}: {way}" : setting);

    /// <summary>A name from outside. Left out when the driver sends car numbers only.</summary>
    public FactSheet Name(string key, string text) => sendNames ? Outside(key, WithoutNumber(text), 24) : this;

    /// <summary>iRacing puts a number behind a name that somebody else has, too, as in "Ann Smith2". Read aloud it would be the number of the car.</summary>
    private static string WithoutNumber(string name) => name.AsSpan().TrimEnd("0123456789") is [.., var last] plain && char.IsLetter(last) ? plain.ToString() : name;

    /// <summary>Any other text from outside, for example a chat message.</summary>
    public FactSheet Outside(string key, string text, int most) => Keep(key, FactKind.Name, float.NaN, Clean(text, most));

    /// <summary>A longer text from outside that a brain shall understand and put into words of its own. It is never spoken as it is.</summary>
    public FactSheet Read(string key, string text, int most) => Keep(key, FactKind.Word, float.NaN, Clean(text, most));

    /// <summary>Something nobody can know from this game: the AI is told so, and to a sentence it is the same as missing.</summary>
    public FactSheet Unknown(string key) => Keep(key, FactKind.NotReported, float.NaN, "");

    /// <summary>A fact of another sheet, as it is.</summary>
    public FactSheet Take(in Fact fact)
    {
        _facts.Add(fact);
        return this;
    }

    /// <summary>Takes a fact out again, for a call that knows it better.</summary>
    public FactSheet Drop(string path)
    {
        _facts.RemoveAll(fact => fact.Path == path);
        return this;
    }

    /// <summary>
    /// Adds what a look-up has found: everything the AI has seen for one answer, in one sheet. The newer value of a path that is there
    /// twice comes first. When a block is about another car now, the older one goes: his gap must not stand beside another name.
    /// </summary>
    public FactSheet Join(FactSheet newer)
    {
        foreach (var fact in newer._facts)
        {
            if (!fact.Path.EndsWith(".car", StringComparison.Ordinal) || !_facts.Exists(old => old.Path == fact.Path && old.Text != fact.Text)) continue;
            var block = fact.Path[..^"car".Length];
            _facts.RemoveAll(old => old.Path.StartsWith(block, StringComparison.Ordinal));
        }
        _facts.InsertRange(0, newer._facts);
        if (Field.Count == 0) (Field, Corners) = (newer.Field, newer.Corners);
        StaysHere |= newer.StaysHere;
        return this;
    }

    /// <summary>For a brain that names the values in its answer. Not on the race thread.</summary>
    public string ToJson() => Write(isShort: false);

    /// <summary>For a brain that talks: lists as tables, where every name stands only once, and corners by their number, never by a name.</summary>
    public string ForTalk() => Write(isShort: true);

    private string Write(bool isShort)
    {
        // Nobody should ask for it then. Whoever does learns nothing.
        if (StaysHere) return "{}";
        var bytes = new ArrayBufferWriter<byte>(4096);
        using var json = new Utf8JsonWriter(bytes, AiJson.Plain);
        json.WriteStartObject();
        var tables = isShort ? Tables() : [];
        var open = "";
        foreach (var fact in _facts)
        {
            if (fact.Kind == FactKind.NotReported) continue;
            var dot = fact.Path.IndexOf('.', StringComparison.Ordinal);
            var block = dot < 0 ? "" : fact.Path[..dot];
            if (block != open)
            {
                if (open.Length > 0 && !tables.ContainsKey(open)) json.WriteEndObject();
                if (tables.TryGetValue(block, out var table)) WriteTable(json, NameOf(block).List, table);
                else if (block.Length > 0) json.WriteStartObject(block);
                open = block;
            }
            if (tables.ContainsKey(block)) continue;
            var key = fact.Path.AsSpan(dot + 1);
            json.WritePropertyName(key);
            WriteValue(json, fact, isShort);
        }
        if (open.Length > 0 && !tables.ContainsKey(open)) json.WriteEndObject();
        List(json, "estimated", Trust.Estimated, tables);
        List(json, "old", Trust.Old, tables);
        json.WriteStartArray("not_reported");
        foreach (var fact in _facts) if (fact.Kind == FactKind.NotReported) json.WriteStringValue(fact.Path);
        json.WriteEndArray();
        json.WriteEndObject();
        json.Flush();
        return Encoding.UTF8.GetString(bytes.WrittenSpan);
    }

    private static void WriteValue(Utf8JsonWriter json, in Fact fact, bool isShort)
    {
        if (fact.Kind == FactKind.LapTime) json.WriteStringValue(LapTime(fact.Value));
        else if (isShort && fact is { Kind: FactKind.Where, Where: { Turn: > 0, Kind: PlaceKind.Turn or PlaceKind.StraightAfterTurn } }) json.WriteStringValue($"{(fact.Where.Kind == PlaceKind.Turn ? "" : "after ")}T{fact.Where.Turn}");
        else if (float.IsNaN(fact.Value)) json.WriteStringValue(fact.Text);
        else json.WriteNumberValue(fact.Value);
    }

    /// <summary>"field_1", "field_2" and "field_3" become one table "field".</summary>
    /// <returns>By its first block the whole table, and nothing by the others.</returns>
    private Dictionary<string, List<IGrouping<string, Fact>>> Tables()
    {
        const int least = 3;
        var tables = new Dictionary<string, List<IGrouping<string, Fact>>>();
        var blocks = _facts.Where(fact => fact.Kind != FactKind.NotReported).GroupBy(fact => fact.Path[..Math.Max(0, fact.Path.IndexOf('.', StringComparison.Ordinal))]);
        foreach (var rows in blocks.Where(block => NameOf(block.Key).Number > 0).GroupBy(block => NameOf(block.Key).List).Select(rows => rows.ToList()).Where(rows => rows.Count >= least))
            foreach (var (number, row) in rows.Index()) tables[row.Key] = number == 0 ? rows : [];
        return tables;
    }

    private static void WriteTable(Utf8JsonWriter json, string name, List<IGrouping<string, Fact>> rows)
    {
        if (rows.Count == 0) return;
        var columns = rows.SelectMany(row => row.Select(fact => fact.Path[(row.Key.Length + 1)..])).Distinct().ToList();
        json.WriteStartObject(name);
        json.WriteStartArray("columns");
        json.WriteStringValue("n");
        foreach (var column in columns) json.WriteStringValue(column);
        json.WriteEndArray();
        json.WriteStartArray("rows");
        foreach (var row in rows)
        {
            json.WriteStartArray();
            json.WriteNumberValue(NameOf(row.Key).Number);
            foreach (var column in columns)
                if (row.FirstOrDefault(fact => fact.Path.AsSpan(row.Key.Length + 1).SequenceEqual(column)) is { Path: not null } fact) WriteValue(json, fact, isShort: true);
                else json.WriteNullValue();
            json.WriteEndArray();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    /// <summary>"field" and 3 of "field_3", and 0 when it is none of a list.</summary>
    private static (string List, int Number) NameOf(string block) =>
        block.LastIndexOf('_') is > 0 and var cut && int.TryParse(block.AsSpan(cut + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? (block[..cut], number) : (block, 0);

    private string UnitOf(FactKind kind) => kind switch
    {
        FactKind.Seconds => "_s",
        FactKind.SecondsPerLap => "_s_per_lap",
        FactKind.Minutes => "_min",
        FactKind.Litres => units.Metric ? "_l" : "_gal",
        FactKind.LitresPerLap => units.Metric ? "_l_per_lap" : "_gal_per_lap",
        FactKind.Celsius => units.Celsius ? "_c" : "_f",
        FactKind.Metres => "_m",
        FactKind.Millimetres => "_mm",
        FactKind.Percent or FactKind.Share => "_pct",
        FactKind.Speed => units.Metric ? "_kmh" : "_mph",
        FactKind.Angle => "_deg",
        FactKind.Laps => "_laps",
        _ => "",
    };

    /// <summary>Nothing that could look like markup, start a new line or turn the writing direction; never half a letter.</summary>
    private static string Clean(string text, int most)
    {
        var clean = new StringBuilder(Math.Min(text.Length, most));
        foreach (var letter in text.EnumerateRunes())
        {
            if (clean.Length + letter.Utf16SequenceLength > most) break;
            if (Rune.GetUnicodeCategory(letter) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                || (letter.IsBmp && (char)letter.Value is '"' or '<' or '>' or '{' or '}' or '[' or ']' or '`' or '\\')) continue;
            clean.Append(letter.ToString());
        }
        return clean.ToString();
    }

    /// <summary>The numbers that are not measured now, "stop.*" when it is all of a block.</summary>
    /// <param name="tables">Of these it says it once for the whole column.</param>
    private void List(Utf8JsonWriter json, string name, Trust trust, Dictionary<string, List<IGrouping<string, Fact>>> tables)
    {
        json.WriteStartArray(name);
        foreach (var column in _facts.Where(fact => fact.Trust == trust && !float.IsNaN(fact.Value)).Select(fact => (Cut: fact.Path.IndexOf('.', StringComparison.Ordinal), fact.Path)).Where(fact => fact.Cut > 0 && tables.ContainsKey(fact.Path[..fact.Cut]))
            .Select(fact => NameOf(fact.Path[..fact.Cut]).List + fact.Path[fact.Cut..]).Distinct()) json.WriteStringValue(column);
        foreach (var block in _facts.Where(fact => !float.IsNaN(fact.Value)).GroupBy(fact => fact.Path[..(fact.Path.IndexOf('.', StringComparison.Ordinal) + 1)]))
        {
            if (tables.ContainsKey(block.Key.TrimEnd('.'))) continue;
            var such = block.Where(fact => fact.Trust == trust).ToList();
            if (such.Count > 1 && such.Count == block.Count()) json.WriteStringValue(block.Key + "*");
            else foreach (var fact in such) json.WriteStringValue(fact.Path);
        }
        json.WriteEndArray();
    }

    private FactSheet Keep(string key, FactKind kind, float value, string text, Trust trust = Trust.Measured, float ageSeconds = 0, Place where = default)
    {
        _facts.Add(new Fact(_block + key, kind, value, text, trust, ageSeconds, where));
        return this;
    }

    /// <summary>Rounds first and splits then, or 59.96 becomes "0:60.0".</summary>
    internal static string LapTime(float seconds)
    {
        var tenths = (int)MathF.Round(seconds * 10);
        return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
    }
}
