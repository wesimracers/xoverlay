using System.ComponentModel;
using System.Text;
using Wsr.Core.Doctor;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Words;

namespace Wsr.Engineer.Ears;

/// <summary>The program that hears for us. It is one of its own, so that neither its memory nor a crash can touch the race.</summary>
public interface IEarsHelper : IDisposable
{
    /// <summary>What we say to it and what it says to us, see <see cref="EarsLine"/>.</summary>
    Stream Input { get; }
    Stream Output { get; }

    /// <summary>Processor time since it has begun, and memory in MB. Zero when it is gone.</summary>
    (TimeSpan Processor, float Memory) Cost { get; }

    /// <summary>
    /// It works behind everybody else, and when a game leaves a gap now and then, which is nearly always, that takes no longer. Any other place cost
    /// a game that needs nearly the whole processor two pictures with every question. This lets it come forward when a game leaves nothing over.
    /// </summary>
    void Hurry(bool on);
}

/// <summary>
/// Free ears: a recogniser on this PC, without a key and without internet. The driver's voice does not leave it. They sleep until somebody
/// wakes them or asks something; a question waits until they are awake.
/// </summary>
/// <param name="start">Starts the helper in this folder. May throw a <see cref="Win32Exception"/> when Windows does not allow it.</param>
/// <param name="obstacle">Why they may not run now, one sentence for the driver. Empty = they may.</param>
public sealed class LocalEars(EarsStore store, Func<string, IEarsHelper> start, Func<string> obstacle, TimeProvider clock) : ISpeechToText, IDisposable
{
    public const string Id = "pc";
    public const int Rate = 16_000;
    /// <summary>In seconds: so long a question may wait for its text, because the helper may just be waking up.</summary>
    public const double Patience = 45;
    /// <summary>What an error is called that a new helper puts right.</summary>
    public const string Lost = "ears_lost";
    /// <summary>In seconds. A slow drive may need a while for 700 MB, and beside a game everything takes longer.</summary>
    private const double LongestStart = 120, LongestThought = 20;
    /// <summary>In seconds, and a quarter of what the sound takes: an answer that is not there by then is late.</summary>
    private const double Late = 1;

    private readonly Lock _gate = new();
    private Talk? _talk;
    private long _asked;

    public string Provider => Id;
    public int SampleRate => Rate;

    /// <summary>What they have heard and how sure they were goes in there, as long as somebody keeps it.</summary>
    public DebugBook Book { get; init; } = DebugBook.None;

    /// <summary>The files that an earlier version has brought. He hears with them until the better ones are there.</summary>
    public EarsStore? Former { get; init; }

    private EarsStore Used => !store.IsReady && Former is { IsReady: true } former ? former : store;

    public bool IsThere => Used.IsReady;

    /// <summary>The helper runs or is just being started.</summary>
    public bool IsAwake => _talk is { IsOver: false };

    /// <summary>When somebody has wanted to be heard the last time, a timestamp of the clock.</summary>
    public long Asked => Volatile.Read(ref _asked);

    /// <summary>Why the last start was in vain, one sentence for the driver. Empty = it was not.</summary>
    public string Fault => _talk?.Fault ?? "";

    public (TimeSpan Processor, float Memory) Cost => _talk?.Cost ?? default;

    /// <summary>Starts the helper, which takes some seconds. Nobody waits for it here.</summary>
    public void Wake() => Awake();

    public void Sleep()
    {
        lock (_gate) _talk?.Dispose();
    }

    public void Dispose() => Sleep();

    private Talk Awake()
    {
        var used = Used;
        lock (_gate)
        {
            if (_talk is { IsOver: false } running && running.Of == used) return running;
            _talk?.Dispose();
            return _talk = new Talk(used, start, clock);
        }
    }

    /// <summary>The same ears for a text that others will read: every word in it stays as it was heard.</summary>
    public ISpeechToText Dictation => new AsHeard(this);

    public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
    {
        var spoken = Languages.Parse(language);
        // Our own words are among them. What is left are names, and they may sound like anything.
        string[] names = [.. words.Except(Hearing.RacingWords(spoken))];
        return Open(spoken, text => NearSounds.Repair(text, spoken, names), Book);
    }

    private Task<ISpeechToTextSession> Open(Language spoken, Func<string, string> repair, DebugBook book)
    {
        Volatile.Write(ref _asked, clock.GetTimestamp());
        if (!IsThere) throw Error("no_ears", "His free ears are not on this PC yet. Get them on the page Engineer.");
        if (obstacle() is { Length: > 0 } why) throw Error("ears_off", why);
        return Task.FromResult<ISpeechToTextSession>(new Session(Awake(), spoken, repair, book));
    }

    private static AiException Error(string code, string message, bool passes = false) => new(new AiError(AiErrorKind.Unknown, code, message, null, passes));

    private sealed class AsHeard(LocalEars ears) : ISpeechToText
    {
        public string Provider => ears.Provider;
        public int SampleRate => ears.SampleRate;
        public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) => ears.Open(Languages.Parse(language), text => text, DebugBook.None);
    }

    private sealed class Session(Talk talk, Language spoken, Func<string, string> repair, DebugBook book) : ISpeechToTextSession
    {
        private const string Ears = "EARS";
        /// <summary>A button that is stuck must not fill the memory: one minute.</summary>
        private const int Most = Rate * 2 * 60;
        private readonly MemoryStream _sound = new();

        public float Certainty { get; private set; } = float.NaN;

        public string AsHeard { get; private set; } = "";

        public string Other { get; private set; } = "";

        public void Send(ReadOnlySpan<byte> pcm)
        {
            lock (_sound) if (_sound.Length + pcm.Length <= Most) _sound.Write(pcm);
        }

        /// <summary>Empty when nobody has said anything, or when it cannot be told from noise.</summary>
        public async Task<string> FinishAsync(CancellationToken stop)
        {
            byte[] sound;
            lock (_sound) sound = _sound.ToArray();
            if (!Noise.MayBeSpeech(sound))
            {
                book.Say(Ears, "(no voice)", "nothing in the sound rises above the noise, so it was not listened to");
                return "";
            }
            var (certainty, text, other) = await talk.AskAsync(spoken, sound, stop).WaitAsync(stop).ConfigureAwait(false);
            var said = Noise.IsInvented(text, certainty) ? "" : repair(text);
            if (book.IsOn) book.Say(Ears, text, $"{certainty * 100:0} % certain{(said.Length == 0 ? ", taken for noise" : said != text ? $", understood as \"{said}\"" : "")}{(other.Length > 0 ? $". Or it was \"{other}\"" : "")}");
            (AsHeard, Other) = (said != text ? text : "", other);
            // What only makes sense with other words than those that were heard is a good guess, and no more.
            if (said.Length > 0) Certainty = said == text && !Noise.MayBeAnything(text) ? certainty : 0;
            return said;
        }

        public ValueTask DisposeAsync() => default;
    }

    /// <summary>One run of the helper, from its start to its end. It is asked one thing after the other.</summary>
    private sealed class Talk : IDisposable
    {
        private readonly TimeProvider _clock;
        private readonly Lock _gate = new();
        private volatile IEarsHelper? _helper;
        private volatile bool _isOver;
        private Task _last;
        private volatile AiException _why = Error(Lost, "His ears on this PC have stopped. They start again by themselves.", passes: true);

        public Talk(EarsStore files, Func<string, IEarsHelper> start, TimeProvider clock)
        {
            (Of, _clock) = (files, clock);
            _last = BeginAsync(start);
        }

        public EarsStore Of { get; }

        /// <summary>Any thread.</summary>
        public bool IsOver => _isOver;

        public string Fault => _isOver && _why.Error is { Retryable: false } error ? error.Message : "";

        /// <summary>Asked every second, also by the race: one that has ended is not asked, because Windows would answer with an error.</summary>
        public (TimeSpan, float) Cost => IsOver ? default : _helper?.Cost ?? default;

        private async Task BeginAsync(Func<string, IEarsHelper> start)
        {
            try
            {
                var said = await Task.Run(() =>
                {
                    var helper = start(Of.Folder);
                    lock (_gate)
                    {
                        _helper = helper;
                        // Nobody wants it any more.
                        if (IsOver) helper.Dispose();
                    }
                    return EarsLine.Read(helper.Output);
                }).WaitAsync(TimeSpan.FromSeconds(LongestStart), _clock).ConfigureAwait(false);
                switch (said?.Kind)
                {
                    case EarsLine.Ready: return;
                    case EarsLine.Damaged:
                        _why = Error("ears_off", "One of the files of his free ears is damaged or gone. The page Engineer gets it again.");
                        Of.Spoiled(Encoding.UTF8.GetString(said.Value.Content));
                        break;
                    case EarsLine.Broken:
                        Log.Warn($"free ears: {Encoding.UTF8.GetString(said.Value.Content)}");
                        _why = Error("ears_off", "His free ears did not start. The log says why.");
                        break;
                }
            }
            catch (Win32Exception error)
            {
                Log.Error("starting the free ears", error);
                _why = Error("ears_off", "Windows does not let his free ears start. A virus scanner may be the reason.");
            }
            catch (Exception error) when (error is TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                Log.Info($"free ears: {error.Message}");
            }
            Dispose();
        }

        public Task<(float Certainty, string Text, string Other)> AskAsync(Language spoken, byte[] sound, CancellationToken stop)
        {
            lock (_gate)
            {
                var answer = AskAsync(_last, spoken, sound, stop);
                _last = answer;
                return answer;
            }
        }

        private async Task<(float, string, string)> AskAsync(Task before, Language spoken, byte[] sound, CancellationToken stop)
        {
            var seconds = sound.Length / 2.0 / Rate;
            var usual = TimeSpan.FromSeconds(Late + (seconds / 4));
            using var late = _clock.CreateTimer(_ => Hurry(true), null, usual, Timeout.InfiniteTimeSpan);
            try
            {
                await before.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
                if (IsOver) throw _why;
                // The driver has gone on to something else before his turn came.
                stop.ThrowIfCancellationRequested();
                late.Change(usual, Timeout.InfiniteTimeSpan);
                var began = _clock.GetTimestamp();
                var said = await Task.Run(() =>
                {
                    EarsLine.Write(_helper!.Input, EarsLine.Sound, [.. Encoding.ASCII.GetBytes(spoken.Code()[..2]), .. sound]);
                    return EarsLine.Read(_helper.Output);
                }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(LongestThought + seconds), _clock, CancellationToken.None).ConfigureAwait(false);
                if (said is { Kind: EarsLine.Text, Content: { Length: >= sizeof(float) } content })
                {
                    var heard = EarsLine.Unpack(content);
                    // Never what he has said.
                    Log.Info($"free ears: {seconds:F1} s of sound took {_clock.GetElapsedTime(began).TotalSeconds:F2} s, {heard.Certainty * 100:F0} % certain");
                    return heard;
                }
            }
            catch (Exception error) when (error is TimeoutException or IOException or ObjectDisposedException or InvalidOperationException)
            {
                Log.Info($"free ears: {error.Message}");
            }
            finally
            {
                Hurry(false);
            }
            Dispose();
            throw _why;
        }

        private void Hurry(bool on)
        {
            lock (_gate)
                if (!_isOver) _helper?.Hurry(on);
        }

        /// <summary>Ends the helper, whatever it is doing.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                _isOver = true;
                _helper?.Dispose();
            }
        }
    }
}
