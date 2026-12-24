using Wsr.Core.Demo;
using Wsr.Core.Model;

namespace Wsr.Core.Tests;

public sealed class DemoTests
{
    [Fact]
    public void Lap_times_look_like_the_real_classes()
    {
        var track = DemoTrack.Default;
        Assert.InRange(track.LapTimeOf(DemoScript.Gtp), 88, 112);
        Assert.InRange(track.LapTimeOf(DemoScript.Lmp2), track.LapTimeOf(DemoScript.Gtp) + 1, track.LapTimeOf(DemoScript.Gtp) + 9);
        Assert.InRange(track.LapTimeOf(DemoScript.Gt3), track.LapTimeOf(DemoScript.Lmp2) + 5, track.LapTimeOf(DemoScript.Lmp2) + 22);
    }

    [Fact]
    public void A_race_runs_from_formation_to_flag_with_stops()
    {
        var race = new RaceSimulator(DemoScript.Dry);
        var frame = new Frame();
        race.RunUntil(3900, 0.25, frame, _ => { });
        Assert.Equal(SessionPhase.Checkered, race.Phase);
        for (var car = 0; car < race.CarCount; car++)
        {
            Assert.True(race.Finished(car), $"car {car} did not finish");
            Assert.True(race.LapsCompleted(car) > 25);
        }
        Assert.Contains(Enumerable.Range(0, race.CarCount), car => race.Stops(car) > 0);
        // Lapped cars come home before others that are ahead of them.
        var laps = Enumerable.Range(0, race.CarCount).OrderBy(car => frame.Cars[car].Position).Select(car => (int)race.Distance(car)).ToList();
        Assert.Equal(laps.OrderDescending(), laps);
        Assert.True(laps[0] > laps[^1]);
    }

    [Fact]
    public void In_a_drying_race_everybody_ends_on_dry_tyres()
    {
        var race = new RaceSimulator(DemoScript.Drying);
        var frame = new Frame();
        race.Step(1, frame);
        Assert.All(Enumerable.Range(0, race.CarCount), car => Assert.Equal(TyreKind.Wet, race.Tyre(car)));
        race.RunUntil(3500, 0.25, frame, _ => { });
        Assert.All(Enumerable.Range(0, race.CarCount), car => Assert.Equal(TyreKind.Dry, race.Tyre(car)));
    }

    [Fact]
    public void The_same_script_gives_the_same_race()
    {
        var (one, two) = (new RaceSimulator(DemoScript.Busy), new RaceSimulator(DemoScript.Busy));
        var frame = new Frame();
        one.RunUntil(700, 0.1, frame, _ => { });
        two.RunUntil(700, 0.1, frame, _ => { });
        Assert.All(Enumerable.Range(0, one.CarCount), car => Assert.Equal(one.Distance(car), two.Distance(car)));
    }
}
