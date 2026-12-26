using Wsr.Core.Race;
using Wsr.Core.Settings;
using Wsr.Core.Setup;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.Core.Tests;

[Collection(Undisturbed.Name)]
public sealed class TargetMemoryTests
{
    [Fact]
    public void Driving_against_a_target_costs_no_memory_between_two_laps()
    {
        var stage = new TargetStage(perSecond: 20);
        var (race, shelf) = (stage.Race, new TargetShelf(new KeptKnowledge(), NoCars.Instance, RunAtOnce.Instance, Path.GetTempPath()));
        race.Settings = new RaceSettings { Target = new TargetSettings { Sound = true, ThrottleSound = true, OnlyTheWorst = false } };
        var coach = TargetStage.Lap(TargetStage.AtTheLimit());
        for (var lap = 0; lap < 5; lap++) stage.Drive(coach, each: _ => shelf.Follow(race));
        Assert.Equal((9, CueKind.Brake, TargetSource.OwnBest), (race.Target.Corners.Count, race.Target.Next.Kind, race.Target.Lap!.Source));
        Assert.Equal(0, Garbage.OnceTranslated(() =>
        {
            race.Target.Update();
            shelf.Follow(race);
            // _ = race.Target.Then(5);  // 261226-134130 CLA
            _ = race.Target.PlaceThen(5, 0.5f);  // 261226-134130 CLA
        }));
    }
}
