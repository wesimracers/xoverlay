namespace Wsr.Core.Clips;

/// <summary>A picture or a moment of sound as the encoder has made it.</summary>
/// <param name="Time">In units of 100 nanoseconds, on the same clock for both.</param>
/// <param name="IsKey">A film can begin with it: it needs no picture before.</param>
public readonly record struct ClipPiece(ReadOnlyMemory<byte> Data, long Time, bool IsKey);

/// <summary>
/// The last seconds of a film. All of it lies in one piece of memory that is taken once and never grows, whatever the encoder does: what is older goes, and it always begins with a picture that stands for itself. While it is saved nothing
/// of it is overwritten, and there is room beside it for the seconds that this may take.
/// </summary>
/// <param name="seconds">So many are there at least, as soon as they have passed.</param>
/// <param name="room">Bytes.</param>
public sealed class ClipRing(double seconds, int room)
{
    private const long Second = 10_000_000;
    private readonly record struct Entry(int From, int Length, long Time, bool IsSound, bool IsKey);
    private readonly Lock _gate = new();
    private readonly byte[] _memory = GC.AllocateUninitializedArray<byte>(room);
    /// <summary>In the order in which they came.</summary>
    private readonly Queue<Entry> _entries = new();
    /// <summary>When the pictures that can begin a film were taken, the oldest first.</summary>
    private readonly Queue<long> _keys = new();
    private int _end;
    private long _newest;
    private bool _isHeld, _isBroken;

    /// <summary>Of film that is there now.</summary>
    public double Seconds
    {
        get
        {
            lock (_gate) return _keys.Count == 0 ? 0 : (double)(_newest - _keys.Peek()) / Second;
        }
    }

    public void AddPicture(ReadOnlySpan<byte> data, long time, bool isKey)
    {
        lock (_gate)
        {
            // Nobody could show it without the one it builds on.
            if ((_keys.Count == 0 || _isBroken) && !isKey) return;
            _isBroken = !Add(data, time, isSound: false, isKey);
            if (_isBroken) return;
            _newest = time;
            if (isKey) _keys.Enqueue(time);
            while (!_isHeld && _keys.Count > 1 && _newest - _keys.ElementAt(1) >= seconds * Second) DropOldest();
        }
    }

    public void AddSound(ReadOnlySpan<byte> data, long time)
    {
        lock (_gate)
            if (_keys.Count > 0) Add(data, time, isSound: true, isKey: false);
    }

    private bool Add(ReadOnlySpan<byte> data, long time, bool isSound, bool isKey)
    {
        int place;
        while ((place = PlaceFor(data.Length)) < 0)
        {
            // Somebody still reads it, or it would not even fit alone.
            if (_isHeld || _entries.Count == 0) return false;
            DropOldest();
            // The picture that this one builds on has just gone.
            if (_keys.Count == 0 && !isKey) return false;
        }
        data.CopyTo(_memory.AsSpan(place));
        _entries.Enqueue(new Entry(place, data.Length, time, isSound, isKey));
        _end = place + data.Length;
        return true;
    }

    /// <summary>Behind the newest one, or at the beginning again when the end is reached. Below zero = nowhere.</summary>
    private int PlaceFor(int length)
    {
        if (_entries.Count == 0) return length <= _memory.Length ? 0 : -1;
        var begin = _entries.Peek().From;
        if (_end <= begin) return length < begin - _end ? _end : -1;
        return length <= _memory.Length - _end ? _end : length < begin ? 0 : -1;
    }

    /// <summary>All before the second picture that can begin a film.</summary>
    private void DropOldest()
    {
        _entries.Dequeue();
        while (_entries.Count > 0 && !_entries.Peek().IsKey) _entries.Dequeue();
        _keys.TryDequeue(out _);
    }

    /// <summary>The film as it is now. It stays as it is until <see cref="LetGo"/>, and the ring goes on.</summary>
    /// <returns>Null when there is none yet, or when somebody still has the last one.</returns>
    public (IReadOnlyList<ClipPiece> Pictures, IReadOnlyList<ClipPiece> Sound)? Hold()
    {
        lock (_gate)
        {
            if (_isHeld || _keys.Count == 0) return null;
            _isHeld = true;
            return ([.. PiecesOf(isSound: false)], [.. PiecesOf(isSound: true)]);
        }
    }

    private IEnumerable<ClipPiece> PiecesOf(bool isSound) => _entries.Where(entry => entry.IsSound == isSound).Select(entry => new ClipPiece(_memory.AsMemory(entry.From, entry.Length), entry.Time, entry.IsKey));

    public void LetGo()
    {
        lock (_gate) _isHeld = false;
    }
}
