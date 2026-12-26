using System.Runtime.CompilerServices;
using Wsr.Core.Demo;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>When the ticks before a corner are heard, and when the driver has other things to do.</summary>
public sealed class CueCallerTests
{
    private readonly TrackEvening _evening = new(TrackEvening.Alone(DemoScript.Gt3) with { Field = [(DemoScript.Gt3, 2)], FuelAtStart = 0.1f });
    private readonly CueCaller _caller = new();

    public CueCallerTests()
    {
        // The other car is far away.
        _evening.Edit = frame => frame.Cars[1].Spot = TrackSpot.NotInWorld;
        _evening.Race.Settings = new RaceSettings { Target = { Sound = true, ThrottleSound = true, SoundInRaces = true } };
        _evening.RunLaps(1.4);
        Drives(1.02f);
    }

    /// <summary>The target drives the same lap, so much faster.</summary>
    private void Drives(float faster)
    {
        const int steps = 2000;
        var (track, seconds) = (DemoTrack.Default, new float[steps + 1]);
        var speed = track.SpeedOf(DemoScript.Gt3);
        for (var i = 0; i < steps; i++) seconds[i + 1] = seconds[i] + (track.Length / steps / (track.At(speed, (i + 0.5f) / steps) * faster));
        _evening.Race.Target.Choose(new TargetLap(track.Length, seconds, new byte[steps + 1], new byte[steps + 1], new sbyte[steps + 1]));
    }

    /// <summary>Plays the last three seconds before a cue and tells in which of them it was offered to the speaker: one letter for every fifth of a second.</summary>
    private string Countdown(CueKind kind = CueKind.Brake, Action<Frame, double>? game = null, Func<double, bool>? ears = null)
    {
        var (race, edit, at, heard) = (_evening.Race, _evening.Edit, _evening.Race.Now + 3, "");
        _evening.Edit = frame =>
        {
            edit?.Invoke(frame);
            // On the way to the corner, whatever the invented driver does at this place.
            (frame.Player.Throttle, frame.Player.Brake) = kind == CueKind.Brake ? (1, 0) : (0, 0);
            game?.Invoke(frame, at - frame.Clock);
        };
        while (race.Now < at - 0.01)
        {
            _evening.Run(_evening.Truth.Time + 0.2);
            Set(race.Target, new TargetCue(kind, at, 4));
            var next = _caller.Next(race, ears?.Invoke(at - race.Now) ?? true);
            Assert.True(next == TargetCue.None || next == race.Target.Next);
            heard += next.Kind == CueKind.None ? '-' : '+';
        }
        _evening.Edit = edit;
        return heard;
    }

    [Fact]
    public void On_a_free_lap_at_full_pace_every_cue_is_heard()
    {
        Assert.Equal("+++++++++++++++", Countdown());
        Assert.Equal("+++++++++++++++", Countdown(CueKind.Throttle));
    }

    [Fact]
    public void What_is_switched_off_is_not_heard()
    {
        _evening.Race.Settings.Target.ThrottleSound = false;
        Assert.Equal("---------------", Countdown(CueKind.Throttle));
        Assert.Equal("+++++++++++++++", Countdown());
        _evening.Race.Settings.Target.SoundInRaces = false;
        Assert.Equal("---------------", Countdown());
        _evening.Race.Settings.Target.SoundInRaces = true;
        _evening.Race.Settings.Target.Sound = false;
        Assert.Equal("---------------", Countdown());
    }

    [Theory]
    [InlineData("in the pit lane")]
    [InlineData("off the track")]
    [InlineData("under yellow")]
    [InlineData("behind the safety car")]
    [InlineData("before the start")]
    [InlineData("after the race")]
    [InlineData("with a car beside him")]
    [InlineData("in a replay")]
    public void There_are_moments_when_nobody_wants_to_hear_a_braking_point(string moment)
    {
        void Game(Frame frame, double before)
        {
            if (before < 0.9) return;
            switch (moment)
            {
                case "in the pit lane": frame.PlayerCar.OnPitRoad = true; break;
                case "off the track": frame.PlayerCar.Spot = TrackSpot.OffTrack; break;
                case "under yellow": frame.Flags |= TrackFlags.Yellow; break;
                case "behind the safety car": frame.Flags |= TrackFlags.Caution; break;
                case "before the start": frame.Phase = SessionPhase.Formation; break;
                case "after the race": frame.Phase = SessionPhase.CoolDown; break;
                case "with a car beside him": frame.Player.Beside = SideBySide.Left; break;
                default: frame.Player.InReplay = true; break;
            }
        }
        // As soon as it is over, the rest of the countdown is worth hearing.
        Assert.Equal("----------+++++", Countdown(game: Game));
    }

    [Fact]
    public void On_the_lap_out_of_the_pits_the_tyres_are_cold()
    {
        while (_evening.Race.Status[_evening.Race.Me] != CarStatus.OutLap) _evening.Run(_evening.Truth.Time + 1);
        Assert.DoesNotContain('+', Countdown());
        _evening.RunLaps(Math.Ceiling(_evening.Truth.Distance(0)) + 0.4);
        Assert.DoesNotContain('-', Countdown());
    }

    [Fact]
    public void Close_behind_another_car_the_target_brakes_too_late()
    {
        void Ahead(Frame frame, float metres)
        {
            ref var other = ref frame.Cars[1];
            other = frame.PlayerCar;
            (other.LapFraction, other.Spot) = (Wrap(other.LapFraction + (metres / DemoTrack.Default.Length)), TrackSpot.OnTrack);
        }
        Assert.Equal("------", Countdown(game: (frame, _) => Ahead(frame, 40))[^6..]);
        // Decided once: a car that comes into the way in the middle of the countdown does not stop it.
        Assert.Equal("++++++", Countdown(game: (frame, before) => Ahead(frame, before > 1.6 ? 400 : 40))[^6..]);
        Assert.Equal("------", Countdown(game: (frame, before) => Ahead(frame, before > 1.6 ? 40 : 400))[^6..]);

        static float Wrap(float place) => place - MathF.Floor(place);
    }

    [Fact]
    public void Whoever_is_much_slower_than_the_target_does_not_drive_a_lap()
    {
        Drives(1.35f);
        Assert.Equal("------", Countdown()[^6..]);
        Drives(1.1f);
        Assert.Equal("++++++", Countdown()[^6..]);
    }

    [Fact]
    public void When_his_foot_is_there_already_the_rest_of_the_countdown_is_not_heard()
    {
        Assert.Equal("+++++++++++----", Countdown(game: (frame, before) => frame.Player.Brake = before < 0.7 ? 0.4f : 0));
        Assert.Equal("+++++++++++----", Countdown(CueKind.Throttle, (frame, before) => frame.Player.Throttle = before < 0.7 ? 0.4f : 0));
        // The last corner is not quite over when the ticks for the next one begin.
        Assert.Equal("+++++++++++++++", Countdown(game: (frame, before) => frame.Player.Brake = before > 0.9 ? 0.4f : 0));
    }

    /// <summary>In fast bends one braking can be for two corners. Their places are a few metres apart, and the second countdown would be one more beep into the braking.</summary>
    [Fact]
    public void Two_corners_with_one_braking_get_one_countdown()
    {
        Assert.Equal("+++++++++++++++", Countdown());
        // The first one is over. The next moment is a tenth of a second later, and in another corner.
        Assert.Equal("", After(0.1));
        Assert.Equal("++++", After(0.7));

        string After(double seconds)
        {
            var (race, heard, at) = (_evening.Race, "", _evening.Race.Now + seconds);
            Set(race.Target, new TargetCue(CueKind.Brake, race.Now, 4));
            _caller.Next(race);
            while (race.Now < at - 0.01)
            {
                Set(race.Target, new TargetCue(CueKind.Brake, at, 5));
                if (_caller.Next(race).Kind != CueKind.None) heard += "+";
                _evening.Run(_evening.Truth.Time + 0.2);
            }
            return heard;
        }
    }

    [Fact]
    public void While_something_more_important_is_said_nothing_ticks()
    {
        Assert.Equal("++++++++++-----", Countdown(ears: before => before > 0.95));
        Assert.Equal("----------+++++", Countdown(ears: before => before < 0.95));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Next")]
    private static extern void Set(TargetBoard board, TargetCue cue);
}
