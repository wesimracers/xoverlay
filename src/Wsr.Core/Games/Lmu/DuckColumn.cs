using System.Text;

namespace Wsr.Core.Games.Lmu;

/// <summary>The numbers of one column. Only a few thousand of them are in memory at a time; going forwards through them is quick.</summary>
internal sealed class DuckColumn(DuckFile file, DuckType type, long rows, List<DuckPiece> pieces)
{
    /// <summary>DuckDB packs values in groups of this many, one of its methods in halves of it.</summary>
    public const int Values = 2048;
    private const int Half = Values / 2, NoBlock = -1;
    private static readonly double[] Tenths = [.. Enumerable.Range(0, 21).Select(i => double.Parse($"1e-{i}"))];
    private static readonly float[] ShortTenths = [.. Enumerable.Range(0, 11).Select(i => float.Parse($"1e-{i}"))];
    private readonly double[] _values = new double[Values];
    private readonly int _width = type switch
    {
        DuckType.Double or DuckType.Int64 or DuckType.UInt64 => 8, DuckType.Single or DuckType.Int32 or DuckType.UInt32 => 4, DuckType.Int16 or DuckType.UInt16 => 2, _ => 1,
    };
    private byte[] _block = [];
    private long _inBlock = NoBlock, _first;
    private int _count, _piece;

    public long Rows => rows;

    /// <summary>Every type LMU uses fits exactly into a double.</summary>
    public double this[long row]
    {
        get
        {
            if ((ulong)row >= (ulong)rows) throw new ArgumentOutOfRangeException(nameof(row));
            if (row < _first || row >= _first + _count) Load(row);
            return _values[row - _first];
        }
    }

    private void Load(long row)
    {
        if (row < pieces[_piece].First) _piece = 0;
        while (row >= pieces[_piece].First + pieces[_piece].Count) _piece++;
        var piece = pieces[_piece];
        var skip = (int)(row - piece.First) / Values * Values;
        _count = 0;
        var count = Math.Min(Values, piece.Count - skip);
        DuckFile.Guard(() => Unpack(piece, skip, _values.AsSpan(0, count)));
        (_first, _count) = (piece.First + skip, count);
    }

    private void Unpack(DuckPiece piece, int skip, Span<double> into)
    {
        const int plain = 1, constant = 2, runs = 3, bits = 6, decimals = 10, splitDecimals = 11;
        if (piece.Packing == constant)
        {
            into.Fill(ToNumber(piece.Only));
            return;
        }
        if (piece.Block != _inBlock)
        {
            if (_block.Length == 0) _block = new byte[file.BlockBytes];
            _inBlock = NoBlock;
            file.ReadBlock(piece.Block, _block);
            _inBlock = piece.Block;
        }
        var data = _block.AsSpan(DuckFile.ChecksumBytes + piece.Offset);
        switch (piece.Packing)
        {
            case plain:
                for (var i = 0; i < into.Length; i++) into[i] = Stored(data, skip + i);
                break;
            case runs: UnpackRuns(data, skip, into); break;
            case bits: UnpackBits(data, skip / Values, into); break;
            case decimals:
                UnpackDecimals(data, skip / Half, into[..Math.Min(Half, into.Length)]);
                if (into.Length > Half) UnpackDecimals(data, (skip / Half) + 1, into[Half..]);
                break;
            case splitDecimals:
                UnpackSplitDecimals(data, skip / Half, into[..Math.Min(Half, into.Length)]);
                if (into.Length > Half) UnpackSplitDecimals(data, (skip / Half) + 1, into[Half..]);
                break;
            default: throw new InvalidDataException("The recording is packed in an unknown way.");
        }
    }

    private double ToNumber(ulong bits) => type switch
    {
        DuckType.Single => BitConverter.UInt32BitsToSingle((uint)bits),
        DuckType.Double => BitConverter.UInt64BitsToDouble(bits),
        DuckType.Int8 => (sbyte)bits,
        DuckType.Int16 => (short)bits,
        DuckType.Int32 => (int)bits,
        DuckType.Int64 => (long)bits,
        DuckType.UInt16 => (ushort)bits,
        DuckType.UInt32 => (uint)bits,
        DuckType.UInt64 => bits,
        _ => (byte)bits,
    };

    private ulong Raw(ReadOnlySpan<byte> data, int at) => _width switch { 8 => DuckFile.U64(data, at), 4 => DuckFile.U32(data, at), 2 => DuckFile.U16(data, at), _ => data[at] };

    private double Stored(ReadOnlySpan<byte> data, int index) => ToNumber(Raw(data, index * _width));

    /// <summary>A number of any width out of a stream of bits, lowest bit first.</summary>
    public static ulong Bits(ReadOnlySpan<byte> data, int index, int width)
    {
        if (width == 0) return 0;
        var bit = (long)index * width;
        var (at, shift) = ((int)(bit >> 3), (int)(bit & 7));
        ulong value = 0;
        for (var have = -shift; have < width; have += 8, at++) value |= have < 0 ? (ulong)data[at] >> shift : (ulong)data[at] << have;
        return width == 64 ? value : value & ((1UL << width) - 1);
    }

    /// <summary>A stream of bits always holds a multiple of 32 numbers.</summary>
    private static int StreamBytes(int count, int width) => (count + 31) / 32 * 32 * width / 8;

    /// <summary>Values, and how often each of them follows.</summary>
    private void UnpackRuns(ReadOnlySpan<byte> data, int skip, Span<double> into)
    {
        var lengths = checked((int)DuckFile.U64(data, 0));
        for (var (run, done) = (0, -skip); done < into.Length; run++)
        {
            int length = DuckFile.U16(data, lengths + (run * 2));
            var (from, to) = (Math.Max(done, 0), Math.Min(done + length, into.Length));
            if (to > from) into[from..to].Fill(ToNumber(Raw(data, 8 + (run * _width))));
            done += length;
        }
    }

    private void UnpackBits(ReadOnlySpan<byte> data, int group, Span<double> into)
    {
        const int constant = 2, steps = 3, differences = 4, offsets = 5;
        // The table of the groups runs backwards from here.
        var entry = DuckFile.U32(data, checked((int)DuckFile.U64(data, 0)) - (4 * (group + 1)));
        var (kind, at) = ((int)(entry >> 24), (int)(entry & 0xFFFFFF));
        var first = Raw(data, at);
        at += _width;
        if (kind == constant)
        {
            into.Fill(ToNumber(first));
            return;
        }
        var second = Raw(data, at);
        at += _width;
        if (kind == steps)
        {
            for (var i = 0; i < into.Length; i++) into[i] = ToNumber(first + (second * (ulong)i));
            return;
        }
        if (kind is not (differences or offsets)) throw new InvalidDataException("The recording is packed in an unknown way.");
        var sum = kind == differences ? Raw(data, at) : 0;
        if (kind == differences) at += _width;
        for (var i = 0; i < into.Length; i++)
        {
            var value = Bits(data[at..], i, (byte)second) + first;
            sum = kind == differences ? sum + value : value;
            into[i] = ToNumber(sum);
        }
    }

    /// <summary>Numbers that were decimal fractions once, as whole numbers with a common exponent. What does not fit follows behind.</summary>
    private void UnpackDecimals(ReadOnlySpan<byte> data, int vector, Span<double> into)
    {
        var at = checked((int)DuckFile.U32(data, (int)DuckFile.U32(data, 0) - (4 * (vector + 1))));
        var (exponent, factor, exceptions, smallest, width) = (data[at], data[at + 1], DuckFile.U16(data, at + 2), DuckFile.U64(data, at + 4), data[at + 12]);
        at += 13;
        var times = 1L;
        for (var i = 0; i < factor; i++) times = checked(times * 10);
        for (var i = 0; i < into.Length; i++)
        {
            var whole = (long)(Bits(data[at..], i, width) + smallest);
            into[i] = type == DuckType.Single ? (float)((float)whole * (float)times) * ShortTenths[exponent] : whole * (double)times * Tenths[exponent];
        }
        at += StreamBytes(into.Length, width);
        for (var i = 0; i < exceptions; i++) into[DuckFile.U16(data, at + (exceptions * _width) + (i * 2))] = Stored(data[at..], i);
    }

    /// <summary>All other fractions: the first bits, of which there are few kinds, stand in a small dictionary, the rest as it is.</summary>
    private void UnpackSplitDecimals(ReadOnlySpan<byte> data, int vector, Span<double> into)
    {
        var (rightWidth, leftWidth) = (data[4], data[5]);
        var dictionary = data[7..];
        var at = checked((int)DuckFile.U32(data, (int)DuckFile.U32(data, 0) - (4 * (vector + 1))));
        int exceptions = DuckFile.U16(data, at);
        var left = data[(at + 2)..];
        var right = left[StreamBytes(into.Length, leftWidth)..];
        var odd = right[StreamBytes(into.Length, rightWidth)..];
        for (var i = 0; i < into.Length; i++) into[i] = Join(DuckFile.U16(dictionary, 2 * (int)Bits(left, i, leftWidth)), right, i, rightWidth);
        for (var i = 0; i < exceptions; i++)
        {
            int place = DuckFile.U16(odd, (exceptions + i) * 2);
            into[place] = Join(DuckFile.U16(odd, i * 2), right, place, rightWidth);
        }
    }

    private double Join(ulong left, ReadOnlySpan<byte> right, int index, int width) => ToNumber((left << width) | Bits(right, index, width));
}

/// <summary>The texts of a column. LMU has few of them, so they are all read at once.</summary>
internal static class DuckText
{
    private const int Longest = 4 << 20, MostTexts = 100_000;

    public static List<string> Read(DuckFile file, List<DuckPiece> pieces)
    {
        const int plain = 1, dictionary = 4;
        var texts = new List<string>();
        var block = new byte[file.BlockBytes];
        foreach (var piece in pieces)
        {
            if (texts.Count + piece.Count > MostTexts) throw new InvalidDataException("The recording has too many texts.");
            file.ReadBlock(piece.Block, block);
            var data = block.AsSpan(DuckFile.ChecksumBytes + piece.Offset);
            // The letters stand at the end of the piece and are counted backwards from there.
            var end = checked((int)DuckFile.U32(data, 4));
            if (piece.Packing == plain) ReadPlain(file, data, end, piece.Count, texts);
            else if (piece.Packing == dictionary) ReadDictionary(data, end, piece.Count, texts);
            else throw new InvalidDataException("The recording is packed in an unknown way.");
        }
        return texts;
    }

    private static void ReadPlain(DuckFile file, ReadOnlySpan<byte> data, int end, int count, List<string> texts)
    {
        var before = 0;
        for (var i = 0; i < count; i++)
        {
            var place = (int)DuckFile.U32(data, 8 + (i * 4));
            var length = Math.Abs(place) - Math.Abs(before);
            before = place;
            // A long text has blocks of its own; here stands only where they are.
            texts.Add(place >= 0 ? Encoding.UTF8.GetString(data.Slice(end - place, length)) : ReadLong(file, (long)DuckFile.U64(data, end + place), checked((int)DuckFile.U32(data, end + place + 8))));
        }
    }

    private static void ReadDictionary(ReadOnlySpan<byte> data, int end, int count, List<string> texts)
    {
        var (words, width) = ((int)DuckFile.U32(data, 8), (int)DuckFile.U32(data, 16));
        for (var i = 0; i < count; i++)
        {
            var word = (int)DuckColumn.Bits(data[20..], i, width);
            var place = (int)DuckFile.U32(data, words + (word * 4));
            var length = word == 0 ? 0 : place - (int)DuckFile.U32(data, words + ((word - 1) * 4));
            texts.Add(Encoding.UTF8.GetString(data.Slice(end - place, length)));
        }
    }

    private static string ReadLong(DuckFile file, long number, int offset)
    {
        var block = new byte[file.BlockBytes];
        file.ReadBlock(number, block);
        var at = DuckFile.ChecksumBytes + offset;
        var length = checked((int)DuckFile.U32(block, at));
        if (length > Longest) throw new InvalidDataException("The recording has a text that is too long.");
        var text = new byte[length];
        at += 4;
        // The last eight bytes of a block name the one in which the text goes on.
        for (var done = 0; done < length;)
        {
            var part = Math.Min(length - done, block.Length - 8 - at);
            block.AsSpan(at, part).CopyTo(text.AsSpan(done));
            done += part;
            if (done == length) break;
            file.ReadBlock((long)DuckFile.U64(block, block.Length - 8), block);
            at = DuckFile.ChecksumBytes;
        }
        return Encoding.UTF8.GetString(text);
    }
}
