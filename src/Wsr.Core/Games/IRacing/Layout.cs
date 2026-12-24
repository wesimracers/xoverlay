using System.Buffers.Binary;
using System.Text;

namespace Wsr.Core.Games.IRacing;

/// <summary>Where things stand in the first 112 bytes of iRacing's memory and of its telemetry files. Whole numbers of four bytes, lowest byte first.</summary>
internal static class Header
{
    public const int Size = 112, Status = 4, TickRate = 8, TextNumber = 12, TextLength = 16, TextStart = 20, VarCount = 24, VarStart = 28, RowCount = 32, RowLength = 36, Rows = 48;

    /// <summary>For each of up to four rows: its tick (written last), where it starts, and the tick again (written first).</summary>
    public const int RowEntry = 16, RowStart = 4, RowBegun = 8, MostRows = 4;

    public static int Int(ReadOnlySpan<byte> block, int at) => BinaryPrimitives.ReadInt32LittleEndian(block[at..]);
}

internal enum VarType { Char, Bool, Int, Bits, Float, Double }

/// <summary>Where one variable stands in a row.</summary>
/// <param name="InTime">Its values are six slices of one tick (360 Hz), the last one is the newest. Not six channels.</param>
internal readonly record struct Var(VarType Type, int Start, int Count, bool InTime)
{
    public int Width => Type switch { VarType.Char or VarType.Bool => 1, VarType.Double => 8, _ => 4 };

    public bool FitsInto(int rowLength) => Type is >= VarType.Char and <= VarType.Double && Start >= 0 && Count > 0 && Start + ((long)Count * Width) <= rowLength;
}

/// <summary>The list of variables that stands before the rows. It differs from car to car and from one version of the game to the next, so everything is found by name.</summary>
internal sealed class VarTable
{
    public const int EntrySize = 144;
    private const int NameStart = 16, NameLength = 32;
    private readonly Dictionary<string, Var> _vars;

    public VarTable(ReadOnlySpan<byte> list, int rowLength)
    {
        _vars = new Dictionary<string, Var>(list.Length / EntrySize);
        for (; list.Length >= EntrySize; list = list[EntrySize..])
        {
            var variable = new Var((VarType)Header.Int(list, 0), Header.Int(list, 4), Header.Int(list, 8), list[12] != 0);
            var name = list.Slice(NameStart, NameLength);
            var end = name.IndexOf((byte)0);
            if (variable.FitsInto(rowLength)) _vars[Encoding.Latin1.GetString(end < 0 ? name : name[..end])] = variable;
        }
    }

    public int Count => _vars.Count;

    public bool Has(string name) => _vars.ContainsKey(name);

    public Var this[string name] => _vars.GetValueOrDefault(name);
}

/// <summary>The values of one variable in one row. Nothing is aligned there, so every value is put together from its bytes.</summary>
internal readonly ref struct Channel(Var variable, ReadOnlySpan<byte> row)
{
    private readonly ReadOnlySpan<byte> _bytes = row.Slice(variable.Start, variable.Count * variable.Width);

    public int Count => variable.Count;

    /// <summary>NaN when the game does not have it.</summary>
    public double this[int index] => (uint)index >= (uint)variable.Count ? double.NaN : variable.Type switch
    {
        VarType.Float => BinaryPrimitives.ReadSingleLittleEndian(_bytes[(index * 4)..]),
        VarType.Int => BinaryPrimitives.ReadInt32LittleEndian(_bytes[(index * 4)..]),
        VarType.Bits => BinaryPrimitives.ReadUInt32LittleEndian(_bytes[(index * 4)..]),
        VarType.Double => BinaryPrimitives.ReadDoubleLittleEndian(_bytes[(index * 8)..]),
        _ => _bytes[index],
    };

    /// <summary>The value now: the last of six slices, else the only one.</summary>
    public double Now => this[variable.InTime ? variable.Count - 1 : 0];

    public float Single(int index) => (float)this[index];

    public int Whole(int index, int missing = -1) => (uint)index < (uint)variable.Count ? (int)this[index] : missing;

    public uint Bits(int index) => (uint)index < (uint)variable.Count ? (uint)(long)this[index] : 0;

    public bool Yes(int index) => (uint)index < (uint)variable.Count && this[index] != 0;
}

/// <summary>One row together with the list that says where everything stands in it.</summary>
internal readonly ref struct Row(VarTable vars, ReadOnlySpan<byte> bytes)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;

    public Channel this[string name] => new(vars[name], _bytes);

    public bool Has(string name) => vars.Has(name);

    public double Double(string name) => this[name].Now;

    /// <summary>NaN when this car or this version of the game does not have it.</summary>
    public float Single(string name) => (float)this[name].Now;

    public int Whole(string name, int missing = -1) => this[name].Whole(0, missing);

    public uint Bits(string name) => this[name].Bits(0);

    public bool Yes(string name) => this[name].Yes(0);
}
