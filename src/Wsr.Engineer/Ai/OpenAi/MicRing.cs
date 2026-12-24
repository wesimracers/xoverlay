namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// The last twenty seconds of the microphone. The audio thread writes and never waits; the conversation reads where it
/// likes, so what was said while the connection was being built, or was lost with one, can be sent again.
/// </summary>
internal sealed class MicRing
{
    private const int Block = 1 << 16, Size = 16 * Block;
    /// <summary>Made when they are needed. In one piece of a megabyte every few talks would cost a full clean-up of the memory.</summary>
    private readonly byte[]?[] _blocks = new byte[Size / Block][];
    private long _head;

    /// <summary>All bytes ever written. A place in the sound stays the same place for ever.</summary>
    public long Head => Volatile.Read(ref _head);

    public void Write(ReadOnlySpan<byte> sound)
    {
        var head = _head;
        for (sound = sound[..(sound.Length & ~1)]; sound.Length > 0;)
        {
            var part = sound[..Math.Min(sound.Length, Block - (int)(head % Block))];
            part.CopyTo((_blocks[head / Block % _blocks.Length] ??= new byte[Block]).AsSpan((int)(head % Block)));
            sound = sound[part.Length..];
            head += part.Length;
        }
        Volatile.Write(ref _head, head);
    }

    /// <summary>The place itself, or the first later one that is still there and stays for a while.</summary>
    public long Oldest(long place) => Math.Max(place, Head - (Size * 9 / 10));

    /// <param name="from">See <see cref="Oldest"/>.</param>
    public void Read(long from, Span<byte> sound)
    {
        while (sound.Length > 0)
        {
            var part = sound[..Math.Min(sound.Length, Block - (int)(from % Block))];
            _blocks[from / Block % _blocks.Length].AsSpan((int)(from % Block), part.Length).CopyTo(part);
            sound = sound[part.Length..];
            from += part.Length;
        }
    }
}
