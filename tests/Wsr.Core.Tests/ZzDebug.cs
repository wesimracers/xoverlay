using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class ZzDebug(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public void Look()
    {
        var frame = new Frame();
        var simulator = new RaceSimulator(DemoScript.Dry with { Field = [(DemoScript.Gtp, 3)], Player = 1, FuelAtStart = 0.28f, Formation = 5 });
        var info = simulator.Info with { Sessions = [new SessionItem(0, SessionKind.Practice, "PRACTICE", 7200, -1), new SessionItem(1, SessionKind.Race, "RACE", 7200, -1)] };
        var race = new RaceState(NoKnowledge.Instance);
        var next = 0.25f;
        while (next < 14)
        {
            simulator.RunUntil(simulator.Time + 0.2, 0.2, frame, f => race.Update(f, info));
            if (frame.Cars[1].RaceDistance < next) continue;
            next += 0.5f;
            var laps = race.Laps[1].All;
            output.WriteLine($"{frame.Cars[1].RaceDistance:F2}: fuel {race.Fuel.LapsKnown} {race.Fuel.PerLap:F2} tank {frame.Player.FuelLitres:F1}/{race.Fuel.Capacity}, clean {race.Pace[1].CleanLaps} {race.Pace[1].Typical:F1}, map {race.Track.Ready}, steering {race.Driving.Calibrated}, lane {race.Pits.BestDriven(info.Driver(1)!.ClassId)} stops {race.Pits[1].Stops.Length} loss {race.Strategy.PitLoss}, lap marks {(laps.Length > 0 ? laps[^1].Marks : 0)}, open {string.Join(' ', Readiness.Of(race).Where(need => need.IsOpen).Select(need => need.Kind))}");
        }
    }
}
