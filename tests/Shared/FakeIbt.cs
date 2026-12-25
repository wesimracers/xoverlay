using System.Buffers.Binary;
using System.Text;

namespace Wsr.Tests;

/// <summary>
/// Writes a telemetry file (.ibt) the way iRacing does: header, times, list of variables, session text, then row after row. The
/// number of rows is only filled in when the file is closed properly.
/// </summary>
internal sealed class FakeIbt : IDisposable
{
    private const int HeaderSize = 112, HeadSize = HeaderSize + 32, VarSize = 144;
    private readonly FileStream _file;
    private readonly FakeIRacing _game;
    private int _rows;

    /// <param name="game">Has the variables and the prepared row.</param>
    public FakeIbt(string path, FakeIRacing game, string text, DateTimeOffset startedAt)
    {
        _game = game;
        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        var (head, words) = (new byte[HeadSize], Encoding.UTF8.GetBytes(text));
        var firstRow = HeadSize + game.List.Length + words.Length;
        foreach (var (at, value) in new[] { (0, 2), (4, 1), (8, 60), (16, words.Length), (20, HeadSize + game.List.Length), (24, game.List.Length / VarSize), (28, HeadSize), (32, 1), (36, game.Row.Length), (52, firstRow) })
            BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(at), value);
        BinaryPrimitives.WriteInt64LittleEndian(head.AsSpan(HeaderSize), startedAt.ToUnixTimeSeconds());
        _file.Write(head);
        _file.Write(game.List);
        _file.Write(words);
        // The real first row is filled only in part.
        Add(new byte[game.Row.Length]);
    }

    /// <summary>Adds the prepared row of the game.</summary>
    public void Add() => Add(_game.Row);

    private void Add(ReadOnlySpan<byte> row)
    {
        _file.Write(row);
        _rows++;
    }

    public void Finish()
    {
        var count = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(count, _rows);
        _file.Position = HeaderSize + 28;
        _file.Write(count);
        Dispose();
    }

    public void Dispose() => _file.Dispose();
}
