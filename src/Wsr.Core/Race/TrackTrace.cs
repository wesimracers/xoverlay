using System.Buffers;

namespace Wsr.Core.Race;

/// <summary>What else was true at a moment of the trace.</summary>
[Flags]
internal enum TraceMarks : ushort
{
    None = 0,
    /// <summary>Readings are missing before this one, or the car was moved.</summary>
    Gap = 1 << 0,
    Pits = 1 << 1,
    OffTrack = 1 << 2,
    Kerb = 1 << 3,
    /// <summary>Another car is close enough to change the line.</summary>
    Traffic = 1 << 4,
    /// <summary>A car ahead takes the wind away: the speed says nothing about the own car.</summary>
    Tow = 1 << 5,
    /// <summary>A car is right in front of him or beside him, or a yellow flag is out.</summary>
    HeldUp = 1 << 6,
}

/// <summary>The player's car at one moment. Units and signs as in <see cref="Model.PlayerSample"/>.</summary>
internal struct TraceSample
{
    /// <summary>Session time.</summary>
    public double Time;
    /// <summary>Lap fraction.</summary>
    public float Place;
    public float Speed, Forward, Side, Yaw, Heading, Pitch, Steering, Throttle, Brake;
    public sbyte Gear;
    /// <summary>See <see cref="TrackModel.Load"/>.</summary>
    public byte Load;
    public TraceMarks Marks;

    public readonly bool Is(TraceMarks mark) => (Marks & mark) != 0;
}

/// <summary>
/// The last minutes of the player's car, at most 80 readings per second. Whoever wants to look at a whole lap borrows a copy
/// and does so in the background. Every sample has a number, counted up from 0 within a session.
/// </summary>
internal sealed class TrackTrace
{
    /// <summary>Seconds between two samples: closer is too much, farther apart is a hole.</summary>
    private const double Closest = 0.0125, Farthest = 0.5;
    /// <summary>Two laps of two minutes fit into the first ring: then nothing has to grow while the driver races.</summary>
    private const int Smallest = 1 << 14, Largest = 1 << 16;
    private TraceSample[] _ring = [];
    private bool _broken = true;

    /// <summary>The number of the next sample.</summary>
    public long Count { get; private set; }

    /// <summary>Samples from this number on are still needed: rather than overwrite them the ring grows.</summary>
    public long Keep { get; set; }

    /// <summary>The oldest sample that is still there.</summary>
    public long First => Math.Max(0, Count - _ring.Length);

    public ref readonly TraceSample this[long number] => ref _ring[(int)(number & (_ring.Length - 1))];

    public ref readonly TraceSample Last => ref this[Count - 1];

    public void Reset() => (Count, Keep, _broken) = (0, 0, true);

    /// <summary>The next sample does not belong to the ones before.</summary>
    public void Break() => _broken = true;

    /// <returns>False when the sample was left out: too soon after the last one, or the game's clock stands still.</returns>
    public bool Add(TraceSample sample, float lapMetres)
    {
        if (Count > 0 && !_broken)
        {
            var passed = sample.Time - Last.Time;
            if (passed is >= 0 and < Closest) return false;
            var moved = LapPlace.Apart(Last.Place, sample.Place) * lapMetres;
            var stands = sample.Speed < 0.3f && Last.Speed < 0.3f;
            // Between the line of the distance and the line of the clock LMU lets the car wait at the end of the lap.
            if (moved == 0 && !stands && passed is > 0 and <= Farthest) return false;
            _broken = passed < 0 || (passed > Farthest && !stands) || moved > (Math.Max(sample.Speed, Last.Speed) * passed * 1.2) + 5;
            // A car that stands needs only two samples: since when, and until when. Where it was put down it also began to stand.
            if (stands && !_broken && !Last.Is(TraceMarks.Gap) && Count - 1 > First && this[Count - 2].Speed < 0.3f) Count--;
        }
        if (_broken) sample.Marks |= TraceMarks.Gap;
        _broken = false;
        if (Count - Keep >= _ring.Length && _ring.Length < Largest) Grow();
        _ring[(int)(Count++ & (_ring.Length - 1))] = sample;
        return true;
    }

    /// <summary>With the first sample, and once more where the lap is long.</summary>
    private void Grow()
    {
        var larger = new TraceSample[Math.Max(Smallest, _ring.Length * 2)];
        for (var number = First; number < Count; number++) larger[(int)(number & (larger.Length - 1))] = this[number];
        _ring = larger;
    }

    /// <summary>
    /// A copy for the background, empty when a part of it has already been overwritten. It must be given back: half a megabyte of
    /// garbage on every lap would now and then make all threads of the app stand still for some milliseconds.
    /// </summary>
    public ArraySegment<TraceSample> Borrow(long from, long until)
    {
        if (from < First || until > Count || until <= from) return ArraySegment<TraceSample>.Empty;
        var copy = Rent((int)(until - from));
        var start = (int)(from & (_ring.Length - 1));
        var first = Math.Min(copy.Count, _ring.Length - start);
        _ring.AsSpan(start, first).CopyTo(copy);
        _ring.AsSpan(0, copy.Count - first).CopyTo(copy.AsSpan(first));
        return copy;
    }

    public static ArraySegment<TraceSample> Rent(int count) => new(ArrayPool<TraceSample>.Shared.Rent(count), 0, count);

    public static void GiveBack(ArraySegment<TraceSample> copy)
    {
        if (copy.Array is { Length: > 0 } array) ArrayPool<TraceSample>.Shared.Return(array);
    }
}
