using Wsr.Core.Model;

namespace Wsr.Core.Games.RFactor2;

/// <summary>
/// Who drives beside the player. The engine does not say it, but it gives the exact position of every car, so this is
/// measured from bumper to bumper and from door to door.
/// </summary>
internal sealed class Neighbours
{
    /// <summary>Metres sideways within which a car counts, the gap lengthwise at which one that was beside us is so no more, and the gap to one that can have knocked us.</summary>
    private const float Reach = 3, LetGo = 0.5f, TouchGap = 0.7f;
    /// <summary>Slower than this, or with a car standing across the track, the word "beside" helps nobody.</summary>
    private const float SlowestSpeed = 10, LargestAngle = MathF.PI / 3;
    /// <summary>More cars than fit around the player, also on the grid.</summary>
    private readonly (Grid.Entry Car, float Length, float Width)[] _near = new (Grid.Entry, float, float)[32];
    private float _x, _z, _forwardX, _forwardZ, _length, _width, _heading;
    private double _clock;
    /// <summary>Metres to the closest and the farthest car beside us, on each side; 0 = nobody.</summary>
    private (float Closest, float Farthest) _left, _right;

    /// <summary>Cars worth looking at until the timing table is read again.</summary>
    public int Count { get; private set; }

    public Grid.Entry this[int i] => _near[i].Car;

    /// <summary>A car so close that a knock now was with it.</summary>
    public Grid.Entry? Touching { get; private set; }

    public void Clear() => (Count, Touching) = (0, null);

    public void Add(Grid.Entry car, (float Length, float Width) size)
    {
        if (Count < _near.Length) _near[Count++] = (car, size.Length, size.Width);
    }

    /// <summary>Where the player's car is now.</summary>
    public void Begin(ReadOnlySpan<byte> mine, (float Length, float Width) size)
    {
        ((_length, _width), _heading, _clock) = (size, OwnCar.HeadingOf(mine), Raw.Double(mine, CarAt.Clock));
        (_x, _z) = Middle(mine);
        (_forwardX, _forwardZ) = (MathF.Sin(_heading), MathF.Cos(_heading));
        (_left, _right, Touching) = (default, default, null);
    }

    /// <summary>Compares one of the cars around with the player's.</summary>
    public void Look(int i, ReadOnlySpan<byte> instruments)
    {
        var (car, length, width) = _near[i];
        var (x, z) = Middle(instruments);
        var (ahead, right) = (((x - _x) * _forwardX) + ((z - _z) * _forwardZ), ((x - _x) * _forwardZ) - ((z - _z) * _forwardX));
        var angle = OwnCar.HeadingOf(instruments) - _heading;
        var (along, across) = (MathF.Cos(angle), MathF.Abs(MathF.Sin(angle)));
        var lengthwise = MathF.Abs(ahead) - ((_length + (length * MathF.Abs(along)) + (width * across)) / 2);
        var sideways = MathF.Abs(right) - ((_width + (length * across) + (width * MathF.Abs(along))) / 2);
        if (lengthwise < TouchGap && sideways < TouchGap) Touching = car;
        car.Beside = along > MathF.Cos(LargestAngle) && sideways < Reach && lengthwise < (car.Beside ? LetGo : 0);
        if (!car.Beside) return;
        ref var side = ref right < 0 ? ref _left : ref _right;
        side = side.Farthest == 0 ? (MathF.Abs(right), MathF.Abs(right)) : (Math.Min(side.Closest, MathF.Abs(right)), Math.Max(side.Farthest, MathF.Abs(right)));
    }

    public SideBySide Result(float speed)
    {
        if (!(speed >= SlowestSpeed)) return SideBySide.Unknown;
        if (_left.Farthest > 0 && _right.Farthest > 0) return SideBySide.Both;
        // Two on one side only when the second one is a car's width further out.
        if (_left.Farthest > 0) return _left.Farthest - _left.Closest > _width ? SideBySide.TwoLeft : SideBySide.Left;
        if (_right.Farthest > 0) return _right.Farthest - _right.Closest > _width ? SideBySide.TwoRight : SideBySide.Right;
        return SideBySide.Clear;
    }

    /// <summary>
    /// Middle of the bodywork at the moment of the player's row: the others are up to 12 ms apart, a metre at full speed. The
    /// position in the table is the centre of gravity.
    /// </summary>
    private (float X, float Z) Middle(ReadOnlySpan<byte> car)
    {
        var late = _clock - Raw.Double(car, CarAt.Clock);
        if (Math.Abs(late) > 0.25) late = 0;
        var (x, z) = (Raw.Double(car, CarAt.Position), Raw.Double(car, CarAt.Position + 16));
        for (var axis = 0; axis < 3; axis++)
        {
            var shift = Raw.Single(car, CarAt.Middle + (axis * 4)) + (Raw.Double(car, CarAt.Speed + (axis * 8)) * late);
            x += Raw.Double(car, CarAt.Axes + (axis * 8)) * shift;
            z += Raw.Double(car, CarAt.Axes + 48 + (axis * 8)) * shift;
        }
        return ((float)x, (float)z);
    }

    /// <summary>Length and width in metres. By class: the cars of a class differ by less than the margin of the whole question.</summary>
    public static (float Length, float Width) SizeOf(string className) => className switch
    {
        _ when className.Contains("Hyper", StringComparison.OrdinalIgnoreCase) => (5.1f, 2),
        _ when className.Contains("LMP2", StringComparison.OrdinalIgnoreCase) => (4.75f, 1.9f),
        _ when className.Contains("LMP3", StringComparison.OrdinalIgnoreCase) => (4.65f, 1.9f),
        _ when className.Contains("GT", StringComparison.OrdinalIgnoreCase) => (4.75f, 2.05f),
        _ => (4.6f, 1.9f),
    };
}
