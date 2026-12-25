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
    private const int MostKept = 24, KnowsThePace = 3, MostStockings = 3;
    /// <summary>In seconds. Whoever is slower than this is of no use to anybody any more.</summary>
    private const double Slow = 15, SlowWhenChecked = 30, RestAfterFault = 60;
    /// <summary>What cannot wait, and stays as long as this voice speaks.</summary>
    private readonly Dictionary<string, Clip> _stock = [];
    private readonly Dictionary<string, Clip> _kept = [];
    private readonly Queue<string> _order = new();
    private readonly Language _language = Languages.Parse(setup.Settings.Language);
    private int _measured, _stockings;
    private long _failed;

    /// <summary>Why the chosen voice does not work now. Null when it does, or when nobody has tried.</summary>
    public AiError? Fault { get; private set; }

    /// <summary>It has just failed: whoever cannot wait should not try it again.</summary>
    public bool Rests => Fault is not null && clock.GetElapsedTime(_failed).TotalSeconds < RestAfterFault;

    public void Failed(AiError why) => (Fault, _failed) = (why, clock.GetTimestamp());

    /// <summary>A sentence that was made before: "copy" comes often, and "box this lap" must not wait.</summary>
    public Clip? Find(string text) => _stock.GetValueOrDefault(text) ?? _kept.GetValueOrDefault(text);

    /// <summary>What cannot wait is not there yet.</summary>
    public bool WantsStock { get => field && !Rests; set; } = setup.Speaks && (setup.WindowsSpeaks || setup.Store is not null);

    /// <summary>Gets these sentences ready. A voice that breaks down is asked again later, but not for ever.</summary>
    public async Task StockAsync(IEnumerable<string> texts, CancellationToken stop)
    {
        WantsStock = false;
        foreach (var text in texts.Where(text => !_stock.ContainsKey(text)).ToList())
        {
            // Windows costs nothing. After half a minute without work it takes half a second for its next sentence.
            if (await (setup.WindowsSpeaks ? SpareAsync(text, stop) : StoredAsync(text, stop)) is { } clip) _stock[text] = clip;
            else if (Rests)
            {
                WantsStock = ++_stockings < MostStockings;
                return;
            }
        }
    }

    /// <summary>From an earlier evening, or made now for all later ones.</summary>
    private async Task<Clip?> StoredAsync(string text, CancellationToken stop)
    {
        var key = $"{setup.Parts.Mouth.Part!.Provider} {setup.Parts.Mouth.Model} {setup.Parts.VoiceName} {setup.Settings.Language} {text}";
        if (await setup.Store!.ReadAsync(key, text, stop) is { } kept) return kept;
        var clip = await MakeAsync(text, stop, isForGood: true);
        if (clip is not null) setup.Store.Keep(key, clip);
        return clip;
    }

    /// <summary>In the chosen voice, and checked when that voice may change words. Null when it did not work, or when he only writes.</summary>
    /// <param name="isForGood">Whatever is kept for many evenings is checked in any case, when somebody can.</param>
    public async Task<Clip?> MakeAsync(string text, CancellationToken stop, bool isForGood = false)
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
                if (await IsRightAsync(clip, mouth.Exact && !(isForGood && setup.Parts.Ears.Part is not null), limit.Token)) return isForGood ? clip : Keep(clip);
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
        // Windows gives everything at once, a service many small pieces. A list that grows would leave some big holes in the memory each time.
        var pieces = new List<byte[]>();
        await foreach (var piece in mouth.SpeakAsync(text, model, voice, setup.Settings.Language, stop)) if (piece.Length > 0) pieces.Add(piece.ToArray());
        if (pieces.Count < 2) return pieces is [var whole] ? whole : throw AiFaults.New(AiErrorKind.Unknown, mouth.Provider, "no_sound");
        var (sound, at) = (new byte[pieces.Sum(piece => piece.Length)], 0);
        foreach (var piece in pieces)
        {
            piece.CopyTo(sound, at);
            at += piece.Length;
        }
        return sound;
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
