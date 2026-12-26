using Wsr.Core.Demo;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

public sealed class TimingSectorTests
{
    private static LapsStage With(params float[] starts)
    {
        var stage = LapsStage.Started(2);
        stage.Info = stage.Info with { Version = 2, Track = stage.Info.Track with { SectorStarts = starts } };
        return stage;
    }

    private static float[] Lap(Func<int, int, float> board, int car, int count = 3) => [.. Enumerable.Range(0, count).Select(sector => board(car, sector))];

    /// <summary>iRacing gives us places, LMU its own times: every lap of the same race has to have the same sectors.</summary>
    [Fact]
    public void The_same_race_has_the_same_sectors_in_every_game()
    {
        var (measured, ours) = Play(Sim.IRacing);
        var (told, theirs) = Play(Sim.LeMansUltimate);
        Assert.True(ours.Count >= 6 * 4);
        foreach (var (lap, sectors) in ours)
        {
            // The race state wakes up after six seconds: it has not seen the start of the first lap.
            if (lap.Number == 1) continue;
            Assert.Equal(theirs[lap], sectors, new Near(0.02));
            Assert.Equal(measured.Laps[lap.Car].All[lap.Number - 1].Time, sectors.Sum(), 0.02);
        }
        for (var car = 0; car < 6; car++)
        {
            for (var sector = 0; sector < 3; sector++) Assert.Equal(ours.Where(lap => lap.Key.Car == car && lap.Key.Number > 1).Min(lap => lap.Value[sector]), measured.Sectors.Best(car, sector), 0.0001);
            Assert.Equal(Lap(told.Sectors.OnBestLap, car), Lap(measured.Sectors.OnBestLap, car), new Near(0.02));
            Assert.Equal(measured.Laps[car].Best, Lap(measured.Sectors.OnBestLap, car).Sum(), 0.02);
            Assert.InRange(measured.Sectors.Ideal(car), 20, measured.Laps[car].Best + 0.02);
            for (var sector = 0; sector < 3; sector++) Assert.True(measured.Sectors.ClassBest(-1, sector) <= measured.Sectors.Best(car, sector));
        }
        Assert.Equal((3, 3), (measured.Sectors.Count, told.Sectors.Count));

        static (RaceState Race, Dictionary<(int Car, int Number), float[]> Laps) Play(Sim sim)
        {
            var race = new RaceState(NoKnowledge.Instance);
            var simulator = new RaceSimulator(new DemoScript { Track = SmallTracks.SmallPark(2600), Field = [(DemoScript.Gtp, 3), (DemoScript.Gt3, 3)], Player = 1, Sim = sim, Seed = 5, Formation = 10 });
            var (laps, seen) = (new Dictionary<(int, int), float[]>(), 0L);
            simulator.RunUntil(300, 0.1, new Frame(), frame =>
            {
                race.Update(frame, simulator.Info);
                while (race.Events.TryNext(ref seen, out var happened))
                    if (happened.Kind == RaceEventKind.LapCompleted) laps[(happened.Car, happened.Lap)] = Lap(race.Sectors.Last, happened.Car);
            });
            return (race, laps);
        }
    }

    /// <summary>"Where did I lose it against the lap before?" needs two laps side by side, each by its own number.</summary>
    [Fact]
    public void The_sectors_of_his_newest_laps_stay_known_by_the_number_of_the_lap()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(13.1);
        stage.Cars[0].LapTime = 80;
        stage.RunTo(14.1);
        stage.Cars[0].LapTime = 60;
        var board = stage.Race.Sectors;
        Assert.Equal([15, 21, 24], Lap((car, sector) => board.OfLap(car, 13, sector), 0), new Near(0.1));
        Assert.Equal([20, 28, 32], Lap((car, sector) => board.OfLap(car, 14, sector), 0), new Near(2.2));
        Assert.Equal(stage.Laps(0).All[13].Time, Lap((car, sector) => board.OfLap(car, 14, sector), 0).Sum(), 0.06);
        // The oldest ones make room, and what is not driven yet has no time.
        foreach (var lap in new[] { 2, 15, 26, 0, -1 }) Assert.All(Lap((car, sector) => board.OfLap(car, lap, sector), 0), time => Assert.True(float.IsNaN(time)));
        Assert.True(float.IsNaN(board.OfLap(0, 13, 3)));
    }

    [Fact]
    public void A_lap_with_a_missed_border_has_no_sectors_and_no_older_lap_takes_its_place()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(1.1);
        Assert.Equal([15, 21, 24], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
        // iRacing counts the first lap of a race from the green flag, wherever that falls: it is nobody's best one.
        Assert.All(Lap(stage.Race.Sectors.OnBestLap, 0), time => Assert.True(float.IsNaN(time)));
        stage.RunTo(2.2);
        stage.Cars[0].Away = true;
        stage.Run(4);
        // The car goes on behind the border while nobody sees it.
        (stage.Cars[0].Away, stage.Cars[0].Distance) = (false, 2.27);
        stage.RunTo(3.15);
        Assert.All(Lap(stage.Race.Sectors.Last, 0), time => Assert.True(float.IsNaN(time)));
        Assert.Equal([15, 21, 24], Lap(stage.Race.Sectors.OnBestLap, 0), new Near(0.05));
        stage.RunTo(3.7);
        Assert.Equal([15, 21], Lap(stage.Race.Sectors.Running, 0, 2), new Near(0.05));
        Assert.True(float.IsNaN(stage.Race.Sectors.Running(0, 2)));
    }

    /// <summary>The car blinks at the line: the game counts the lap, but nobody has seen where the last sector ended.</summary>
    [Fact]
    public void A_lap_whose_end_nobody_saw_has_no_sectors_either()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(1.97);
        Assert.Equal([15, 21, 24], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
        stage.Cars[0].Away = true;
        stage.Run(4);
        (stage.Cars[0].Away, stage.Cars[0].Distance) = (false, 2.04);
        stage.RunTo(2.2);
        Assert.Equal(2, stage.Laps(0).All[^1].Number);
        Assert.All(Lap(stage.Race.Sectors.Last, 0), time => Assert.True(float.IsNaN(time)));
        stage.RunTo(4.1);
        Assert.Equal([15, 21, 24], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
    }

    /// <summary>iRacing: he presses Esc, looks at his setup and drives out again. Or the PC has slept for some laps. Then he read "S1 3:35.059" in his row.</summary>
    [Fact]
    public void Minutes_out_of_the_car_are_no_part_of_a_sector()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(2.1);
        stage.Cars[0].Away = true;
        stage.Run(200);
        (stage.Cars[0].Away, stage.Cars[0].Distance) = (false, 2.15);
        stage.RunTo(2.3);
        Assert.True(float.IsNaN(stage.Race.Sectors.Running(0, 0)));
        stage.RunTo(2.65);
        Assert.Equal(21, stage.Race.Sectors.Running(0, 1), 0.05);
    }

    /// <summary>iRacing needs 1.6 seconds and more for the time of a lap. The driver looks at his sectors right after the line.</summary>
    [Fact]
    public void The_lap_that_has_just_ended_stands_there_until_its_time_is_known()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(1.98);
        stage.Cars[0].LapTime = 66;
        stage.RunTo(2.01);
        Assert.True(stage.Race.Sectors.Waits(0));
        Assert.Equal([15, 21, 24.1f], Lap(stage.Race.Sectors.Running, 0), new Near(0.05));
        Assert.Equal(1, stage.Laps(0).All[^1].Number);
        stage.Run(2);
        Assert.False(stage.Race.Sectors.Waits(0));
        Assert.Equal([15, 21, 24.1f], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
        Assert.All(Lap(stage.Race.Sectors.Running, 0), time => Assert.True(float.IsNaN(time)));
    }

    /// <summary>The game stands still for almost two seconds while the car crosses a border and, right behind it, the line.</summary>
    [Fact]
    public void Two_borders_in_one_step_are_taken_in_driving_order()
    {
        var stage = With(0, 0.5f, 0.97f);
        stage.RunTo(1.969);
        stage.Step = 1.9;
        stage.Run(1.9);
        stage.Step = 0.1;
        stage.RunTo(2.1);
        Assert.Equal([30, 28.2f, 1.8f], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
        stage.RunTo(3.1);
        Assert.Equal([30, 28.2f, 1.8f], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
    }

    [Fact]
    public void Sectors_that_do_not_fit_the_lap_time_are_thrown_away()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(1.02);
        stage.Cars[0].LastLap = 55;
        stage.Run(0.1);
        stage.Cars[0].LastLap = 55;
        stage.Run(3);
        Assert.True(float.IsNaN(stage.Race.Sectors.Last(0, 0)));
        Assert.Equal(15, stage.Race.Sectors.Last(1, 0), 0.05);
    }

    /// <summary>LMU puts a car that goes to the garage behind the line. That ends no lap, so the last one stays on show.</summary>
    [Fact]
    public void Going_back_to_the_garage_ends_no_lap()
    {
        var stage = new LapsStage(1, SessionKind.Practice, Sim.LeMansUltimate, at: 0.01, phase: SessionPhase.Racing);
        stage.Cars[0].Twist = seen => seen with
        {
            Sector = (sbyte)(seen.LapFraction < 0.25f ? 0 : seen.LapFraction < 0.6f ? 1 : 2),
            RunningSectors = seen.LapFraction < 0.25f ? Splits.Unknown : seen.LapFraction < 0.6f ? new Splits(15, float.NaN) : new Splits(15, 21),
        };
        stage.RunTo(2.7);
        Assert.Equal([15, 21, 24], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
        stage.Cars[0].Away = true;
        stage.Run(30);
        (stage.Cars[0].Away, stage.Cars[0].Distance, stage.Cars[0].Laps) = (false, 3.02, 2);
        stage.Run(14);
        Assert.Equal([15, 21, 24], Lap(stage.Race.Sectors.Last, 0), new Near(0.05));
    }

    [Fact]
    public void An_invalid_lap_is_nobodys_best()
    {
        var stage = With(0, 0.25f, 0.6f);
        stage.RunTo(1.1);
        stage.Cars[0].LapTime = 57;
        stage.Cars[0].Flags = CarFlags.LapInvalid;
        stage.RunTo(2);
        stage.Cars[0].Flags = CarFlags.None;
        stage.RunTo(2.1);
        Assert.Equal((60 * 0.1) + (57 * 0.15), stage.Race.Sectors.Last(0, 0), 0.05);
        Assert.Equal(15, stage.Race.Sectors.Best(0, 0), 0.05);
        Assert.Equal(15, stage.Race.Sectors.ClassBest(1, 0), 0.05);
    }

    [Fact]
    public void Of_many_sectors_the_three_longest_are_shown_in_driving_order()
    {
        var stage = With(0, 0.1f, 0.35f, 0.45f, 0.75f, 0.8f);
        stage.Run(1);
        Assert.Equal([1, 3, 5], stage.Race.Sectors.Shown.ToArray());
        stage.RunTo(3.1);
        Assert.Equal([1, 3, 5], stage.Race.Sectors.Shown.ToArray());
        Assert.Equal(6, stage.Race.Sectors.Count);
    }

    /// <summary>Equal within some hundredths, so that lists can be compared.</summary>
    private sealed class Near(double tolerance) : IEqualityComparer<float>
    {
        public bool Equals(float a, float b) => Math.Abs(a - b) <= tolerance;

        public int GetHashCode(float value) => 0;
    }
}
