using System.Runtime.InteropServices;
using System.Text;

namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>A text that shall be spoken.</summary>
/// <param name="Answer">To a question of the driver; otherwise the engineer speaks first.</param>
internal sealed record Wish(string Id, string Text, bool Answer)
{
    /// <summary>Without signs and capitals, to find them again in what was said.</summary>
    public string[] Words { get; } = LiveSpeech.WordsOf(Text);
    /// <summary>How long it will roughly take.</summary>
    public double Seconds { get; } = 0.3 + (Text.Length * 0.055);
}

/// <summary>
/// What GPT-Live is saying. The service sends sound all the time and marks neither the beginning nor the end of a speech,
/// so both are found here. Only sound that was asked for is let through: anything else is the rest of an interrupted
/// answer, or something the model made up.
/// </summary>
/// <param name="reading">Makes a clip: it must not end with a pause, and nobody is listening yet.</param>
/// <param name="emit">Takes sound, words and the end of a speech.</param>
internal sealed class LiveSpeech(bool reading, Action<LiveVoiceEvent> emit)
{
    /// <summary>Of full scale. Silence is zeros, speech is at least ten times louder than this.</summary>
    private const double Audible = 0.001;
    // In seconds.
    private const double Pause = 0.7, EndWhenAllIsSaid = 0.4, LongestBreath = 1.5, NothingArrives = 1.5, OldSpeechOver = 0.2, WithoutWords = 2.5;

    private readonly List<Wish> _wishes = [];
    private readonly List<byte[]> _pause = [];
    private readonly StringBuilder _said = new(), _early = new();
    private bool _open;
    private double _quiet, _wordless, _spoken, _lastSound, _lastLoud = double.NegativeInfinity;

    /// <summary>Something that was asked for is being spoken right now.</summary>
    public bool Running { get; private set; }

    /// <summary>This line also sends sound while the model says nothing. Then no sound at all means that the internet stands still.</summary>
    public bool SendsSilence { get; private set; }

    /// <summary>Not everything that was asked for has been spoken.</summary>
    public bool Owes => _wishes.Count > 0;

    /// <summary>Since when somebody is waiting: for the first sound, or for the next one after a pause.</summary>
    public double WaitingSince { get; private set; }

    /// <summary>The words of this answer so far. Still complete while its end is reported.</summary>
    public string Text => _said.ToString();

    /// <summary>The model is talking, wanted or not.</summary>
    public bool IsLoud(double now) => now - _lastLoud < Pause;

    public void NewLine() => (SendsSilence, _quiet) = (false, 0);

    public void Ask(Wish wish, double now)
    {
        _wishes.Add(wish);
        WaitingSince = now;
        OpenWhenQuiet(now);
    }

    public bool Withdraw(string id) => _wishes.RemoveAll(wish => wish.Id == id) > 0;

    /// <param name="sound">Null for pure silence.</param>
    /// <returns>False when this is no longer what was asked for and must be cut off.</returns>
    public bool Sound(byte[]? sound, int bytes, double now)
    {
        var seconds = bytes / (double)LiveLine.BytesPerSecond;
        _lastSound = now;
        if (sound is null || Loudness(sound) < Audible)
        {
            _quiet += seconds;
            SendsSilence |= _quiet >= 0.5;
            if (!Running) return true;
            // The driver gets a pause at once, or it would be twice as long.
            var silence = sound ?? new byte[bytes & ~1];
            if (reading) _pause.Add(silence);
            else emit(new LiveSound(silence));
            // A breath between two sentences is not the end, and the last word may still be on its way.
            if (_quiet >= LongestBreath || (_quiet >= EndWhenAllIsSaid && HasEverything)) End();
            return true;
        }
        OpenWhenQuiet(now);
        _lastLoud = now;
        if (_open)
        {
            if (Running) _spoken += _quiet;
            Running = true;
            TellEarly();
            foreach (var silence in _pause) emit(new LiveSound(silence));
            _pause.Clear();
            emit(new LiveSound(sound));
            _spoken += seconds;
            _wordless += seconds;
        }
        _quiet = 0;
        // A known fault of 1.2: after an interruption it makes something up, for up to eleven seconds and without any words.
        return _wordless <= WithoutWords && _spoken <= (_wishes.Sum(wish => wish.Seconds) * 1.6) + 4;
    }

    public void Words(string words, double now)
    {
        OpenWhenQuiet(now);
        if (!_open) return;
        _wordless = 0;
        // They can run ahead of their sound, or limp behind it. Both go with the next sound.
        if (Running) Tell(words);
        else _early.Append(words);
    }

    /// <summary>What only time can tell.</summary>
    public void Watch(double now)
    {
        // Words can also limp so far behind that they come after the end: then nothing is owed after all.
        if (Running ? now - _lastSound >= NothingArrives : Owes && _spoken > 0 && _early.Length > 0 && now - _lastLoud >= LongestBreath && Owed().Count == 0) End();
        OpenWhenQuiet(now);
        // The gate stays open for a moment after the last word, in case that was only a long breath.
        if (_open && !Owes && !Running && now - _lastLoud >= WithoutWords) Forget();
    }

    /// <summary>Whatever comes from now on is not wanted any more.</summary>
    public void Forget()
    {
        _wishes.Clear();
        _pause.Clear();
        _said.Clear();
        _early.Clear();
        (_open, Running, _wordless, _spoken) = (false, false, 0, 0);
    }

    /// <summary>
    /// The texts that were left out. The transcript writes numbers and names in its own way ("2.3" for "two point three"),
    /// so a text counts as spoken when half of its words were heard. For one that is all numbers, words that belong to no
    /// other text will do, but only when the model has talked long enough for everything.
    /// </summary>
    public List<Wish> Owed()
    {
        var heard = WordsOf($"{_said}{_early}").ToList();
        if (heard.Count == 0 && _spoken > 0) return [];
        var owed = _wishes.Where(wish => wish.Words.Count(heard.Remove) * 2 < wish.Words.Length).ToList();
        if (_spoken >= _wishes.Sum(wish => wish.Seconds) * 0.6) owed.RemoveAll(wish => heard.Count * 3 >= wish.Words.Length);
        return owed;
    }

    public static string[] WordsOf(string text) =>
        [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => string.Concat(word.Where(char.IsLetterOrDigit)).ToLowerInvariant()).Where(word => word.Length > 0)];

    private bool HasEverything => !Owes || (WordsOf(Text).LastOrDefault() == _wishes[^1].Words.LastOrDefault() && Owed().Count == 0);

    private void OpenWhenQuiet(double now) => _open |= Owes && (_quiet >= OldSpeechOver || (!SendsSilence && !IsLoud(now)));

    private void Tell(string words)
    {
        _said.Append(words);
        emit(new LiveSaid(words));
    }

    private void TellEarly()
    {
        if (_early.Length > 0) Tell(_early.ToString());
        _early.Clear();
    }

    private void End()
    {
        (Running, WaitingSince, _wordless) = (false, _lastLoud, 0);
        _pause.Clear();
        TellEarly();
        if (Owed().Count == 0)
        {
            _wishes.Clear();
            _spoken = 0;
        }
        emit(new LiveSilent());
        if (!Owes) _said.Clear();
    }

    private static double Loudness(ReadOnlySpan<byte> sound)
    {
        var samples = MemoryMarshal.Cast<byte, short>(sound);
        long sum = 0;
        foreach (var sample in samples) sum += sample * sample;
        return samples.Length == 0 ? 0 : Math.Sqrt((double)sum / samples.Length) / 32768;
    }
}
