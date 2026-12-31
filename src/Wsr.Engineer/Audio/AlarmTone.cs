using System.Runtime.InteropServices;

namespace Wsr.Engineer.Audio;

/// <summary>Three short double knocks, high and low: like no sound of a car, and over in a second.</summary>
public static class AlarmTone
{
    public const int Rate = 24_000;

    /// <summary>16 bit, mono. A little silence comes first, because many headsets swallow the beginning.</summary>
    public static byte[] Make()
    {
        const double wakes = 0.12, tone = 0.085, pause = 0.075, high = 1480, low = 988, edge = 0.006, loud = 0.8;
        var samples = new short[(int)(Rate * (wakes + (3 * ((2 * tone) + pause))))];
        for (var i = 0; i < 6; i++)
        {
            var (from, pitch) = ((int)(Rate * (wakes + (i / 2 * ((2 * tone) + pause)) + (i % 2 * tone))), i % 2 == 0 ? high : low);
            for (var at = 0; at < (int)(Rate * tone); at++)
            {
                var time = at / (double)Rate;
                // Without soft edges every tone would crack. The second, quieter tone above it goes through the noise of an engine.
                var shape = Math.Min(1, Math.Min(time, tone - time) / edge);
                samples[from + at] = (short)(short.MaxValue * loud * shape * ((0.75 * Math.Sin(Math.Tau * pitch * time)) + (0.25 * Math.Sin(Math.Tau * 2 * pitch * time))));
            }
        }
        return MemoryMarshal.AsBytes(samples.AsSpan()).ToArray();
    }
}
