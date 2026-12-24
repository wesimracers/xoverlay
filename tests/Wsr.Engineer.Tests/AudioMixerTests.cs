using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Tests;

public sealed class AudioMixerTests
{
    private const int Rate = Mixer.Rate;

    /// <summary>A speaker that has been on for a moment. It takes 10 ms at a time and plays them 30 ms later.</summary>
    private sealed class Room
    {
        private const int Piece = Rate / 100;
        private readonly Mixer _mixer;
        private long _written;

        public Room(Mixer mixer)
        {
            _mixer = mixer;
            mixer.SpeakerChanged();
            Run(0.22);
            Sound.Clear();
        }

        public List<short> Sound { get; } = [];
        public double Now { get; private set; } = 100;

        public short[] Run(double seconds)
        {
            var before = Sound.Count;
            var piece = new short[Piece];
            for (var i = 0; i < (int)Math.Round(seconds * 100); i++)
            {
                _mixer.Render(piece);
                Sound.AddRange(piece);
                _written += Piece;
                Now += 0.01;
                _mixer.Report(Math.Max(0, _written - (3 * Piece)), Now);
            }
            return [.. Sound.Skip(before)];
        }
    }

    private static Mixer Clean()
    {
        var mixer = new Mixer();
        mixer.Set(1, radio: false);
        return mixer;
    }

    [Fact]
    public void Sentences_added_in_time_follow_each_other_without_a_gap_or_a_crack()
    {
        var whole = Tones.Sine(440, 1.2);
        var (one, many) = (Clean(), Clean());
        var (roomOne, roomMany) = (new Room(one), new Room(many));
        one.Add(Tones.Bytes(whole), Rate);
        for (var part = 0; part < 4; part++)
        {
            many.Add(Tones.Bytes(whole[(part * whole.Length / 4)..((part + 1) * whole.Length / 4)]), Rate);
            roomMany.Run(0.2);
        }
        roomMany.Run(1);
        roomOne.Run(1.8);
        Assert.Equal(roomOne.Sound, roomMany.Sound);
        Assert.InRange(roomOne.Sound.Count(sample => Math.Abs((int)sample) > 200) / (double)Rate, 1.1, 1.25);
    }

    [Fact]
    public void The_clock_counts_heard_voice_only_and_never_goes_back()
    {
        var mixer = new Mixer();
        var room = new Room(mixer);
        var last = TimeSpan.Zero;
        void Look(double from, double to)
        {
            for (var now = from; now < to; now += 0.002)
            {
                var heard = mixer.Heard(now);
                Assert.True(heard >= last);
                last = heard;
            }
        }
        var end = mixer.Add(Tones.Bytes(Tones.Sine(300, 0.5)), Rate);
        Assert.Equal(0.5, end.TotalSeconds, 4);
        var start = -1.0;
        for (var i = 0; i < 100; i++)
        {
            var before = room.Now;
            room.Run(0.01);
            Look(before, room.Now);
            if (start < 0 && last > TimeSpan.Zero) start = room.Now - last.TotalSeconds;
            // Between the reports of the speaker it runs on evenly.
            if (start > 0 && last < end) Assert.InRange(last.TotalSeconds - (room.Now - start), -0.02, 0.02);
        }
        Assert.Equal(end, last);
        Assert.True(mixer.AllHeard(room.Now));
        room.Run(2);
        Assert.Equal(end, mixer.Heard(room.Now + 60));
        mixer.SpeakerChanged();
        Assert.Equal(end, mixer.Heard(room.Now + 120));
        Assert.Equal(1, mixer.Add(Tones.Bytes(Tones.Sine(300, 0.5)), Rate).TotalSeconds, 4);
    }

    [Fact]
    public void Stop_is_silent_within_ten_milliseconds_without_a_crack_and_tells_what_was_heard()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        mixer.Add(Tones.Bytes(Tones.Sine(300, 3, loud: 0.5)), Rate);
        var normal = Tones.LargestJump(room.Run(1));
        var heard = mixer.Stop();
        Assert.InRange(heard.TotalSeconds, 0.95, 1);
        Assert.Equal(heard, mixer.Heard(room.Now));
        Assert.True(mixer.AllHeard(room.Now));
        var after = room.Run(0.5);
        Assert.All(after.Skip(Rate / 100), sample => Assert.InRange(sample, -40, 40));
        Assert.InRange(Tones.LargestJump([.. room.Sound.TakeLast(Rate * 6 / 10)]), 0, normal * 11 / 10);
        Assert.Equal(heard, mixer.Heard(room.Now));
        // Only the new sentence is said now.
        var end = mixer.Add(Tones.Bytes(Tones.Sine(900, 0.5)), Rate);
        Assert.Equal(heard.TotalSeconds + 0.5, end.TotalSeconds, 3);
        var next = room.Run(1);
        Assert.True(Tones.Strength(next, 900) > 50 * Tones.Strength(next, 300));
        Assert.Equal(end, mixer.Heard(room.Now));
    }

    [Fact]
    public void A_stream_waits_for_a_reserve_and_for_a_larger_one_until_the_internet_is_good_again()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        var piece = Tones.Sine(300, 0.1, loud: 0.5);
        double Start()
        {
            var from = room.Now;
            for (var i = 0; i < 100; i++)
            {
                if (i % 10 == 0) mixer.Add(Tones.Bytes(piece), Rate);
                if (Level.Peak(room.Run(0.01)) > 500) return room.Now - from;
            }
            return 1;
        }
        Assert.InRange(Start(), 0.1, 0.15);
        // The internet hangs in the middle of a word: it fades, it does not crack.
        var normal = Tones.LargestJump([.. room.Sound.TakeLast(50)]) + 1500;
        Assert.InRange(Tones.LargestJump(room.Run(1.5)), 0, normal);
        Assert.InRange(Start(), 0.2, 0.25);
        for (var sentence = 0; sentence < 7; sentence++)
        {
            // These end the way people end a sentence.
            mixer.Add(Tones.Bytes(new short[Rate / 20]), Rate);
            room.Run(1);
            Assert.InRange(Start(), 0.1, sentence < 5 ? 0.25 : 0.15);
        }
    }

    [Fact]
    public void A_short_clip_does_not_wait_for_more()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        var end = mixer.Add(Tones.Bytes(Tones.Sine(300, 0.12)), Rate);
        room.Run(0.4);
        Assert.Equal(end, mixer.Heard(room.Now));
    }

    [Fact]
    public void Half_a_sample_at_the_end_of_a_clip_does_not_turn_the_next_one_into_noise()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        var tone = Tones.Bytes(Tones.Sine(440, 0.5));
        mixer.Add(tone[..^1], Rate);
        mixer.Add(tone, Rate);
        Assert.InRange(Tones.Strength([.. room.Run(1).Skip(Rate * 6 / 10).Take(Rate * 3 / 10)], 440), 0.25, 0.35);
    }

    [Fact]
    public void Volume_and_radio_act_at_once_and_without_a_crack()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        mixer.Add(Tones.Bytes(Tones.Sine(300, 3)), Rate);
        var loud = room.Run(0.5);
        var normal = Tones.LargestJump(loud);
        mixer.Set(0.5f, radio: false);
        Assert.InRange(Tones.LargestJump(room.Run(0.1)), 0, normal * 11 / 10);
        var half = room.Run(0.4);
        Assert.InRange(Level.Peak(half) / (double)Level.Peak([.. loud.TakeLast(Rate / 10)]), 0.24, 0.26);
        mixer.Set(1, radio: true);
        Assert.InRange(Tones.LargestJump(room.Run(0.3)), 0, normal * 2);
        mixer.Set(0, radio: true);
        room.Run(0.2);
        Assert.InRange(Level.Peak(room.Run(0.2)), 0, 2);
    }

    [Fact]
    public void With_the_radio_sound_the_channel_opens_before_the_first_word_and_closes_after_the_last()
    {
        var mixer = new Mixer();
        var room = new Room(mixer);
        room.Run(0.2);
        Assert.InRange(Level.Peak([.. room.Sound]), 0, 1);
        mixer.Add(Tones.Bytes(Tones.Sine(1000, 0.5)), Rate);
        var hiss = room.Run(0.1);
        Assert.InRange(Level.Peak(hiss), 100, 3000);
        room.Run(0.52);
        // Still open for the next sentence, which then starts at once.
        Assert.InRange(Level.Peak(room.Run(0.1)), 10, 400);
        mixer.Add(Tones.Bytes(Tones.Sine(1000, 0.5)), Rate);
        Assert.True(Level.Peak(room.Run(0.03)) > 5000);
        room.Run(0.8);
        Assert.InRange(Level.Peak(room.Run(0.5)), 0, 3000);
        Assert.Equal(0, Level.Peak(room.Run(0.1)));
        Assert.InRange(mixer.StillFor, 0.1, 0.7);
        Assert.False(mixer.Busy);
    }

    [Fact]
    public void A_speaker_that_was_just_opened_may_wake_up_before_the_first_word()
    {
        var mixer = Clean();
        _ = new Room(mixer);
        mixer.Add(Tones.Bytes(Tones.Sine(300, 0.5)), Rate);
        mixer.SpeakerChanged();
        var sound = new short[Rate * 3 / 10];
        mixer.Render(sound);
        Assert.InRange(Level.Peak(sound.AsSpan(0, Rate * 19 / 100)), 0, 1);
        Assert.True(Level.Peak(sound.AsSpan(Rate / 5)) > 5000);
    }

    [Fact]
    public void A_new_speaker_in_mid_sentence_wakes_up_first_and_misses_nothing()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        var end = mixer.Add(Tones.Bytes(Tones.Sine(300, 2)), Rate);
        room.Run(0.5);
        mixer.SpeakerChanged();
        var next = new short[Rate * 2];
        mixer.Render(next);
        Assert.InRange(Level.Peak(next.AsSpan(0, Rate * 19 / 100)), 0, 1);
        var loud = room.Sound.Concat(next).Count(sample => Math.Abs((int)sample) > 200) / (double)Rate;
        Assert.InRange(loud, 1.93, 2);
        mixer.Report(next.Length, room.Now);
        Assert.Equal(end, mixer.Heard(room.Now));
    }

    [Fact]
    public void A_volume_that_was_changed_in_silence_counts_from_the_first_click()
    {
        var mixer = new Mixer();
        mixer.Set(0, radio: false);
        mixer.SpeakerChanged();
        mixer.Click(down: true);
        var sound = new short[Rate / 10];
        mixer.Render(sound);
        Assert.Equal(0, Level.Peak(sound));
        // A volume that is no number is silence, not the end of all sound.
        mixer.Set(float.NaN, radio: false);
        mixer.Set(1, radio: false);
        mixer.SpeakerChanged();
        mixer.Click(down: true);
        mixer.Render(sound);
        Assert.InRange(Level.Peak(sound), 4000, 14000);
    }

    [Fact]
    public void A_click_is_heard_over_the_voice_and_does_not_move_its_clock()
    {
        var mixer = Clean();
        var room = new Room(mixer);
        mixer.Click(down: true);
        Assert.True(mixer.Busy);
        Assert.InRange(Level.Peak(room.Run(0.02)), 4000, 14000);
        Assert.Equal(TimeSpan.Zero, mixer.Heard(room.Now));
        room.Run(0.1);
        Assert.InRange(Level.Peak(room.Run(0.1)), 0, 1);
    }
}
