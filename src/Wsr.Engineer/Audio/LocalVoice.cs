using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Wsr.Core.Ui.Pages;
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
/// minute without work. An engine that fails is replaced by the next one for that sentence. An engine that hangs costs one
/// sentence: it is left behind with its thread and not asked again unless it comes back.
/// </summary>
public sealed class LocalVoice(params IReadOnlyList<Func<IVoiceEngine>> engines) : ILocalVoice
{
    private const string Install = $"{VoicesState.NoVoice} The page Engineer has a button for it, under How he talks.";
    private readonly object _gate = new();
    /// <summary>The thread that hangs in an engine, for each of them.</summary>
    private readonly Worker?[] _stuck = new Worker?[engines.Count];
    private volatile IReadOnlyList<VoiceInfo> _voices = [];
    private Worker? _worker;
    private long _nextLook;

    internal TimeSpan RestAfter { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>The first sentence after Windows has started can take seconds, all others a tenth of one.</summary>
    internal TimeSpan Hopeless { get; init; } = TimeSpan.FromSeconds(10);

    public string Provider => "windows";
    public int SampleRate => Mixer.Rate;
    public bool Exact => true;

    /// <summary>Never waits: Windows is asked in the background, so the first answer is empty. Ask again a moment later.</summary>
    public IReadOnlyList<VoiceInfo> Voices
    {
        get
        {
            if (Environment.TickCount64 >= Volatile.Read(ref _nextLook))
            {
                LeaveIfHung(null);
                Give(null);
            }
            return _voices;
        }
    }

    /// <summary>There may be other voices now: the next look asks Windows again.</summary>
    public void LookAgain()
    {
        lock (_gate)
        {
            if (_worker is { } worker) Replace(worker);
            Volatile.Write(ref _nextLook, 0);
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;
        var job = new Job(text, voice, language, stop);
        Give(job);
        byte[]? sound = null;
        while (sound is null)
        {
            try
            {
                sound = await job.Done.Task.WaitAsync(Hopeless, stop).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Otherwise it only waits behind others, and all is well.
                if (LeaveIfHung(job)) throw new AiException(new AiError(AiErrorKind.Timeout, "voice-hangs", "The Windows voice does not answer.", null, Retryable: true));
            }
        }
        yield return sound;
    }

    /// <summary>Hands a sentence to the voice thread and starts the thread if there is none. Without a sentence it only looks which voices there are.</summary>
    private void Give(Job? job)
    {
        lock (_gate)
        {
            if (_worker is null)
            {
                Volatile.Write(ref _nextLook, Environment.TickCount64 + (long)Hopeless.TotalMilliseconds);
                var worker = _worker = new Worker();
                // No lower priority: beside a game that takes every core it would never get a turn, and he would hear nothing.
                new Thread(() => Run(worker)) { Name = "voice", IsBackground = true }.Start();
            }
            if (job is null) return;
            job.With = _worker;
            _worker.Jobs.Enqueue(job);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Leaves the thread behind if it hangs in foreign code. True when this sentence is lost with it.</summary>
    private bool LeaveIfHung(Job? job)
    {
        lock (_gate)
        {
            if (_worker is { } worker && worker.AtWork is >= 0 and var engine && Environment.TickCount64 - Volatile.Read(ref worker.Since) >= Hopeless.TotalMilliseconds / 2)
            {
                Log.Warn($"voice engine {engine} hangs, its thread was left behind");
                _stuck[engine] = worker;
                Replace(worker);
            }
            return job?.With != _worker;
        }
    }

    /// <summary>The next sentence gets a new thread that looks for voices again, and so does everything that still waits.</summary>
    private void Replace(Worker worker)
    {
        lock (_gate)
        {
            if (_worker != worker) return;
            _worker = null;
            while (worker.Jobs.TryDequeue(out var waiting)) Give(waiting);
        }
    }

    private void Run(Worker me)
    {
        var made = new IVoiceEngine?[engines.Count];
        try
        {
            var found = new List<Found>();
            for (var engine = 0; engine < made.Length; engine++)
            {
                if (_stuck[engine] is not null) continue;
                try
                {
                    made[engine] = me.Call(engine, engines[engine]);
                    var voices = made[engine]!.Voices;
                    for (var number = 0; number < voices.Count; number++) found.Add(new Found(voices[number], engine, number));
                }
                catch (Exception error)
                {
                    Log.Error($"voice engine {engine}", error);
                }
            }
            // Both engines have their own copy of most voices, under the same name.
            var list = new List<VoiceInfo>();
            foreach (var voice in found) if (!list.Exists(known => known.Name == voice.Info.Name)) list.Add(voice.Info);
            _voices = list;
            while (Next(me) is { } job) Work(me, job, made, found);
        }
        catch (Exception error)
        {
            Log.Error("voices", error);
            lock (_gate) if (_worker == me) _worker = null;
        }
        finally
        {
            // If it was left behind, it came back after all: it was only slow, as everything is when Windows has just started.
            lock (_gate) if (Array.IndexOf(_stuck, me) is >= 0 and var place) _stuck[place] = null;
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

    private void Work(Worker me, Job job, IVoiceEngine?[] made, List<Found> found)
    {
        var broken = new bool[made.Length];
        foreach (var place in VoiceChoice.Rank(found.ConvertAll(voice => voice.Info), job.Voice, job.Language))
        {
            if (job.Stop.IsCancellationRequested) return;
            var (_, engine, number) = found[place];
            if (broken[engine]) continue;
            try
            {
                var (sound, rate) = me.Call(engine, () => made[engine]!.Speak(number, job.Text));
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
        // He may be adding the voice this very minute.
        if (!broken.Contains(true)) Replace(me);
        job.Done.TrySetException(broken.Contains(true) ? Failure("voice-failed", "The Windows voice could not read this sentence.")
            : Array.Exists(_stuck, worker => worker is not null) ? Failure("voice-hangs", "The voices of Windows do not answer. Restart the PC.") : Failure("no-voice", Install));
    }

    private static AiException Failure(string code, string message) => new(new AiError(AiErrorKind.Unknown, code, message, null, Retryable: false));

    private sealed record Job(string Text, string Voice, string Language, CancellationToken Stop)
    {
        public readonly TaskCompletionSource<byte[]> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        /// <summary>Whose turn it is.</summary>
        public Worker? With;
    }

    private sealed record Found(VoiceInfo Info, int Engine, int Number);

    private sealed class Worker
    {
        public readonly Queue<Job> Jobs = new();
        /// <summary>The engine whose code is running now, -1 = none, and since when.</summary>
        public volatile int AtWork = -1;
        public long Since;

        public T Call<T>(int engine, Func<T> foreignCode)
        {
            Volatile.Write(ref Since, Environment.TickCount64);
            AtWork = engine;
            try
            {
                return foreignCode();
            }
            finally
            {
                AtWork = -1;
            }
        }
    }
}
