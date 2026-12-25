using System.Runtime.InteropServices;

namespace Wsr.Engineer.Ears;

/// <summary>
/// Noise is no sentence. Out of an engine, a click or nothing at all the recogniser makes a word now and then: "Yeah.", "Okay.", "Thank you."
/// Any of them could answer a question of the engineer or tell him that a call was heard. So a press without a voice in it is not even
/// listened to, and what may be invented is believed only when it was heard clearly. Then he asks again, which costs the driver less.
/// <para>The limits are from 1,800 noises, of which 524 became words, and 1,467 spoken sentences, a third of them with an engine only 6 dB
/// below the voice: no noise is left, and of 1,033 sentences that are understood 8 have to be said again.</para>
/// </summary>
public static class Noise
{
    /// <summary>Everything that a noise has ever become, and its like in the other languages.</summary>
    private static readonly HashSet<string> Invented =
    [
        .. "yeah yes yep yup uh um er erm mm mhm hm hmm mm-hmm uh-huh huh oh ah eh ha hey whoa wow okay ok thank thanks you well so but and the a an it it's its that that's is i i'm we who what wait no nope right t w h u th".Split(' '),
        .. "sim não obrigado obrigada tá é e o que sí si gracias vale claro bueno".Split(' '),
    ];

    private const float ClearEnough = 0.55f, BeyondDoubt = 0.85f;

    /// <summary>A voice rises above what was there before it, and be it for one short word. An engine that runs, a hiss or a silent microphone does not.</summary>
    /// <param name="pcm">Everything since the button went down, <see cref="LocalEars.Rate"/>.</param>
    public static bool MayBeSpeech(ReadOnlySpan<byte> pcm)
    {
        const int part = LocalEars.Rate / 50, shortestWord = 3;
        // Twice as much swing, 6 dB.
        const double rise = 2;
        var sound = MemoryMarshal.Cast<byte, short>(pcm);
        var parts = new double[sound.Length / part];
        for (var i = 0; i < parts.Length; i++)
        {
            foreach (var sample in sound.Slice(i * part, part)) parts[i] += (double)sample * sample;
            parts[i] = Math.Sqrt(parts[i] / part);
        }
        if (parts.Length == 0) return false;
        var background = Math.Max(1, parts.Order().ElementAt(parts.Length * 15 / 100));
        return parts.Count(loudness => loudness > background * rise) >= shortestWord;
    }

    /// <summary>0 to 1: how likely the pieces of all words are together.</summary>
    /// <param name="likely">Of each piece.</param>
    public static float CertaintyOf(ReadOnlySpan<float> likely)
    {
        var sum = 0f;
        foreach (var one in likely) sum += MathF.Log(Math.Max(one, 0.0001f));
        return likely.Length == 0 ? 0 : MathF.Exp(sum / likely.Length);
    }

    /// <summary>It is better to ask again than to believe this.</summary>
    public static bool IsInvented(string text, float certainty) =>
        certainty < (text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).All(word => Invented.Contains(word.Trim('.', ',', '!', '?', '\u2026', '\u00BF', '\u00A1').ToLowerInvariant())) ? BeyondDoubt : ClearEnough);
}
