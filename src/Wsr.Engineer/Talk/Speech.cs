using System.Text;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Facts;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>
/// One thing he says, from the first word to the last. It remembers which words belong to which sound, so that it knows what the
/// driver has really heard when it is cut off.
/// </summary>
/// <param name="since">When somebody began to wait for it, on the clock of the radio.</param>
internal sealed class Speech(ISpeaker speaker, SpeakingTime time, double since, Call? call = null)
{
    /// <summary>What was said, and how much sound was there before it.</summary>
    private readonly List<(string Words, double From)> _parts = [];
    private readonly Queue<(byte[] Pcm, int Rate)> _early = new();
    private readonly StringBuilder _said = new();
    private readonly TaskCompletionSource _begun = new(TaskCreationOptions.RunContinuationsAsynchronously), _over = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TimeSpan _start;
    /// <summary>A voice has said something of it that is not bound to our words.</summary>
    private bool _isFree;
    /// <summary>Seconds of sound so far.</summary>
    private double _length;

    /// <summary>Null for an answer out of a conversation.</summary>
    public Call? Call => call;

    public double Since => since;
    /// <summary>When its first sound went to the speaker, NaN before that.</summary>
    public double Began { get; set; } = double.NaN;

    /// <summary>Where its sentences are spoken, and the question they answer there. Null = they are made as clips.</summary>
    public Link? Line { get; set; }
    public string? Question { get; init; }

    /// <summary>The brain knows its words: they are in the story.</summary>
    public bool IsKnown { get; set; }

    /// <summary>The checked sentences, in their order.</summary>
    public List<string> Sentences { get; } = [];
    public List<Fact> Facts { get; } = [];

    /// <summary>No more sentences will come.</summary>
    public bool Complete { get; set; }

    /// <summary>Sentences that a voice is still making.</summary>
    public int Owed { get; set; }

    /// <summary>It has the air: its sound goes to the driver as it arrives. Before that it waits here.</summary>
    public bool Begun { get; private set; }

    /// <summary>Somebody is already waiting for the air on its behalf, or for its last word.</summary>
    public bool IsBeginning { get; set; }
    public bool IsEnding { get; set; }

    /// <summary>It cannot wait, and only another one of its kind or the button may cut it off.</summary>
    public bool IsUrgent { get; init; }

    /// <summary>It speaks of something that may not leave this PC: only Windows says it, and no brain gets to know the words.</summary>
    public bool StaysHere => call?.Facts.StaysHere == true;

    /// <summary>He may add that this is another voice: nobody has to brake for it, and nothing hurries.</summary>
    public bool HasRoom { get; init; } = true;

    /// <summary>Something was added to it or said twice: how long it took says nothing about its sentences.</summary>
    public bool IsLonger { get; set; }

    /// <summary>No voice could say a part of it.</summary>
    public bool IsLost { get; set; }

    /// <summary>Completes when it has the air, or never needs it any more.</summary>
    public Task HasBegun => _begun.Task;

    public bool IsOver => _over.Task.IsCompleted;

    /// <summary>Completes when it was heard to its end, cut off, or given up.</summary>
    public Task Over => _over.Task;

    /// <summary>Ends whatever is still being made for it.</summary>
    public CancellationToken Stop => Stopping.Token;
    private CancellationTokenSource Stopping { get; } = new();

    /// <summary>The clip that is delivered last: the next one waits for it.</summary>
    public Task Making { get; set; } = Task.CompletedTask;

    public string Text => string.Join(' ', Sentences);

    /// <summary>A voice has begun to say it.</summary>
    public bool HasSound => _length > 0;

    /// <summary>All of it was given out and heard.</summary>
    public bool IsHeard => Begun && Complete && Owed == 0 && !IsLost && _early.Count == 0 && SecondsUntil(speaker.Heard) >= _length - 0.1;

    public void Begin()
    {
        (Begun, _start) = (true, speaker.Heard);
        while (_early.TryDequeue(out var piece)) speaker.Play(piece.Pcm, piece.Rate);
        _begun.TrySetResult();
    }

    /// <summary>What the next sound says. A live voice tells it word by word.</summary>
    public void Words(string words)
    {
        if (!IsOver) _parts.Add((words, _length));
    }

    public void Sound(ReadOnlySpan<byte> pcm, int rate)
    {
        if (IsOver || pcm.Length == 0) return;
        _length += pcm.Length / 2.0 / rate;
        if (Begun) speaker.Play(pcm, rate);
        else _early.Enqueue((pcm.ToArray(), rate));
    }

    /// <summary>Seconds of sound that were heard when it ended here.</summary>
    public float SecondsUntil(TimeSpan heard) => (float)(heard - _start).TotalSeconds;

    /// <summary>The words that were heard when the sound ended here.</summary>
    public string HeardUntil(TimeSpan heard)
    {
        var text = new StringBuilder();
        var seconds = SecondsUntil(heard);
        for (var i = 0; i < _parts.Count && seconds > _parts[i].From; i++)
        {
            var (words, from) = _parts[i];
            // The last words may still wait for a part of their sound.
            var to = i + 1 < _parts.Count ? _parts[i + 1].From : Owed == 0 ? _length : Math.Max(_length, from + time.Seconds(words));
            text.Append(Beginning(words, (seconds - from) / Math.Max(to - from, 0.001))).Append(' ');
        }
        return text.ToString().Trim();
    }

    public void End()
    {
        _early.Clear();
        _begun.TrySetResult();
        _over.TrySetResult();
        Stopping.CancelSoon();
    }

    // What the voice on the line was given, and what it says it has said. A live one is not bound to our words, so somebody has to look.

    public List<string> Given { get; } = [];

    public void Said(string words)
    {
        _said.Append(words);
        _isFree |= Line is { Voice.Traits.SpeaksExactly: false };
    }

    /// <summary>What a live voice has said instead of the words it was given. Empty when it has kept to them, and for a voice that always does.</summary>
    public string OwnWords => _isFree && _said.ToString().Trim() is var said && said != Text ? said : "";

    /// <summary>The sentences the voice has not brought to their end.</summary>
    /// <param name="broke">The line has let us down. An exact voice tells a whole sentence with its first sound, so the last one may lack most of its sound.</param>
    public IReadOnlyList<string> Unsaid(bool broke = false)
    {
        var said = Split(_said.ToString()).Count(IsWhole);
        // A live one tells word by word, or some words at once.
        if (broke && said > 0 && _parts is [.., var last] && (Line is { Voice.Traits.SpeaksExactly: true } || last.Words.Trim().Contains(' ')) && _length - last.From < 0.6 * time.Seconds(last.Words)) said--;
        var ends = 0;
        return [.. Given.SkipWhile(sentence => (ends += Split(sentence).Count) <= said)];
    }

    /// <summary>The line has let us down. Whatever it told of a sentence, only this much of it was to be heard.</summary>
    /// <returns>What somebody else has to say, and whether something of that was said wrong before.</returns>
    public (IReadOnlyList<string> Again, bool IsWrong) BreakOff(Language language)
    {
        var rest = Unsaid(broke: true);
        var isWrong = Line is { Voice.Traits.SpeaksExactly: false } && Missed(language).IsWrong;
        IReadOnlyList<string> wrong = isWrong ? Wrong(Given.Count - Unsaid().Count, string.Join(' ', Split(_said.ToString()).Where(IsWhole)), language) : [];
        if (rest.Count > 0 && _parts is [.., var last]) _parts[^1] = last with { Words = Beginning(last.Words, (_length - last.From) / Math.Max(time.Seconds(last.Words), 0.1)) + " " };
        (Line, Owed) = (null, 0);
        return ([.. wrong.Where(sentence => !rest.Any(text => text.Contains(sentence, StringComparison.Ordinal))), .. rest], isWrong);
    }

    /// <summary>
    /// What a live voice still owes when it says that it is done. Other words for the same are fine, but not another number or the
    /// other direction, and nothing that counts may be missing.
    /// </summary>
    /// <returns>The sentences to say again, and whether something was wrong with them and not only missing.</returns>
    public (IReadOnlyList<string> Again, bool IsWrong) Missed(Language language)
    {
        var all = _said.ToString();
        if (IsRight(Given.Count)) return ([], false);
        for (var until = 1; until <= Given.Count; until++)
        {
            if (IsRight(until)) return ([.. Given.Skip(until)], false);
            if (ClipCheck.IsBeginning(First(until), all, language)) return ([.. Given.Skip(until - 1)], false);
        }
        return (Wrong(Given.Count, all, language), true);

        bool IsRight(int until) => ClipCheck.Compare(First(until), all, language, wording: false) is null;
    }

    /// <summary>Which of the first so many texts have come out with another number or the other direction.</summary>
    private IReadOnlyList<string> Wrong(int until, string heard, Language language)
    {
        if (ClipCheck.Compare(First(until), heard, language, wording: false) is null) return [];
        // Which sentence it was can be told only when there are as many as there should be.
        var (given, said) = (Split(First(until)), Split(heard));
        return given.Count != said.Count ? [.. Given.Take(until)] : [.. given.Where((sentence, at) => ClipCheck.Compare(sentence, said[at], language, wording: false) is not null)];
    }

    private string First(int count) => string.Join(' ', Given.Take(count));

    private static string Beginning(string words, double share)
    {
        var each = words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', each.Take((int)(each.Length * Math.Clamp(share, 0, 1))));
    }

    private static bool IsWhole(string sentence) => sentence[^1] is '.' or '!' or '?';

    private static List<string> Split(string text)
    {
        List<string> sentences = [];
        var from = 0;
        for (var at = 0; at < text.Length; at++)
        {
            if (at + 1 < text.Length && !(IsWhole(text[at..(at + 1)]) && char.IsWhiteSpace(text[at + 1]))) continue;
            if (text[from..(at + 1)].Trim() is { Length: > 0 } sentence) sentences.Add(sentence);
            from = at + 1;
        }
        return sentences;
    }
}
