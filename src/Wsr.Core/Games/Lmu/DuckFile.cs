using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Wsr.Core.Games.Lmu;

internal enum DuckType { Boolean = 10, Int8 = 11, Int16 = 12, Int32 = 13, Int64 = 14, Single = 22, Double = 23, Text = 25, UInt8 = 28, UInt16 = 29, UInt32 = 30, UInt64 = 31, Validity = 53 }

/// <param name="At">Where its data is described: block and place in it.</param>
internal sealed record DuckTable(IReadOnlyList<(string Name, DuckType Type)> Columns, long Rows, ulong At, int Offset);

/// <summary>A piece of a column in which all values are packed the same way.</summary>
/// <param name="First">Its first row.</param>
/// <param name="Only">The value of all rows when they are all the same.</param>
internal readonly record struct DuckPiece(long First, int Count, long Block, int Offset, int Packing, ulong Only);

/// <summary>
/// The files in which LMU records a drive. They are DuckDB databases, but always the same narrow kind: a table for each signal,
/// numbers without gaps. This reads just that kind, in a few megabytes; DuckDB itself would be 35. How the files are built is
/// taken from DuckDB's public source (MIT licence). Every block carries a checksum, so a damaged file ends in an
/// <see cref="InvalidDataException"/> and never in a wrong number.
/// </summary>
internal sealed class DuckFile
{
    private const int HeaderBytes = 4096, Headers = 3 * HeaderBytes, OldestForm = 64, NewestForm = 67, MostRows = 1 << 30;
    /// <summary>In front of every block.</summary>
    public const int ChecksumBytes = 8;
    private const ulong Nowhere = ulong.MaxValue;
    private readonly Stream _stream;
    private readonly Dictionary<string, DuckTable> _tables = new(StringComparer.Ordinal);

    /// <param name="stream">Belongs to the caller.</param>
    public DuckFile(Stream stream)
    {
        _stream = stream;
        Guard(() =>
        {
            var headers = new byte[Headers];
            Fill(headers, 0);
            if (!headers.AsSpan(8, 4).SequenceEqual("DUCK"u8)) throw new InvalidDataException("This is not a recording.");
            var form = U64(headers, 12);
            if (form is < OldestForm or > NewestForm) throw new InvalidDataException($"Recordings of form {form} are not known.");
            if (U64(headers, 20) != 0) throw new InvalidDataException("The recording is locked with a key.");
            for (var at = 0; at < Headers; at += HeaderBytes) Check(headers.AsSpan(at, HeaderBytes));
            var newest = headers.AsSpan(U64(headers, HeaderBytes + 8) > U64(headers, (2 * HeaderBytes) + 8) ? HeaderBytes : 2 * HeaderBytes, HeaderBytes);
            BlockBytes = checked((int)U64(newest, 40));
            if (!BitOperations.IsPow2(BlockBytes) || BlockBytes is < 16 * 1024 or > 256 * 1024 || U64(newest, 48) != DuckColumn.Values)
                throw new InvalidDataException("The recording is built in an unknown way.");
            // After a crash everything can still stand in the second file beside this one.
            if (U64(newest, 16) is not Nowhere and var root) ReadCatalog(new DuckObjects(this, root));
        });
    }

    /// <summary>With the checksum.</summary>
    public int BlockBytes { get; private set; }

    public bool Has(string table) => _tables.ContainsKey(table);

    /// <summary>Null when there is no such column of numbers.</summary>
    public DuckColumn? Column(string table, string column = "value")
    {
        var (found, index) = Find(table, column);
        return found is null || found.Columns[index].Type is DuckType.Text ? null : new DuckColumn(this, found.Columns[index].Type, found.Rows, Guard(() => Pieces(found, index)));
    }

    /// <summary>All values of a column of texts, empty when there is no such column.</summary>
    public IReadOnlyList<string> Texts(string table, string column)
    {
        var (found, index) = Find(table, column);
        return found is null || found.Columns[index].Type is not DuckType.Text ? [] : Guard(() => DuckText.Read(this, Pieces(found, index)));
    }

    private (DuckTable? Table, int Index) Find(string table, string column)
    {
        if (_tables.TryGetValue(table, out var found))
            for (var i = 0; i < found.Columns.Count; i++)
                if (found.Columns[i].Name == column) return (found, i);
        return (null, -1);
    }

    public static ulong U64(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);

    public static uint U32(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);

    public static ushort U16(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

    /// <param name="block">Room for <see cref="BlockBytes"/>, the checksum included.</param>
    public void ReadBlock(long number, byte[] block)
    {
        if (number is < 0 or > int.MaxValue) throw new InvalidDataException("The recording points outside of itself.");
        Fill(block, Headers + (number * BlockBytes));
        Check(block);
    }

    private void Fill(Span<byte> into, long at)
    {
        _stream.Position = at;
        _stream.ReadExactly(into);
    }

    private static void Check(ReadOnlySpan<byte> block)
    {
        ulong sum = 5381;
        foreach (var word in MemoryMarshal.Cast<byte, ulong>(block[ChecksumBytes..])) sum ^= word * 0xbf58476d1ce4e5b9;
        if (sum != U64(block, 0)) throw new InvalidDataException("The recording is damaged.");
    }

    /// <summary>A file with the right checksums can still be nonsense, made by a new version or by hand.</summary>
    public static T Guard<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is IndexOutOfRangeException or ArgumentException or OverflowException or EndOfStreamException)
        {
            throw new InvalidDataException("The recording is damaged or built in an unknown way.", error);
        }
    }

    public static void Guard(Action read) => Guard(() =>
    {
        read();
        return true;
    });

    private void ReadCatalog(DuckObjects objects)
    {
        const int schema = 2, table = 1;
        objects.Need(100);
        for (var entries = objects.Count(); entries > 0; entries--)
        {
            objects.Need(99);
            var kind = objects.Number();
            objects.Need(100);
            objects.Flag();
            SkipNaming(objects);
            if (kind == table) ReadTable(objects);
            else if (kind != schema) throw new InvalidDataException("The recording holds something unknown.");
            else objects.End();
            if (kind == schema) objects.End();
        }
    }

    /// <summary>Kind, database, schema and what else every entry has in common.</summary>
    private static void SkipNaming(DuckObjects objects)
    {
        objects.Need(100);
        objects.Number();
        if (objects.Has(101)) objects.Text();
        if (objects.Has(102)) objects.Text();
        if (objects.Has(103)) objects.Flag();
        if (objects.Has(104)) objects.Flag();
        objects.Need(105);
        objects.Number();
        if (objects.Has(106)) objects.Text();
    }

    private void ReadTable(DuckObjects objects)
    {
        var name = objects.Has(200) ? objects.Text() : "";
        var columns = new List<(string, DuckType)>();
        objects.Need(201);
        objects.Need(100);
        for (var count = objects.Count(); count > 0; count--)
        {
            var column = objects.Has(100) ? objects.Text() : "";
            objects.Need(101);
            objects.Need(100);
            var type = (DuckType)objects.Number();
            objects.End();
            objects.Need(103);
            objects.Number();
            objects.Need(104);
            objects.Number();
            objects.End();
            columns.Add((column, type));
        }
        objects.End();
        if (objects.Has(202)) SkipConstraints(objects);
        objects.End();
        objects.Need(101);
        var at = objects.Has(100) ? (ulong)objects.Number() : 0;
        var offset = objects.Has(101) ? checked((int)objects.Number()) : 0;
        objects.End();
        objects.Need(102);
        var rows = objects.Number();
        if (rows is < 0 or > MostRows) throw new InvalidDataException("The recording has too many rows.");
        if (objects.Has(103)) objects.NeedNothing();
        if (objects.Has(104))
            for (var count = objects.Count(); count > 0; count--) SkipIndex(objects);
        objects.End();
        _tables[name] = new DuckTable(columns, rows, at, offset);
    }

    private static void SkipConstraints(DuckObjects objects)
    {
        const int notNull = 1, unique = 3;
        for (var count = objects.Count(); count > 0; count--)
        {
            objects.Flag();
            objects.Need(100);
            var kind = objects.Number();
            if (kind == notNull)
            {
                objects.Need(200);
                objects.Number();
            }
            else if (kind == unique)
            {
                if (objects.Has(200)) objects.Flag();
                objects.Need(201);
                objects.Number();
                if (objects.Has(202))
                    for (var names = objects.Count(); names > 0; names--) objects.Text();
            }
            else
            {
                throw new InvalidDataException("The recording holds an unknown rule.");
            }
            objects.End();
        }
    }

    /// <summary>The lists of names have an index each, which we do not need.</summary>
    private static void SkipIndex(DuckObjects objects)
    {
        if (objects.Has(100)) objects.Text();
        if (objects.Has(101)) objects.Number();
        if (objects.Has(102))
        {
            for (var count = objects.Count(); count > 0; count--)
            {
                if (objects.Has(100)) objects.Number();
                if (objects.Has(101)) objects.SkipNumbers();
                if (objects.Has(102))
                {
                    for (var buffers = objects.Count(); buffers > 0; buffers--)
                    {
                        objects.Need(100);
                        objects.Number();
                        if (objects.Has(101)) objects.Number();
                        objects.End();
                    }
                }
                for (var list = 103; list <= 105; list++)
                    if (objects.Has(list)) objects.SkipNumbers();
                objects.End();
            }
        }
        // From form 65 on: options, each a name with yes or no.
        if (objects.Has(103))
        {
            for (var options = objects.Count(); options > 0; options--)
            {
                objects.Need(0);
                objects.Text();
                objects.Need(1);
                objects.Need(100);
                objects.Need(100);
                if (objects.Number() != (int)DuckType.Boolean) throw new InvalidDataException("The recording holds an unknown option.");
                objects.End();
                objects.Need(101);
                if (!objects.Flag())
                {
                    objects.Need(102);
                    objects.Flag();
                }
                objects.End();
                objects.End();
            }
        }
        objects.End();
    }

    /// <summary>Where the values of one column lie. The rows come in groups, and every group has its own pieces.</summary>
    private List<DuckPiece> Pieces(DuckTable table, int index)
    {
        var pieces = new List<DuckPiece>();
        if (table.Rows == 0) return pieces;
        var objects = new DuckObjects(this, table.At, table.Offset);
        objects.Need(100);
        var columns = objects.Count();
        if (columns != table.Columns.Count) throw new InvalidDataException("The recording does not fit together.");
        foreach (var column in table.Columns) SkipColumnStatistics(objects, column.Type);
        if (objects.Has(101) && objects.Flag()) SkipSample(objects);
        objects.End();
        var row = 0L;
        for (var groups = (long)objects.Raw(8); groups > 0; groups--)
        {
            objects.Need(100);
            objects.Number();
            objects.Need(101);
            objects.Number();
            objects.Need(102);
            var (at, offset) = (0UL, 0);
            var count = objects.Count();
            for (var i = 0; i < count; i++)
            {
                var place = objects.Has(100) ? (ulong)objects.Number() : 0;
                var inside = objects.Has(101) ? checked((int)objects.Number()) : 0;
                objects.End();
                if (i == index) (at, offset) = (place, inside);
            }
            objects.Need(103);
            objects.NeedNothing();
            if (objects.Has(104)) objects.Flag();
            if (objects.Has(105)) objects.SkipNumbers();
            objects.End();
            var column = new DuckObjects(this, at, offset);
            AddPieces(column, table.Columns[index].Type, pieces, ref row);
            column.Need(101);
            var ignored = 0L;
            AddPieces(column, DuckType.Validity, null, ref ignored);
            if (row > table.Rows) break;
        }
        return row == table.Rows ? pieces : throw new InvalidDataException("The recording does not fit together.");
    }

    /// <param name="pieces">Null for the list that says which values are missing: LMU leaves none out.</param>
    private static void AddPieces(DuckObjects objects, DuckType type, List<DuckPiece>? pieces, ref long row)
    {
        if (!objects.Has(100)) return;
        for (var count = objects.Count(); count > 0; count--)
        {
            if (objects.Has(100)) objects.Number();
            var rows = objects.Has(101) ? checked((int)objects.Number()) : 0;
            objects.Need(102);
            objects.Need(100);
            var block = objects.Signed();
            var offset = objects.Has(101) ? checked((int)objects.Number()) : 0;
            objects.End();
            objects.Need(103);
            var packing = (int)objects.Number();
            objects.Need(104);
            var (hasGaps, smallest) = Statistics(objects, type);
            if (hasGaps) throw new InvalidDataException("The recording has gaps.");
            if (objects.Has(105) && objects.Flag())
            {
                objects.Need(1);
                objects.SkipNumbers();
                objects.End();
            }
            objects.End();
            pieces?.Add(new DuckPiece(row, rows, block, offset, packing, smallest));
            row = checked(row + rows);
        }
    }

    private static void SkipColumnStatistics(DuckObjects objects, DuckType type)
    {
        objects.Flag();
        objects.Need(100);
        Statistics(objects, type);
        if (objects.Has(101) && objects.Flag())
        {
            if (objects.Has(100)) objects.Number();
            if (objects.Has(101)) objects.Number();
            if (objects.Has(102) && objects.Flag())
            {
                objects.Need(100);
                objects.Number();
                objects.Need(101);
                objects.Skip(objects.Count());
                objects.End();
            }
            objects.End();
        }
        objects.End();
    }

    /// <summary>The smallest value is that of the whole piece when all its values are the same.</summary>
    private static (bool HasGaps, ulong Smallest) Statistics(DuckObjects objects, DuckType type)
    {
        objects.Need(100);
        var hasGaps = objects.Flag();
        objects.Need(101);
        objects.Flag();
        objects.Need(102);
        objects.Number();
        objects.Need(103);
        ulong smallest = 0;
        if (type == DuckType.Text)
        {
            objects.Need(200);
            objects.Skip(objects.Count());
            objects.Need(201);
            objects.Skip(objects.Count());
            objects.Need(202);
            objects.Flag();
            objects.Need(203);
            objects.Flag();
            objects.Need(204);
            objects.Number();
        }
        else if (type != DuckType.Validity)
        {
            objects.Need(200);
            smallest = Limit(objects, type);
            objects.Need(201);
            Limit(objects, type);
        }
        objects.End();
        objects.End();
        return (hasGaps, smallest);
    }

    private static ulong Limit(DuckObjects objects, DuckType type)
    {
        ulong value = 0;
        objects.Need(100);
        if (objects.Flag())
        {
            objects.Need(101);
            value = type switch
            {
                DuckType.Single => objects.Raw(4),
                DuckType.Double => objects.Raw(8),
                DuckType.Boolean => objects.Raw(1),
                DuckType.Int8 or DuckType.Int16 or DuckType.Int32 or DuckType.Int64 => (ulong)objects.Signed(),
                _ => (ulong)objects.Number(),
            };
        }
        objects.End();
        return value;
    }

    /// <summary>DuckDB keeps some random rows of each table for itself, in front of the real ones.</summary>
    private static void SkipSample(DuckObjects objects)
    {
        if (objects.Has(100) && objects.Flag())
        {
            if (objects.Has(100)) objects.Number();
            if (objects.Has(101)) objects.Skip(8);
            for (var number = 102; number <= 104; number++)
                if (objects.Has(number)) objects.Number();
            if (objects.Has(105))
            {
                for (var count = objects.Count(); count > 0; count--)
                {
                    objects.Need(0);
                    objects.Skip(8);
                    objects.Need(1);
                    objects.Number();
                    objects.End();
                }
            }
            objects.End();
        }
        objects.Need(101);
        objects.Number();
        if (objects.Has(102)) objects.Flag();
        if (objects.Has(200)) objects.Number();
        if (objects.Has(201) && objects.Flag())
        {
            objects.Need(100);
            objects.Number();
            objects.Need(101);
            var types = new DuckType[objects.Count()];
            for (var i = 0; i < types.Length; i++)
            {
                objects.Need(100);
                types[i] = (DuckType)objects.Number();
                objects.End();
            }
            objects.Need(102);
            objects.Number();
            foreach (var type in types)
            {
                objects.Need(100);
                objects.Flag();
                if (objects.Has(101)) objects.Skip(objects.Count());
                objects.Need(102);
                if (type == DuckType.Text)
                    for (var texts = objects.Count(); texts > 0; texts--) objects.Skip(objects.Count());
                else objects.Skip(objects.Count());
                objects.End();
            }
            objects.End();
        }
        objects.End();
    }
}

/// <summary>
/// DuckDB's way to store descriptions: numbered fields one after the other, where missing ones are simply not there, in a
/// chain of small pieces that can lie anywhere in the file.
/// </summary>
internal sealed class DuckObjects(DuckFile file, ulong at, int offset = 0)
{
    private const int Finished = 0xFFFF, Largest = 16 << 20, PiecesInBlock = 64, MostPieces = 1 << 16;
    private readonly byte[] _block = new byte[file.BlockBytes];
    private readonly int _pieceBytes = ((file.BlockBytes - DuckFile.ChecksumBytes) / PiecesInBlock) & ~7;
    private ulong _next = at;
    private int _skip = Math.Max(8, offset), _position, _end, _field = -1, _pieces;

    /// <summary>Is this the next field? Fields come in order, so a missing one is noticed at once.</summary>
    public bool Has(int field)
    {
        if (_field < 0) _field = (int)Raw(2);
        if (_field != field) return false;
        _field = -1;
        return true;
    }

    public void Need(int field)
    {
        if (!Has(field)) throw new InvalidDataException("The recording is built in an unknown way.");
    }

    public void End() => Need(Finished);

    public void NeedNothing()
    {
        if (Number() != 0) throw new InvalidDataException("Parts of the recording were deleted.");
    }

    public bool Flag() => Byte() != 0;

    /// <summary>How many of something follow.</summary>
    public int Count() => Number() is >= 0 and <= Largest and var count ? (int)count : throw new InvalidDataException("The recording is built in an unknown way.");

    public string Text()
    {
        var bytes = new byte[Count()];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = Byte();
        return Encoding.UTF8.GetString(bytes);
    }

    public ulong Raw(int bytes)
    {
        ulong value = 0;
        for (var i = 0; i < bytes; i++) value |= (ulong)Byte() << (8 * i);
        return value;
    }

    public long Number() => (long)Packed(out _, out _);

    public long Signed()
    {
        var value = (long)Packed(out var bits, out var last);
        return bits < 64 && (last & 64) != 0 ? value | (-1L << bits) : value;
    }

    /// <summary>Seven bits in each byte, the eighth says that another one follows.</summary>
    private ulong Packed(out int bits, out byte last)
    {
        ulong value = 0;
        bits = 0;
        do
        {
            if (bits > 63) throw new InvalidDataException("The recording is built in an unknown way.");
            last = Byte();
            value |= (ulong)(last & 127) << bits;
            bits += 7;
        }
        while ((last & 128) != 0);
        return value;
    }

    public void Skip(int bytes)
    {
        while (bytes-- > 0) Byte();
    }

    public void SkipNumbers()
    {
        for (var count = Count(); count > 0; count--) Number();
    }

    private byte Byte()
    {
        if (_position >= _end) Follow();
        return _block[_position++];
    }

    private void Follow()
    {
        if (_next == ulong.MaxValue || ++_pieces > MostPieces) throw new InvalidDataException("The recording ends too early.");
        file.ReadBlock((long)(_next & 0x00FF_FFFF_FFFF_FFFF), _block);
        var start = DuckFile.ChecksumBytes + ((int)(_next >> 56) * _pieceBytes);
        (_next, _position, _end, _skip) = (DuckFile.U64(_block, start), start + _skip, start + _pieceBytes, 8);
    }
}
