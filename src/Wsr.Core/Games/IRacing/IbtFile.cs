using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Games.IRacing;

/// <summary>
/// One telemetry file of iRacing (.ibt): the player's car 60 times per second, with ride heights, hot pressures and everything
/// else the live data leaves out. It is read in blocks, so half a gigabyte needs a quarter of a megabyte of memory. A file that
/// was never finished because the game crashed is read as far as it goes.
/// </summary>
public sealed class IbtFile : IDisposable
{
    private const int DateAt = Header.Size, HeadSize = DateAt + 32, FirstRowAt = Header.Rows + Header.RowStart;
    private const int Block = 256 * 1024, MostVars = 4096, LongestText = 4 * 1024 * 1024, LongestRow = 1024 * 1024;
    private readonly SafeFileHandle _file;
    private readonly VarTable _vars;
    private readonly long _firstRow;
    private readonly int _rowLength;

    private IbtFile(SafeFileHandle file, ReadOnlySpan<byte> head, VarTable vars, SessionFacts facts, in Row early, int rowLength, long firstRow, long rows)
    {
        (_file, _vars, _rowLength, _firstRow) = (file, vars, rowLength, firstRow);
        (Info, Player, Session, ClockAtStart, Rows) = (facts.Info, facts.Player, early.Whole("SessionNum"), early.Double("SessionTime"), rows);
        RowsPerSecond = Math.Max(1, Header.Int(head, Header.TickRate));
        StartedAt = DateTimeOffset.FromUnixTimeSeconds(Math.Clamp(BinaryPrimitives.ReadInt64LittleEndian(head[DateAt..]), 0, 32_503_680_000));
    }

    /// <summary>What the game knew when the driver got into the car: track, car, setup, everybody else. It never changes within a file.</summary>
    public RaceInfo Info { get; }
    /// <summary>Index of the driver's own car.</summary>
    public int Player { get; }
    /// <summary>Index into <see cref="RaceInfo.Sessions"/>.</summary>
    public int Session { get; }
    public DateTimeOffset StartedAt { get; }
    /// <summary>The clock of the session at that moment, in seconds.</summary>
    public double ClockAtStart { get; }
    public int RowsPerSecond { get; }
    /// <summary>Counted from the size: the number inside is only written when the game closes the file.</summary>
    public long Rows { get; }

    public bool Has(string channel) => _vars.Has(channel);

    /// <summary>Null when it is not a telemetry file, is damaged, or cannot be opened because the game still writes it; the reason goes to the log.</summary>
    public static IbtFile? Open(string path, ICarLibrary cars)
    {
        SafeFileHandle? file = null;
        try
        {
            // Without the right to share it with a writer this fails as long as the game holds it: a file is only read when it is done.
            file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, FileOptions.SequentialScan);
            if (Read(file, cars) is { } good) return good;
            Log.Warn("a telemetry file is damaged or empty");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("telemetry file", error);
        }
        file?.Dispose();
        return null;
    }

    private static IbtFile? Read(SafeFileHandle file, ICarLibrary cars)
    {
        var size = RandomAccess.GetLength(file);
        var head = new byte[HeadSize];
        if (!Fill(file, head, 0)) return null;
        var (vars, list, text, textStart, rowLength) = (Header.Int(head, Header.VarCount), Header.Int(head, Header.VarStart), Header.Int(head, Header.TextLength), Header.Int(head, Header.TextStart), Header.Int(head, Header.RowLength));
        long firstRow = Header.Int(head, FirstRowAt);
        if (vars is <= 0 or > MostVars || rowLength is <= 0 or > LongestRow || text is < 0 or > LongestText || list < Header.Size || textStart < Header.Size || firstRow < Header.Size || firstRow + rowLength > size) return null;
        var listBytes = new byte[vars * VarTable.EntrySize];
        var textBytes = new byte[text];
        var row = new byte[rowLength];
        if (!Fill(file, listBytes, list) || !Fill(file, textBytes, textStart)) return null;
        var table = new VarTable(listBytes, rowLength);
        var rows = (size - firstRow) / rowLength;
        Fill(file, row, firstRow + ((rows > 1 ? 1 : 0) * (long)rowLength));
        var early = new Row(table, row);
        var end = textBytes.AsSpan().IndexOf((byte)0);
        var facts = new SessionText(cars).Read(end < 0 ? textBytes : textBytes.AsSpan(0, end), early.Whole("SessionNum"));
        return new IbtFile(file, head, table, facts, early, rowLength, firstRow, rows);
    }

    /// <param name="values">In the order of the channels, NaN for one the file does not have. Of six slices of one tick the newest.</param>
    public delegate void RowVisitor(long row, ReadOnlySpan<double> values);

    /// <summary>Hands out all rows with the chosen channels. The very first one is left out: iRacing fills it only in part.</summary>
    public void Read(IReadOnlyList<string> channels, RowVisitor visit, CancellationToken stop = default)
    {
        var vars = channels.Select(name => _vars[name]).ToArray();
        var values = new double[vars.Length];
        var block = new byte[Math.Max(1, Block / _rowLength) * _rowLength];
        for (var row = 1L; row < Rows;)
        {
            stop.ThrowIfCancellationRequested();
            var part = block.AsSpan(0, (int)Math.Min(block.Length, (Rows - row) * _rowLength));
            if (!Fill(_file, part, _firstRow + (row * _rowLength))) return;
            for (; !part.IsEmpty; part = part[_rowLength..])
            {
                for (var i = 0; i < vars.Length; i++) values[i] = new Channel(vars[i], part[.._rowLength]).Now;
                visit(row++, values);
            }
        }
    }

    private static bool Fill(SafeFileHandle file, Span<byte> to, long at)
    {
        while (!to.IsEmpty)
        {
            var read = RandomAccess.Read(file, to, at);
            if (read <= 0) return false;
            to = to[read..];
            at += read;
        }
        return true;
    }

    public void Dispose() => _file.Dispose();
}
