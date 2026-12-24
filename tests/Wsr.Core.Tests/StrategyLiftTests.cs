using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>Who of the others saves fuel? One car of the player's class lifts early on every straight for some laps.</summary>
public sealed class StrategyLiftTests
{
    private const int Saver = 7, Shadow = 6;
    private const float From = 1000, Until = 1900;

    /// <summary>The laps after the first and after the last lift on which he was said to be saving, and whether anybody else ever was.</summary>
    /// <param name="game">What the game shows otherwise.</param>
    private static (int First, int Last, bool Others) Watch(Sim sim, Action<Frame>? game = null)
    {
        var (race, first, last, others) = (new RaceState(NoKnowledge.Instance), -1, -1, false);
        var simulator = new RaceSimulator(DemoScript.Dry with { Sim = sim, Plants = [new Plant(PlantKind.Lifts, From, Until, Saver, Strength: 90)] });
        simulator.RunUntil(2600, 0.2, new Frame(), frame =>
        {
            game?.Invoke(frame);
            race.Update(frame, simulator.Info);
            for (var car = 0; car < frame.CarCount; car++)
            {
                if (!race.Strategy.PlanOf(car).SavingFuel) continue;
                others |= car != Saver;
                if (car == Saver) (first, last) = (first < 0 ? frame.Cars[car].Lap : first, frame.Cars[car].Lap);
            }
        });
        var (began, ended) = (simulator.LineCrossings(Saver).Count(at => at < From) + 1, simulator.LineCrossings(Saver).Count(at => at < Until) + 1);
        return (first < 0 ? -1 : first - began, first < 0 ? -1 : last - ended, others);
    }

    [Theory]
    [InlineData(Sim.IRacing)]           // from the places where he slows down
    [InlineData(Sim.LeMansUltimate)]    // from his energy
    public void Who_lifts_lap_after_lap_is_saving_and_nobody_else(Sim sim)
    {
        var (first, last, others) = Watch(sim);
        Assert.InRange(first, 1, 5);
        Assert.InRange(last, 0, 5);
        Assert.False(others);
    }

    [Fact]
    public void Who_lifts_because_of_the_car_in_front_of_him_is_not_saving() => Assert.Equal(-1, Watch(Sim.IRacing, frame =>
    {
        // Another car drives thirty metres in front of him all the time.
        ref var car = ref frame.Cars[Saver];
        ref var ahead = ref frame.Cars[Shadow];
        if (!car.InWorld) return;
        var place = car.LapFraction + 0.007f;
        (ahead.LapFraction, ahead.Lap, ahead.LapsCompleted, ahead.Spot, ahead.OnPitRoad) = (place % 1, car.Lap + (place >= 1 ? 1 : 0), car.LapsCompleted + (place >= 1 ? 1 : 0), car.Spot, car.OnPitRoad);
    }).First);
}
