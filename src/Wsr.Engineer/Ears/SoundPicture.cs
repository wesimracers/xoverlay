namespace Wsr.Engineer.Ears;

/// <summary>
/// What a recogniser gets to see of a sound: how strong each of 128 bands of pitch is, a hundred times a second, measured against its own average, so that a whisper looks
/// like a shout. The numbers are those with which the model was trained, and with any other it understands less.
/// </summary>
internal static class SoundPicture
{
    public const int Bands = 128;
    private const int Rate = LocalEars.Rate, Step = Rate / 100, Window = Rate / 40, Size = 512, Bins = (Size / 2) + 1;
    /// <summary>High tones are weak in every voice. This lifts them.</summary>
    private const double Lift = 0.97;
    /// <summary>So quiet is silence.</summary>
    private static readonly double Nothing = Math.Pow(2, -24);
    /// <summary>A piece of sound fades in and out, or its edges would be heard as clicks.</summary>
    private static readonly double[] Fade = [.. Enumerable.Range(0, Window).Select(i => 0.5 - (0.5 * Math.Cos(2 * Math.PI * i / (Window - 1))))];
    /// <summary>For every band the first bin that belongs to it, and how much each of its bins counts.</summary>
    private static readonly (int From, double[] Weights)[] Filters = MakeFilters();

    /// <summary>All values of the first band, then all of the second and so on.</summary>
    /// <param name="sound">Samples from -1 to 1, <see cref="LocalEars.Rate"/>.</param>
    public static float[] Of(ReadOnlySpan<float> sound, out int steps)
    {
        steps = Math.Max(1, sound.Length / Step);
        var picture = new double[Bands, steps];
        Span<double> real = stackalloc double[Size], imaginary = stackalloc double[Size];
        for (var step = 0; step < steps; step++)
        {
            real.Clear();
            imaginary.Clear();
            for (var i = 0; i < Window; i++)
            {
                var at = (step * Step) - (Window / 2) + i;
                if (at >= 0 && at < sound.Length) real[i + ((Size - Window) / 2)] = Fade[i] * (sound[at] - (at > 0 ? Lift * sound[at - 1] : 0));
            }
            Turn(real, imaginary);
            for (var band = 0; band < Bands; band++)
            {
                var (from, weights) = Filters[band];
                var sum = 0.0;
                for (var i = 0; i < weights.Length; i++) sum += weights[i] * ((real[from + i] * real[from + i]) + (imaginary[from + i] * imaginary[from + i]));
                picture[band, step] = Math.Log(sum + Nothing);
            }
        }
        var level = new float[Bands * steps];
        for (var band = 0; band < Bands; band++)
        {
            var (sum, squares) = (0.0, 0.0);
            for (var step = 0; step < steps; step++) sum += picture[band, step];
            var average = sum / steps;
            for (var step = 0; step < steps; step++) squares += Math.Pow(picture[band, step] - average, 2);
            var spread = Math.Sqrt(squares / Math.Max(1, steps - 1)) + 1e-5;
            for (var step = 0; step < steps; step++) level[(band * steps) + step] = (float)((picture[band, step] - average) / spread);
        }
        return level;
    }

    /// <summary>From a piece of sound to the strength of its tones, the fast Fourier transform.</summary>
    private static void Turn(Span<double> real, Span<double> imaginary)
    {
        for (int i = 1, j = 0; i < Size; i++)
        {
            var bit = Size / 2;
            for (; (j & bit) != 0; bit /= 2) j ^= bit;
            j |= bit;
            if (i < j) (real[i], real[j]) = (real[j], real[i]);
        }
        for (var length = 2; length <= Size; length *= 2)
        {
            var (sine, cosine) = Math.SinCos(-2 * Math.PI / length);
            for (var start = 0; start < Size; start += length)
            {
                var (x, y) = (1.0, 0.0);
                for (var i = start; i < start + (length / 2); i++)
                {
                    var other = i + (length / 2);
                    var (a, b) = ((real[other] * x) - (imaginary[other] * y), (real[other] * y) + (imaginary[other] * x));
                    (real[other], imaginary[other]) = (real[i] - a, imaginary[i] - b);
                    (real[i], imaginary[i]) = (real[i] + a, imaginary[i] + b);
                    (x, y) = ((x * cosine) - (y * sine), (x * sine) + (y * cosine));
                }
            }
        }
    }

    /// <summary>Bands as an ear has them: narrow for low tones, wider and wider above 1,000 Hz. Each reaches from the middle of the one before to the middle of the next.</summary>
    private static (int, double[])[] MakeFilters()
    {
        const double linear = 200.0 / 3, bend = 1000, bendAt = bend / linear;
        var growth = Math.Log(6.4) / 27;
        var last = bendAt + (Math.Log(Rate / 2 / bend) / growth);
        var edges = Enumerable.Range(0, Bands + 2).Select(i => last * i / (Bands + 1)).Select(mel => mel < bendAt ? mel * linear : bend * Math.Exp((mel - bendAt) * growth)).ToArray();
        return [.. Enumerable.Range(0, Bands).Select(band =>
        {
            var (low, middle, high) = (edges[band], edges[band + 1], edges[band + 2]);
            var weights = Enumerable.Range(0, Bins).Select(bin => (double)bin * Rate / Size).Select(tone => Math.Max(0, Math.Min((tone - low) / (middle - low), (high - tone) / (high - middle))) * 2 / (high - low)).ToArray();
            var from = Array.FindIndex(weights, weight => weight > 0);
            return from < 0 ? (0, []) : (from, weights[from..(Array.FindLastIndex(weights, weight => weight > 0) + 1)]);
        })];
    }
}
