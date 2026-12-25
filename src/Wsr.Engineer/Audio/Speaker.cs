using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.Core.Race;
using Wsr.Core.Util;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Plays the engineer. Only a thread of its own talks to Windows, so nobody else ever waits for a driver. The thread lives
/// while there is something to play and a few seconds longer. When a speaker vanishes in mid-sentence the next one goes on:
/// first the chosen one, then the Windows default.
/// </summary>
public sealed class Speaker(ISoundSystem system) : ISpeaker
{
    /// <summary>How far the sound is written ahead: enough for a busy PC, short enough for a quick stop. It follows the PC up and down in steps.</summary>
    private const int LeastAhead = Mixer.Rate * 6 / 100, MostAhead = Mixer.Rate * 16 / 100, AheadStep = Mixer.Rate / 50;
    private readonly Mixer _mixer = new();
    private readonly DeviceList _devices = new(system.Speakers);
    private readonly Lock _gate = new();
    /// <summary>Null = no thread, nothing open. A thread that finds another one here has been left behind.</summary>
    private volatile Thread? _thread;
    private volatile string _deviceId = "", _problem = "", _openId = "";
    private int _ahead = LeastAhead, _hangs;
    private double _alive, _restUntil;
    private bool _cued;
    private volatile bool _isBluetooth;

    /// <summary>Seconds until a speaker is open and awake. Many headsets swallow the first sound.</summary>
    private const double WakesIn = 0.8;
    /// <summary>Milliseconds that a sound needs from Windows to the ear: by cable or with a stick of its own, and by Bluetooth, where it depends on the headset. The first one also holds the age of what the game says.</summary>
    public const int UsualDelay = 25, UsualBluetoothDelay = 250;

    /// <summary>Seconds after the last sound. An answer comes sooner, so the click and the answer share one open speaker.</summary>
    internal double KeepOpen { get; init; } = 4;
    /// <summary>Seconds without a working speaker. Older speech would no longer be true.</summary>
    internal double Patience { get; init; } = 2;
    /// <summary>Seconds a driver may take before its thread is left behind.</summary>
    internal double Hopeless { get; init; } = 5;

    /// <summary>What the driver has set for single speakers, see <see cref="Core.Settings.EngineerSettings.SpeakerDelays"/>.</summary>
    public IReadOnlyDictionary<string, int> Delays { get; set; } = new Dictionary<string, int>();

    /// <summary>Never waits: Windows is asked in the background, so the first answer is empty. Ask again a moment later.</summary>
    public IReadOnlyList<AudioDevice> Devices => _devices.Get();
    /// <summary>What is wrong and what to do, for the user. Empty when all is well.</summary>
    public string Problem => _problem;
    public TimeSpan Heard => _mixer.Heard(Now);
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Configure(string deviceId, float volume, bool radio)
    {
        _mixer.Set(volume, radio);
        if (_deviceId == deviceId) return;
        // What was wrong with the old one says nothing about this one.
        (_deviceId, _problem) = (deviceId, "");
        lock (_gate) _restUntil = 0;
    }

    public TimeSpan Play(ReadOnlySpan<byte> pcm, int sampleRate)
    {
        LeaveHungThread();
        var end = _mixer.Add(pcm, sampleRate);
        StartThread();
        return end;
    }

    public void Click(bool down)
    {
        LeaveHungThread();
        _mixer.Click(down);
        StartThread();
    }

    public TimeSpan Stop() => _mixer.Stop();

    /// <summary>
    /// The next braking point, or the next place for the throttle: it is heard exactly then. After every frame, always from the
    /// same thread, because its moment moves with the car; one that is far away costs nothing. None = silence.
    /// </summary>
    /// <param name="volume">See <see cref="Mixer.Cue"/>.</param>
    public void Cue(in TargetCue cue, float volume)
    {
        // What was set for another speaker says nothing about this one: a quarter of a second too late is sixteen metres.
        var delay = (Delays.TryGetValue(_openId, out var known) ? known : _isBluetooth ? UsualBluetoothDelay : UsualDelay) / 1000.0;
        var isNear = cue.At - Now < CueCaller.Lead + WakesIn + delay;
        if (!isNear && !_cued) return;
        _cued = isNear;
        if (!_mixer.Cue(isNear ? cue : TargetCue.None, volume, delay)) return;
        LeaveHungThread();
        // Whoever drives does not wait until Windows has made a thread.
        if (_thread is null) ThreadPool.UnsafeQueueUserWorkItem(static speaker => speaker.StartThread(), this, preferLocal: false);
    }

    public async Task WhenSilentAsync(CancellationToken stop)
    {
        while (!_mixer.AllHeard(Now))
        {
            LeaveHungThread();
            await Task.Delay(20, stop).ConfigureAwait(false);
        }
    }

    private void StartThread()
    {
        lock (_gate)
        {
            if (_thread is not null) return;
            if (Now < _restUntil)
            {
                _mixer.Forget();
                return;
            }
            _alive = Now;
            _thread = new Thread(Run) { Name = "sound", IsBackground = true, Priority = ThreadPriority.Highest };
            _thread.Start();
        }
    }

    /// <summary>A thread that hangs in a driver cannot be ended. The pauses grow, so that a broken driver does not collect many.</summary>
    private void LeaveHungThread()
    {
        lock (_gate)
        {
            if (_thread is null || Now - _alive < Hopeless) return;
            _thread = null;
            _restUntil = Now + (30 * ++_hangs);
        }
        _mixer.Forget();
        _problem = "The speaker does not answer. Unplug it and plug it in again, or choose another one.";
        Log.Warn("the speaker hangs, its thread was left behind");
    }

    private void Run()
    {
        IOpenSpeaker? open = null;
        try
        {
            var asked = "";
            double failingSince = double.NaN, tookSound = 0, nextLook = 0;
            while (StillMine())
            {
                try
                {
                    if (open is not null && (asked != _deviceId || (asked.Length == 0 && DefaultMoved(open, ref nextLook)))) Close(ref open);
                    if (open is null)
                    {
                        asked = _deviceId;
                        (open, var problem) = Open(asked);
                        if (!StillMine()) return;
                        (_problem, tookSound, nextLook) = (problem, Now, Now + (KeepOpen / 4));
                        (_openId, _isBluetooth) = (open.Id, open.Bluetooth);
                        _mixer.SpeakerChanged();
                        _ahead = Math.Max(LeastAhead, _ahead - AheadStep);
                        Write(open, _ahead);
                    }
                    else if (Refill(open)) (tookSound, failingSince, _hangs) = (Now, double.NaN, 0);
                    else if (Now - tookSound > Patience / 2) throw new ExternalException("It takes no sound any more.", SoundFault.Stalled);
                }
                catch (ExternalException fault)
                {
                    Close(ref open);
                    if (!StillMine()) return;
                    _mixer.SpeakerChanged();
                    if (double.IsNaN(failingSince))
                    {
                        failingSince = Now;
                        Log.Warn($"speaker: {fault.Message}");
                    }
                    else if (Now - failingSince >= Patience)
                    {
                        _problem = Explain(fault);
                        _mixer.Forget();
                    }
                }
                if (IsOver(open)) return;
                Thread.Sleep(open is null ? 200 : 10);
            }
        }
        catch (Exception error)
        {
            Log.Error("speaker", error);
            if (!StillMine()) return;
            _mixer.Forget();
            lock (_gate) _thread = null;
        }
        finally
        {
            open?.Dispose();
        }
    }

    /// <summary>
    /// False when this thread was left behind while it hung in a driver: another one may be at work, so hands off the mixer.
    /// Asked after every call to Windows; it is the thread's sign of life at the same time.
    /// </summary>
    private bool StillMine()
    {
        lock (_gate)
        {
            if (_thread != Thread.CurrentThread) return false;
            _alive = Now;
            return true;
        }
    }

    private bool IsOver(IOpenSpeaker? open)
    {
        lock (_gate)
        {
            if (_thread != Thread.CurrentThread) return true;
            if (_mixer.Busy || (open is not null && _mixer.StillFor < KeepOpen)) return false;
            _thread = null;
            return true;
        }
    }

    private (IOpenSpeaker Open, string Problem) Open(string asked)
    {
        try
        {
            var open = system.OpenSpeaker(asked);
            return (open, open.Muted ? "wesimracers is turned down in the volume mixer of Windows. Right-click the speaker in the task bar to open it." : "");
        }
        catch (ExternalException fault) when (asked.Length > 0)
        {
            return (system.OpenSpeaker(""), fault.ErrorCode switch
            {
                SoundFault.NotFound or SoundFault.PulledOut => "The chosen speaker is not connected, so the Windows default is used.",
                SoundFault.InUse => "Another program keeps the chosen speaker for itself, so the Windows default is used.",
                _ => "The chosen speaker does not work, so the Windows default is used.",
            });
        }
    }

    /// <summary>False when the speaker has taken nothing since the last time.</summary>
    private bool Refill(IOpenSpeaker open)
    {
        var waiting = open.Waiting;
        var (samples, time) = open.Heard;
        if (!StillMine()) return false;
        _mixer.Report(samples, time);
        // It ran dry: this PC is very busy.
        if (waiting == 0) _ahead = Math.Min(MostAhead, _ahead + AheadStep);
        if (waiting >= _ahead) return false;
        Write(open, _ahead - waiting);
        return true;
    }

    private void Write(IOpenSpeaker open, int count)
    {
        Span<short> sound = stackalloc short[count];
        _mixer.Render(sound);
        open.Write(sound);
    }

    private bool DefaultMoved(IOpenSpeaker open, ref double nextLook)
    {
        if (Now < nextLook) return false;
        nextLook = Now + (KeepOpen / 4);
        return system.DefaultSpeaker() != open.Id;
    }

    private static void Close(ref IOpenSpeaker? open)
    {
        open?.Dispose();
        open = null;
    }

    private static string Explain(ExternalException fault) => fault.ErrorCode switch
    {
        SoundFault.NotFound => "No speaker or headset found. Plug one in, or switch it on in the Windows sound settings.",
        SoundFault.InUse => "Another program keeps the speaker for itself. Close that program or choose another speaker.",
        SoundFault.NoService => "The sound service of Windows is not running. Restart the PC.",
        _ => $"The speaker does not work. Plug it in again or choose another one. (Windows says {fault.ErrorCode:X8})",
    };
}
