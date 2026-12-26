using System.Runtime.InteropServices;
using Wsr.Core.Util;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Records while somebody holds the button, and only then: before and after, no microphone is open. Each recording has a
/// thread of its own, so a slow driver never keeps anybody waiting.
/// </summary>
public sealed class Microphone(ISoundSystem system) : IMicrophone
{
    private readonly DeviceList _devices = new(system.Microphones);
    /// <summary>What the latest recording has to say. The older ones keep their news to themselves.</summary>
    private volatile Func<string> _news = () => "";
    private int _threads;

    /// <summary>Milliseconds. Bluetooth headsets need more than one second to start.</summary>
    internal int SlowestAnswer { get; init; } = 1500;

    /// <summary>Never waits: Windows is asked in the background, so the first answer is empty. Ask again a moment later.</summary>
    public IReadOnlyList<AudioDevice> Devices => _devices.Get();

    /// <summary>False until Windows has answered: an empty list says nothing before.</summary>
    public bool KnowsDevices => _devices.IsKnown;

    public string Problem => _news();

    /// <summary>How loud it is right now, 0..1 from a quiet room to the loudest speech. 0 when nobody records.</summary>
    public float Loudness => _loudness();
    private volatile Func<float> _loudness = static () => 0;

    public IDisposable Record(string deviceId, int sampleRate, SoundHandler onSound)
    {
        var recording = new Recording(this, deviceId, sampleRate, onSound);
        (_news, _loudness) = (() => recording.Problem, () => recording.Loudness);
        return recording;
    }

    private (IOpenMicrophone Open, string Problem) Open(string asked, int sampleRate)
    {
        try
        {
            return (system.OpenMicrophone(asked, sampleRate), "");
        }
        catch (ExternalException fault) when (asked.Length > 0 && fault.ErrorCode != SoundFault.Denied)
        {
            return (system.OpenMicrophone("", sampleRate), "The chosen microphone does not work or is not connected, so the Windows default is used.");
        }
    }

    private static string Explain(ExternalException fault) => fault.ErrorCode switch
    {
        SoundFault.NotFound => "No microphone found. Plug one in, or switch it on in the Windows sound settings.",
        SoundFault.Denied => "Windows does not let programs use the microphone. Change it in Windows Settings > Privacy & security > Microphone > Let desktop apps access your microphone.",
        SoundFault.InUse => "Another program keeps the microphone for itself. Close that program or choose another microphone.",
        SoundFault.NoService => "The sound service of Windows is not running. Restart the PC.",
        _ => $"The microphone does not work. Plug it in again or choose another one. (Windows says {fault.ErrorCode:X8})",
    };

    private sealed class Recording : IDisposable
    {
        private const string NoAnswer = "The microphone does not answer. Unplug it and plug it in again, or choose another one.";
        private const string Silent = "The microphone is silent. Check its mute switch and its volume, and Windows Settings > Privacy & security > Microphone.";
        /// <summary>-50 dB. A microphone that is switched on hears more than this as soon as somebody talks.</summary>
        private const int Dead = 104;
        /// <summary>Decibels: a quiet room, and somebody who speaks up.</summary>
        private const double Room = -46, Loud = -6;
        /// <summary>A thread that hangs in a driver cannot be ended. When so many hang, one more would hang too.</summary>
        private const int MostThreads = 10;
        private readonly Microphone _owner;
        private readonly string _deviceId;
        private readonly int _sampleRate;
        private readonly SoundHandler _collect;
        private readonly Lock _gate = new();
        private readonly byte[] _block;
        private readonly long _start = Environment.TickCount64;
        private long _end = long.MaxValue;
        private int _filled, _peak, _blocks;
        /// <summary>Null when the recording is over.</summary>
        private volatile SoundHandler? _onSound;
        private volatile bool _answered;
        private volatile string _problem = "";
        /// <summary>Of the last piece of sound.</summary>
        private volatile int _swing;

        public Recording(Microphone owner, string deviceId, int sampleRate, SoundHandler onSound)
        {
            (_owner, _deviceId, _sampleRate, _onSound, _collect) = (owner, deviceId, sampleRate, onSound, Collect);
            _block = new byte[sampleRate / 50 * 2];
            if (Volatile.Read(ref owner._threads) >= MostThreads) return;
            Interlocked.Increment(ref owner._threads);
            new Thread(Run) { Name = "microphone", IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>Looks at the clock itself: a driver that hangs reports nothing.</summary>
        public string Problem => _problem.Length == 0 && !_answered && Math.Min(Environment.TickCount64, Volatile.Read(ref _end)) - _start > _owner.SlowestAnswer ? NoAnswer : _problem;

        public float Loudness => IsOver ? 0 : (float)Math.Clamp((Level.Decibels(_swing) - Room) / (Loud - Room), 0, 1);

        /// <summary>Waits at most for a piece that is being handed over, never for Windows.</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (IsOver) return;
                _onSound = null;
                Volatile.Write(ref _end, Environment.TickCount64);
            }
        }

        private bool IsOver => _onSound is null;

        private void Run()
        {
            var logged = 0;
            while (!IsOver)
            {
                try
                {
                    var (open, problem) = _owner.Open(_deviceId, _sampleRate);
                    using var microphone = open;
                    if (IsOver) break;
                    _problem = problem;
                    while (!IsOver)
                    {
                        open.Read(_collect);
                        Thread.Sleep(10);
                    }
                }
                catch (ExternalException fault)
                {
                    // What a slow driver tells after the end is of no use to anybody.
                    if (IsOver) break;
                    _problem = Explain(fault);
                    if (logged != fault.ErrorCode) Log.Warn($"microphone: {fault.Message}");
                    logged = fault.ErrorCode;
                    Thread.Sleep(300);
                }
                catch (Exception error)
                {
                    Log.Error("microphone", error);
                    break;
                }
            }
            Interlocked.Decrement(ref _owner._threads);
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
                if (IsOver) return;
                Watch();
                lock (_gate) _onSound?.Invoke(_block);
            }
        }

        /// <summary>Muted headsets and the privacy switch of Windows may give no error, only silence. Half a second of it is enough: many questions are short.</summary>
        private void Watch()
        {
            _answered = true;
            _swing = Level.Peak(MemoryMarshal.Cast<byte, short>(_block));
            _peak = Math.Max(_peak, _swing);
            if (_peak < Dead && ++_blocks == 25) _problem = Silent;
            else if (_peak >= Dead && _problem == Silent) _problem = "";
        }
    }
}
