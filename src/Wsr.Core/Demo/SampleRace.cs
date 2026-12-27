using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;

namespace Wsr.Core.Demo;

/// <summary>A race that has already run for a while. It fills overlays while the driver arranges them, the preview in the settings, and test pictures.</summary>
public static class SampleRace
{
    /// <summary>Takes about a second: not on the race thread or the window thread.</summary>
    public static OverlayContext Make(DemoScript? script = null, double seconds = 900)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(script ?? DemoScript.Busy);
        var frame = new Frame();
        // For the laps long ago half-second steps are fine: the race is ready three times sooner.
        simulator.RunUntil(seconds - 240, 0.5, frame, _ => race.Update(frame, simulator.Info));
        // A new session begins without a target, so it can only be chosen now. The invented driver takes every corner like this lap: so that there are two lines to see, the coach does everything a little later.
        // race.Target.Choose(simulator.Track.LapOf(simulator.ClassOf(simulator.Player)));  // 261226-134130 CLA
        var lap = simulator.Track.LapOf(simulator.ClassOf(simulator.Player));  // 261226-134130 CLA
        var (coach, best) = (Later(lap, 10), Later(lap, -6));
        race.Target.Choose(coach);
        race.Target.Name(best, coach);
        var feet = new Feet();
        // simulator.RunUntil(seconds, 1 / 20.0, frame, _ => race.Update(frame, simulator.Info));  // 261226-134130 CLA
        simulator.RunUntil(seconds, 1 / 20.0, frame, _ =>  // 261226-134130 CLA
        {
            feet.Press(frame.Player);
            race.Update(frame, simulator.Info);
        });
        return new OverlayContext(race) { Example = true, Heart = new HeartRate(142, race.Now), Chat = Chat };
    }

    /// <summary>The invented driver has switches for pedals. Feet need a moment, here with twenty pictures a second.</summary>
    public sealed class Feet
    {
        private float _throttle, _brake;

        public void Press(PlayerSample player) => (player.Throttle, player.Brake) = (_throttle += (player.Throttle - _throttle) * 0.4f, _brake += (player.Brake - _brake) * 0.4f);
    }

    /// <summary>The same lap by somebody whose feet do everything so many steps of the road later.</summary>
    public static TargetLap Later(TargetLap lap, int steps)
    {
        return new TargetLap(lap.Length, lap.Seconds.ToArray(), Pressed(lap.Throttle.ToArray()), Pressed(lap.Brake.ToArray()), Moved(lap.Gear.ToArray())) { Speed = lap.Speed, Yaw = Moved(lap.Yaw), Source = lap.Source };

        T[] Moved<T>(T[] values) => [.. values.Select((_, step) => values[(step - steps + values.Length) % values.Length])];

        // Over ten metres, as a foot does it.
        byte[] Pressed(byte[] pedal) => [.. pedal.Select((_, step) => (byte)Enumerable.Range(-2, 5).Average(near => pedal[(step - steps + near + pedal.Length) % pedal.Length]))];
    }

    /// <summary>The same race in its first moment. Who is there and which columns this game has is known at once, and more is not needed to measure an overlay.</summary>
    public static OverlayContext Begin(DemoScript script)
    {
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script), new Frame());
        simulator.Step(0.05, frame);
        race.Update(frame, simulator.Info);
        return new OverlayContext(race) { Example = true };
    }

    /// <summary>A few invented messages and an answer that waits for the second press.</summary>
    public static readonly ChatPanel Chat = new(
    [
        new("Twitch", "", "pitwall_pete", "that was close in the first corner, well saved", false, false),
        new("YouTube", "", "Anna", "\u20AC5.00 Good luck for the last hour!", false, true),
        new("Discord", "#team", "Jo", "I'm in the car in ten minutes, tyres are ready", false, false),
        new("Twitch", "", "You", "box in two laps", true, false),
        new("Twitch", "", "mark_racing", "how much fuel do you need to the end?", false, true, Target: true),
    ], "about thirty litres, it will be tight", false, "mark_racing on Twitch", "Press send, or record again.");
}
