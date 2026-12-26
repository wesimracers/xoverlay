using System.Buffers.Binary;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>
/// iRacing as it was when it wrote a telemetry file (.ibt): the rows of the file stand in the memory of the game one after the other, and our own reader reads them there.
/// Newer files hold the places of all cars, so this is a real race with everything that the driver's hands and feet did.
/// </summary>
internal sealed class TelemetryGame : IGameMemory
{
    private const int Rows = 3, PerSecond = 60;
    private readonly FileStream _file;
    private readonly byte[] _block, _row;
    private readonly int _firstRow;
    private int _tick = 1000;

    public TelemetryGame(string path)
    {
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var head = new byte[Header.Size + 32];
        _file.ReadExactly(head);
        var (vars, list, text, textStart, rowLength) = (Header.Int(head, Header.VarCount), Header.Int(head, Header.VarStart), Header.Int(head, Header.TextLength), Header.Int(head, Header.TextStart), Header.Int(head, Header.RowLength));
        // The files begin with another row than the game does.
        var start = Header.Int(head, Header.Rows + Header.RowStart);
        _firstRow = Header.Size + text + (vars * VarTable.EntrySize);
        (_block, _row) = (new byte[_firstRow + (Rows * rowLength)], new byte[rowLength]);
        foreach (var (at, value) in new[] { (0, 2), (Header.Status, 1), (Header.TickRate, PerSecond), (Header.TextNumber, 1), (Header.TextLength, text), (Header.TextStart, Header.Size), (Header.VarCount, vars), (Header.VarStart, Header.Size + text), (Header.RowCount, Rows), (Header.RowLength, rowLength) })
            Put(at, value);
        for (var i = 0; i < Rows; i++) Put(Header.Rows + (i * Header.RowEntry) + Header.RowStart, _firstRow + (i * rowLength));
        Copy(textStart, text, Header.Size);
        Copy(list, vars * VarTable.EntrySize, Header.Size + text);
        // iRacing fills the first row only in part.
        _file.Position = start + rowLength;

        void Copy(long from, int count, int to)
        {
            _file.Position = from;
            _file.ReadExactly(_block, to, count);
        }
    }

    public bool IsOpen => true;
    public ReadOnlySpan<byte> Bytes => _block;

    public bool TryOpen() => true;

    public void Close()
    {
    }

    public void Dispose() => _file.Dispose();

    /// <summary>The next row of the file. False at its end.</summary>
    private bool Next()
    {
        if (_file.ReadAtLeast(_row, _row.Length, throwOnEndOfStream: false) < _row.Length) return false;
        var (turn, tick) = (++_tick % Rows, _tick);
        _row.CopyTo(_block.AsSpan(_firstRow + (turn * _row.Length)));
        Put(Header.Rows + (turn * Header.RowEntry), tick);
        Put(Header.Rows + (turn * Header.RowEntry) + Header.RowBegun, tick);
        return true;
    }

    private void Put(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(_block.AsSpan(at), value);

    /// <param name="each">After every row that our reader understands.</param>
    public static void Play(string path, Action<Frame, RaceInfo> each)
    {
        using var game = new TelemetryGame(path);
        using var reader = new IRacingReader(game, NoCars.Instance, RunAtOnce.Instance);
        var (frame, clock) = (new Frame(), 0.0);
        for (; game.Next(); clock += 1.0 / PerSecond)
        {
            if (reader.Read(frame) != ReadResult.Fresh) continue;
            // What the clock of this PC is in the app.
            frame.Clock = clock;
            each(frame, reader.Info);
        }
    }
}
