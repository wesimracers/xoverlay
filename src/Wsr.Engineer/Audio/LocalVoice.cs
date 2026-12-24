using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Audio;

/// <summary>
/// One family of voices on this PC. Foreign code that may fail in any way or hang: it is made, used and disposed on the
/// voice thread only.
/// </summary>
public interface IVoiceEngine : IDisposable
{
    IReadOnlyList<VoiceInfo> Voices { get; }

    /// <param name="voice">Its place in <see cref="Voices"/>.</param>
    (short[] Sound, int SampleRate) Speak(int voice, string text);
}

/// <summary>
/// The free voices of Windows. They work on a thread of their own that ends, with everything they loaded, after half a
/// minute without work. An engine that fails is replaced by the next one for that sentence, an engine that hangs is left
/// behind with its thread and not asked again until the app restarts.
/// </summary>
public sealed class LocalVoice(params IReadOnlyList<Func<IVoiceEngine>> engines) : ILocalVoice
{
    private const string Install = "Windows has no voice for this language. Add one in Windows Settings > Time & language > Speech > Add voices.";
    private readonly object _gate = new();
    private readonly bool[] _hung = new bool[engines.Count];
    private volatile IReadOnlyList<VoiceInfo> _voices = [];
    private Worker? _worker;
    private long _nextLook;

    internal TimeSpan RestAfter { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>The first sentence after Windows has started can take seconds, all others a tenth of one.</summary>
    internal TimeSpan Hopeless { get; init; } = TimeSpan.FromSeconds(10);

    public string Provider => "windows";
    public int SampleRate => Mixer.Rate;
    public bool Exact => true;
    public TimeSpan LeadTime => TimeSpan.FromSeconds(1);

    /// <summary>Never waits: Windows is asked in the background, so the first answer is empty. Ask again a moment later.</summary>
    public IReadOnlyList<VoiceInfo> Voices
    {
        get
        {
            if (Environment.TickCount64 >= Volatile.Read(ref _nextLook)) Give(null);
            return _voices;
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        var job = new Job(text, voice, language, stop);
        var worker = Give(job);
        byte[] sound;
        try
        {
            sound = await job.Done.Task.WaitAsync(Hopeless, stop).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            LeaveHungThread(worker);
            throw new AiException(new AiError(AiErrorKind.Timeout, "voice-hangs", "The Windows voice does not answer.", null, Retryable: true));
        }
        yield return sound;
    }

    /// <summary>Hands a sentence to the voice thread and starts the thread if there is none. Without a sentence it only looks which voices there are.</summary>
    private Worker Give(Job? job)
    {
        lock (_gate)
        {
            if (_worker is null)
            {
                Volatile.Write(ref _nextLook, Environment.TickCount64 + 10_000);
                var worker = _worker = new Worker();
                new Thread(() => Run(worker)) { Name = "voice", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
            }
            if (job is not null) _worker.Jobs.Enqueue(job);
            Monitor.PulseAll(_gate);
            return _worker;
        }
    }

    private void LeaveHungThread(Worker worker)
    {
        lock (_gate)
        {
            if (_worker != worker) return;
            _worker = null;
            if (worker.AtWork >= 0) _hung[worker.AtWork] = true;
        }
        Log.Warn($"voice engine {worker.AtWork} hangs, its thread was left behind");
    }

    private void Run(Worker me)
    {
        var made = new IVoiceEngine?[engines.Count];
        try
        {
            var found = new List<(VoiceInfo Info, int Engine, int Number)>();
            for (var engine = 0; engine < made.Length; engine++)
            {
                if (_hung[engine]) continue;
                me.AtWork = engine;
                try
                {
                    made[engine] = engines[engine]();
                    var voices = made[engine]!.Voices;
                    for (var number = 0; number < voices.Count; number++) found.Add((voices[number], engine, number));
                }
                catch (Exception error)
                {
                    Log.Error($"voice engine {engine}", error);
                }
            }
            me.AtWork = -1;
            // Both engines have their own copy of most voices, under the same name.
            _voices = [.. found.Select(voice => voice.Info).DistinctBy(voice => voice.Name)];
            while (Next(me) is { } job) Work(me, job, made, found);
        }
        catch (Exception error)
        {
            Log.Error("voices", error);
            lock (_gate) if (_worker == me) _worker = null;
        }
        finally
        {
            foreach (var engine in made) engine?.Dispose();
        }
    }

    /// <summary>The next sentence, or null when there was nothing to say for a while or the thread was left behind.</summary>
    private Job? Next(Worker me)
    {
        lock (_gate)
        {
            while (_worker == me && me.Jobs.Count == 0)
                if (!Monitor.Wait(_gate, RestAfter) && _worker == me && me.Jobs.Count == 0) _worker = null;
            return _worker == me ? me.Jobs.Dequeue() : null;
        }
    }

    private void Work(Worker me, Job job, IVoiceEngine?[] made, List<(VoiceInfo Info, int Engine, int Number)> found)
    {
        var broken = new bool[made.Length];
        foreach (var place in VoiceChoice.Rank([.. found.Select(voice => voice.Info)], job.Voice, job.Language))
        {
            if (job.Stop.IsCancellationRequested) return;
            var (_, engine, number) = found[place];
            if (broken[engine]) continue;
            try
            {
                me.AtWork = engine;
                var (sound, rate) = made[engine]!.Speak(number, job.Text);
                me.AtWork = -1;
                var speech = Level.Trim(sound, rate);
                if (speech.Length == 0) throw new InvalidDataException("The voice stayed silent.");
                job.Done.TrySetResult(MemoryMarshal.AsBytes(Resampler.Whole(speech, rate, SampleRate).AsSpan()).ToArray());
                return;
            }
            catch (Exception error)
            {
                Log.Error($"voice engine {engine}", error);
                broken[engine] = true;
            }
        }
        job.Done.TrySetException(broken.Contains(true) ? Failure("voice-failed", "The Windows voice could not read this sentence.")
            : _hung.Contains(true) ? Failure("voice-hangs", "The voices of Windows do not answer. Restart the PC.") : Failure("no-voice", Install));
    }

    private static AiException Failure(string code, string message) => new(new AiError(AiErrorKind.Unknown, code, message, null, Retryable: false));

    private sealed record Job(string Text, string Voice, string Language, CancellationToken Stop)
    {
        public readonly TaskCompletionSource<byte[]> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Worker
    {
        public readonly Queue<Job> Jobs = new();
        /// <summary>The engine whose code is running now, -1 = none.</summary>
        public volatile int AtWork = -1;
    }
}
