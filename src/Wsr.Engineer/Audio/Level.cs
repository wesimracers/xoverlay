namespace Wsr.Engineer.Audio;

/// <summary>How loud sound is. Decibels count down from 0, the loudest a file can hold.</summary>
public static class Level
{
    /// <summary>Below this nobody speaks: -48 dB.</summary>
    private const int Quiet = 130;

    /// <summary>The largest swing, 0 to 32768.</summary>
    public static int Peak(ReadOnlySpan<short> sound)
    {
        var peak = 0;
        foreach (var sample in sound) peak = Math.Max(peak, Math.Abs((int)sample));
        return peak;
    }

    public static double Decibels(double swing) => 20 * Math.Log10(Math.Max(swing, 0.5) / 32768);

    /// <summary>Average loudness of speech without its pauses, in decibels.</summary>
    public static double Speech(ReadOnlySpan<short> sound, int sampleRate)
    {
        var (sum, count, part) = (0.0, 0, sampleRate / 50);
        for (var at = 0; at + part <= sound.Length; at += part)
        {
            var power = 0.0;
            foreach (var sample in sound.Slice(at, part)) power += (double)sample * sample;
            power /= part;
            if (power < Quiet * Quiet) continue;
            sum += power;
            count++;
        }
        return Decibels(count == 0 ? 0 : Math.Sqrt(sum / count));
    }

    /// <summary>Cuts the silence off both ends, so that sentences follow each other without waiting. Empty when nobody speaks.</summary>
    public static ReadOnlySpan<short> Trim(ReadOnlySpan<short> sound, int sampleRate)
    {
        var (first, last) = (-1, 0);
        for (var i = 0; i < sound.Length; i++)
        {
            if (Math.Abs((int)sound[i]) < Quiet) continue;
            if (first < 0) first = i;
            last = i;
        }
        if (first < 0) return default;
        // Soft sounds like "f" begin before and fade out after the loud part.
        return sound[Math.Max(0, first - (sampleRate * 3 / 100))..Math.Min(sound.Length, last + (sampleRate * 8 / 100))];
    }
}
