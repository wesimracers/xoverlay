using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class StrategyMemoryTests
{
    /// <summary>The look at the field every two seconds is ordinary work: a full field, stops on their way, and everybody asked for his plan.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void Between_two_plans_nothing_is_left_behind(Sim sim)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(DemoScript.Busy with { Sim = sim });
        simulator.RunUntil(1500, 0.5, new Frame(), frame => race.Update(frame, simulator.Info));
        // A thread of its own does the thinking in the app. Here it would count: only frames without a new lap of the player are watched.
        while (race.Frame.PlayerCar.LapFraction is not (> 0.1f and < 0.12f)) Step(1);
        Step(20);
        Garbage.AssertNone(() =>
        {
            var frames = Enumerable.Range(0, 60).Select(_ =>
            {
                var frame = new Frame();
                simulator.Step(0.1, frame);
                return frame;
            }).ToArray();
            race.Update(frames[0], simulator.Info);
            return Garbage.Of(() =>
            {
                foreach (var frame in frames.AsSpan(1))
                {
                    race.Update(frame, simulator.Info);
                    for (var car = 0; car < frame.CarCount; car++) _ = race.Strategy.PlanOf(car).NetGap + race.Strategy.Catch(car, 3).Laps;
                }
            });
        });

        void Step(double seconds)
        {
            var frame = new Frame();
            simulator.Step(seconds, frame);
            race.Update(frame, simulator.Info);
        }
    }
}
