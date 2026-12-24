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
        simulator.RunUntil(seconds, 1 / 20.0, frame, _ => race.Update(frame, simulator.Info));
        return new OverlayContext(race) { Example = true, Heart = new HeartRate(142, race.Now) };
    }
}
