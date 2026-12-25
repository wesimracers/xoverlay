using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;

namespace Wsr.Core.Doctor;

/// <summary>A piece of what a game has handed out, on its way from the race thread to the disk.</summary>
internal sealed class LookBlock
{
    public readonly byte[] Bytes = new byte[256 << 10];
    public int Length;
    /// <summary>A new file begins with it. / When, by the clock that <see cref="GameLook.Take"/> gets.</summary>
    public bool Begins;
    public double Began;
    /// <summary>The work of the worker with it.</summary>
    public Action Store = static () => { };
}

/// <summary>
/// What a game hands out to other programs, byte for byte but without the chat, as tools/look-at-game.ps1 writes it down too: "wsr-lab look" plays such a file into our
/// readers as if the game ran here. A file is a line of text, the size of the memory, and then pieces: milliseconds, place in the memory, length, bytes. A place of -1 ends
/// one look. On the race thread only what has changed is copied into a block. Packing and writing is for the worker.
/// </summary>
/// <param name="post">Gives a full block to the worker.</param>
/// <param name="store">What the worker does with it.</param>
internal sealed class GameLook(Action<Action> post, Action<LookBlock> store)
{
    // In seconds.
    /// <summary>Every third row of iRacing. The memory of the others changes in far more places at once.</summary>
    private const double RowEvery = 0.045, PagesEvery = 0.5;
    /// <summary>Every file begins with everything the game has: each can be read alone, and when the room is used up the oldest can go.</summary>
    private const double FileLasts = 1800;
    /// <summary>What a crash may cost, and the pause between two tries when a file could not be written.</summary>
    private const double BlockLasts = 5, TriesAgain = 10;
    private const int Page = 1024, Head = 12, End = -1, MostBlocks = 16, None = int.MinValue;
    private readonly ConcurrentQueue<LookBlock> _free = new();
    private IGameReader? _game;
    private LookBlock? _block;
    /// <summary>What stands in the file so far, one block of memory behind the other.</summary>
    private byte[] _before = [];
    /// <summary>The memory as it is now, of a game whose texts have to be gone through first.</summary>
    private byte[] _now = [];
    private double _began, _blockBegan, _next;
    private int _blocks, _at, _row, _text;
    /// <summary>This look holds everything, whether it has changed or not. / A piece of it is missing, because the disk is too slow.</summary>
    private bool _isWhole, _isTorn;

    /// <summary>Looks at the memory of the game, some times per second. On the race thread, some microseconds.</summary>
    /// <param name="now">Seconds on a steady clock.</param>
    /// <param name="isLost">The file could not be written.</param>
    public void Take(IGameReader game, double now, bool isLost)
    {
        if (now < _next) return;
        var (blocks, size) = (game.Blocks, 0);
        for (var i = 0; i < blocks.Count; i++) size += blocks[i].Memory.Bytes.Length;
        if (size == 0) return;
        var isNew = !ReferenceEquals(game, _game) || size != _before.Length || now - _began > FileLasts || (isLost && now - _began > TriesAgain);
        if (isNew && !Begin(game, size, now)) return;
        _at = (int)((now - _began) * 1000);
        if (game.Sim == Sim.IRacing)
        {
            _next = now + RowEvery;
            if (!TakeRow(blocks[0].Memory.Bytes)) return;
        }
        else
        {
            _next = now + PagesEvery;
            for (var (i, place) = (0, 0); i < blocks.Count; place += blocks[i++].Memory.Bytes.Length) TakePages(blocks[i].Memory.Bytes, place);
        }
        Put(End, []);
        // What is missing in the file comes with the next look, together with all the rest.
        (_isWhole, _isTorn) = (_isTorn, false);
        if (now - _blockBegan > BlockLasts) HandOver();
    }

    /// <returns>False when the worker still has all the blocks.</returns>
    private bool Begin(IGameReader game, int size, double now)
    {
        BeginAnew();
        if (Room(Page) is not { } block) return false;
        (_game, _began, _blockBegan, _isWhole, _row) = (game, now, now, true, None);
        if (_before.Length != size) _before = new byte[size];
        if (game.Sim != Sim.IRacing && _now.Length != size) _now = new byte[size];
        // Of several blocks of memory the reader has to know where each one begins.
        var names = game.Sim == Sim.IRacing ? "iracing" : string.Join(' ', game.Blocks.Select(one => game.Blocks.Count == 1 ? one.Name : $"{one.Name}:{one.Memory.Bytes.Length}"));
        (block.Begins, block.Began) = (true, now);
        block.Length = Encoding.UTF8.GetBytes($"wsr-look 1 {names}", block.Bytes.AsSpan(1)) + 1;
        block.Bytes[0] = (byte)(block.Length - 1);
        BinaryPrimitives.WriteInt32LittleEndian(block.Bytes.AsSpan(block.Length), size);
        block.Length += sizeof(int);
        return true;
    }

    /// <summary>What comes now goes into a file of its own.</summary>
    public void BeginAnew()
    {
        HandOver();
        _game = null;
    }

    /// <returns>False when there is no news.</returns>
    private bool TakeRow(ReadOnlySpan<byte> memory)
    {
        if (memory.Length < Header.Size || (Header.Int(memory, Header.Status) & 1) == 0) return false;
        var (entry, tick) = IRacingReader.Newest(memory);
        if (tick == _row) return false;
        _row = tick;
        TakeChanged(memory, 0, Header.Int(memory, Header.VarStart), Header.Int(memory, Header.VarCount) * VarTable.EntrySize);
        // The game raises the number when the text is complete. Behind its end stands what is left of an older one.
        var number = Header.Int(memory, Header.TextNumber);
        if (number != _text || _isWhole)
        {
            _text = number;
            var (from, room) = (Header.Int(memory, Header.TextStart), Header.Int(memory, Header.TextLength));
            if (from >= Header.Size && room > 0 && from + (long)room <= memory.Length) TakeChanged(memory, 0, from, memory.Slice(from, room).IndexOf((byte)0) is >= 0 and var end ? end + 1 : room);
        }
        var (start, length) = (Header.Int(memory, entry + Header.RowStart), Header.Int(memory, Header.RowLength));
        if (start >= Header.Size && length > 0 && start + (long)length <= memory.Length) Put(start, memory.Slice(start, length));
        Put(0, memory[..Header.Size]);
        return true;
    }

    private void TakePages(ReadOnlySpan<byte> memory, int place)
    {
        var copy = _now.AsSpan(place, memory.Length);
        memory.CopyTo(copy);
        LeaveOutChat(copy);
        TakeChanged(copy, place, 0, copy.Length);
    }

    /// <summary>
    /// LMU tells what people write to each other between its contacts and penalties, "&lt;ChatMessage et="376.8"&gt;Name: text&lt;/ChatMessage&gt;", and behind the end of a text
    /// stands what is left of older ones. Every line with such a word goes, wherever it stands: a new version of the game may keep its texts at another place.
    /// </summary>
    internal static void LeaveOutChat(Span<byte> memory)
    {
        for (var at = 0; memory[at..].IndexOf("Chat"u8) is >= 0 and var found;)
        {
            at += found;
            if (at > 0 && memory[at - 1] is (byte)'<' or (byte)'/')
            {
                var (from, rest) = (memory[..at].LastIndexOfAny((byte)'\n', (byte)0) + 1, memory[at..].IndexOfAny((byte)'\n', (byte)0));
                memory[from..(rest < 0 ? memory.Length : at + rest)].Fill((byte)' ');
            }
            at += "Chat".Length;
        }
    }

    /// <param name="place">Where this block of memory begins in the file.</param>
    private void TakeChanged(ReadOnlySpan<byte> memory, int place, int from, int length)
    {
        if (from < 0 || length < 0 || from + (long)length > memory.Length) return;
        for (var end = from + length; from < end; from += Page)
        {
            var now = memory[from..Math.Min(from + Page, end)];
            var before = _before.AsSpan(place + from, now.Length);
            if (!_isWhole && now.SequenceEqual(before)) continue;
            now.CopyTo(before);
            // The copy: the game may have written meanwhile.
            Put(place + from, before);
        }
    }

    private void Put(int place, ReadOnlySpan<byte> bytes)
    {
        do
        {
            if (Room(Head + Math.Min(bytes.Length, 1)) is not { } block)
            {
                _isTorn = true;
                return;
            }
            var to = block.Bytes.AsSpan(block.Length);
            var part = bytes[..Math.Min(bytes.Length, to.Length - Head)];
            BinaryPrimitives.WriteInt32LittleEndian(to, _at);
            BinaryPrimitives.WriteInt32LittleEndian(to[4..], place);
            BinaryPrimitives.WriteInt32LittleEndian(to[8..], part.Length);
            part.CopyTo(to[Head..]);
            block.Length += Head + part.Length;
            place += part.Length;
            bytes = bytes[part.Length..];
        }
        while (bytes.Length > 0);
    }

    /// <summary>A block with so much room, null when the worker still has all of them.</summary>
    private LookBlock? Room(int bytes)
    {
        if (_block is { } full && full.Bytes.Length - full.Length < bytes) HandOver();
        if (_block is not null) return _block;
        if (!_free.TryDequeue(out _block) && _blocks++ < MostBlocks) _block = NewBlock();
        return _block;
    }

    private LookBlock NewBlock()
    {
        var block = new LookBlock();
        block.Store = () =>
        {
            store(block);
            (block.Length, block.Begins) = (0, false);
            _free.Enqueue(block);
        };
        return block;
    }

    /// <summary>What is there goes to the disk now.</summary>
    public void HandOver()
    {
        _blockBegan = _began + (_at / 1000.0);
        if (_block is not { Length: > 0 } block) return;
        _block = null;
        post(block.Store);
    }
}
