using System.Diagnostics;
using System.Runtime.InteropServices;
using Wsr.Engineer.Audio;

namespace Wsr.Lab;

/// <summary>
/// Writes sound files to listen to: a voice as it comes in, with and without the radio sound, both again over an engine, and
/// the two clicks. Prints how loud everything is and what the sound costs. Without a voice file a made-up mumble talks.
/// </summary>
internal static class SoundSheet
{
    private const int Rate = Mixer.Rate;

    public static int Run(string folder, string voiceFile)
    {
        Directory.CreateDirectory(folder);
        var voice = voiceFile.Length == 0 ? Mumble() : Read(voiceFile);
        var engine = Engine((int)(voice.Length * 1.2) + (Rate * 2));
        // The first rounds are slow because .NET is still compiling.
        for (var i = 0; i < 20; i++) Play(voice, radio: true);
        Console.WriteLine($"{"file",-26}{"length",8}{"loudest",10}{"speech",9}{"processor",24}");
        Save("voice.wav", voice);
        foreach (var radio in (bool[])[true, false])
        {
            var name = radio ? "radio" : "clean";
            var (sound, cost) = Play(voice, radio);
            Save($"{name}.wav", sound, cost);
            Save($"{name}-over-engine.wav", Join(sound, engine));
        }
        Save("click-down.wav", Click(down: true));
        Save("click-up.wav", Click(down: false));
        return 0;

        void Save(string name, short[] sound, string cost = "")
        {
            File.WriteAllBytes(Path.Combine(folder, name), Wav.Write(sound, Rate));
            Console.WriteLine($"{name,-26}{sound.Length / (double)Rate,6:F2} s{Level.Decibels(Level.Peak(sound)),7:F1} dB{Level.Speech(sound, Rate),6:F1} dB{cost,24}");
        }
    }

    /// <summary>The way every voice goes through the app: a click, then the voice, here in two halves whose joint nobody should hear.</summary>
    private static (short[] Sound, string Cost) Play(short[] voice, bool radio)
    {
        var mixer = new Mixer();
        mixer.Set(1, radio);
        var sound = new short[voice.Length + Rate];
        mixer.Click(down: false);
        mixer.Render(sound.AsSpan(0, Rate / 5));
        mixer.Add(MemoryMarshal.AsBytes(voice.AsSpan(0, voice.Length / 2)), Rate);
        mixer.Add(MemoryMarshal.AsBytes(voice.AsSpan(voice.Length / 2)), Rate);
        var watch = Stopwatch.StartNew();
        mixer.Render(sound.AsSpan(Rate / 5));
        return (sound, $"{watch.Elapsed.TotalMilliseconds / (sound.Length / (double)Rate):F2} ms per second");
    }

    private static short[] Click(bool down)
    {
        var mixer = new Mixer();
        var sound = new short[Rate / 5];
        mixer.Click(down);
        mixer.Render(sound);
        return sound;
    }

    private static short[] Read(string file)
    {
        var (pcm, rate) = Wav.Read(File.ReadAllBytes(file));
        return Resampler.Whole(MemoryMarshal.Cast<byte, short>(pcm.Span), rate, Rate);
    }

    private static short[] Join(short[] one, short[] other) => [.. one.Zip(other, (a, b) => (short)Math.Clamp(a + b, short.MinValue, short.MaxValue))];

    /// <summary>An eight-cylinder going up through its gears, about as loud as the voice.</summary>
    private static short[] Engine(int length)
    {
        var random = new Random(1);
        var (sound, turn, wind) = (new short[length], 0.0, 0.0);
        for (var i = 0; i < length; i++)
        {
            turn += (5200 + (1800 * (i / (2.2 * Rate) % 1))) / 60 * 4 / Rate;
            var value = 0.0;
            foreach (var part in (ReadOnlySpan<double>)[0.25, 0.5, 1, 1.5, 2, 3, 4, 6]) value += Math.Sin(2 * Math.PI * part * turn) / (0.8 + (part * part * 0.2));
            wind += (((random.NextDouble() * 2) - 1) - wind) * 0.15;
            sound[i] = (short)(4200 * (Math.Tanh(value * 0.8) + (2 * wind)));
        }
        return sound;
    }

    /// <summary>Three phrases of a man's voice without words: enough to judge levels, noise and joints.</summary>
    private static short[] Mumble() =>
    [
        .. Enumerable.Range(0, Rate * 5).Select(i =>
        {
            var time = i / (double)Rate;
            var (syllable, phrase) = (Math.Pow(Math.Sin(Math.PI * 4.3 * time), 2), Math.Sin(Math.PI * 0.6 * time) > -0.3 ? 1.0 : 0);
            var formant = 500 + (300 * Math.Sin(2 * Math.PI * 1.7 * time));
            var pitch = (115 * time) + (0.8 * Math.Sin(2 * Math.PI * 0.4 * time));
            var buzz = Enumerable.Range(1, 30).Sum(k => Math.Sin(2 * Math.PI * k * pitch) / (1 + Math.Pow(((115 * k) - formant) / 250, 2) + (k * 0.05)));
            return (short)(4500 * buzz * syllable * phrase);
        }),
    ];
}
