using System.Runtime.InteropServices;
using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Tests;

public sealed class AudioSignalTests
{
    private const int Rate = RadioEffect.Rate;

    private static short[] Through(RadioEffect effect, short[] sound, bool radio)
    {
        var values = Array.ConvertAll(sound, sample => sample / 32768f);
        effect.Process(values, radio);
        return Array.ConvertAll(values, value => (short)(RadioEffect.Limit(value) * 32767));
    }

    private static double Response(double hertz, bool radio)
    {
        var sound = Through(new RadioEffect(), Tones.Sine(hertz, 0.5, loud: 0.01), radio);
        return Tones.Strength(sound.AsSpan(Rate / 4), hertz);
    }

    [Fact]
    public void The_radio_sound_keeps_what_words_are_made_of_and_drops_the_rest()
    {
        var middle = Response(1000, radio: true);
        double Below(double hertz) => 20 * Math.Log10(Response(hertz, radio: true) / middle);
        Assert.InRange(Below(60), -40, -20);
        Assert.InRange(Below(500), -3, 1);
        Assert.InRange(Below(2300), 0, 4);
        Assert.InRange(Below(3000), -2, 4);
        Assert.InRange(Below(7000), -60, -18);
        Assert.InRange(20 * Math.Log10(Response(7000, radio: false) / Response(1000, radio: false)), -1, 1);
    }

    [Fact]
    public void Quiet_and_loud_voices_come_out_alike_with_and_without_the_radio_sound()
    {
        double Loudness(double loud, bool radio) => Level.Speech(Through(new RadioEffect(), Talk(loud), radio).AsSpan(Rate / 2), Rate);
        Assert.InRange(Loudness(0.5, radio: true) - Loudness(0.06, radio: true), 0, 4.5);
        Assert.InRange(Loudness(0.5, radio: false) - Loudness(0.06, radio: false), 0, 4.5);
        Assert.InRange(Loudness(0.2, radio: true) - Loudness(0.2, radio: false), -5, 5);
    }

    [Fact]
    public void Even_the_loudest_sound_stays_inside_the_scale()
    {
        var square = Enumerable.Range(0, Rate).Select(i => i / 30 % 2 == 0 ? short.MaxValue : short.MinValue).ToArray();
        Assert.All((bool[])[true, false], radio => Assert.InRange(Level.Peak(Through(new RadioEffect(), square, radio)), 10000, 31500));
    }

    [Theory]
    [InlineData(22050, 24000)]
    [InlineData(16000, 24000)]
    [InlineData(8000, 24000)]
    [InlineData(44100, 24000)]
    [InlineData(48000, 24000)]
    [InlineData(24000, 16000)]
    public void Another_sample_rate_changes_neither_pitch_nor_length_nor_loudness(int from, int to)
    {
        var sound = Resampler.Whole(Tones.Sine(1000, 0.5, 0.5, from), from, to);
        Assert.InRange(sound.Length, (to / 2) - 1, (to / 2) + 1);
        var middle = sound.AsSpan(to / 20, to * 2 / 5);
        Assert.InRange(Tones.Strength(middle, 1000, to), 0.495, 0.505);
        // What is left without the tone is the error: at least 60 dB below it.
        var error = 0.0;
        for (var i = 0; i < middle.Length; i++) error += Math.Pow(middle[i] - (0.5 * 32767 * Math.Sin(2 * Math.PI * 1000 * (i + (to / 20)) / to)), 2);
        Assert.InRange(Math.Sqrt(error / middle.Length) / (0.5 * 32767), 0, 0.001);
    }

    [Fact]
    public void Sound_that_the_lower_rate_cannot_carry_disappears_instead_of_whistling()
    {
        var sound = Resampler.Whole(Tones.Sine(10000, 0.5, 0.5), 24000, 16000);
        Assert.InRange(Level.Peak(sound.AsSpan(1000, 6000)), 0, 40);
    }

    [Fact]
    public void Resampling_piece_by_piece_gives_the_same_as_at_once()
    {
        var sound = Tones.Sine(700, 0.4, 0.5, 22050);
        var whole = Resampler.Whole(sound, 22050, 24000);
        var pieces = new Resampler(22050, 24000);
        var joined = new List<short>();
        var (at, length) = (0, 1);
        while (at < sound.Length)
        {
            var piece = sound.AsSpan(at, Math.Min(length, sound.Length - at));
            at += piece.Length;
            joined.AddRange(pieces.Convert(piece, last: at == sound.Length));
            length = (length * 3 % 1009) + 1;
        }
        Assert.Equal(whole, joined);
    }

    [Fact]
    public void Silence_is_cut_off_but_soft_sounds_at_the_edges_stay()
    {
        short[] sound = [.. new short[Rate], .. Tones.Sine(300, 0.5), .. new short[Rate * 2]];
        var speech = Level.Trim(sound, Rate);
        Assert.InRange(speech.Length / (double)Rate, 0.6, 0.62);
        Assert.True(Level.Trim(new short[Rate], Rate).IsEmpty);
        Assert.True(Level.Trim([], Rate).IsEmpty);
        Assert.InRange(Level.Speech(sound, Rate), -13.6, -13.3);
    }

    [Fact]
    public void Sound_files_are_read_whatever_lies_between_their_parts()
    {
        var sound = Tones.Sine(440, 0.1, 0.3, 22050);
        var file = Wav.Write(sound, 22050);
        Same(file);
        // An extra part of odd length before the sound, and a length that was never filled in.
        byte[] unusual = [.. file[..36], .. "LIST"u8, 3, 0, 0, 0, 1, 2, 3, 0, .. file[36..40], 0xFF, 0xFF, 0xFF, 0xFF, .. file[44..]];
        Same(unusual);
        Same([.. file[..40], 0, 0, 0, 0, .. file[44..]]);

        void Same(byte[] bytes)
        {
            var (pcm, rate) = Wav.Read(bytes);
            Assert.Equal(22050, rate);
            Assert.Equal(sound, MemoryMarshal.Cast<byte, short>(pcm.Span).ToArray());
        }
    }

    [Fact]
    public void A_broken_sound_file_is_an_error_and_not_a_crash()
    {
        var file = Wav.Write(Tones.Sine(440, 0.01), 24000);
        for (var length = 0; length < 44; length++) Assert.Throws<InvalidDataException>(() => Wav.Read(file.AsMemory(0, length)));
        for (var place = 0; place < 44; place++)
        {
            foreach (var value in (byte[])[0, 1, 0x7F, 0xFF])
            {
                var broken = file.ToArray();
                broken[place] = value;
                try
                {
                    Assert.InRange(Wav.Read(broken).Pcm.Length, 0, file.Length);
                }
                catch (InvalidDataException)
                {
                    // Said clearly, that is all we ask.
                }
            }
        }
        var stereo = file.ToArray();
        stereo[22] = 2;
        Assert.Throws<InvalidDataException>(() => Wav.Read(stereo));
    }

    /// <summary>Syllables: a buzz with the pitch of a man that swells and fades four times a second.</summary>
    private static short[] Talk(double loud) =>
        [.. Enumerable.Range(0, Rate * 2).Select(i =>
        {
            var time = i / (double)Rate;
            var buzz = 0.0;
            for (var k = 1; k <= 24; k++) buzz += Math.Sin(2 * Math.PI * 120 * k * time) / (1 + (Math.Abs(k - 5) * 0.6)) / 4;
            return (short)(32767 * loud * buzz * Math.Pow(Math.Sin(Math.PI * 4 * time), 2));
        })];
}
