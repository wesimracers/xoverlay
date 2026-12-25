using System.Runtime.InteropServices;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Tests;

/// <summary>
/// Sound hardware for tests, five times faster than life. Devices can be unplugged, belong to another program or hang.
/// The first device in <see cref="Plugged"/> is the Windows default.
/// </summary>
internal sealed class FakeSound : ISoundSystem
{
    private readonly Lock _gate = new();
    private readonly Queue<short[]> _spoken = new();
    public List<string> Plugged { get; } = [];
    public Dictionary<string, int> Faults { get; } = [];
    public Dictionary<string, List<short>> Heard { get; } = [];
    /// <summary>The cable of a device comes out after this many samples.</summary>
    public (string Id, int After) Accident { get; set; } = ("", 0);
    public ManualResetEventSlim Works { get; } = new(true);
    public bool Muted { get; set; }
    public bool Bluetooth { get; set; }
    /// <summary>The speaker opens and takes sound, but its clock stands still.</summary>
    public bool Frozen { get; set; }
    /// <summary>So many times in a row the PC is so busy that everything written is already gone.</summary>
    public int Stalls { get; set; }
    /// <summary>How much every speaker got before it started.</summary>
    public List<int> FirstWrites { get; } = [];
    public int Open;
    public int Opened;
    /// <summary>How often somebody wanted to open something.</summary>
    public int Asked;

    public IReadOnlyList<AudioDevice> Speakers()
    {
        Works.Wait();
        lock (_gate) return [.. Plugged.Select((id, place) => new AudioDevice(id, $"Name of {id}", place == 0))];
    }

    public IReadOnlyList<AudioDevice> Microphones() => Speakers();

    public string DefaultSpeaker() => Find("");

    public IOpenSpeaker OpenSpeaker(string deviceId) => new Out(this, Find(deviceId));

    public IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate) => new In(this, Find(deviceId));

    public void Plug(string id)
    {
        lock (_gate) Plugged.Insert(0, id);
    }

    /// <summary>The microphone hears this; afterwards it delivers nothing.</summary>
    public void Speak(short[] sound)
    {
        lock (_gate) _spoken.Enqueue(sound);
    }

    public void Unplug(string id)
    {
        lock (_gate) Plugged.Remove(id);
    }

    public short[] HeardOn(string id)
    {
        lock (_gate) return Heard.TryGetValue(id, out var sound) ? [.. sound] : [];
    }

    private string Find(string id)
    {
        Interlocked.Increment(ref Asked);
        Works.Wait();
        lock (_gate)
        {
            if (id.Length == 0) id = Plugged.FirstOrDefault() ?? throw new ExternalException("", SoundFault.NotFound);
            if (!Plugged.Contains(id)) throw new ExternalException("", SoundFault.NotFound);
            return Faults.TryGetValue(id, out var code) ? throw new ExternalException("", code) : id;
        }
    }

    private void MustBeThere(string id)
    {
        Works.Wait();
        lock (_gate) if (!Plugged.Contains(id)) throw new ExternalException("", SoundFault.PulledOut);
    }

    private sealed class Out : IOpenSpeaker
    {
        private readonly FakeSound _pc;
        private long _written, _fetched;

        public Out(FakeSound pc, string id)
        {
            (_pc, Id) = (pc, id);
            Interlocked.Increment(ref pc.Open);
            Interlocked.Increment(ref pc.Opened);
        }

        public string Id { get; }
        public bool Muted => _pc.Muted;
        public bool Bluetooth => _pc.Bluetooth;

        public int Waiting
        {
            get
            {
                _pc.MustBeThere(Id);
                if (!_pc.Frozen) _fetched = _pc.Stalls-- > 0 ? _written : Math.Min(_written, _fetched + 1200);
                return (int)(_written - _fetched);
            }
        }

        public (long Samples, double Time) Heard => (_fetched, System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);

        public void Write(ReadOnlySpan<short> sound)
        {
            if (Id == _pc.Accident.Id && _written >= _pc.Accident.After) _pc.Unplug(Id);
            _pc.MustBeThere(Id);
            lock (_pc._gate)
            {
                if (_written == 0) _pc.FirstWrites.Add(sound.Length);
                _written += sound.Length;
                if (!_pc.Heard.TryGetValue(Id, out var all)) _pc.Heard[Id] = all = [];
                all.AddRange(sound);
            }
        }

        public void Dispose() => Interlocked.Decrement(ref _pc.Open);
    }

    private sealed class In : IOpenMicrophone
    {
        private readonly FakeSound _pc;
        private readonly string _id;

        public In(FakeSound pc, string id)
        {
            (_pc, _id) = (pc, id);
            Interlocked.Increment(ref pc.Open);
        }

        public void Read(SoundHandler onSound)
        {
            _pc.MustBeThere(_id);
            while (true)
            {
                short[]? piece;
                lock (_pc._gate) if (!_pc._spoken.TryDequeue(out piece)) return;
                onSound(MemoryMarshal.AsBytes(piece.AsSpan()));
            }
        }

        public void Dispose() => Interlocked.Decrement(ref _pc.Open);
    }
}

/// <summary>A voice that says every word as a beep of a tenth of a second, with silence around it.</summary>
internal sealed class FakeEngine(int sampleRate, params VoiceInfo[] voices) : IVoiceEngine
{
    public List<string> Said { get; } = [];
    public bool Broken { get; set; }
    /// <summary>Milliseconds per sentence.</summary>
    public int Takes { get; set; }
    public ManualResetEventSlim Works { get; } = new(true);
    public bool Disposed { get; private set; }

    public IReadOnlyList<VoiceInfo> Voices => voices;

    public (short[] Sound, int SampleRate) Speak(int voice, string text)
    {
        Works.Wait();
        Thread.Sleep(Takes);
        if (Broken) throw new InvalidOperationException("no voice today");
        lock (Said) Said.Add($"{voices[voice].Name}: {text}");
        return ([.. new short[sampleRate], .. Tones.Sine(440, text.Split(' ').Length * 0.1, 0.3, sampleRate), .. new short[sampleRate]], sampleRate);
    }

    public void Dispose() => Disposed = true;
}

internal static class Tones
{
    public static short[] Sine(double hertz, double seconds, double loud = 0.3, int sampleRate = Mixer.Rate) =>
        [.. Enumerable.Range(0, (int)(seconds * sampleRate)).Select(i => (short)(loud * 32767 * Math.Sin(2 * Math.PI * hertz * i / sampleRate)))];

    public static ReadOnlySpan<byte> Bytes(short[] sound) => MemoryMarshal.AsBytes(sound.AsSpan());

    /// <summary>How strong one tone is in the sound, as the height of its wave (1 = as loud as possible).</summary>
    public static double Strength(ReadOnlySpan<short> sound, double hertz, int sampleRate = Mixer.Rate)
    {
        var (cos, sin) = (0.0, 0.0);
        for (var i = 0; i < sound.Length; i++)
        {
            cos += sound[i] * Math.Cos(2 * Math.PI * hertz * i / sampleRate);
            sin += sound[i] * Math.Sin(2 * Math.PI * hertz * i / sampleRate);
        }
        return 2 * Math.Sqrt((cos * cos) + (sin * sin)) / sound.Length / 32767;
    }

    /// <summary>The largest jump from one sample to the next: a crack is one that the sound itself does not have.</summary>
    public static int LargestJump(ReadOnlySpan<short> sound)
    {
        var largest = 0;
        for (var i = 1; i < sound.Length; i++) largest = Math.Max(largest, Math.Abs(sound[i] - sound[i - 1]));
        return largest;
    }

    public static async Task Until(Func<bool> true_, string what, double seconds = 3)
    {
        var start = Environment.TickCount64;
        while (!true_())
        {
            Assert.True(Environment.TickCount64 - start < seconds * 1000, $"waited too long: {what}");
            await Task.Delay(5);
        }
    }
}
