using System.Runtime.CompilerServices;
using Wsr.App.Host;
using Wsr.App.Sound;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Audio;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The ticks as a part of the app: on the real thread of the race and through the real mixer, to a speaker that only writes down when something begins. No game runs.</summary>
[Collection(Alone.Name)]
public sealed class TargetServiceTests : IDisposable
{
    private readonly Worker _worker = new();
    private readonly OverlayHost _overlays = new(AllOverlays.Create());
    private readonly RaceLoop _loop;
    private readonly StandInApp _app = new();
    private readonly StandInLaps _laps = new();
    private readonly Ears _ears = new();
    private readonly Speaker _speaker;
    private readonly TargetService _desk;

    public TargetServiceTests()
    {
        _loop = new RaceLoop([], NoKnowledge.Instance, _worker, _overlays);
        _loop.Start();
        _speaker = new Speaker(_ears);
        _desk = new TargetService(_app, _loop, _overlays.Context, _speaker, _laps, () => false, post => post());
    }

    public void Dispose()
    {
        _loop.Dispose();
        _worker.Dispose();
    }

    private static double Now => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;

    private void Set(Action<TargetSettings> change)
    {
        change(_app.Settings.Race.Target);
        _app.Save();
        _desk.Apply(_app.Settings);
    }

    /// <summary>These ears hear at once.</summary>
    private void WithoutDelay() => _speaker.Delays = new Dictionary<string, int> { [_ears.DefaultSpeaker()] = 0 };

    private static async Task Until(double time)
    {
        while (Now < time) await Task.Delay(20);
    }

    [Fact]
    public async Task Let_me_hear_it_plays_a_countdown_without_a_game_and_the_last_tick_comes_when_it_was_promised()
    {
        WithoutDelay();
        var promised = _desk.LetMeHear();
        await Until(promised + 0.5);
        var begins = _ears.Begins;
        Assert.Equal(CueCaller.Ticks + 1, begins.Count);
        Assert.InRange(begins[^1] - promised, -0.02, 0.02);
        for (var i = 1; i < begins.Count; i++) Assert.InRange(begins[i] - begins[i - 1], CueCaller.Beat - 0.02, CueCaller.Beat + 0.02);
    }

    /// <summary>What kind of speaker it is turns out only when it is open: the very first countdown must be right all the same.</summary>
    [Fact]
    public async Task To_wireless_headphones_it_is_sent_a_quarter_of_a_second_earlier_also_the_first_time()
    {
        _ears.Bluetooth = true;
        Set(target => target.ThrottleSound = true);
        var promised = _desk.LetMeHear();
        await Until(promised + 1.6);
        var begins = _ears.Begins;
        // Four ticks, and the two notes for the throttle in one go.
        Assert.Equal(CueCaller.Ticks + 2, begins.Count);
        Assert.InRange(promised - begins[^2], (Speaker.UsualBluetoothDelay / 1000.0) - 0.02, (Speaker.UsualBluetoothDelay / 1000.0) + 0.02);
        Assert.InRange(begins[^1] - begins[^2], 1, 1.4);
        while (_desk.UsualDelay != Speaker.UsualBluetoothDelay && Now < promised + 10) await Task.Delay(50);
        Assert.Equal((_ears.DefaultSpeaker(), Speaker.UsualBluetoothDelay), (((ICueDesk)_desk).Speaker, _desk.UsualDelay));
    }

    [Fact]
    public async Task Whoever_presses_again_hears_one_countdown_and_not_two_at_once()
    {
        WithoutDelay();
        _desk.LetMeHear();
        await Task.Delay(500);
        var promised = _desk.LetMeHear();
        await Until(promised + 0.5);
        Assert.Equal(CueCaller.Ticks + 1, _ears.Begins.Count);
        Assert.InRange(_ears.Begins[^1] - promised, -0.02, 0.02);
    }

    /// <summary>The PC was started again in the middle of a race: the clock of the race goes on, that of the PC begins anew.</summary>
    [Fact]
    public async Task After_a_restart_in_the_race_the_ticks_come_in_time_and_the_note_is_seen()
    {
        const double ahead = 5000;
        var folder = Directory.CreateTempSubdirectory("wsr-target").FullName;
        using var memory = new RaceMemory(folder, RunAtOnce.Instance);
        Set(memory.Comeback, ahead);
        using (var loop = new RaceLoop([], NoKnowledge.Instance, _worker, _overlays, memory.Comeback))
        {
            loop.Start();
            WithoutDelay();
            var desk = new TargetService(_app, loop, _overlays.Context, _speaker, _laps, () => false, post => post());
            Assert.True(desk.Handle(new AppCommand(CommandKind.ToggleBrakingSound)));
            for (var tries = 0; tries < 200 && _overlays.Context.Notice.Text.Length == 0; tries++) await Task.Delay(10);
            Assert.InRange(_overlays.Context.Notice.Clock - Now, ahead - 5, ahead + 0.1);

            var (stage, lap) = (new TargetStage(perSecond: 20), TargetStage.Lap(TargetStage.AtTheLimit()));
            stage.Race.Target.Choose(lap);
            for (var laps = 0; laps < 2; laps++) stage.Drive(lap);
            stage.Race.Settings = new RaceSettings { Target = { Sound = true } };
            var brakes = Now + 2.5;
            Set(stage.Race.Target, new TargetCue(CueKind.Brake, brakes + ahead, 4));
            for (; Now < brakes + 0.3; await Task.Delay(15)) loop.Post(() => desk.Follow(stage.Race));
            Assert.Equal(CueCaller.Ticks + 1, _ears.Begins.Count);
            Assert.InRange(_ears.Begins[^1] - brakes, -0.02, 0.02);
        }
        Directory.Delete(folder, recursive: true);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Ahead")]
    private static extern void Set(Comeback comeback, double seconds);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Next")]
    private static extern void Set(TargetBoard board, TargetCue cue);

    [Fact]
    public async Task A_button_switches_the_sound_and_the_screen_says_so()
    {
        Assert.False(_desk.Handle(new AppCommand(CommandKind.ToggleButtons)));
        foreach (var on in (bool[])[true, false])
        {
            Assert.True(_desk.Handle(new AppCommand(CommandKind.ToggleBrakingSound)));
            Assert.Equal(on, _app.Settings.Race.Target.Sound);
            for (var tries = 0; tries < 200 && _overlays.Context.Notice.Text != $"Braking sound {(on ? "on" : "off")}"; tries++) await Task.Delay(10);
            Assert.Equal($"Braking sound {(on ? "on" : "off")}", _overlays.Context.Notice.Text);
        }
        Assert.Empty(_ears.Begins);
    }

    [Fact]
    public void Home_hears_which_lap_it_is()
    {
        Assert.Equal(ServiceHealth.Waiting, _desk.State.Health);
        _laps.Now = TargetPages.Coach with { Time = 96.356f };
        Assert.Equal(new ServiceState(ServiceHealth.Good, "The fastest lap file for this car and track, 1:36.356"), _desk.State);
        Set(target => (target.Lap, target.Sound) = (TargetPages.Coach.Id, true));
        Assert.Equal("The lap you have chosen, 1:36.356, with ticks", _desk.State.Text);
        _laps.Now = TargetPages.Own with { Time = 98.1f };
        Assert.Equal("Your own best lap, 1:38.100, with ticks", _desk.State.Text);
        (_laps.Now, _app.Settings.Race.Target.Lap) = (null, TargetSettings.None);
        Assert.Equal(ServiceState.Off, _desk.State);
    }

    /// <summary>Takes sound as fast as a real speaker.</summary>
    private sealed class Ears : ISoundSystem
    {
        private readonly NoSound _nowhere = new();
        private readonly List<double> _begins = [];

        public bool Bluetooth { get; set; }

        /// <summary>When something began after a silence, on the clock of the app.</summary>
        public IReadOnlyList<double> Begins
        {
            get { lock (_begins) return [.. _begins]; }
        }

        public IReadOnlyList<AudioDevice> Speakers() => [new(DefaultSpeaker(), "Ears", Default: true, Bluetooth)];
        public IReadOnlyList<AudioDevice> Microphones() => [];
        public string DefaultSpeaker() => _nowhere.DefaultSpeaker();
        public IOpenSpeaker OpenSpeaker(string deviceId) => new Ear(this, _nowhere.OpenSpeaker(deviceId));
        public IOpenMicrophone OpenMicrophone(string deviceId, int sampleRate) => _nowhere.OpenMicrophone(deviceId, sampleRate);

        private sealed class Ear(Ears owner, IOpenSpeaker speaker) : IOpenSpeaker
        {
            private long _written, _silent = Mixer.Rate;

            public string Id => speaker.Id;
            public bool Bluetooth => owner.Bluetooth;
            public bool Muted => false;
            public int Waiting => speaker.Waiting;
            public (long Samples, double Time) Heard => speaker.Heard;

            public void Write(ReadOnlySpan<short> sound)
            {
                var (heard, now) = speaker.Heard;
                foreach (var sample in sound)
                {
                    var isLoud = Math.Abs((int)sample) > 60;
                    if (isLoud && _silent > Mixer.Rate / 20)
                        lock (owner._begins) owner._begins.Add(now + ((_written - heard) / (double)Mixer.Rate));
                    _silent = isLoud ? 0 : _silent + 1;
                    _written++;
                }
                speaker.Write(sound);
            }

            public void Dispose() => speaker.Dispose();
        }
    }
}
