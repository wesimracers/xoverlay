using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Overlays;
using Wsr.Core.Race;
using Wsr.Core.Settings;

namespace Wsr.App.Tests;

/// <summary>The real windows of the overlays.</summary>
public sealed class OverlayHostTests
{
    [Fact]
    public void Who_starts_the_app_in_the_middle_of_a_race_sees_what_belongs_to_his_game_at_once()
    {
        var race = new RaceState(NoKnowledge.Instance);
        using var host = new OverlayHost([new FuelOverlay(), new RelativeOverlay()]);
        host.Attach(race);
        host.Apply(new AppSettings());
        host.Step(0.5);
        Assert.Empty(host.Shown());

        var simulator = new RaceSimulator(DemoScript.Busy with { Sim = Sim.LeMansUltimate });
        var frame = new Frame();
        simulator.RunUntil(300, 0.5, frame, now => race.Update(now, simulator.Info));
        Assert.True(frame.Player.Driving && frame.Player.Speed > 1);
        for (var clock = 1.0; clock < 2; clock += 0.05) host.Step(clock);
        var texts = host.Shown().Select(shown => shown.Text).ToArray();
        // Both lines of Fuel are there, and the column that only iRacing has is not.
        Assert.Superset(new HashSet<string> { "FUEL", "NRG" }, texts.ToHashSet());
        Assert.DoesNotContain("iR", texts);
    }
}
