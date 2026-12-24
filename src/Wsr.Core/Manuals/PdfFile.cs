using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Wsr.Core.Manuals;

internal readonly record struct PdfName(string Text);

internal readonly record struct PdfReference(int Number);

/// <param name="At">Where its bytes begin in the file.</param>
internal sealed record PdfStream(Dictionary<string, object?> Facts, int At, int Length);

/// <summary>More than a manual ever needs. Files that want more are broken or meant to do harm.</summary>
internal sealed class PdfTooHeavy : Exception;

/// <summary>What reading one file may cost. A tiny file can unpack to gigabytes or draw itself a million times.</summary>
/// <remarks>The largest manual needs a fortieth of these limits.</remarks>
internal sealed class PdfLimits(int mostWork = 400_000_000, int mostValues = 3_000_000)
{
    public const int LargestFile = 200 << 20, LargestStream = 64 << 20;
    private readonly long _end = Environment.TickCount64 + 60_000;
    private long _work;
    private int _values;

    /// <summary>Everything that takes time comes by here, counted in bytes or steps of a loop.</summary>
    public void Spend(long work)
    {
        var before = _work;
        _work += work;
        if (_work > mostWork || (_work >> 20 != before >> 20 && Environment.TickCount64 > _end)) throw new PdfTooHeavy();
    }

    /// <summary>One more thing that stays in memory.</summary>
    public void Keep()
    {
        if (++_values > mostValues) throw new PdfTooHeavy();
    }
}

/// <summary>
/// The objects of a PDF. They are found by walking through the whole file, not through its table of contents: so a damaged
/// table does not matter, and of several versions of an object the last one counts.
/// </summary>
internal sealed class PdfFile
{
    private const int DeepestNesting = 60, MostPages = 5000, HighestNumber = 10_000_000, CostOfUnpacking = 20_000;
    private readonly byte[] _file;
    private readonly PdfLimits _limits;
    private readonly Dictionary<int, (int Place, object? Value)> _objects = [];
    private readonly PdfBytes _text = new();

    public PdfFile(byte[] file, PdfLimits limits)
    {
        (_file, _limits) = (file, limits);
        var packed = Walk();
        foreach (var (place, stream) in packed) Unpack(place, stream);
    }

    /// <summary>Only the password, or the program that made the file, can open what is inside.</summary>
    public bool IsLocked { get; private set; }

    /// <param name="Rotation">0, 90, 180 or 270 degrees clockwise.</param>
    public sealed record Page(Dictionary<string, object?> Facts, Dictionary<string, object?>? Resources, int Rotation);

    /// <summary>Follows an address to what lies there.</summary>
    public object? Get(object? value)
    {
        for (var steps = 0; value is PdfReference reference; steps++) value = steps < 20 && _objects.TryGetValue(reference.Number, out var found) ? found.Value : null;
        return value;
    }

    public Dictionary<string, object?>? Facts(object? value) => Get(value) switch { Dictionary<string, object?> facts => facts, PdfStream stream => stream.Facts, _ => null };

    public List<object?>? List(object? value) => Get(value) as List<object?>;

    public double Number(object? value, double none = 0) => Get(value) is double number ? number : none;

    public string Name(object? value) => Get(value) is PdfName name ? name.Text : "";

    public List<Page> Pages()
    {
        var pages = new List<Page>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (OfType("Catalog").LastOrDefault() is { } newest) Visit(newest.GetValueOrDefault("Pages"), null, 0, 0);
        // The tree is lost: the pages in the order of the file.
        if (pages.Count == 0)
            foreach (var page in OfType("Page")) Visit(page, null, 0, 0);
        return pages;

        IEnumerable<Dictionary<string, object?>> OfType(string type) =>
            _objects.Values.OrderBy(entry => entry.Place).Select(entry => entry.Value).OfType<Dictionary<string, object?>>().Where(facts => Name(facts.GetValueOrDefault("Type")) == type);

        void Visit(object? node, Dictionary<string, object?>? resources, int rotation, int depth)
        {
            if (depth > DeepestNesting || pages.Count >= MostPages || Facts(node) is not { } facts || !seen.Add(facts)) return;
            resources = Facts(facts.GetValueOrDefault("Resources")) ?? resources;
            rotation = (int)Math.Clamp(Number(facts.GetValueOrDefault("Rotate"), rotation), -360000, 360000);
            if (List(facts.GetValueOrDefault("Kids")) is { } kids)
                foreach (var kid in kids) Visit(kid, resources, rotation, depth + 1);
            else pages.Add(new Page(facts, resources, ((rotation % 360) + 360) % 360));
        }
    }

    /// <summary>The content of a stream. Empty when it is packed in a way that manuals do not use, for example pictures.</summary>
    public ArraySegment<byte> Unpacked(PdfStream stream)
    {
        _limits.Spend(stream.Length + CostOfUnpacking);
        var content = new ArraySegment<byte>(_file, stream.At, stream.Length);
        var filter = Get(stream.Facts.GetValueOrDefault("Filter"));
        foreach (var next in filter as List<object?> ?? (filter is null ? [] : [filter]))
        {
            _limits.Spend(content.Count + CostOfUnpacking);
            switch (Name(next))
            {
                case "FlateDecode" or "Fl": content = Inflate(content); break;
                case "ASCII85Decode" or "A85": content = FromLetters(content); break;
                default: return ArraySegment<byte>.Empty;
            }
        }
        return content;
    }

    private byte[] Inflate(ArraySegment<byte> packed)
    {
        using var source = new ZLibStream(new MemoryStream(packed.Array!, packed.Offset, packed.Count), CompressionMode.Decompress);
        using var plain = new MemoryStream();
        var buffer = new byte[32768];
        try
        {
            while (source.Read(buffer) is > 0 and var read)
            {
                _limits.Spend(read);
                Add(plain, buffer.AsSpan(0, read));
            }
        }
        catch (InvalidDataException)
        {
            // The end is damaged. What came before it is good.
        }
        return plain.ToArray();
    }

    /// <summary>Some programs write everything in plain letters: five for four bytes, "z" for four times nothing, "~" at the end.</summary>
    private static byte[] FromLetters(ReadOnlySpan<byte> letters)
    {
        using var plain = new MemoryStream();
        Span<byte> four = stackalloc byte[4];
        var (value, count) = (0u, 0);
        foreach (var letter in letters)
        {
            if (letter == '~') break;
            if (letter == 'z' && count == 0) count = 5;
            else if (letter is >= (byte)'!' and <= (byte)'u') (value, count) = (unchecked((value * 85) + letter - '!'), count + 1);
            if (count < 5) continue;
            BinaryPrimitives.WriteUInt32BigEndian(four, value);
            Add(plain, four);
            (value, count) = (0, 0);
        }
        if (count < 2) return plain.ToArray();
        // The last letters stand for one byte less than they are.
        for (var missing = count; missing < 5; missing++) value = unchecked((value * 85) + 84);
        BinaryPrimitives.WriteUInt32BigEndian(four, value);
        Add(plain, four[..(count - 1)]);
        return plain.ToArray();
    }

    private static void Add(MemoryStream plain, ReadOnlySpan<byte> bytes)
    {
        if (plain.Length + bytes.Length > PdfLimits.LargestStream) throw new PdfTooHeavy();
        plain.Write(bytes);
    }

    /// <summary>Finds "12 0 obj" and reads what follows, from the beginning to the end of the file. Returns the streams in which more objects are packed.</summary>
    private List<(int Place, PdfStream Stream)> Walk()
    {
        var packed = new List<(int, PdfStream)>();
        for (var at = 0; Find("obj"u8, at) is >= 0 and var place;)
        {
            at = place + 3;
            if (NumberBefore(place) is not (>= 0 and var number)) continue;
            var value = Value(_file, ref at);
            if (value is Dictionary<string, object?> facts)
            {
                if (Stream(facts, ref at) is { } stream)
                {
                    value = stream;
                    if (Name(facts.GetValueOrDefault("Type")) == "ObjStm") packed.Add((place, stream));
                }
                if (facts.ContainsKey("Encrypt")) IsLocked = true;
            }
            Keep(number, place, value);
        }
        // Without a packed table of contents the note about a password stands in the trailer.
        for (var at = 0; !IsLocked && Find("trailer"u8, at) is >= 0 and var place;)
        {
            at = place + 7;
            if (Value(_file, ref at) is Dictionary<string, object?> trailer && trailer.ContainsKey("Encrypt")) IsLocked = true;
        }
        return packed;
    }

    private void Keep(int number, int place, object? value)
    {
        _limits.Keep();
        if (!_objects.TryGetValue(number, out var known) || known.Place <= place) _objects[number] = (place, value);
    }

    private int Find(ReadOnlySpan<byte> word, int from) => _file.AsSpan(from).IndexOf(word) is >= 0 and var at ? from + at : -1;

    /// <summary>The object number in "12 0 obj", -1 when the letters stand somewhere else, for example in "endobj".</summary>
    private int NumberBefore(int place)
    {
        var at = place - 1;
        if (!Skip(PdfTokens.IsSpace) || !Skip(IsDigit) || !Skip(PdfTokens.IsSpace)) return -1;
        var end = at + 1;
        if (!Skip(IsDigit) || end - at - 1 > 8) return -1;
        var number = 0;
        for (var i = at + 1; i < end; i++) number = (number * 10) + _file[i] - '0';
        return number <= HighestNumber ? number : -1;

        bool Skip(Func<byte, bool> kind)
        {
            var before = at;
            while (at >= 0 && before - at < 20 && kind(_file[at])) at--;
            return at < before;
        }
    }

    private static bool IsDigit(byte value) => value is >= (byte)'0' and <= (byte)'9';

    private PdfStream? Stream(Dictionary<string, object?> facts, ref int at)
    {
        var tokens = new PdfTokens(_file, at);
        if (!tokens.Take("stream"u8)) return null;
        var start = tokens.At;
        if (start < _file.Length && _file[start] == 13) start++;
        if (start < _file.Length && _file[start] == 10) start++;
        // The length may stand in an object further back. Then the end is looked for.
        var length = facts.GetValueOrDefault("Length") is double said and >= 0 && said <= _file.Length - start ? (int)said : -1;
        var isRight = length >= 0 && _file.AsSpan(start + length, Math.Min(20, _file.Length - start - length)).IndexOf("endstream"u8) >= 0;
        if (!isRight) length = Find("endstream"u8, start) is >= 0 and var end ? end - start : _file.Length - start;
        at = start + length;
        return new PdfStream(facts, start, length);
    }

    /// <summary>First come pairs of object number and place, then the objects.</summary>
    private void Unpack(int place, PdfStream stream)
    {
        var content = Unpacked(stream);
        var (count, first) = (Number(stream.Facts.GetValueOrDefault("N")), Number(stream.Facts.GetValueOrDefault("First")));
        var tokens = new PdfTokens(content);
        for (var i = 0; i < count && tokens.Next(_text) == PdfToken.Number; i++)
        {
            var number = tokens.Number;
            if (tokens.Next(_text) != PdfToken.Number || first + tokens.Number is not (>= 0 and var start) || start >= content.Count || number is < 0 or > HighestNumber) return;
            var at = (int)start;
            Keep((int)number, place, Value(content, ref at));
        }
    }

    /// <summary>Reads one object: a double, a name, a reference, a list or a dictionary. Texts are null, nothing here needs them.</summary>
    private object? Value(ReadOnlySpan<byte> bytes, ref int at)
    {
        var tokens = new PdfTokens(bytes, at);
        var value = Value(ref tokens, Next(ref tokens), 0);
        at = tokens.At;
        return value;
    }

    private PdfToken Next(ref PdfTokens tokens)
    {
        var before = tokens.At;
        _text.Clear();
        var token = tokens.Next(_text);
        _limits.Spend(tokens.At - before);
        return token;
    }

    private object? Value(ref PdfTokens tokens, PdfToken token, int depth)
    {
        _limits.Keep();
        switch (token)
        {
            case PdfToken.Number:
                var number = tokens.Number;
                return number is >= 0 and <= HighestNumber && number == (int)number && tokens.TakeReference() ? new PdfReference((int)number) : number;
            case PdfToken.Name: return new PdfName(Decode(tokens.Word));
            case PdfToken.ArrayOpen:
                var list = new List<object?>();
                while (Next(ref tokens) is var item && item != PdfToken.ArrayClose && !IsOver(item, tokens) && depth < DeepestNesting) list.Add(Value(ref tokens, item, depth + 1));
                return list;
            case PdfToken.DictionaryOpen:
                var facts = new Dictionary<string, object?>();
                while (Next(ref tokens) is var key && key != PdfToken.DictionaryClose && !IsOver(key, tokens) && depth < DeepestNesting)
                {
                    if (key != PdfToken.Name) continue;
                    var name = Decode(tokens.Word);
                    var next = Next(ref tokens);
                    if (next == PdfToken.DictionaryClose || IsOver(next, tokens)) break;
                    facts[name] = Value(ref tokens, next, depth + 1);
                }
                return facts;
            default: return null;
        }
    }

    /// <summary>A list or dictionary that was never closed ends with its object.</summary>
    private static bool IsOver(PdfToken token, in PdfTokens tokens) => token == PdfToken.End || (token == PdfToken.Word && tokens.Word.SequenceEqual("endobj"u8));

    /// <summary>In names "#20" stands for a letter that may not stand there itself. More than 127 letters are not allowed.</summary>
    public static string Decode(ReadOnlySpan<byte> name)
    {
        var text = new StringBuilder();
        for (var i = 0; i < Math.Min(name.Length, 127); i++)
        {
            if (name[i] == '#' && i + 2 < name.Length && byte.TryParse(name.Slice(i + 1, 2), NumberStyles.AllowHexSpecifier, null, out var code)) i += 2;
            else code = name[i];
            text.Append((char)code);
        }
        return text.ToString();
    }
}
