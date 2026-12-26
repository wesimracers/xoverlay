using System.Diagnostics;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;

namespace Wsr.App.Sound;

/// <summary>
/// Plays into nothing, as fast as a real speaker, and hears only silence. For trial runs of the whole app on machines without
/// a sound card: started with --no-sound.
/// </summary>
/// <param name="spoken">A folder with sound files, from --spoken: every time the microphone is opened somebody says the next one of them. Null = nobody says a word.</param>
internal sealed class NoSound(string? spoken = null) : ISoundSystem
{
    private readonly Queue<string> _spoken = new(spoken is null ? [] : Directory.GetFiles(spoken, "*.wav").Order());
    private static readonly AudioDevice Nowhere = new("nowhere", "Nowhere", Default: true);

    public IReadOnlyList<AudioDevice> Speakers() => [Nowhere];
    public IReadOnlyList<AudioDevice> Microphones() => [Nowhere];
    public string DefaultSpeaker() => Nowhere.Id;
    public IOpenSpeaker OpenSpeaker(string deviceId) => new Hole();
    public IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate) => new Pretended(sampleRate, _spoken.TryDequeue(out var file) ? Wav.Read(File.ReadAllBytes(file)).Pcm : default);

    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    private sealed class Hole : IOpenSpeaker
    {
        private const int Audible = 60;
        private long _written, _heard, _silent, _pause = Mixer.Rate;
        private double _looked = Now;

        public string Id => Nowhere.Id;
        public bool Bluetooth => false;
        public bool Muted => false;
        public int Waiting => (int)(_written - Heard.Samples);

        public (long Samples, double Time) Heard
        {
            get
            {
                var now = Now;
                _heard = Math.Min(_written, _heard + (long)((now - _looked) * Mixer.Rate));
                _looked = now;
                return (_heard, now);
            }
        }

        public void Write(ReadOnlySpan<short> sound)
        {
            var (heard, now) = Heard;
            foreach (var sample in sound)
            {
                _silent = Math.Abs((int)sample) < Audible ? _silent + 1 : 0;
                // The diary says when something begins after a silence, so that a trial run can hold it against the clock of a pretend game.
                if (_silent == 0 && _pause > Mixer.Rate / 20) Log.Info($"no sound: something begins at {now + ((_written - heard) / (double)Mixer.Rate):F4}");
                _pause = _silent;
                _written++;
            }
        }

        public void Dispose()
        {
        }
    }

    /// <param name="said">With the same rate.</param>
    private sealed class Pretended(int sampleRate, ReadOnlyMemory<byte> said) : IOpenMicrophone
    {
        private double _read = Now;

        public void Read(SoundHandler onSound)
        {
            var now = Now;
            var sound = new byte[(int)((now - _read) * sampleRate) * 2];
            var part = said[..Math.Min(sound.Length, said.Length)];
            part.CopyTo(sound);
            said = said[part.Length..];
            onSound(sound);
            _read = now;
        }

        public void Dispose()
        {
        }
    }
}
