using System.Runtime.InteropServices;
using Wsr.Core.Util;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Records while somebody holds the button, and only then: before and after, no microphone is open. Each recording has a
/// thread of its own, so a slow driver never keeps anybody waiting.
/// </summary>
public sealed class Microphone(ISoundSystem system) : IMicrophone
{
    private const string NoAnswer = "The microphone does not answer. Unplug it and plug it in again, or choose another one.";
    private const string Silent = "The microphone is silent. Check its mute switch and its volume, and Windows Settings > Privacy & security > Microphone.";
    private readonly DeviceList _devices = new(system.Microphones);
    private volatile string _problem = "";
    /// <summary>When the recording began that has not brought any sound yet, 0 = there is none.</summary>
    private long _waitingSince;

    /// <summary>Milliseconds. Bluetooth headsets need more than one second to start.</summary>
    internal int SlowestAnswer { get; init; } = 1500;

    public IReadOnlyList<AudioDevice> Devices => _devices.Get();

    public string Problem
    {
        get
        {
            NoteSlowAnswer();
            return _problem;
        }
    }

    public IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound)
    {
        _problem = "";
        Volatile.Write(ref _waitingSince, Environment.TickCount64);
        return new Recording(this, deviceId, sampleRate, onSound);
    }

    private void NoteSlowAnswer()
    {
        var since = Volatile.Read(ref _waitingSince);
        if (since > 0 && Environment.TickCount64 - since > SlowestAnswer && _problem.Length == 0) _problem = NoAnswer;
    }

    private (IOpenMicrophone Open, string Problem) Open(string asked, int sampleRate)
    {
        if (asked.Length == 0) return (system.OpenMicrophone("", sampleRate), "");
        try
        {
            return (system.OpenMicrophone(asked, sampleRate), "");
        }
        catch (SoundException fault) when (fault.Code != SoundException.Denied)
        {
            return (system.OpenMicrophone("", sampleRate), "The chosen microphone does not work or is not connected, so the Windows default is used.");
        }
    }

    private static string Explain(SoundException fault) => fault.Code switch
    {
        SoundException.NotFound => "No microphone found. Plug one in, or switch it on in the Windows sound settings.",
        SoundException.Denied => "Windows does not let programs use the microphone. Change it in Windows Settings > Privacy & security > Microphone > Let desktop apps access your microphone.",
        SoundException.InUse => "Another program keeps the microphone for itself. Close that program or choose another microphone.",
        SoundException.NoService => "The sound service of Windows is not running. Restart the PC.",
        _ => $"The microphone does not work. Plug it in again or choose another one. (Windows says {fault.Code:X8})",
    };

    private sealed class Recording : IDisposable
    {
        /// <summary>-50 dB. A microphone that is switched on hears more than this as soon as somebody talks.</summary>
        private const int Dead = 104;
        private readonly Microphone _owner;
        private readonly string _deviceId;
        private readonly int _sampleRate;
        private readonly SoundHandler _onSound, _collect;
        private readonly Lock _gate = new();
        private readonly byte[] _block;
        private int _filled, _peak, _blocks;
        private volatile bool _over;

        public Recording(Microphone owner, string deviceId, int sampleRate, SoundHandler onSound)
        {
            (_owner, _deviceId, _sampleRate, _onSound, _collect) = (owner, deviceId, sampleRate, onSound, Collect);
            _block = new byte[sampleRate / 50 * 2];
            new Thread(Run) { Name = "microphone", IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>Waits at most for a piece that is being handed over, never for Windows.</summary>
        public void Dispose()
        {
            lock (_gate) _over = true;
            _owner.NoteSlowAnswer();
            Volatile.Write(ref _owner._waitingSince, 0);
        }

        /// <summary>A slow driver may come back when this recording is over and the next one runs: then nothing may be said any more.</summary>
        private void Run()
        {
            var logged = 0;
            while (!_over)
            {
                try
                {
                    var (open, problem) = _owner.Open(_deviceId, _sampleRate);
                    using var microphone = open;
                    if (_over) return;
                    _owner._problem = problem;
                    while (!_over)
                    {
                        open.Read(_collect);
                        Thread.Sleep(10);
                    }
                }
                catch (SoundException fault)
                {
                    if (_over) return;
                    _owner._problem = Explain(fault);
                    if (logged != fault.Code) Log.Warn($"microphone: {fault.Message}");
                    logged = fault.Code;
                    Thread.Sleep(300);
                }
                catch (Exception error)
                {
                    Log.Error("microphone", error);
                    return;
                }
            }
        }

        private void Collect(ReadOnlySpan<byte> sound)
        {
            while (sound.Length > 0)
            {
                var part = sound[..Math.Min(sound.Length, _block.Length - _filled)];
                part.CopyTo(_block.AsSpan(_filled));
                _filled += part.Length;
                sound = sound[part.Length..];
                if (_filled < _block.Length) return;
                _filled = 0;
                if (_over) return;
                Watch();
                lock (_gate) if (!_over) _onSound(_block);
            }
        }

        /// <summary>Muted headsets and the privacy switch of Windows may give no error, only silence.</summary>
        private void Watch()
        {
            Volatile.Write(ref _owner._waitingSince, 0);
            _peak = Math.Max(_peak, Level.Peak(MemoryMarshal.Cast<byte, short>(_block)));
            if (_peak >= Dead && _owner._problem is Silent or NoAnswer) _owner._problem = "";
            else if (_peak < Dead && ++_blocks == 50) _owner._problem = Silent;
        }
    }
}
