using Wsr.Core.Demo;
using Wsr.Core.Drawing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.Core.Tests;

/// <summary>Whole races from the grid to the pits after the flag, in every game.</summary>
public sealed class ViewsRaceTests
{
    /// <summary>The settings page offers a third of the usual size, a file can hold anything, and every monitor has other text sizes.</summary>
    [Fact]
    public void Any_size_can_be_drawn()
    {
        var stage = new ViewsStage(150);
        stage.Context.Card = new EngineerCard("Stop any time from lap 24 to 29.", "Klaus", false, false, "62 L and four new tyres", [new("Rear wing", "6", "8", null)], ["gap 6.4 s"], stage.Race.Now);
        foreach (var (width, height) in new[] { (1, 1), (8, 4), (30, 200), (80, 56), (146, 20), (4000, 30), (3000, 2000) })
            foreach (var pixels in new[] { 11, 15, 60 })
                foreach (var garage in new[] { false, true })
                {
                    stage.Context.Garage = garage;
                    foreach (var (overlay, shape) in new (Overlay, string)[] { (new MapOverlay(), "map"), (new MapOverlay(), "strip"), (new EngineerOverlay(), "") })
                    {
                        var style = stage.Style(overlay, pixels, settings: new OverlaySettings { Width = width, Height = height, Options = { ["shape"] = shape } });
                        var list = stage.Draw(overlay, style);
                        using var surface = new Surface(list.Width, list.Height);
                        Painter.PaintAll(surface, list, stage.Fonts);
                    }
                }
    }

    [Theory]
    [InlineData(Sim.IRacing, 17, 0)]
    [InlineData(Sim.LeMansUltimate, 17, 0)]
    [InlineData(Sim.RFactor2, 17, 0)]
    // He starts the app in the middle of the race, the largest field there is, and rain.
    [InlineData(Sim.LeMansUltimate, 17, 230)]
    [InlineData(Sim.IRacing, 128, 200)]
    public void Whatever_happens_in_a_race_everything_stays_inside_its_window(Sim game, int cars, double from)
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
