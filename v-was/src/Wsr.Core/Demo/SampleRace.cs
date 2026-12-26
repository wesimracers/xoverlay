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
        // A new session begins without a target, so it can only be chosen now.
        race.Target.Choose(simulator.Track.LapOf(simulator.ClassOf(simulator.Player)));
        simulator.RunUntil(seconds, 1 / 20.0, frame, _ => race.Update(frame, simulator.Info));
        return new OverlayContext(race) { Example = true, Heart = new HeartRate(142, race.Now), Chat = Chat };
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
