using System.Runtime.InteropServices;
using Wsr.App.Sound;
using Wsr.Engineer.Audio;
using Xunit.Abstractions;

namespace Wsr.App.Tests;

/// <summary>Run on any Windows, with or without a sound card, microphone or voices: every way must end well.</summary>
public sealed class SoundTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_sentence_is_heard_or_the_user_learns_why_not()
    {
        var speaker = new Speaker(new CoreAudio());
        var start = Environment.TickCount64;
        speaker.Click(down: true);
        var end = speaker.Play(new byte[24000], 24000);
        Assert.InRange(Environment.TickCount64 - start, 0, 200);
        await speaker.WhenSilentAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
        output.WriteLine($"heard {speaker.Heard} of {end}. {speaker.Problem}");
        Assert.True(speaker.Heard == end || speaker.Problem.Length > 0);
    }

    [Fact]
    public async Task A_microphone_delivers_or_the_user_learns_why_not()
    {
        var microphone = new Microphone(new CoreAudio());
        var count = 0;
        var recording = microphone.Record("", 16000, pcm => count += pcm.Length);
        await Task.Delay(2500);
        var start = Environment.TickCount64;
        recording.Dispose();
        Assert.InRange(Environment.TickCount64 - start, 0, 200);
        var problem = microphone.Problem;
        output.WriteLine($"{count / 32000.0:F2} s of sound. {problem}");
        Assert.True(count > 0 || problem.Length > 0);
    }

    [Fact]
    public void A_device_that_does_not_exist_is_an_error_and_not_a_crash()
    {
        Assert.Throws<SoundException>(() => new CoreAudio().OpenSpeaker("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}"));
        Assert.Throws<SoundException>(() => new CoreAudio().OpenMicrophone("nonsense", 16000));
    }

    [Fact]
    public void Windows_own_voices_speak()
    {
        foreach (var make in (Func<IVoiceEngine>[])[() => new WinRtVoices(), () => new SapiVoices()])
        {
            using var engine = make();
            for (var i = 0; i < engine.Voices.Count; i++)
            {
                var voice = engine.Voices[i];
                var (sound, rate) = engine.Speak(i, "Box this lap. <break/> Box & refuel.");
                output.WriteLine($"{engine.GetType().Name}: {voice.Name}, {string.Join(' ', voice.Languages)}, {(voice.Feminine ? "feminine" : "masculine")}: {sound.Length / (double)rate:F2} s at {rate} Hz, {Level.Speech(sound, rate):F0} dB");
                Assert.InRange(Level.Trim(sound, rate).Length / (double)rate, 1, 8);
                Assert.InRange(Level.Speech(sound, rate), -40, -3);
                Assert.Matches("^[a-z]{2,3}(-[A-Za-z0-9]+)*$", voice.Languages[0]);
            }
        }
    }

    [Fact]
    public async Task The_voices_together_read_a_sentence_or_say_where_to_get_a_voice()
    {
        var voice = new LocalVoice(() => new WinRtVoices(), () => new SapiVoices());
        try
        {
            await foreach (var piece in voice.SpeakAsync("Fuel for twelve laps.", "", "", "en", CancellationToken.None)) Assert.InRange(MemoryMarshal.Cast<byte, short>(piece.Span).Length, 24000 / 2, 24000 * 6);
        }
        catch (Engineer.Ai.AiException failure)
        {
            output.WriteLine(failure.Message);
            Assert.Equal("no-voice", failure.Error.Code);
        }
    }
}
