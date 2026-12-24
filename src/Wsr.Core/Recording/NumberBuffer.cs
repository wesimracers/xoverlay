using System.IO.Compression;
using System.Numerics;

namespace Wsr.Core.Recording;

/// <summary>Whole numbers in few bytes: small ones, positive or negative, take one. Columns store the difference from what was to be expected.</summary>
internal sealed class NumberBuffer
{
    private enum Guess : byte
    {
        /// <summary>Like the last one: noisy or slow values.</summary>
        Same,
        /// <summary>As much more as last time: positions, clocks, speeds.</summary>
        StraightOn,
        /// <summary>Every number is the first one.</summary>
        Constant,
    }

    private byte[] _bytes = new byte[1 << 16];
    private int _used, _at, _packed = 1 << 12;

    public void Clear() => _used = _at = 0;

    public void Put(long value)
    {
        const int longest = 10;
        if (_used + longest > _bytes.Length) Array.Resize(ref _bytes, _bytes.Length * 2);
        var rest = (ulong)((value << 1) ^ (value >> 63));
        for (; rest >= 0x80; rest >>= 7) _bytes[_used++] = (byte)(rest | 0x80);
        _bytes[_used++] = (byte)rest;
    }

    public long Take()
    {
        ulong value = 0;
        for (var shift = 0; ; shift += 7)
        {
            if (_at == _used || shift > 63) throw new InvalidDataException("The numbers end too early.");
            var next = _bytes[_at++];
            value |= (ulong)(next & 0x7F) << shift;
            if (next < 0x80) return (long)(value >> 1) ^ -(long)(value & 1);
        }
    }

    /// <summary>Puts <paramref name="count"/> numbers that belong together, <paramref name="step"/> places apart.</summary>
    public void PutColumn(ReadOnlySpan<int> from, ReadOnlySpan<int> places, int offset)
    {
        if (places.IsEmpty) return;
        long first = from[places[0] + offset], last = first, before = first, same = 0, straightOn = 0;
        foreach (var place in places)
        {
            long now = from[place + offset];
            same += Bits(now - last);
            straightOn += Bits(now - (2 * last) + before);
            (before, last) = (last, now);
        }
        var guess = same == 0 ? Guess.Constant : straightOn < same ? Guess.StraightOn : Guess.Same;
        Put((long)guess);
        Put(first);
        if (guess == Guess.Constant) return;
        last = before = first;
        foreach (var place in places[1..])
        {
            long now = from[place + offset];
            Put(guess == Guess.Same ? now - last : now - (2 * last) + before);
            (before, last) = (last, now);
        }
    }

    public void TakeColumn(Span<int> to, ReadOnlySpan<int> places, int offset)
    {
        if (places.IsEmpty) return;
        var guess = (Guess)Take();
        long last = Take(), before = last;
        to[places[0] + offset] = (int)last;
        foreach (var place in places[1..])
        {
            var now = guess switch { Guess.Constant => last, Guess.Same => last + Take(), _ => (2 * last) - before + Take() };
            to[place + offset] = (int)now;
            (before, last) = (last, now);
        }
    }

    private static int Bits(long value) => 64 - BitOperations.LeadingZeroCount((ulong)Math.Abs(value));

    /// <summary>What was put in, deflated.</summary>
    public ReadOnlyMemory<byte> Pack()
    {
        var packed = new MemoryStream(_packed);
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zip.Write(_bytes, 0, _used);
        // The next one will be about as long.
        _packed = (int)packed.Length * 9 / 8;
        return packed.GetBuffer().AsMemory(0, (int)packed.Length);
    }

    /// <summary>Takes in what <see cref="Pack"/> gave. Damaged bytes throw.</summary>
    public void Unpack(Stream packed)
    {
        Clear();
        using var zip = new ZLibStream(packed, CompressionMode.Decompress, leaveOpen: true);
        for (int read; (read = zip.Read(_bytes, _used, _bytes.Length - _used)) > 0;)
        {
            _used += read;
            if (_used == _bytes.Length) Array.Resize(ref _bytes, _bytes.Length * 2);
        }
    }
}
