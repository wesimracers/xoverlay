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
/// so both are found here. The model is let through from the moment something was asked for until it has been said.
/// Anything else is the rest of an interrupted answer, or something the model made up.
/// </summary>
/// <param name="reading">Makes a clip: it must not end with a pause, and nobody is listening yet.</param>
/// <param name="emit">Takes sound, words and the end of a speech.</param>
internal sealed class LiveSpeech(bool reading, Action<LiveVoiceEvent> emit)
{
    /// <summary>Of full scale. Silence is zeros, speech is at least ten times louder than this.</summary>
    private const double Audible = 0.001;
    // In seconds.
    private const double Pause = 0.7, EndWhenAllIsSaid = 0.4, LongestBreath = 1.5, WithoutWords = 2.5;

    private readonly List<Wish> _wishes = [];
    private readonly List<byte[]> _pause = [];
    private readonly StringBuilder _said = new(), _early = new();
    private bool _open;
    private double _asked, _quiet, _wordless, _spoken, _lastSound, _lastLoud = double.NegativeInfinity;

    /// <summary>Something that was asked for is being heard and is not over yet.</summary>
    public bool Running { get; private set; }

    /// <summary>This line also sends sound while the model says nothing. Then no sound at all means that the internet stands still.</summary>
    public bool SendsSilence { get; private set; }

    /// <summary>Something was asked for, and its end was not reported yet.</summary>
    public bool Owes => _wishes.Count > 0;

    /// <summary>Since when nothing is heard although something was asked for.</summary>
    public double WaitingSince => Math.Max(_asked, _lastLoud);

    /// <summary>The words of this speech so far. Still complete while its end is reported.</summary>
    public string Text => _said.ToString();

    /// <summary>The model is talking, wanted or not.</summary>
    public bool IsLoud(double now) => now - _lastLoud < Pause;

    /// <summary>The model is talking although nobody has asked for it.</summary>
    public bool Babbles(double now) => !_open && IsLoud(now);

    /// <summary>A new line starts in silence and says everything from the beginning.</summary>
    public void NewLine()
    {
        _early.Clear();
        (SendsSilence, _quiet, _lastLoud) = (false, 0, double.NegativeInfinity);
    }

    public void Ask(Wish wish, double now)
    {
        // Late words of the speech before must not count for this one.
        if (!Owes && !Running) Forget();
        _wishes.Add(wish);
        (_open, _asked) = (true, now);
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
            var isBreath = _quiet < LongestBreath;
            _quiet += seconds;
            SendsSilence |= _quiet >= 0.5;
            if (!Running) return true;
            // The driver gets a breath at once, or it would be twice as long. A longer pause means that a text was left out.
            var silence = sound ?? new byte[bytes & ~1];
            if (reading) _pause.Add(silence);
            else if (isBreath) emit(new LiveSound(silence));
            // A breath between two sentences is not the end, and the last word may still be on its way.
            if (_quiet >= LongestBreath ? Owed().Count == 0 : _quiet >= EndWhenAllIsSaid && IsComplete) End();
            return true;
        }
        _lastLoud = now;
        if (_open)
        {
            if (Running && _quiet < LongestBreath) _spoken += _quiet;
            Running = true;
            TellEarly();
            foreach (var silence in _pause) emit(new LiveSound(silence));
            _pause.Clear();
            emit(new LiveSound(sound));
            _spoken += seconds;
            _wordless += seconds;
        }
        _quiet = 0;
        // A known fault of 1.2: it makes something up, for up to eleven seconds and without any words.
        return _wordless <= WithoutWords && _spoken <= (_wishes.Sum(wish => wish.Seconds) * 1.6) + 4;
    }

    public void Words(string words)
    {
        if (!_open) return;
        _wordless = 0;
        // They can run ahead of their sound, or limp behind it. Both go with the next sound.
        if (Running) Tell(words);
        else _early.Append(words);
    }

    /// <summary>What only time can tell: not every line sends sound while the model is silent.</summary>
    public void Watch(double now)
    {
        if (Running && now - _lastSound >= LongestBreath && Owed().Count == 0) End();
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
    /// The texts that were not heard: more than half of their words are missing. The transcript writes numbers and names in
    /// its own way, so one strange word in it may stand for three missing ones ("2.3" for "two point three"); a word of ours that
    /// was said once too often stands for nothing. When there is no transcript at all, the length has to do.
    /// </summary>
    public List<Wish> Owed()
    {
        if (_spoken == 0) return [.. _wishes];
        var heard = WordsOf($"{_said}{_early}").ToList();
        if (heard.Count == 0) return LongEnough ? [] : [.. _wishes];
        var missing = _wishes.ToDictionary(wish => wish, wish => wish.Words.Length - wish.Words.Count(heard.Remove));
        // They belong to the texts that are nearly complete first. If not, the "30" of one sentence would prove that the next one was spoken.
        var strange = LongEnough ? heard.Count(word => !_wishes.Exists(wish => wish.Words.Contains(word))) : 0;
        foreach (var wish in _wishes.OrderBy(wish => missing[wish] / (double)wish.Words.Length))
        {
            var used = Math.Min((missing[wish] + 2) / 3, strange);
            strange -= used;
            missing[wish] -= used * 3;
        }
        return _wishes.FindAll(wish => missing[wish] * 2 > wish.Words.Length);
    }

    public static string[] WordsOf(string text) =>
        [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word => string.Concat(word.Where(char.IsLetterOrDigit)).ToLowerInvariant()).Where(word => word.Length > 0)];

    private bool LongEnough => _spoken >= _wishes.Sum(wish => wish.Seconds) * 0.7;

    /// <summary>The last word alone proves nothing: words can be there before their sound.</summary>
    private bool IsComplete => !Owes || (LongEnough && WordsOf(Text).LastOrDefault() == _wishes[^1].Words.LastOrDefault() && Owed().Count == 0);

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
        TellEarly();
        emit(new LiveSilent());
        // Without its last word the speech may only have stopped for a long breath, so the rest is still let through.
        var maybeMore = !IsComplete;
        Forget();
        _open = maybeMore;
        // From here on only new sound counts as talking.
        if (!maybeMore) _lastLoud = double.NegativeInfinity;
    }

    private static double Loudness(ReadOnlySpan<byte> sound)
    {
        var samples = MemoryMarshal.Cast<byte, short>(sound);
        long sum = 0;
        foreach (var sample in samples) sum += sample * sample;
        return samples.Length == 0 ? 0 : Math.Sqrt((double)sum / samples.Length) / 32768;
    }
}
