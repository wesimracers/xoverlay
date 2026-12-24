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
        simulator.RunUntil(seconds, 1 / 20.0, new Frame(), frame => race.Update(frame, simulator.Info));
        return new OverlayContext(race) { Heart = new HeartRate(142, race.Now) };
    }
}
