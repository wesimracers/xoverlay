using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class StrategyLiftTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(Sim.IRacing, 60f, 0.1)]
    [InlineData(Sim.IRacing, 100f, 0.1)]
    [InlineData(Sim.IRacing, 150f, 0.1)]
    [InlineData(Sim.IRacing, 100f, 0.5)]
    [InlineData(Sim.LeMansUltimate, 100f, 0.2)]
    [InlineData(Sim.RFactor2, 100f, 0.2)]
    public void Look(Sim sim, float metres, double step)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var script = DemoScript.Dry with { Sim = sim, Plants = [new Plant(PlantKind.Lifts, 1200, 2400, 7, Strength: metres)] };
        var simulator = new RaceSimulator(script);
        var (first, last, laps, others, all) = (-1, -1, 0, 0, 0);
        simulator.RunUntil(3500, step, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            for (var car = 0; car < frame.CarCount; car++)
            {
                if (!race.SameClass(car, race.Me) || car == race.Me) continue;
                all++;
                if (!race.Strategy.PlanOf(car).SavingFuel) continue;
                if (car != 7) { others++; continue; }
                (first, last) = (first < 0 ? frame.Cars[7].Lap : first, frame.Cars[7].Lap);
                laps++;
            }
        });
        output.WriteLine($"{sim} {metres} m, {step} s: first lap {first}, last {last}; lifts from lap {1 + simulator.LineCrossings(7).Count(at => at < 1200)} to {1 + simulator.LineCrossings(7).Count(at => at < 2400)}; others {100.0 * others / all:F2}% of the time; cost {simulator.PerLap(7, script.Plants[0])}");
    }
}
