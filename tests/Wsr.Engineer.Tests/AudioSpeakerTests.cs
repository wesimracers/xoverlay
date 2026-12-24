using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Tests;

public sealed class AudioSpeakerTests
{
    private static Speaker Make(FakeSound pc, double hopeless = 5) => new(pc) { KeepOpen = 0.08, Patience = 0.1, Hopeless = hopeless };

    private static readonly CancellationToken Never = CancellationToken.None;

    [Fact]
    public async Task A_sentence_is_heard_to_its_end_and_then_nothing_stays_open()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        var speaker = Make(pc);
        var end = speaker.Play(Tones.Bytes(Tones.Sine(500, 1)), 24000);
        Assert.Equal(1, end.TotalSeconds, 3);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal(end, speaker.Heard);
        Assert.Equal("", speaker.Problem);
        await Tones.Until(() => pc.Open == 0, "the speaker is closed");
        // The clock goes on with the next sentence, it never starts again at zero.
        var next = speaker.Play(Tones.Bytes(Tones.Sine(500, 0.5)), 24000);
        Assert.Equal(1.5, next.TotalSeconds, 3);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal(next, speaker.Heard);
        Assert.Equal(2, pc.Opened);
        // Nor does it run late by everything that was played before.
        Assert.InRange(pc.HeardOn("desk").Length / 24000.0, 1.6, 2.8);
    }

    [Fact]
    public async Task A_driver_that_wakes_up_again_takes_nothing_from_the_speaker_that_replaced_it()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        var speaker = Make(pc, hopeless: 0.4);
        speaker.Play(Tones.Bytes(Tones.Sine(500, 2)), 24000);
        await Tones.Until(() => speaker.Heard.TotalSeconds > 0.2, "the desk plays");
        pc.Works.Reset();
        await speaker.WhenSilentAsync(Never);
        Assert.StartsWith("The speaker does not answer", speaker.Problem, StringComparison.Ordinal);
        pc.Plug("usb");
        speaker.Configure("usb", 1, radio: false);
        var end = speaker.Play(Tones.Bytes(Tones.Sine(500, 0.5)), 24000);
        pc.Works.Set();
        await speaker.WhenSilentAsync(Never);
        Assert.Equal((end, ""), (speaker.Heard, speaker.Problem));
        Assert.InRange(pc.HeardOn("usb").Count(sample => Math.Abs((int)sample) > 1000), Tones.Sine(500, 0.5).Count(sample => Math.Abs((int)sample) > 1000) * 0.98, 24000);
        await Tones.Until(() => pc.Open == 0, "both speakers are closed");
    }

    [Fact]
    public async Task When_the_headset_is_unplugged_the_default_speaker_says_the_rest()
    {
        var pc = new FakeSound { Plugged = { "desk", "headset" }, Accident = ("headset", 24000) };
        var speaker = Make(pc);
        speaker.Configure("headset", 1, radio: false);
        var end = speaker.Play(Tones.Bytes(Tones.Sine(500, 2)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal(end, speaker.Heard);
        Assert.Contains("not connected", speaker.Problem, StringComparison.Ordinal);
        var both = pc.HeardOn("headset").Count(Loud) + pc.HeardOn("desk").Count(Loud);
        var all = Tones.Sine(500, 2).Count(Loud);
        Assert.InRange(both, all * 0.95, all * 1.05);
        Assert.InRange(pc.HeardOn("desk").Count(Loud), all * 0.4, all * 0.6);

        static bool Loud(short sample) => Math.Abs((int)sample) > 1000;
    }

    [Fact]
    public async Task Without_a_speaker_nobody_waits_and_the_user_learns_why()
    {
        var pc = new FakeSound();
        var speaker = Make(pc);
        var end = speaker.Play(Tones.Bytes(Tones.Sine(500, 5)), 24000);
        Assert.Equal(5, end.TotalSeconds, 3);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal(TimeSpan.Zero, speaker.Heard);
        Assert.StartsWith("No speaker or headset found", speaker.Problem, StringComparison.Ordinal);
        // Old speech does not come out later, new speech does.
        pc.Plug("desk");
        end = speaker.Play(Tones.Bytes(Tones.Sine(500, 0.3)), 24000);
        Assert.Equal(0.3, end.TotalSeconds, 3);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal((end, ""), (speaker.Heard, speaker.Problem));
    }

    [Fact]
    public async Task A_speaker_that_another_program_keeps_for_itself_is_explained_and_replaced()
    {
        var pc = new FakeSound { Plugged = { "desk", "headset" }, Faults = { ["headset"] = SoundException.InUse } };
        var speaker = Make(pc);
        speaker.Configure("headset", 1, radio: true);
        speaker.Click(down: true);
        await Tones.Until(() => pc.HeardOn("desk").Any(sample => sample > 3000), "the click is on the desk");
        Assert.StartsWith("Another program keeps the chosen speaker", speaker.Problem, StringComparison.Ordinal);
        await Tones.Until(() => pc.Open == 0, "the speaker is closed");
        pc.Faults["desk"] = SoundException.InUse;
        speaker.Play(Tones.Bytes(Tones.Sine(500, 0.3)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.StartsWith("Another program keeps the speaker for itself", speaker.Problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SoundException.NotFound, "is not connected")]
    [InlineData(SoundException.PulledOut, "is not connected")]
    [InlineData(SoundException.InUse, "Another program keeps the chosen speaker")]
    [InlineData(0x1234, "does not work")]
    public async Task Why_the_default_speaker_talks_instead_is_said_truly(int code, string words)
    {
        var pc = new FakeSound { Plugged = { "desk", "headset", "usb" }, Faults = { ["headset"] = code } };
        var speaker = Make(pc);
        speaker.Configure("headset", 1, radio: false);
        speaker.Play(Tones.Bytes(Tones.Sine(500, 0.2)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.Contains(words, speaker.Problem, StringComparison.Ordinal);
        await Tones.Until(() => pc.Open == 0, "the speaker is closed");
        // Whoever chooses another one does not read about the old one any more.
        speaker.Configure("usb", 1, radio: false);
        Assert.Equal("", speaker.Problem);
        // When the default does not work either, that is the problem.
        speaker.Configure("headset", 1, radio: false);
        pc.Faults["desk"] = SoundException.InUse;
        speaker.Play(Tones.Bytes(Tones.Sine(500, 0.2)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.StartsWith("Another program keeps the speaker for itself", speaker.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_a_busy_moment_of_the_PC_a_stop_becomes_quick_again()
    {
        var pc = new FakeSound { Plugged = { "desk" }, Stalls = 5 };
        var speaker = Make(pc);
        speaker.Play(Tones.Bytes(Tones.Sine(500, 1)), 24000);
        for (var talk = 1; talk <= 7; talk++)
        {
            await Tones.Until(() => pc.Opened == talk && pc.Open == 0, "the speaker is closed");
            speaker.Click(down: true);
        }
        // Milliseconds written ahead: so long he goes on talking after a stop.
        Assert.Equal([60, 140, 120, 100, 80, 60, 60], pc.FirstWrites.Take(7).Select(count => count / 24));
    }

    [Fact]
    public async Task A_driver_that_hangs_holds_nobody_up_and_gets_no_second_voice()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        pc.Works.Reset();
        var speaker = Make(pc, hopeless: 0.4);
        // Whoever waited for the driver would never get past these lines.
        speaker.Play(Tones.Bytes(Tones.Sine(500, 1)), 24000);
        speaker.Click(down: true);
        speaker.Stop();
        speaker.Play(Tones.Bytes(Tones.Sine(500, 1)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.StartsWith("The speaker does not answer", speaker.Problem, StringComparison.Ordinal);
        // The next sentence is given up at once instead of risking another thread.
        speaker.Play(Tones.Bytes(Tones.Sine(500, 1)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal(TimeSpan.Zero, speaker.Heard);
        // Another speaker is tried right away. The old thread wakes up and must not take part.
        pc.Plug("usb");
        speaker.Configure("usb", 1, radio: false);
        pc.Works.Set();
        var end = speaker.Play(Tones.Bytes(Tones.Sine(500, 0.5)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.Equal((end, ""), (speaker.Heard, speaker.Problem));
        Assert.DoesNotContain(pc.HeardOn("desk"), sample => sample != 0);
        await Tones.Until(() => pc.Open == 0, "both speakers are closed");
    }

    [Fact]
    public async Task A_speaker_that_takes_no_sound_is_given_up()
    {
        var pc = new FakeSound { Plugged = { "desk" }, Frozen = true };
        var speaker = Make(pc);
        speaker.Play(Tones.Bytes(Tones.Sine(500, 60)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.StartsWith("The speaker does not work", speaker.Problem, StringComparison.Ordinal);
        await Tones.Until(() => pc.Open == 0, "the speaker is closed");
    }

    [Fact]
    public async Task A_new_default_speaker_is_followed_in_mid_sentence()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        var speaker = Make(pc);
        var end = speaker.Play(Tones.Bytes(Tones.Sine(500, 2)), 24000);
        await Tones.Until(() => speaker.Heard.TotalSeconds > 0.3, "the desk plays");
        pc.Plug("headset");
        await speaker.WhenSilentAsync(Never);
        Assert.Equal((end, ""), (speaker.Heard, speaker.Problem));
        Assert.Contains(pc.HeardOn("headset"), sample => sample > 3000);
    }

    [Fact]
    public async Task A_muted_app_is_noticed()
    {
        var pc = new FakeSound { Plugged = { "desk" }, Muted = true };
        var speaker = Make(pc);
        speaker.Play(Tones.Bytes(Tones.Sine(500, 0.3)), 24000);
        await speaker.WhenSilentAsync(Never);
        Assert.Contains("volume mixer", speaker.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Everybody_may_talk_at_once()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        var speaker = Make(pc);
        var piece = Tones.Sine(300, 0.02);
        var last = TimeSpan.Zero;
        await Task.WhenAll(Enumerable.Range(0, 6).Select(person => Task.Run(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                switch ((person + i) % 6)
                {
                    case 0 when i % 5 == 0: speaker.Stop(); break;
                    case 1: speaker.Click(i % 2 == 0); break;
                    case 2: speaker.Configure("", i % 10 / 10f, i % 3 == 0); break;
                    case 3: Assert.True(speaker.Heard >= TimeSpan.Zero); break;
                    default: speaker.Play(Tones.Bytes(piece), 24000); break;
                }
            }
        })));
        speaker.Stop();
        await speaker.WhenSilentAsync(Never);
        await Tones.Until(() => pc.Open == 0, "the speaker is closed");
        Assert.True(speaker.Heard >= last);
    }

    [Fact]
    public async Task The_list_of_speakers_never_waits()
    {
        var pc = new FakeSound { Plugged = { "desk", "headset" } };
        pc.Works.Reset();
        var speaker = Make(pc);
        Assert.Empty(speaker.Devices);
        Assert.Empty(speaker.Devices);
        pc.Works.Set();
        await Tones.Until(() => speaker.Devices.Count == 2, "the list is there");
        Assert.Equal(new AudioDevice("desk", "Name of desk", Default: true), speaker.Devices[0]);
    }
}
