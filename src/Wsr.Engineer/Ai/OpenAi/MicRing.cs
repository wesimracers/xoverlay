namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// The last twenty seconds of the microphone. The audio thread writes and never waits; the conversation reads where it
/// likes, so what was said while the connection was being built, or was lost with one, can be sent again. Takes no memory
/// before somebody talks.
/// </summary>
internal sealed class MicRing
{
    private const int Size = 1 << 20;
    private byte[] _sound = [];
    private long _head;

    /// <summary>All bytes ever written. A place in the sound stays the same place for ever.</summary>
    public long Head => Volatile.Read(ref _head);

    public void Write(ReadOnlySpan<byte> sound)
    {
        if (_sound.Length == 0) _sound = new byte[Size];
        sound = sound[..(sound.Length & ~1)];
        if (sound.Length > Size) sound = sound[^Size..];
        var at = (int)(_head % Size);
        var first = Math.Min(sound.Length, Size - at);
        sound[..first].CopyTo(_sound.AsSpan(at));
        sound[first..].CopyTo(_sound);
        Volatile.Write(ref _head, _head + sound.Length);
    }

    /// <summary>The place itself, or the first later one that is still there and stays for a while.</summary>
    public long Oldest(long place) => Math.Max(place, Head - (Size * 9 / 10));

    /// <param name="from">See <see cref="Oldest"/>.</param>
    public void Read(long from, Span<byte> sound)
    {
        var at = (int)(from % Size);
        var first = Math.Min(sound.Length, Size - at);
        _sound.AsSpan(at, first).CopyTo(sound);
        _sound.AsSpan(0, sound.Length - first).CopyTo(sound[first..]);
    }
}
