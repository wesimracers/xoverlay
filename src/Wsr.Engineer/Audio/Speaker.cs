using System.Diagnostics;
using Wsr.Core.Util;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Plays the engineer. Only a thread of its own talks to Windows, so nobody else ever waits for a driver. The thread lives
/// while there is something to play and a few seconds longer. When a speaker vanishes in mid-sentence the next one goes on:
/// first the chosen one, then the Windows default.
/// </summary>
public sealed class Speaker(ISoundSystem system) : ISpeaker
{
    /// <summary>How far the sound is written ahead: enough for a busy PC, short enough for a quick stop.</summary>
    private const int FirstAhead = Mixer.Rate * 6 / 100, MostAhead = Mixer.Rate * 16 / 100;
    private readonly Mixer _mixer = new();
    private readonly DeviceList _devices = new(system.Speakers);
    private readonly Lock _gate = new();
    /// <summary>Null = no thread, nothing open. A thread that finds another one here has been left behind.</summary>
    private volatile Thread? _thread;
    private volatile string _deviceId = "", _problem = "";
    private int _ahead = FirstAhead, _hangs;
    private double _alive, _restUntil;

    /// <summary>Seconds after the last sound. An answer comes sooner, so the click and the answer share one open speaker.</summary>
    internal double KeepOpen { get; init; } = 4;
    /// <summary>Seconds without a working speaker. Older speech would no longer be true.</summary>
    internal double Patience { get; init; } = 2;
    /// <summary>Seconds a driver may take before its thread is left behind.</summary>
    internal double Hopeless { get; init; } = 5;

    public IReadOnlyList<AudioDevice> Devices => _devices.Get();
    public string Problem => _problem;
    public TimeSpan Heard => _mixer.Heard(Now);
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public void Configure(string deviceId, float volume, bool radio)
    {
        _mixer.Set(volume, radio);
        if (_deviceId == deviceId) return;
        _deviceId = deviceId;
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
            Volatile.Write(ref _alive, Now);
            _thread = new Thread(Run) { Name = "sound", IsBackground = true, Priority = ThreadPriority.Highest };
            _thread.Start();
        }
    }

    /// <summary>A thread that hangs in a driver cannot be ended. The pauses grow, so that a broken driver does not collect many.</summary>
    private void LeaveHungThread()
    {
        lock (_gate)
        {
            if (_thread is null || Now - Volatile.Read(ref _alive) < Hopeless) return;
            _thread = null;
            _restUntil = Now + (30 * ++_hangs);
        }
        _mixer.Forget();
        _problem = "The speaker does not answer. Unplug it and plug it in again, or choose another one.";
        Log.Warn("the speaker hangs, its thread was left behind");
    }

    private void Run()
    {
        var me = Thread.CurrentThread;
        IOpenSpeaker? open = null;
        try
        {
            var asked = "";
            double failingSince = double.NaN, tookSound = 0, nextLook = 0;
            while (_thread == me)
            {
                Volatile.Write(ref _alive, Now);
                try
                {
                    if (open is not null && (asked != _deviceId || (asked.Length == 0 && DefaultMoved(open, ref nextLook)))) Close(ref open);
                    if (open is null)
                    {
                        asked = _deviceId;
                        open = Open(asked);
                        Write(open, _ahead);
                        (tookSound, nextLook) = (Now, Now + (KeepOpen / 4));
                    }
                    else if (Refill(open)) (tookSound, failingSince, _hangs) = (Now, double.NaN, 0);
                    else if (Now - tookSound > Patience / 2) throw new SoundException(SoundException.Stalled);
                }
                catch (SoundException fault)
                {
                    Close(ref open);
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
            lock (_gate) if (_thread == me) _thread = null;
            _mixer.Forget();
        }
        finally
        {
            open?.Dispose();
        }
    }

    private bool IsOver(IOpenSpeaker? open)
    {
        lock (_gate)
        {
            if (_mixer.Busy || (open is not null && _mixer.StillFor < KeepOpen)) return false;
            if (_thread == Thread.CurrentThread) _thread = null;
            return true;
        }
    }

    private IOpenSpeaker Open(string asked)
    {
        SoundException? first = null;
        foreach (var id in asked.Length > 0 ? [asked, ""] : (string[])[""])
        {
            try
            {
                var open = system.OpenSpeaker(id);
                _problem = first?.Code == SoundException.InUse ? "Another program keeps the chosen speaker for itself, so the Windows default is used."
                    : first is not null ? "The chosen speaker is not connected, so the Windows default is used."
                    : open.Muted ? "wesimracers is turned down in the volume mixer of Windows. Right-click the speaker in the task bar to open it." : "";
                return open;
            }
            catch (SoundException fault)
            {
                first ??= fault;
            }
        }
        throw first!;
    }

    /// <summary>False when the speaker has taken nothing since the last time.</summary>
    private bool Refill(IOpenSpeaker open)
    {
        var waiting = open.Waiting;
        // It ran dry: this PC is very busy. Stay further ahead from now on.
        if (waiting == 0) _ahead = Math.Min(MostAhead, _ahead + (Mixer.Rate / 50));
        if (waiting < _ahead) Write(open, _ahead - waiting);
        var (samples, time) = open.Heard;
        _mixer.Report(samples, time);
        return waiting < _ahead;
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

    private void Close(ref IOpenSpeaker? open)
    {
        open?.Dispose();
        open = null;
        _mixer.SpeakerChanged();
    }

    private static string Explain(SoundException fault) => fault.Code switch
    {
        SoundException.NotFound => "No speaker or headset found. Plug one in, or switch it on in the Windows sound settings.",
        SoundException.InUse => "Another program keeps the speaker for itself. Close that program or choose another speaker.",
        SoundException.NoService => "The sound service of Windows is not running. Restart the PC.",
        _ => $"The speaker does not work. Plug it in again or choose another one. (Windows says {fault.Code:X8})",
    };
}
