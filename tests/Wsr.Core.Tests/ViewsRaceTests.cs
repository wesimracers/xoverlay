using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>Whole races from the grid to the pits after the flag: whatever happens, the overlays draw something sensible.</summary>
public sealed class ViewsRaceTests
{
    [Theory]
    [InlineData(Sim.IRacing, 17, 0)]
    [InlineData(Sim.LeMansUltimate, 17, 0)]
    [InlineData(Sim.RFactor2, 17, 0)]
    // He starts the app in the middle of the race, the largest field there is, and rain.
    [InlineData(Sim.LeMansUltimate, 17, 230)]
    [InlineData(Sim.IRacing, 128, 200)]
    public void Nothing_sticks_out_and_nobody_is_drawn_who_is_not_there(Sim game, int cars, double from)
    {
        var script = DemoScript.Busy with
        {
            Sim = game, Field = [(DemoScript.Gtp, cars / 3), (DemoScript.Lmp2, cars / 3), (DemoScript.Gt3, cars - (cars / 3 * 2))], Player = cars - 3, Formation = 20, RaceSeconds = 400, FuelAtStart = 0.12f,
            Weather = [new(0, 1, 0), new(250, 4, 0.3f)], Plants = [new(PlantKind.OffTrack, 60, 400, Place: 0.33f, Strength: 0.3f)],
        };
        var (race, simulator, frame) = (new RaceState(NoKnowledge.Instance), new RaceSimulator(script), new Frame());
        var stage = new ViewsStage(race);
        var (map, strategy, engineer) = (new MapOverlay(), new StrategyOverlay(), new EngineerOverlay());
        var (looks, pits, finished, drawn) = (0, 0, 0, 0);
        simulator.RunUntil(from, 0.5, frame, _ => { });
        simulator.RunUntil(560, 0.25, frame, now =>
        {
            race.Update(now, simulator.Info);
            if (++looks % 20 != 0) return;
            pits += race.Me >= 0 && race.Pits[race.Me].InLane ? 1 : 0;
            finished += race.Finish.Finished ? 1 : 0;
            stage.Context.Garage = looks % 40 == 0;
            foreach (var (overlay, shape) in new (Overlay, string)[] { (map, "map"), (map, "strip"), (strategy, ""), (engineer, "") })
            {
                var list = stage.Draw(overlay, stage.Style(overlay, settings: new OverlaySettings { Options = { ["shape"] = shape } }));
                Assert.Empty(stage.Faults(list));
                if (overlay == strategy) Assert.Equal(!race.Finish.Finished && race.Session.IsRace, overlay.HasData(stage.Context));
                drawn += list.Count;
            }
        });
        Assert.True(looks > 1000 && finished > 0 && drawn > 1000);
        Assert.True(pits > 0 || from > 0);
    }
}
