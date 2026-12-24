using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class ViewsProbeTests
{
    [Fact]
    public void Probe()
    {
        var evening = new IRacingEvening(DemoScript.Busy);
        var direct = new RaceState(NoKnowledge.Instance);
        var lines = new List<string>();
        var next = 0.0;
        evening.Until(330, 0.25, () =>
        {
            evening.Truth.Clock = evening.Truth.SessionTime;
            direct.Update(evening.Truth, evening.Info);
            if (evening.Truth.SessionTime < next) return;
            next = evening.Truth.SessionTime + 20;
            foreach (var race in new[] { direct, evening.Race })
                lines.Add($"{evening.Truth.SessionTime:F0} {(race == direct ? "direct" : "reader")} outline {race.Track.Outline.Count} corners {race.Track.Corners.Count} here {race.Track.Here:F4} length {race.Track.Length} lap {race.Frame.PlayerCar.Lap} speed {race.Frame.Player.Speed:F2} fwd {race.Frame.Player.ForwardSpeed:F2} side {race.Frame.Player.SideSpeed:F2} head {race.Frame.Player.Heading:F3} pitch {race.Frame.Player.Pitch:F3} phase {race.Session.Phase} trace {race.Track.Trace.Count} spot {race.Frame.PlayerCar.Spot} pit {race.Frame.PlayerCar.OnPitRoad}");
        });
        Assert.Fail(string.Join("\n", lines));
    }
}
