using System.Globalization;
using System.Text;

namespace Wsr.Core.Manuals;

/// <summary>What the codes of one font stand for and how wide they are.</summary>
internal sealed class PdfFont
{
    /// <summary>Bytes of the letters that one code may stand for: "ffi" are three, more than eight make no sense.</summary>
    private const int MostJoined = 16;
    private const int MostCodes = 65536;
    /// <summary>The letters from 128 to 159, a point where there is none.</summary>
    private const string Windows = "€.‚ƒ„…†‡ˆ‰Š‹Œ.Ž..‘’“”•–—˜™š›œ.žŸ";
    /// <summary>From 128 to 255.</summary>
    private const string Macintosh = "ÄÅÇÉÑÖÜáàâäãåçéèêëíìîïñóòôöõúùûü†°¢£§•¶ß®©™´¨≠ÆØ∞±≤≥¥µ∂∑∏π∫ªºΩæø"
        + "¿¡¬√ƒ≈∆«»… ÀÃÕŒœ–—“”‘’÷◊ÿŸ⁄€‹›ﬁﬂ‡·‚„‰ÂÊÁËÈÍÎÏÌÓÔ.ÒÚÛÙıˆ˜¯˘˙˚¸˝˛ˇ";

    /// <summary>What PDF calls the letters whose name is not the letter itself.</summary>
    private static readonly Dictionary<string, char> Names = Named(32, "space exclam quotedbl numbersign dollar percent ampersand quotesingle parenleft parenright asterisk plus comma hyphen period slash"
            + " zero one two three four five six seven eight nine colon semicolon less equal greater question at")
        .Concat(Named(91, "bracketleft backslash bracketright asciicircum underscore grave")).Concat(Named(123, "braceleft bar braceright asciitilde"))
        .Concat(Named(161, "exclamdown cent sterling currency yen brokenbar section dieresis copyright ordfeminine guillemotleft logicalnot . registered macron degree plusminus twosuperior threesuperior"
            + " acute mu paragraph periodcentered cedilla onesuperior ordmasculine guillemotright onequarter onehalf threequarters questiondown"
            + " Agrave Aacute Acircumflex Atilde Adieresis Aring AE Ccedilla Egrave Eacute Ecircumflex Edieresis Igrave Iacute Icircumflex Idieresis Eth Ntilde Ograve Oacute Ocircumflex Otilde"
            + " Odieresis multiply Oslash Ugrave Uacute Ucircumflex Udieresis Yacute Thorn germandbls"
            + " agrave aacute acircumflex atilde adieresis aring ae ccedilla egrave eacute ecircumflex edieresis igrave iacute icircumflex idieresis eth ntilde ograve oacute ocircumflex otilde"
            + " odieresis divide oslash ugrave uacute ucircumflex udieresis yacute thorn ydieresis"))
        .Concat([new("quoteright", '’'), new("quoteleft", '‘'), new("quotedblleft", '“'), new("quotedblright", '”'), new("endash", '–'), new("emdash", '—'), new("bullet", '•'), new("ellipsis", '…'),
            new("minus", '-'), new("Euro", '€'), new("trademark", '™'), new("fi", 'ﬁ'), new("fl", 'ﬂ'), new("ff", 'ﬀ'), new("ffi", 'ﬃ'), new("ffl", 'ﬄ')])
        .DistinctBy(pair => pair.Key).ToDictionary();

    /// <summary>Old files leave out the widths of common fonts. These are Helvetica's from 32 to 126, in thousandths; other common fonts are close enough.</summary>
    private static ReadOnlySpan<short> CommonWidths =>
    [
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278, 556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778, 667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556, 556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584,
    ];

    private readonly PdfLimits _limits;
    private readonly Dictionary<int, string> _letters = [];
    private readonly Dictionary<int, float> _widths = [];
    private readonly float _usualWidth;

    public PdfFont(PdfFile file, Dictionary<string, object?> facts, PdfLimits limits)
    {
        _limits = limits;
        IsWide = file.Name(facts.GetValueOrDefault("Subtype")) == "Type0";
        if (IsWide) _usualWidth = ReadWideWidths(file, facts);
        else
        {
            // Drawn letters (Type3) are measured in a grid of their own.
            var unit = file.List(facts.GetValueOrDefault("FontMatrix")) is { Count: 6 } grid ? (float)Math.Abs(file.Number(grid[0], 0.001)) : 0.001f;
            var isTypewriter = file.Name(facts.GetValueOrDefault("BaseFont")).Contains("Courier", StringComparison.Ordinal);
            _usualWidth = isTypewriter ? 0.6f : 0.5f;
            var first = (int)Math.Clamp(file.Number(facts.GetValueOrDefault("FirstChar")), 0, MostCodes);
            if (file.List(facts.GetValueOrDefault("Widths")) is { } widths)
                for (var i = 0; i < Math.Min(widths.Count, 256); i++) SetWidth(first + i, (float)file.Number(widths[i]) * unit);
            else if (!isTypewriter)
                for (var i = 0; i < CommonWidths.Length; i++) SetWidth(32 + i, CommonWidths[i] / 1000f);
            ReadEncoding(file, file.Get(facts.GetValueOrDefault("Encoding")));
        }
        if (file.Get(facts.GetValueOrDefault("ToUnicode")) is PdfStream map) ReadLetters(file.Unpacked(map));
    }

    /// <summary>Its codes are two bytes long.</summary>
    public bool IsWide { get; }

    /// <summary>Empty when nobody says which letter it is.</summary>
    public string Letter(int code) => _letters.GetValueOrDefault(code, "");

    /// <summary>For a font of size 1.</summary>
    public float Width(int code) => _widths.GetValueOrDefault(code, _usualWidth);

    private void SetWidth(int code, float width)
    {
        _limits.Keep();
        _widths[code] = width;
    }

    private void SetLetter(int code, string letter)
    {
        _limits.Keep();
        _letters[code] = letter;
    }

    private static IEnumerable<KeyValuePair<string, char>> Named(int first, string names) => names.Split(' ').Select((name, i) => new KeyValuePair<string, char>(name, (char)(first + i)));

    private float ReadWideWidths(PdfFile file, Dictionary<string, object?> facts)
    {
        if (file.List(facts.GetValueOrDefault("DescendantFonts")) is not { Count: > 0 } inner || file.Facts(inner[0]) is not { } font) return 1;
        // Either "first [width width ...]" or "first last width".
        var list = file.List(font.GetValueOrDefault("W")) ?? [];
        for (var i = 0; i + 1 < list.Count && _widths.Count < MostCodes;)
        {
            var first = (int)Math.Clamp(file.Number(list[i]), 0, MostCodes);
            if (file.List(list[i + 1]) is { } widths)
            {
                for (var k = 0; k < Math.Min(widths.Count, MostCodes); k++) SetWidth(first + k, (float)file.Number(widths[k]) / 1000);
                i += 2;
            }
            else if (i + 2 < list.Count)
            {
                var (last, width) = (Math.Min(file.Number(list[i + 1]), MostCodes), (float)file.Number(list[i + 2]) / 1000);
                for (var code = first; code <= last; code++) SetWidth(code, width);
                i += 3;
            }
            else break;
        }
        return (float)file.Number(font.GetValueOrDefault("DW"), 1000) / 1000;
    }

    private void ReadEncoding(PdfFile file, object? encoding)
    {
        var own = encoding as Dictionary<string, object?>;
        var isMacintosh = (own is null ? file.Name(encoding) : file.Name(own.GetValueOrDefault("BaseEncoding"))) == "MacRomanEncoding";
        for (var code = 32; code < 256; code++)
        {
            var letter = code < 128 ? (char)code : isMacintosh ? Macintosh[code - 128] : code < 160 ? Windows[code - 128] : (char)code;
            if (code < 128 || letter != '.') SetLetter(code, Plain(letter.ToString()));
        }
        // A number, then the names of the letters from there on.
        var next = 0;
        foreach (var item in file.List(own?.GetValueOrDefault("Differences")) ?? [])
        {
            if (file.Get(item) is double code) next = (int)Math.Clamp(code, 0, MostCodes);
            else if (file.Get(item) is PdfName name) SetLetter(next++, LetterOf(name.Text));
        }
    }

    private static string LetterOf(string name)
    {
        // "a.alt" and "f_i" are variants of plain letters.
        name = name.IndexOf('.', StringComparison.Ordinal) is > 0 and var dot ? name[..dot] : name;
        if (name.Length == 1) return name;
        if (Names.TryGetValue(name, out var letter)) return Plain(letter.ToString());
        if (name.Contains('_', StringComparison.Ordinal)) return string.Concat(name.Split('_').Select(LetterOf));
        var digits = name.StartsWith("uni", StringComparison.Ordinal) && name.Length >= 7 ? name.AsSpan(3, 4) : name.StartsWith('u') && name.Length is 5 or 6 ? name.AsSpan(1) : default;
        return digits.Length > 0 && ushort.TryParse(digits, NumberStyles.AllowHexSpecifier, null, out var code) ? Plain(((char)code).ToString()) : "";
    }

    /// <summary>The table of the maker: pairs of code and letters, or whole ranges of them.</summary>
    private void ReadLetters(ReadOnlySpan<byte> map)
    {
        var tokens = new PdfTokens(map);
        var (text, parts, inList) = (new PdfBytes(), new List<(int Value, string Letters, bool InList)>(), false);
        while (_letters.Count < MostCodes && tokens.Next(text) is not PdfToken.End and var token)
        {
            switch (token)
            {
                case PdfToken.Text:
                    _limits.Keep();
                    parts.Add((ValueOf(text[..]), Plain(Encoding.BigEndianUnicode.GetString(text[..Math.Min(text.Count, MostJoined)])), inList));
                    break;
                case PdfToken.ArrayOpen: inList = true; break;
                case PdfToken.ArrayClose: inList = false; break;
                case PdfToken.Word when tokens.Word.SequenceEqual("endbfchar"u8):
                    for (var i = 0; i + 1 < parts.Count; i += 2) SetLetter(parts[i].Value, parts[i + 1].Letters);
                    break;
                case PdfToken.Word when tokens.Word.SequenceEqual("endbfrange"u8): ReadRanges(parts); break;
            }
            text.Clear();
            if (token == PdfToken.Word) parts.Clear();
        }
    }

    private void ReadRanges(List<(int Value, string Letters, bool InList)> parts)
    {
        for (var i = 0; i + 2 < parts.Count;)
        {
            var (first, last) = (parts[i].Value, Math.Min(parts[i + 1].Value, parts[i].Value + MostCodes));
            i += 2;
            if (parts[i].InList)
                for (var code = first; i < parts.Count && parts[i].InList; i++, code++)
                {
                    if (code <= last) SetLetter(code, parts[i].Letters);
                }
            else
            {
                var letters = parts[i++].Letters;
                for (var code = first; code <= last && letters.Length > 0; code++) SetLetter(code, Plain(letters[..^1] + (char)(letters[^1] + code - first)));
            }
        }
    }

    private static int ValueOf(ReadOnlySpan<byte> bytes)
    {
        var value = 0;
        foreach (var part in bytes) value = ((value << 8) | part) & 0xFFFFFF;
        return value;
    }

    /// <summary>Joined letters are taken apart, signs that only this font knows are left out.</summary>
    private static string Plain(string letters)
    {
        if (letters.Length == 1 && letters[0] is >= ' ' and < '\u00A0') return letters;
        var plain = new StringBuilder(letters.Length);
        foreach (var letter in letters)
            plain.Append(letter switch
            {
                'ﬀ' => "ff", 'ﬁ' => "fi", 'ﬂ' => "fl", 'ﬃ' => "ffi", 'ﬄ' => "ffl", '\u00A0' or (>= '\u2000' and <= '\u200A') => " ", '\u00AD' or '\u2010' or '\u2011' => "-",
                < ' ' or (>= '\uE000' and <= '\uF8FF') or '\uFFFD' or '\uFFFE' or '\uFFFF' or '\u200B' or '\uFEFF' => "", _ => letter.ToString(),
            });
        return plain.ToString();
    }
}
