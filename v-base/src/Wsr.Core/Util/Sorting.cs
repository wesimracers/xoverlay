using System.Numerics;

// Not in Wsr.Core.Util: from here every "span.Sort()" of the app finds it before the one of .NET.
namespace Wsr;

/// <summary>
/// The Sort() of .NET makes an object with every call in the finished program, though not in the tests, and compares through it. A
/// race sorts laps and gaps some hundred times a second, so numbers have a way of their own that leaves nothing behind.
/// </summary>
public static class Sorting
{
    /// <summary>Ascending, and what is unknown (NaN) first, as in .NET. Made for some hundred values, not for thousands.</summary>
    public static void Sort<T>(this Span<T> values) where T : unmanaged, IBinaryNumber<T>
    {
        var step = 1;
        while (step < values.Length / 3) step = (step * 3) + 1;
        for (; step > 0; step /= 3)
        {
            for (var i = step; i < values.Length; i++)
            {
                var (value, to) = (values[i], i);
                for (; to >= step && (value < values[to - step] || (T.IsNaN(value) && !T.IsNaN(values[to - step]))); to -= step) values[to] = values[to - step];
                values[to] = value;
            }
        }
    }
}
