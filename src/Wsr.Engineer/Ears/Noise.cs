using System.Runtime.InteropServices;

namespace Wsr.Engineer.Ears;

/// <summary>
/// Noise is no sentence. Out of an engine, a click or nothing at all the recogniser makes a word now and then: "Yeah.", "Okay.", "Thank you."
/// Any of them could answer a question of the engineer or tell him that a call was heard. So a press without a voice in it is not even
/// listened to, and what may be invented is believed only when it was heard clearly. Then he asks again, which costs the driver less.
/// <para>Measured with 2,408 presses in which only real recorded noises are to be heard, from a dog to an engine: 293 became words and 96 of those are left, most of them "Okay",
/// "Thank you" and "Ah", and five a yes or a no. Of 664 spoken sentences 3 have to be said again, and of 824 people who say a single "yes" or "no" 15. The former ears had 17
/// left, and 27 people had to say it again.</para>
/// </summary>
public static class Noise
{
    /// <summary>What noises turn into, and a "nope" or a "pior" that was not understood. A real one is heard much more clearly.</summary>
    private static readonly HashSet<string> Invented = [.. "yeah yep yup sure alright all right uh um mm mmm mhm hm hmm mm-hmm mm-mm uh-huh huh oh ah ahhh ha sh okay ok thank you well wait wow whoa yahoo hello what it is it's but i'm a h o t th w u m p".Split(' '),
        .. "gracias muchas obrigado obrigada valeu thanks né oi ay ai hola tipo e aí woo hey so bye tchau voilà ow brilliant beautiful cool bro yo wee puff eh opa hã".Split(' ')];

    /// <summary>A dog and a cough become one now and then. To take that for his answer does more harm than to ask once more. The former ears are right with less certainty: they would
    /// have lost every second answer.</summary>
    private static readonly HashSet<string> Answers = [.. "yes no nope sim não sí".Split(' ')];

    private const float ClearEnough = 0.5f, ClearAnswer = 0.8f, BeyondDoubt = 0.85f;
    /// <summary>English, Portuguese and Spanish need no letter behind this one.</summary>
    private const char LastOfOurs = '\u0250';
    /// <summary>For something that cannot be taken back.</summary>
    private const float SureEnough = 0.7f;

    /// <summary>A voice rises above what was there before it, and be it for one short word. An engine that runs, a hiss or a silent microphone does not.</summary>
    /// <param name="pcm">Everything since the button went down, <see cref="LocalEars.Rate"/>.</param>
    public static bool MayBeSpeech(ReadOnlySpan<byte> pcm)
    {
        const int shortestWord = 3;
        // Twice as much swing, 6 dB.
        const double rise = 2;
        var parts = Loudness(MemoryMarshal.Cast<byte, short>(pcm));
        if (parts.Length == 0) return false;
        var background = Math.Max(1, parts.Order().ElementAt(parts.Length * 15 / 100));
        return parts.Count(loudness => loudness > background * rise) >= shortestWord;
    }

    /// <summary>The average swing in every 20 ms. Around their middle: the silence of some microphones is not zero, and that is not loud.</summary>
    private static double[] Loudness(ReadOnlySpan<short> sound)
    {
        const int part = LocalEars.Rate / 50;
        var parts = new double[sound.Length / part];
        for (var i = 0; i < parts.Length; i++)
        {
            var (sum, squares) = (0.0, 0.0);
            foreach (var sample in sound.Slice(i * part, part)) (sum, squares) = (sum + sample, squares + ((double)sample * sample));
            parts[i] = Math.Sqrt(Math.Max(0, squares - (sum * sum / part)) / part);
        }
        return parts;
    }

    /// <summary>
    /// The library keeps all the memory that its longest sound has needed, and a minute in one piece takes more than a gigabyte. So a long one
    /// is heard in parts, and each ends where it is quietest: there somebody takes a breath, and no word is torn.
    /// </summary>
    /// <param name="sound">Samples, <see cref="LocalEars.Rate"/>.</param>
    public static IEnumerable<Range> PartsOf(float[] sound)
    {
        const int longest = LocalEars.Rate * 8, breath = LocalEars.Rate / 5, step = breath / 10, leastLeft = LocalEars.Rate / 2;
        var from = 0;
        while (sound.Length - from > longest)
        {
            var begin = from;
            var quietest = Enumerable.Range(0, (longest / 2 - leastLeft) / step).Select(i => begin + (longest / 2) + (i * step)).MinBy(at => sound.AsSpan(at, breath).ToArray().Sum(sample => sample * sample));
            from = quietest + (breath / 2);
            yield return begin..from;
        }
        yield return from..sound.Length;
    }

    /// <summary>0 to 1: how likely the pieces of all words are together.</summary>
    /// <param name="likely">Of each piece.</param>
    public static float CertaintyOf(ReadOnlySpan<float> likely)
    {
        var sum = 0f;
        foreach (var one in likely) sum += MathF.Log(Math.Max(one, 0.0001f));
        return likely.Length == 0 ? 0 : MathF.Exp(sum / likely.Length);
    }

    /// <summary>
    /// Clear enough for something that cannot be taken back. What only makes sense with other words than those that were heard is a good guess, and no more. Ears that do not
    /// say how sure they are count as sure.
    /// </summary>
    /// <param name="asHeard">Empty = the text is as it was heard.</param>
    public static bool IsSure(string text, string asHeard, float certainty) => float.IsNaN(certainty) || (certainty >= SureEnough && asHeard.Length == 0 && !MayBeAnything(text));

    /// <summary>It is better to ask again than to believe this. A sigh and an engine become a Japanese "yes" too, and that nobody here has said.</summary>
    public static bool IsInvented(string text, float certainty, bool isFormer = false) =>
        certainty < (MayBeAnything(text) ? BeyondDoubt : !isFormer && WordsOf(text).All(Answers.Contains) ? ClearAnswer : ClearEnough) || (text.Any(char.IsLetter) && !text.Any(letter => char.IsLetter(letter) && letter < LastOfOurs));

    /// <summary>Such a word is written for noises and for other short words too, and then as if it were certain: of 66 times "no" from a synthetic voice four became "Yeah.".</summary>
    public static bool MayBeAnything(string text) => WordsOf(text).All(Invented.Contains);

    private static IEnumerable<string> WordsOf(string text) =>
        text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => word.Trim('.', ',', '!', '?', '\u2026', '\u00BF', '\u00A1').ToLowerInvariant());
}
