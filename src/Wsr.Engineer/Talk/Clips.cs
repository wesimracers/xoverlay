using System.Runtime.InteropServices;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Talk;

/// <param name="Spare">In the voice of Windows, because the chosen one was late or did not work.</param>
internal sealed record Clip(string Text, byte[] Sound, int Rate, bool Spare)
{
    public float Seconds => Sound.Length / 2f / Rate;
}

/// <summary>
/// Whole sentences as sound, made before they are played. A voice that may change words is written down by a recogniser first,
/// which is never told what it should hear.
/// </summary>
internal sealed class Clips(RadioSetup setup, SpeakingTime time, TimeProvider clock)
{
    private const int MostKept = 24, KnowsThePace = 3;
    /// <summary>In seconds. Whoever is slower than this is of no use to anybody any more.</summary>
    private const double Slow = 15, SlowWhenChecked = 30, RestAfterFault = 60;
    private readonly Dictionary<string, Clip> _kept = [];
    private readonly Queue<string> _order = new();
    private readonly Language _language = Languages.Parse(setup.Settings.Language);
    private int _measured;
    private long _failed;

    /// <summary>Why the chosen voice does not work now. Null when it does, or when nobody has tried.</summary>
    public AiError? Fault { get; private set; }

    /// <summary>It has just failed: whoever cannot wait should not try it again.</summary>
    public bool Rests => Fault is not null && clock.GetElapsedTime(_failed).TotalSeconds < RestAfterFault;

    public void Failed(AiError why) => (Fault, _failed) = (why, clock.GetTimestamp());

    /// <summary>A sentence that was made before: "copy" comes often, and "box this lap" must not wait.</summary>
    public Clip? Find(string text) => _kept.GetValueOrDefault(text);

    /// <summary>In the chosen voice, and checked when that voice may change words. Null when it did not work, or when he only writes.</summary>
    public async Task<Clip?> MakeAsync(string text, CancellationToken stop)
    {
        if (Find(text) is { } kept) return kept;
        if (setup.Parts.Mouth is not { Part: { } mouth, Model: var model } || (!mouth.Exact && setup.Parts.Ears.Part is null)) return null;
        for (var again = false; ; again = true)
        {
            try
            {
                using var limit = new Patience(mouth.Exact ? Slow : SlowWhenChecked, clock, stop);
                var clip = new Clip(text, await ReadAsync(mouth, text, model, setup.Parts.VoiceName, limit.Token), mouth.SampleRate, Spare: false);
                Fault = null;
                if (await IsRightAsync(clip, mouth.Exact, limit.Token)) return Keep(clip);
                Log.Info($"engineer: the voice of {mouth.Provider} did not say a sentence as it is written");
                if (again) return null;
            }
            catch (AiException error)
            {
                Failed(error.Error);
                if (again || error.Error is not { Retryable: true, Kind: not (AiErrorKind.Timeout or AiErrorKind.RateLimited) }) return null;
            }
            catch (Exception error) when (!stop.IsCancellationRequested)
            {
                // A fault of our own is no reason to say nothing: then Windows does it.
                if (error is not OperationCanceledException) Log.Error("clip of the engineer", error);
                Failed(AiFaults.New(error is OperationCanceledException ? AiErrorKind.Timeout : AiErrorKind.Unknown, mouth.Provider, "no_clip").Error);
                return null;
            }
        }
    }

    /// <summary>In the voice of Windows: free, exact and there within a tenth of a second.</summary>
    public async Task<Clip?> SpareAsync(string text, CancellationToken stop)
    {
        try
        {
            using var limit = new Patience(Slow, clock, stop);
            var voice = AiServices.VoiceNameFor(setup.Windows.Voices, setup.Settings);
            var clip = new Clip(text, await ReadAsync(setup.Windows, text, "", voice, limit.Token), setup.Windows.SampleRate, Spare: true);
            if (setup.WindowsSpeaks)
            {
                time.Learn(text, clip.Seconds);
                Fault = null;
            }
            return clip;
        }
        catch (AiException error)
        {
            if (setup.WindowsSpeaks) Failed(error.Error);
            return null;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<byte[]> ReadAsync(ITextToSpeech mouth, string text, string model, string voice, CancellationToken stop)
    {
        var sound = new List<byte>(100_000);
        await foreach (var piece in mouth.SpeakAsync(text, model, voice, setup.Settings.Language, stop)) sound.AddRange(piece.Span);
        return sound.Count > 0 ? [.. sound] : throw AiFaults.New(AiErrorKind.Unknown, mouth.Provider, "no_sound");
    }

    private async Task<bool> IsRightAsync(Clip clip, bool exact, CancellationToken stop)
    {
        var fits = _measured < KnowsThePace || time.IsPlausible(clip.Text, clip.Seconds);
        if (fits && !exact)
        {
            var (ears, model) = (setup.Parts.Ears.Part!, setup.Parts.Ears.Model);
            await using var hearing = await ears.OpenAsync(model, setup.Settings.Language, [], stop);
            hearing.Send(MemoryMarshal.AsBytes(Resampler.Whole(MemoryMarshal.Cast<byte, short>(clip.Sound), clip.Rate, ears.SampleRate).AsSpan()));
            fits = ClipCheck.Compare(clip.Text, await hearing.FinishAsync(stop), _language) is null;
        }
        if (!fits) return false;
        time.Learn(clip.Text, clip.Seconds);
        _measured++;
        return true;
    }

    private Clip Keep(Clip clip)
    {
        if (!_kept.TryAdd(clip.Text, clip)) return clip;
        _order.Enqueue(clip.Text);
        if (_order.Count > MostKept) _kept.Remove(_order.Dequeue());
        return clip;
    }
}
