namespace Wsr.Engineer.Words;

/// <summary>
/// How long a sentence takes to say, before there is any sound. Starts with what is usual and learns the pace of the voice from real
/// clips. English is counted in words, Portuguese and Spanish in syllables.
/// </summary>
public sealed class SpeakingTime(Language language)
{
    private const float SecondsPerWord = 0.42f, SecondsPerSyllable = 0.18f;
    private const string Vowels = "aeiouyáàâãéêíóôõúü";
    private float _pace = 1;
    private int _learned;

    public float Seconds(string text) => _pace * Usual(text);

    /// <summary>A clip of this text really had this length.</summary>
    public void Learn(string text, float seconds)
    {
        if (Usual(text) is not (> 0.5f and var usual)) return;
        _learned = Math.Min(_learned + 1, 20);
        _pace += (Math.Clamp(seconds / usual, 0.5f, 2) - _pace) / (_learned + 1);
    }

    /// <summary>A clip far from the usual length has lost words or invented some.</summary>
    public bool IsPlausible(string text, float seconds) => seconds > 0.6f * Seconds(text) && seconds < (1.6f * Seconds(text)) + 0.5f;

    private float Usual(string text)
    {
        var count = 0;
        var before = ' ';
        foreach (var raw in text)
        {
            var letter = char.ToLowerInvariant(raw);
            if (language == Language.English ? char.IsLetterOrDigit(letter) && !char.IsLetterOrDigit(before) && before != '\'' : IsNewSyllable(before, letter)) count++;
            before = letter;
        }
        return count * (language == Language.English ? SecondsPerWord : SecondsPerSyllable);
    }

    /// <summary>A vowel starts a syllable, unless it glides on from the one before: "ei", "ão", "ia" are one, "ea" and "aí" are two.</summary>
    private static bool IsNewSyllable(char before, char letter)
    {
        if (!Vowels.Contains(letter, StringComparison.Ordinal)) return char.IsAsciiDigit(letter);
        if (!Vowels.Contains(before, StringComparison.Ordinal)) return true;
        return letter is 'í' or 'ú' || (Strong(before) && Strong(letter) && before is not ('ã' or 'õ'));
        static bool Strong(char vowel) => "aeoáàâéêóô".Contains(vowel, StringComparison.Ordinal);
    }
}
