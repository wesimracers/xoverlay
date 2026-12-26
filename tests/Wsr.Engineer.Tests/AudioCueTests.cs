using Wsr.Core.Race;
using Wsr.Engineer.Audio;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>The ticks before a corner. What counts is when they reach the ear, not when they were ordered.</summary>
public sealed class AudioCueTests
{
    private const int Rate = Mixer.Rate;
    private static readonly double[] Countdown = [-1.2, -0.8, -0.4, 0];

    /// <summary>A speaker that plays everything so many seconds after it was written, and a race thread beside it.</summary>
    private sealed class Ear
    {
        private const double Step = 0.01, Ahead = 0.06;
        private readonly Mixer _mixer = new();
        private readonly double _late;
        private readonly double _began;
        private long _written;

        public Ear(double late = 0.045, double began = 500)
        {
            (_late, _began, Now) = (late, began, began);
            _mixer.Set(1, radio: false);
            _mixer.SpeakerChanged();
        }

        public Mixer Mixer => _mixer;
        public double Now { get; private set; }
        public List<short> Sound { get; } = [];

        /// <param name="frames">Per second.</param>
        /// <param name="cue">What the race thread says at this moment.</param>
        /// <param name="air">Seconds that the headphones need after the speaker says that it was heard.</param>
        public void Listen(double seconds, int frames, Func<double, TargetCue> cue, float volume = 0.5f, double air = 0)
        {
            for (var (next, until) = (Now, Now + seconds); next < until; next += 1.0 / frames)
            {
                Until(next);
                _mixer.Cue(cue(next), volume, air);
            }
            Until(Now + Step);
        }

        /// <summary>The speaker goes on by itself until this moment.</summary>
        public void Until(double time)
        {
            for (; Now + Step <= time; Now += Step)
            {
                var played = Math.Max(0, (long)((Now - _began - _late) * Rate));
                _mixer.Report(Math.Min(played, _written), Now);
                var piece = new short[Math.Max(0, (int)(played + ((_late + Ahead) * Rate) - _written))];
                _mixer.Render(piece);
                Sound.AddRange(piece);
                _written += piece.Length;
            }
        }

        /// <summary>When something begins after a silence, on the clock of the race.</summary>
        public List<double> Begins()
        {
            var (begins, silent) = (new List<double>(), Rate);
            for (var i = 0; i < Sound.Count; i++)
            {
                if (Math.Abs((int)Sound[i]) < 60) silent++;
                else
                {
                    if (silent > Rate / 20) begins.Add(_began + _late + (i / (double)Rate));
                    silent = 0;
                }
            }
            return begins;
        }
    }

    private static TargetCue Brake(double at, int corner = 5) => new(CueKind.Brake, at, corner);

    [Theory]
    [InlineData(60, 0.045)]
    [InlineData(20, 0.045)]
    [InlineData(60, 0.12)]
    [InlineData(20, 0.12)]
    public void The_last_tick_is_heard_at_the_braking_point_also_when_the_speed_changes_on_the_way(int frames, double late)
    {
        var ear = new Ear(late);
        // Out of a corner, pulling hard, then the engine reaches its limit: the guess of the first frames is far off.
        const double pull = 9, limit = 74, first = 30, reached = (limit - first) / pull;
        double SpeedAt(double time) => Math.Min(limit, first + (pull * (time - 500)));
        double MetresAt(double time) => time - 500 is var t && t < reached ? (first * t) + (pull * t * t / 2) : (first * reached) + (pull * reached * reached / 2) + (limit * (t - reached));
        const double brakes = 420;
        var truth = 500.0;
        while (MetresAt(truth) < brakes) truth += 0.002;
        ear.Listen(9, frames, now => now < truth ? Brake(now + ((brakes - MetresAt(now)) / SpeedAt(now))) : TargetCue.None);
        var heard = ear.Begins();
        Assert.Equal(4, heard.Count);
        Assert.InRange(heard[3] - truth, -0.02, 0.02);
        // On the way there the rhythm stays one.
        for (var i = 1; i < 4; i++) Assert.InRange(heard[i] - heard[i - 1], 0.34, 0.46);
    }

    /// <summary>Everything together: an invented driver on an invented circuit, the board that says when, the rules that say whether, and the speaker.</summary>
    [Theory]
    [InlineData(60)]
    [InlineData(20)]
    public void On_a_lap_against_a_target_every_last_tick_is_heard_where_the_target_brakes_and_never_later(int frames)
    {
        var (stage, caller, target) = (new TargetStage(frames), new CueCaller(), TargetStage.Lap(TargetStage.AtTheLimit()));
        stage.Race.Settings = new Wsr.Core.Settings.RaceSettings { Target = { Sound = true, OnlyTheWorst = false, Pace = Wsr.Core.Settings.CuePace.LikeTheTarget } };
        stage.Race.Target.Choose(target);
        // He brakes as hard as the target, but fifteen metres too early everywhere, and rolls the rest of the way.
        TargetTurn[] early = [.. TargetStage.AtTheLimit().Select(turn => turn with { Brakes = turn.Brakes - 15, Rolls = turn.Rolls - 15 })];
        for (var lap = 0; lap < 4; lap++) stage.Drive(TargetStage.Lap(early));
        // Now he waits for the tick.
        var (ear, starts) = (new Ear(began: stage.Clock), stage.Clock);
        stage.Drive(target, each: _ =>
        {
            ear.Until(stage.Race.Now);
            ear.Mixer.Cue(caller.Next(stage.Race), 0.5f, 0);
        });
        var (begins, brakes) = (ear.Begins(), TargetBraking.In(target));
        var last = begins.Where((begin, i) => i + 1 == begins.Count || begins[i + 1] - begin > 0.5).ToList();
        foreach (var braking in brakes)
        {
            var truth = starts + target.SecondsAt(braking.From);
            var off = last.Select(heard => heard - truth).MinBy(Math.Abs);
            // What he can do is measured on his own laps, and in doubt the place is a few metres earlier.
            Assert.True(off is > -0.07 and < 0.02, $"at {braking.From * target.Length:F0} m: {off * 1000:F0} ms");
        }
        Assert.Equal(brakes.Length, last.Count);
    }

    [Fact]
    public void Every_corner_and_every_lap_gets_its_countdown_once()
    {
        var ear = new Ear();
        ear.Listen(20, 60, now => now < 503 ? Brake(503) : now < 508 ? Brake(508, corner: 6) : Brake(516, corner: 6));
        Assert.Equal([.. new double[] { 503, 508, 516 }.SelectMany(at => Countdown.Select(tick => at + tick))], ear.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
    }

    [Fact]
    public void Of_a_corner_that_comes_quickly_only_the_end_of_the_countdown_is_heard_and_nothing_too_late()
    {
        var ear = new Ear();
        // The first corner is over, the next one is seven tenths away; a third one was only noticed when it had passed.
        ear.Listen(6, 60, now => now < 502 ? Brake(502) : now < 503.5 ? Brake(502.7, corner: 6) : Brake(503.45, corner: 7));
        Assert.Equal([.. Countdown.Select(tick => 502 + tick), 502.3, 502.7], ear.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
    }

    [Fact]
    public void Ticks_that_are_taken_back_are_not_heard_any_more()
    {
        var ear = new Ear();
        ear.Listen(6, 60, now => now < 502.4 ? Brake(503) : TargetCue.None);
        Assert.Equal([503 + Countdown[0], 503 + Countdown[1]], ear.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
        Assert.False(ear.Mixer.Busy);
    }

    [Fact]
    public void For_the_throttle_there_are_two_soft_notes_a_moment_before_because_he_reacts_to_them()
    {
        var ear = new Ear();
        ear.Listen(3, 60, _ => new TargetCue(CueKind.Throttle, 502, 5));
        Assert.Equal([501.8], ear.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
        var notes = ear.Sound.Skip((int)((501.8 - 500 - 0.045) * Rate)).ToArray();
        short[] first = notes[..(Rate * 6 / 100)], second = notes[(Rate * 6 / 100)..(Rate * 15 / 100)];
        Assert.True(Tones.Strength(first, 1200) > 10 * Tones.Strength(first, 1800));
        Assert.True(Tones.Strength(second, 1800) > 10 * Tones.Strength(second, 1200));
    }

    [Fact]
    public void A_moment_that_jumps_in_the_middle_of_the_countdown_ends_it()
    {
        var ear = new Ear();
        ear.Listen(4, 60, now => Brake(now < 501.3 ? 502 : 502.2));
        Assert.Equal([500.8, 501.2], ear.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
    }

    [Fact]
    public void They_are_quieter_than_the_engineer_and_quieter_still_while_he_speaks()
    {
        var (alone, talked) = (new Ear(), new Ear());
        alone.Listen(3, 60, _ => Brake(502));
        // He says nothing that could be heard, but he is speaking.
        talked.Mixer.Add(Tones.Bytes(new short[Rate * 3]), Rate);
        talked.Listen(3, 60, _ => Brake(502));
        // An ordinary voice at an ordinary volume has -20 dB.
        Assert.InRange(Level.Speech([.. alone.Sound], Rate), -29, -23);
        Assert.InRange(Level.Peak([.. talked.Sound]) / (double)Level.Peak([.. alone.Sound]), 0.4, 0.6);
        Assert.Equal(alone.Begins(), talked.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
    }

    [Theory]
    [InlineData(0.03)]
    [InlineData(0.2)]
    [InlineData(0.3)]
    public void For_headphones_that_are_late_everything_is_sent_so_much_earlier(double air)
    {
        var ear = new Ear();
        ear.Listen(4, 60, _ => Brake(503), air: air);
        Assert.Equal([.. Countdown.Select(tick => 503 + tick - air)], ear.Begins(), (a, b) => Math.Abs(a - b) < 0.005);
    }

    [Fact]
    public void The_volume_goes_from_hardly_audible_to_louder_than_the_engineer()
    {
        double[] loud = [.. new[] { 0, 0.5f, 1 }.Select(volume =>
        {
            var ear = new Ear();
            ear.Listen(3, 60, _ => Brake(502), volume);
            return Level.Speech([.. ear.Sound], Rate);
        })];
        Assert.InRange(loud[1] - loud[0], 10, 13);
        Assert.InRange(loud[2] - loud[1], 10, 13);
        // Never as loud as sound can be, or it cracks.
        Assert.InRange(loud[2], -16, -10);
    }

    [Fact]
    public void The_clock_of_the_voice_does_not_count_them()
    {
        var ear = new Ear();
        ear.Listen(3, 60, _ => Brake(502));
        Assert.Equal(TimeSpan.Zero, ear.Mixer.Heard(ear.Now));
        Assert.True(ear.Mixer.AllHeard(ear.Now));
    }

    [Fact]
    public async Task The_speaker_is_open_only_around_a_cue()
    {
        var pc = new FakeSound { Plugged = { "desk" } };
        var speaker = new Speaker(pc) { KeepOpen = 0.08, Patience = 0.1 };
        double Now() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        for (var i = 0; i < 20; i++) speaker.Cue(Brake(Now() + 30), 1);
        speaker.Cue(TargetCue.None, 1);
        await Task.Delay(50);
        Assert.Equal(0, pc.Asked);
        var at = Now() + 0.3;
        for (; Now() < at; await Task.Delay(10)) speaker.Cue(Brake(at), 1);
        Assert.Equal(1, pc.Opened);
        speaker.Cue(TargetCue.None, 1);
        await Tones.Until(() => pc.Open == 0, "the speaker is closed");
        Assert.True(Level.Peak(pc.HeardOn("desk")) > 500);
        Assert.Equal(1, pc.Opened);
    }

    [Fact]
    public async Task Without_a_speaker_the_driver_learns_why_and_nobody_tries_for_ever()
    {
        var pc = new FakeSound();
        var speaker = new Speaker(pc) { KeepOpen = 0.08, Patience = 0.1 };
        double Now() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
        var at = Now() + 1;
        while (speaker.Problem.Length == 0 && Now() < at)
        {
            speaker.Cue(Brake(at), 1);
            await Task.Delay(10);
        }
        Assert.StartsWith("No speaker or headset found", speaker.Problem, StringComparison.Ordinal);
        await Task.Delay(50);
        var asked = pc.Asked;
        for (var i = 0; i < 20; i++) speaker.Cue(Brake(at), 1);
        await Task.Delay(50);
        Assert.Equal(asked, pc.Asked);
    }

    [Fact]
    public async Task A_speaker_with_Bluetooth_gets_everything_a_quarter_of_a_second_early_unless_the_driver_knows_better()
    {
        // On a busy PC every sound comes some hundredths later. Between the two numbers lie two or three tenths.
        var usual = await SentBeforeAsync([]);
        Assert.InRange(usual - await SentBeforeAsync(new() { ["headset"] = 50 }), 0.1, 0.3);
        // He has set his cable to nothing and puts on the wireless ones: with that number every tick would come sixteen metres too late.
        Assert.InRange(usual - await SentBeforeAsync(new() { ["desk"] = 0 }), -0.1, 0.1);

        // Seconds from the moment when the first sound was in the speaker until the throttle point.
        static async Task<double> SentBeforeAsync(Dictionary<string, int> delays)
        {
            var pc = new FakeSound { Plugged = { "headset" }, Bluetooth = true };
            var speaker = new Speaker(pc) { KeepOpen = 0.02, Delays = delays };
            static double Now() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
            var at = Now() + 0.65;
            while (Level.Peak(pc.HeardOn("headset")) < 300)
            {
                Assert.True(Now() < at);
                speaker.Cue(new TargetCue(CueKind.Throttle, at, 5), 0.5f);
                await Task.Delay(5);
            }
            return at - Now();
        }
    }
}
