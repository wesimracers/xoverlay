using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Tests;

namespace Wsr.Core.Tests;

public sealed class TimingDeltaTests
{
    /// <summary>A stage with the driver's car named, so that things can be kept for it.</summary>
    private static LapsStage Named(IKnowledge kept, char tyre = 'D', int minutes = 60)
    {
        var stage = new LapsStage(2, at: -0.3, limit: minutes * 60, knowledge: kept) { Step = 1 };
        stage.Info = stage.Info with { PlayerCar = new PlayerCarInfo { Path = "car" } };
        stage.Cars[0].Tyre = tyre;
        stage.Cockpit = player => player.FuelLitres = 50;
        stage.Run(12);
        stage.Phase = SessionPhase.Racing;
        return stage;
    }

    /// <summary>LMU measures the car five times per second, iRacing in every frame.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void At_the_line_the_delta_is_the_difference_of_the_lap_times(Sim sim)
    {
        var race = new RaceState(NoKnowledge.Instance);
        var simulator = new RaceSimulator(new DemoScript { Track = SmallTracks.SmallPark(2600), Field = [(DemoScript.Gtp, 2)], Player = 0, Sim = sim, Noise = 0.01f, Formation = 10 });
        var (seen, last, best, predicted, checkedLaps, largest) = (0L, float.NaN, float.NaN, float.NaN, 0, 0f);
        simulator.RunUntil(280, 0.1, new Frame(), frame =>
        {
            race.Update(frame, simulator.Info);
            while (race.Events.TryNext(ref seen, out var happened))
            {
                if (happened.Kind != RaceEventKind.LapCompleted || happened.Car != 0) continue;
                if (happened.Lap > 2 && !float.IsNaN(best))
                {
                    Assert.Equal(happened.Value - best, last, 0.05);
                    Assert.Equal(happened.Value, predicted, 0.05);
                    checkedLaps++;
                }
                if (happened.Lap > 1) best = float.MinNumber(best, happened.Value);
            }
            var delta = race.Delta.Against(DeltaAgainst.SessionBest);
            var place = frame.Cars[0].LapFraction;
            if (place is > 0.06f and < 0.9f && !float.IsNaN(delta) && !float.IsNaN(last)) largest = Math.Max(largest, MathF.Abs(delta - last));
            // The lap time comes 1.6 seconds after the line.
            if (place > 0.05f) (last, predicted) = (delta, race.Delta.Predicted(DeltaAgainst.SessionBest));
        });
        Assert.True(checkedLaps >= 3);
        Assert.True(largest < 0.03, $"it never jumps while driving: {largest:F3} s");
    }

    [Fact]
    public void What_is_lost_shows_against_every_lap_he_is_compared_with()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(3.2);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.LastLap), 0.02);
        // Ten percent slower: a tenth is lost in every second of the reference.
        stage.Cars[0].Slower = 1.1;
        stage.RunTo(3.5);
        Assert.Equal(1.8, stage.Race.Delta.Against(DeltaAgainst.SessionBest), 0.05);
        Assert.Equal(61.8, stage.Race.Delta.Predicted(DeltaAgainst.SessionBest), 0.05);
        Assert.Equal(1.8, stage.Race.Delta.Against(DeltaAgainst.ClassBest), 0.1);
        Assert.Equal(1.8, stage.Race.Delta.Against(DeltaAgainst.AllTimeBest), 0.05);
    }

    [Fact]
    public void After_a_tow_and_on_a_lap_out_of_the_pits_there_is_no_delta()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(3.4);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.SessionBest), 0.02);
        // Towed to the box just behind the line.
        (stage.Cars[0].Distance, stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Stands) = (4.02, TrackSpot.PitStall, true, true);
        stage.Run(0.1);
        stage.Run(30, Nothing);
        (stage.Cars[0].Spot, stage.Cars[0].OnPitRoad, stage.Cars[0].Stands) = (TrackSpot.OnTrack, false, false);
        stage.Run(30, Nothing);
        stage.RunTo(5.3);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.SessionBest), 0.02);
        stage.Stop(0, 20, Nothing);
        stage.Run(30, Nothing);
        stage.RunTo(7.3);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.LastLap), 0.02);

        void Nothing() => Assert.True(float.IsNaN(stage.Race.Delta.Against(DeltaAgainst.SessionBest)) && float.IsNaN(stage.Race.Delta.Predicted(DeltaAgainst.SessionBest)));
    }

    /// <summary>In one recorded race every lap had a point, and the bar stayed empty for 45 minutes.</summary>
    [Fact]
    public void Until_a_lap_counts_the_fastest_one_that_does_not_helps_out_and_is_never_kept()
    {
        var kept = new KeptKnowledge();
        var stage = Named(kept);
        (stage.Cars[0].LapTime, stage.Cars[0].Flags) = (58, CarFlags.LapInvalid);
        stage.RunTo(3.02);
        var delta = stage.Race.Delta;
        Assert.True(delta.IsStandIn(DeltaAgainst.SessionBest) && delta.IsStandIn(DeltaAgainst.LastLap));
        Assert.Equal(0, delta.Against(DeltaAgainst.SessionBest), 0.05);
        Assert.True(float.IsNaN(delta.Against(DeltaAgainst.AllTimeBest)), "it is no best lap of all times");
        // The first lap that counts takes its place, also when it is slower.
        (stage.Cars[0].LapTime, stage.Cars[0].Flags) = (60, CarFlags.None);
        stage.RunTo(5.5);
        Assert.False(delta.IsStandIn(DeltaAgainst.SessionBest) || delta.IsStandIn(DeltaAgainst.LastLap));
        Assert.Equal(0, delta.Against(DeltaAgainst.SessionBest), 0.05);
        Assert.Equal(0, delta.Against(DeltaAgainst.AllTimeBest), 0.05);
    }

    /// <summary>He has started the app late, or it was away for his best lap: he is two seconds slower than that, and the bar was green without a word.</summary>
    [Fact]
    public void A_best_lap_that_nobody_saw_is_not_replaced_in_silence()
    {
        var stage = LapsStage.Started(2);
        stage.Cars[0].Twist = seen => seen with { BestLap = float.MinNumber(seen.LastLap, 58) };
        stage.RunTo(3.5);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.SessionBest), 0.05);
        Assert.True(stage.Race.Delta.IsStandIn(DeltaAgainst.SessionBest));
        Assert.False(stage.Race.Delta.IsStandIn(DeltaAgainst.LastLap));
        stage.Cars[0].LapTime = 57;
        stage.RunTo(5.5);
        Assert.False(stage.Race.Delta.IsStandIn(DeltaAgainst.SessionBest));
    }

    [Fact]
    public void Laps_that_do_not_count_or_that_somebody_else_drove_are_no_reference()
    {
        var stage = LapsStage.Started(2);
        stage.RunTo(2.1);
        (stage.Cars[0].LapTime, stage.Cars[0].Flags) = (55, CarFlags.LapInvalid);
        stage.RunTo(3);
        (stage.Cars[0].LapTime, stage.Cars[0].Flags) = (60, CarFlags.None);
        stage.RunTo(3.5);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.SessionBest), 0.05);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.LastLap), 0.05);
        // A team mate takes over.
        stage.Cockpit = player => player.Driving = false;
        stage.Cars[0].LapTime = 50;
        stage.RunTo(5.1);
        stage.Cockpit = null;
        stage.Cars[0].LapTime = 60;
        stage.RunTo(6.5);
        Assert.Equal(0, stage.Race.Delta.Against(DeltaAgainst.SessionBest), 0.05);
    }

    [Fact]
    public void The_best_lap_of_all_times_is_there_on_the_first_lap_and_is_only_replaced_by_a_better_one()
    {
        var kept = new KeptKnowledge();
        foreach (var lapTime in new[] { 59.0, 61.0 })
        {
            var stage = Named(kept);
            stage.RunTo(0);
            stage.Cars[0].LapTime = lapTime;
            if (lapTime > 60)
            {
                stage.RunTo(0.5);
                Assert.Equal(1, stage.Race.Delta.Against(DeltaAgainst.AllTimeBest), 0.05);
                Assert.True(float.IsNaN(stage.Race.Delta.Against(DeltaAgainst.SessionBest)));
            }
            stage.RunTo(4.2);
            stage.Race.End();
        }
        var third = Named(kept);
        third.RunTo(0.5);
        Assert.Equal(0.5, third.Race.Delta.Against(DeltaAgainst.AllTimeBest), 0.05);
    }

    /// <summary>LMU names the car when the driver sits in it, and may forget it when he gets out. A slower evening must not replace what is kept.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_car_that_is_known_late_loses_nothing(bool forgotten)
    {
        var kept = new KeptKnowledge();
        Race(kept, 26, 'D', 11);
        var late = new LapsStage(2, at: -0.3, limit: 300, knowledge: kept) { Step = 1 };
        late.Run(12);
        late.Phase = SessionPhase.Racing;
        late.RunTo(0);
        late.Cars[0].LapTime = 27;
        late.RunTo(3.5);
        Assert.False(late.Race.Delta.AgainstLastRace.IsKnown);
        late.Info = late.Info with { Version = 2, PlayerCar = new PlayerCarInfo { Path = "car" } };
        late.RunTo(10.5);
        Assert.Equal(0.5, late.Race.Delta.Against(DeltaAgainst.AllTimeBest), 0.05);
        Assert.Equal(-10, late.Race.Delta.AgainstLastRace.Value, 0.1);
        if (forgotten) late.Info = late.Info with { Version = 3, PlayerCar = PlayerCarInfo.Unknown };
        late.Run(5);
        late.Race.End();
        Assert.Equal(26, Kept("best-lap", DeltaJson.Default.BestLapDocument).Seconds[^1], 0.01);
        Assert.Equal([11, 10], Kept("race-line", DeltaJson.Default.RaceLineDocument).Races.Select(race => race.Seconds.Length));

        T Kept<T>(string topic, JsonTypeInfo<T> type) where T : KnowledgeDocument => kept.Load(Assert.Single(kept.Texts.Keys, key => key.Topic == topic), type)!;
    }

    [Fact]
    public void Against_the_last_race_the_known_difference_shows_on_every_lap()
    {
        var kept = new KeptKnowledge();
        Race(kept, 26, 'D', 11);
        Race(kept, 25, 'D', 11, (race, lap) =>
        {
            Assert.Equal(lap, race.Delta.AgainstLastRace.Value, 0.1);
            Assert.Equal(Trust.Measured, race.Delta.AgainstLastRace.Trust);
            Assert.NotNull(race.Delta.LastRaceAt);
        });
        // The newest race of the same length counts.
        Race(kept, 27, 'D', 5, (race, lap) => Assert.Equal(-2 * lap, race.Delta.AgainstLastRace.Value, 0.1));
    }

    [Fact]
    public void Rain_another_length_and_a_race_that_ended_early_are_never_compared()
    {
        var kept = new KeptKnowledge();
        Race(kept, 26, 'D', 7);
        Race(kept, 30, 'W', 6, (race, _) => Assert.False(race.Delta.AgainstLastRace.IsKnown));
        // The dry one is older but fits, and a race of three laps out of twelve is not kept.
        Race(kept, 25, 'D', 3, (race, lap) => Assert.Equal(lap, race.Delta.AgainstLastRace.Value, 0.1));
        Race(kept, 25, 'D', 3, (race, lap) => Assert.Equal(lap, race.Delta.AgainstLastRace.Value, 0.1));
        Race(kept, 25, 'D', 3, (race, _) => Assert.False(race.Delta.AgainstLastRace.IsKnown), minutes: 7);
        // Races of another length take no place away, but of each length only the last five stay.
        for (var i = 0; i < 5; i++) Race(kept, 30, 'W', 6, minutes: 4);
        Race(kept, 25, 'D', 3, (race, lap) => Assert.Equal(lap, race.Delta.AgainstLastRace.Value, 0.1));
        for (var i = 0; i < 4; i++) Race(kept, 30, 'W', 6);
        Race(kept, 25, 'D', 3, (race, _) => Assert.False(race.Delta.AgainstLastRace.IsKnown));
    }

    /// <summary>A race of five minutes, driven for some laps.</summary>
    private static void Race(KeptKnowledge kept, double lapTime, char tyre, int laps, Action<RaceState, int>? eachLap = null, int minutes = 5)
    {
        var stage = Named(kept, tyre, minutes);
        stage.RunTo(0);
        stage.Cars[0].LapTime = lapTime;
        for (var lap = 1; lap <= laps; lap++)
        {
            stage.RunTo(lap);
            stage.Run(5);
            eachLap?.Invoke(stage.Race, lap);
        }
        stage.Race.End();
    }
}
