namespace Wsr.Engineer.Ears;

/// <summary>Noise is no sentence.</summary>
public static class Noise
{
    public static bool MayBeSpeech(ReadOnlySpan<byte> pcm) => pcm.Length > 0;
    public static bool IsInvented(string text, float certainty) => false;
    public static float CertaintyOf(ReadOnlySpan<float> likely) => 1;
}
