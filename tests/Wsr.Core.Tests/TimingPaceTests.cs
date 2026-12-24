using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class TimingPaceTests
{
    /// <summary>Drives a car lap by lap with the given lap times.</summary>
    private static void Drive(LapsStage stage, params double[] times)
    {
        foreach (var time in times)
        {
            var lap = Math.Floor(stage.Cars[0].Distance);
            stage.Cars[0].LapTime = time;
            stage.RunTo(lap + 1);
        }
        stage.Run(6);
    }

    private static CarPace Pace(LapsStage stage, int car = 0) => stage.Race.Pace[car];

    private static LapsStage Alone()
    {
        var stage = LapsStage.Started(1);
        stage.Step = 0.5;
        stage.RunTo(0);
        return stage;
    }

    [Fact]
    public void Three_good_laps_after_the_start_are_needed()
    {
        var stage = Alone();
        Drive(stage, 70, 62, 60, 60);
        Assert.Equal(2, Pace(stage).CleanLaps);
        Assert.True(float.IsNaN(Pace(stage).Now) && float.IsNaN(Pace(stage).Noise) && float.IsNaN(stage.Race.Pace.ClassNow(1)));
        Drive(stage, 60);
        Assert.Equal(60, Pace(stage).Now, 0.01);
        Assert.Equal(60, stage.Race.Pace.ClassNow(1), 0.01);
        Assert.InRange(Pace(stage).Noise, 0.18, 0.36);
        Assert.True(float.IsNaN(Pace(stage).Slope));
    }

    [Fact]
    public void A_slow_lap_is_a_part_of_the_forecast_but_a_spin_does_not_ruin_it()
    {
        var stage = Alone();
        Drive(stage, 62, 61, 60, 60, 60, 60, 60, 60, 60, 63.5);
        // Counted as 61.2 with a weight of a fifth of all: a mean, not a median.
        Assert.InRange(Pace(stage).Now, 60.2f, 60.35f);
        Assert.InRange(Pace(stage).Forecast, 60.1f, 60.3f);
        Assert.Equal(60, Pace(stage).Typical, 0.01);
        Assert.Equal(60, Pace(stage).Potential, 0.01);
    }

    [Fact]
    public void Laps_on_wet_tyres_say_nothing_about_dry_ones()
    {
        var stage = Alone();
        stage.Cars[0].Tyre = 'W';
        Drive(stage, 70, 69, 67, 67, 67, 67);
        Assert.Equal(67, Pace(stage).Now, 0.01);
        stage.Stop(0, 20, () => stage.Cars[0].Tyre = 'D');
        stage.RunTo(Math.Ceiling(stage.Cars[0].Distance));
        Drive(stage, 60.5, 60, 60);
        Assert.True(float.IsNaN(Pace(stage).Now));      // the first of them warmed up the tyres
        Drive(stage, 60);
        Assert.Equal(60, Pace(stage).Now, 0.01);
        Assert.Equal(3, Pace(stage).CleanLaps);
    }

    /// <summary>The first laps on other tyres do not count: one comes out of the pits and one warms them up. Until then the old pace would be a tenth wrong.</summary>
    [Fact]
    public void Right_after_a_change_of_tyres_the_old_pace_is_gone_and_a_first_guess_is_there()
    {
        var stage = Alone();
        stage.Cars[0].Tyre = 'W';
        Drive(stage, 70, 69, 67, 67, 67, 67);
        stage.Stop(0, 20, () => stage.Cars[0].Tyre = 'D');
        stage.Cars[0].LapTime = 60;
        stage.RunTo(Math.Ceiling(stage.Cars[0].Distance));
        stage.Run(6);
        Assert.True(float.IsNaN(Pace(stage).Now) && float.IsNaN(Pace(stage).Forecast) && float.IsNaN(Pace(stage).Typical));
        Assert.Equal(60.3, Pace(stage).Early, 0.01);
        Assert.Equal(TyreKind.Dry, Pace(stage).Tyre);
    }

    [Fact]
    public void Another_driver_in_the_same_car_starts_from_nothing()
    {
        var stage = Alone();
        Drive(stage, 62, 61, 60, 60, 60, 60);
        stage.Info = stage.Info with { Version = 2, Drivers = [stage.Info.Drivers[0]! with { Name = "The other one", DriverId = 7 }] };
        Drive(stage, 65, 64);
        Assert.True(float.IsNaN(Pace(stage).Now));
        Drive(stage, 64, 64, 64);
        Assert.InRange(Pace(stage).Now, 63.9f, 64.3f);
    }

    [Fact]
    public void A_car_that_gets_slower_through_the_stint_shows_a_slope()
    {
        var (steady, fading) = (Alone(), Alone());
        Drive(steady, 60, 60, 60.1, 59.9, 60, 60.1, 60, 59.9, 60.1, 60, 60, 59.9, 60.1, 60);
        Drive(fading, [.. Enumerable.Range(0, 14).Select(lap => 60 + (lap * 0.05))]);
        Assert.Equal(0, Pace(steady).Slope, 0.01);
        Assert.InRange(Pace(fading).Slope, 0.025, 0.051);
    }

    [Fact]
    public void A_lasting_loss_of_pace_is_told_once_and_a_single_bad_lap_never()
    {
        var stage = Alone();
        Drive(stage, 62, 61, 60, 60.1, 59.9, 60, 60.1, 60, 61.5, 60, 59.9, 60.1);
        Assert.Equal((0, 0f), (stage.Count(RaceEventKind.PaceSlower), Pace(stage).Shift));
        Drive(stage, 61.2, 61.1, 61.3, 61.2, 61.2, 61.1, 61.2, 61.2);
        var told = Assert.Single(stage.Events, happened => happened.Kind == RaceEventKind.PaceSlower);
        Assert.InRange(told.Value, 1, 1.4);
        Assert.Equal(60, told.Before, 0.15);
        Assert.InRange(Pace(stage).Shift, 1, 1.4);
        // Repaired in the pits: a new beginning.
        stage.Stop(0, 20);
        stage.RunTo(Math.Ceiling(stage.Cars[0].Distance));
        Drive(stage, 60, 60, 60);
        Assert.Equal(0, Pace(stage).Shift);
        Assert.Equal(1, stage.Count(RaceEventKind.PaceSlower));
    }

    [Fact]
    public void When_the_whole_class_slows_down_nobody_has_changed()
    {
        var stage = LapsStage.Started(6);
        stage.Step = 0.5;
        stage.RunTo(10);
        foreach (var car in stage.Cars) car.LapTime = 61;
        stage.RunTo(20);
        Assert.Equal(0, stage.Count(RaceEventKind.PaceSlower));
        stage.Cars[3].LapTime = 62;
        stage.RunTo(30);
        Assert.Equal(1, stage.Count(RaceEventKind.PaceSlower));
        Assert.Equal(1, stage.Count(RaceEventKind.PaceSlower, 3));
    }

    [Fact]
    public void The_pace_of_a_class_is_kept_for_the_next_race_here_but_not_from_rain()
    {
        var kept = new KeptKnowledge();
        var wet = Named();
        wet.Weather.Wetness = 5;
        wet.RunTo(7);
        wet.Race.End();
        Assert.DoesNotContain(kept.Documents.Keys, key => key.Topic == "pace");
        // Qualifying helps out as long as nothing better is known: with an empty tank a lap is quicker than in any race.
        Qualify();
        Assert.Equal(55 * 1.025, Named().Race.Pace.Learned(1), 0.01);
        var dry = Named();
        dry.RunTo(7);
        dry.Race.End();
        dry.Race.End();
        Qualify();
        var next = Named();
        Assert.Equal(60, next.Race.Pace.Learned(1), 0.01);
        Assert.True(float.IsNaN(next.Race.Pace.Learned(2)) && float.IsNaN(next.Race.Pace.ClassNow(1)));

        void Qualify()
        {
            var qualifying = Named(SessionKind.Qualifying);
            qualifying.Cars[0].LapTime = 55;
            qualifying.RunTo(3);
            qualifying.Race.End();
        }

        LapsStage Named(SessionKind kind = SessionKind.Race)
        {
            var stage = new LapsStage(1, kind, at: -0.3, knowledge: kept) { Step = 0.5 };
            stage.Info = stage.Info with { Drivers = [stage.Info.Drivers[0]! with { ClassName = "GT3" }] };
            stage.Run(12);
            stage.Phase = SessionPhase.Racing;
            return stage;
        }
    }

    [Fact]
    public void The_pace_of_a_simulated_field_is_right()
    {
        var race = new RaceState(NoKnowledge.Instance);
        var track = new DemoTrack("Small Park", 2600, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45));
        var simulator = new RaceSimulator(new DemoScript { Track = track, Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Noise = 0.003f, Formation = 10 });
        simulator.RunUntil(560, 0.5, new Frame(), frame => race.Update(frame, simulator.Info));
        for (var car = 0; car < simulator.CarCount; car++)
        {
            var lines = simulator.LineCrossings(car);
            var mean = (lines[^1] - lines[^6]) / 5;
            Assert.InRange(race.Pace[car].Now / mean, 0.992, 1.008);
            Assert.InRange(race.Pace[car].Noise / mean, 0.002, 0.007);
        }
    }
}
