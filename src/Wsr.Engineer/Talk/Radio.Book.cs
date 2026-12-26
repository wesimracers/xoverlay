using System.Runtime.InteropServices;
using Wsr.Core.Doctor;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <summary>What the switch "Debug" keeps of the talk: every press as a sound, what was understood of it, and every word that he says.</summary>
public sealed partial class Radio
{
    private const string You = "YOU", He = "HE";

    /// <summary>The sound of the last press, for the line that tells what became of it.</summary>
    private string _kept = "";

    public DebugBook Book { get; init; } = DebugBook.None;

    /// <summary>Learns what the check made of every sentence that an AI has written, see <see cref="Inquiry.Judged"/>.</summary>
    internal Action<string, Checked> Judged { get; init; } = static (_, _) => { };

    /// <summary>After every press that was more than a touch.</summary>
    private void KeepSound(Press press)
    {
        _kept = "";
        if (press.Kept is not { Count: > 0 } pieces) return;
        var sound = pieces.SelectMany(piece => piece).ToArray();
        _kept = $"; {Book.Hear(Wav.Write(MemoryMarshal.Cast<byte, short>(sound), press.Rate))}, {sound.Length / 2.0 / press.Rate:0.0} s{(press.Deaf > 0.05 ? $", without the first {press.Deaf:0.00} s, because the microphone had to wake up" : "")}";
        if (press.IsNote) Book.Say(You, "(a note for himself)", _kept[2..]);
    }

    private void KeepQuestion(string text, Heard heard)
    {
        if (!Book.IsOn) return;
        var meaning = heard.Kind != HeardKind.Unsure ? $"{heard.Kind} {heard.Topic}".TrimEnd().ToLowerInvariant() : heard.Car is { HasComplaint: true } ? "how his car feels" : _thinker.CanThink ? "not one of the sentences he knows, so the AI is asked" : "not one of the sentences he knows";
        // The free ears have a line of their own.
        var ears = _setup.Parts.Listener is { } who and not LocalEars.Id ? $"; heard by {AiFaults.NameOf(who)}" : "";
        Book.Say(You, text, meaning + ears + _kept);
    }

    /// <summary>When an answer sounds odd, this tells whether the AI has written it or the check has made it. A wrong number is put right; everything else the AI gets one chance to say better.</summary>
    private void Judge(string sentence, Checked result)
    {
        Judged(sentence, result);
        if (!Book.IsOn || result is { Problems.Count: 0, Text.Length: > 0 }) return;
        if (result.Text.Length > 0) Book.Say("PUT RIGHT", sentence, $"answer of the AI, spoken as \"{result.Text}\": {result.Complaint}");
        else Book.Say("HELD BACK", sentence, $"answer of the AI, not let through: {(result.Problems.Count > 0 ? result.Complaint : "he had talked long enough")}");
    }

    /// <summary>He wanted to say it, and it never came to that.</summary>
    private void KeepUnsaid(Call call)
    {
        if (Book.IsOn) Book.Say(He, "(not said)", $"too late, or somebody else was talking; {call.Name}: \"{call.Line?.Text}\"");
    }

    /// <summary>The end of something that he has said, or wanted to say.</summary>
    /// <param name="heard">As much of it as the driver has heard.</param>
    private void KeepSpeech(Speech speech, string heard, bool isWhole)
    {
        if (!Book.IsOn) return;
        var what = speech.Call?.Name ?? "answer of the AI";
        var delay = double.IsNaN(speech.Began) ? "" : $", began after {speech.Began - speech.Since:0.0} s";
        var own = speech.OwnWords is { Length: > 0 } words ? $", in the words of the voice: \"{words}\"" : "";
        if (isWhole) Book.Say(He, speech.Text, what + delay + own);
        else if (heard.Length > 0) Book.Say(He, $"{heard} ...", $"{what}{delay}, cut off: \"{speech.Text}\"");
        else Book.Say(He, "(not a word was heard)", $"{what}: \"{speech.Text}\"");
    }
}
