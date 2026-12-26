using System.Runtime.InteropServices;
using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Tests;

public sealed class AudioMicrophoneTests
{
    [Fact]
    public async Task Speech_arrives_complete_in_pieces_of_20_ms_and_the_microphone_is_closed_afterwards()
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        var speech = Tones.Sine(300, 0.5, 0.3, 16000);
        for (var (at, length) = (0, 1); at < speech.Length; at += length, length = (length * 7 % 501) + 1) pc.Speak(speech[at..Math.Min(speech.Length, at + length)]);
        var heard = new List<short>();
        var sizes = new HashSet<int>();
        var microphone = new Microphone(pc);
        using (microphone.Record("", 16000, pcm =>
        {
            lock (heard)
            {
                sizes.Add(pcm.Length);
                heard.AddRange(MemoryMarshal.Cast<byte, short>(pcm));
            }
        }))
        {
            await Tones.Until(() => { lock (heard) return heard.Count >= speech.Length; }, "all sound");
            Assert.Equal(1, pc.Open);
        }
        Assert.Equal(640, Assert.Single(sizes));
        Assert.Equal(speech, heard);
        Assert.Equal("", microphone.Problem);
        await Tones.Until(() => pc.Open == 0, "the microphone is closed");
    }

    /// <summary>The bar on his page: nothing in a quiet room, most of it for a voice, and nothing at all when nobody holds the button.</summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0.004, 0, 0.05)]
    [InlineData(0.06, 0.4, 0.7)]
    [InlineData(0.9, 1, 1)]
    public async Task It_tells_how_loud_it_is_while_somebody_holds_the_button(double swing, float least, float most)
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        pc.Speak(Tones.Sine(300, 0.3, swing, 16000));
        var microphone = new Microphone(pc);
        Assert.Equal((0, false), (microphone.Loudness, microphone.KnowsDevices));
        var pieces = 0;
        using (microphone.Record("", 16000, _ => Interlocked.Increment(ref pieces)))
        {
            await Tones.Until(() => Volatile.Read(ref pieces) > 5, "some sound");
            Assert.InRange(microphone.Loudness, least, most);
        }
        Assert.Equal(0, microphone.Loudness);
        await Tones.Until(() => microphone.Devices.Count == 1 && microphone.KnowsDevices, "Windows has answered");
    }

    [Fact]
    public async Task After_the_end_not_one_piece_arrives_any_more()
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        var microphone = new Microphone(pc);
        for (var round = 0; round < 10; round++)
        {
            for (var i = 0; i < 50; i++) pc.Speak(new short[480]);
            var (count, over, late) = (0, false, false);
            var recording = microphone.Record("", 24000, _ =>
            {
                late |= Volatile.Read(ref over);
                Interlocked.Increment(ref count);
                Thread.SpinWait(2000);
            });
            await Tones.Until(() => Volatile.Read(ref count) > round % 5, "the first pieces");
            recording.Dispose();
            Volatile.Write(ref over, true);
            await Tones.Until(() => pc.Open == 0, "the microphone is closed");
            Assert.False(late);
        }
    }

    [Fact]
    public async Task A_recording_may_end_itself_from_inside()
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        var count = 0;
        IDisposable? recording = null;
        recording = new Microphone(pc).Record("", 24000, _ =>
        {
            count++;
            recording!.Dispose();
        });
        pc.Speak(new short[480 * 5]);
        await Tones.Until(() => pc.Open == 0 && count > 0, "it ended itself");
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(SoundFault.Denied, "Let desktop apps access your microphone")]
    [InlineData(SoundFault.InUse, "Another program keeps the microphone")]
    [InlineData(SoundFault.NoService, "Restart the PC")]
    [InlineData(0x1234, "00001234")]
    public async Task What_is_wrong_with_the_microphone_is_said_in_plain_words(int code, string words)
    {
        var pc = new FakeSound { Plugged = { "headset" }, Faults = { ["headset"] = code } };
        var microphone = new Microphone(pc);
        using var recording = microphone.Record("headset", 24000, _ => { });
        await Tones.Until(() => microphone.Problem.Length > 0, "the explanation");
        Assert.Contains(words, microphone.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_microphone_that_never_answers_is_named_and_holds_nobody_up()
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        pc.Works.Reset();
        var microphone = new Microphone(pc) { SlowestAnswer = 300 };
        // Whoever waited for the driver would never get past these lines.
        microphone.Record("", 24000, _ => { }).Dispose();
        var recording = microphone.Record("", 24000, _ => { });
        await Tones.Until(() => microphone.Problem.Length > 0, "the explanation");
        recording.Dispose();
        Assert.StartsWith("The microphone does not answer", microphone.Problem, StringComparison.Ordinal);
        // The driver wakes up when all is over, with bad news about a recording that nobody waits for any more.
        pc.Unplug("headset");
        pc.Works.Set();
        await Task.Delay(50);
        Assert.StartsWith("The microphone does not answer", microphone.Problem, StringComparison.Ordinal);
        Assert.Equal(0, pc.Open);
    }

    [Fact]
    public async Task The_end_of_one_recording_does_not_hide_that_the_next_one_hangs()
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        var microphone = new Microphone(pc) { SlowestAnswer = 100 };
        var first = microphone.Record("", 24000, _ => { });
        await Tones.Until(() => pc.Open == 1, "the first is open");
        pc.Works.Reset();
        // Pressed again before the first one was put away.
        using var second = microphone.Record("", 24000, _ => { });
        first.Dispose();
        await Tones.Until(() => microphone.Problem.Length > 0, "the explanation");
        Assert.StartsWith("The microphone does not answer", microphone.Problem, StringComparison.Ordinal);
        pc.Works.Set();
        await Tones.Until(() =>
        {
            pc.Speak(Tones.Sine(300, 0.02));
            return microphone.Problem.Length == 0;
        }, "it was only slow");
    }

    [Fact]
    public async Task Fifty_presses_on_a_dead_driver_leave_few_threads_behind_and_it_may_come_back()
    {
        var pc = new FakeSound { Plugged = { "headset" } };
        pc.Works.Reset();
        var microphone = new Microphone(pc);
        for (var press = 0; press < 50; press++) microphone.Record("", 24000, _ => { }).Dispose();
        await Tones.Until(() => pc.Asked >= 10, "the threads hang");
        await Task.Delay(50);
        Assert.Equal(10, pc.Asked);
        pc.Works.Set();
        var count = 0;
        await Tones.Until(() =>
        {
            pc.Speak(Tones.Sine(300, 0.02));
            using (microphone.Record("", 24000, _ => Interlocked.Increment(ref count))) Thread.Sleep(20);
            return Volatile.Read(ref count) > 0;
        }, "sound again");
    }

    [Fact]
    public async Task A_microphone_that_comes_back_while_the_button_is_held_goes_on()
    {
        var pc = new FakeSound();
        var microphone = new Microphone(pc);
        var count = 0;
        using var recording = microphone.Record("", 24000, _ => count++);
        await Tones.Until(() => microphone.Problem.StartsWith("No microphone found", StringComparison.Ordinal), "no microphone");
        pc.Speak(Tones.Sine(300, 0.1));
        pc.Plug("headset");
        await Tones.Until(() => count == 5, "sound after all");
        Assert.Equal("", microphone.Problem);
    }

    [Fact]
    public async Task A_missing_microphone_is_replaced_by_the_default_and_a_muted_one_is_noticed()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        var microphone = new Microphone(pc);
        var count = 0;
        using var recording = microphone.Record("headset", 24000, _ => Interlocked.Increment(ref count));
        await Tones.Until(() => microphone.Problem.Contains("Windows default", StringComparison.Ordinal), "the default is used");
        // As long as "gap ahead?".
        for (var i = 0; i < 30; i++) pc.Speak(new short[480]);
        await Tones.Until(() => microphone.Problem.Contains("silent", StringComparison.Ordinal), "silence is noticed");
        // He was only thinking before he spoke.
        pc.Speak(Tones.Sine(300, 0.1));
        await Tones.Until(() => microphone.Problem.Length == 0, "all is well");
    }
}
