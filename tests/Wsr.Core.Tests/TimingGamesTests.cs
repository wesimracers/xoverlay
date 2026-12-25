using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;

namespace Wsr.Core.Tests;

/// <summary>A race goes through the memory of Le Mans Ultimate and rFactor 2 and through their readers: what then stands on the boards.</summary>
public sealed class TimingGamesTests
{
    /// <summary>A simulated race, seen the way the app sees the game.</summary>
    private sealed class Evening
    {
        private readonly FakeGame _game;
        private readonly Frame _truth = new();
        private long _seen;

        public Evening(Sim sim, int player)
        {
            _game = new FakeGame(sim);
            var track = new DemoTrack("Small Park", 2600, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45));
            Simulator = new RaceSimulator(new DemoScript { Track = track, Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 3)], Sim = sim, RaceSeconds = 200, Player = player });
        }

        public RaceSimulator Simulator { get; }
        public RaceState Race { get; } = new(NoKnowledge.Instance);
        public List<RaceEvent> Events { get; } = [];

        /// <summary>One frame. The instruments of the player's car are always new, the timing table with all cars only five times a second.</summary>
        public void Step(double seconds, bool timing = true)
        {
            Simulator.Step(seconds, _truth);
            _game.Show(Simulator, _truth);
            _game.Now += seconds;
            if (timing) _game.WriteTiming();
            _game.WriteInstruments();
            Assert.Equal(ReadResult.Fresh, _game.Reader.Read(_game.Frame));
            // The app's loop does it.
            _game.Frame.Clock = _game.Now;
            Race.Update(_game.Frame, _game.Reader.Info);
            while (Race.Events.TryNext(ref _seen, out var happened)) Events.Add(happened);
        }

        /// <summary>The number the simulator has for a car of the reader.</summary>
        public int Of(int car) => _game.Cars.FindIndex(fake => _game.IndexOf(fake.Driver) == car);

        /// <summary>Laps at the flag and the session time of it.</summary>
        public (int Laps, double At) FlagOf(int car) => (Simulator.LapsCompleted(Of(car)), Simulator.LineCrossings(Of(car))[Simulator.LapsCompleted(Of(car))]);
    }

    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void The_boards_are_right_from_the_second_lap_until_after_the_flag(Sim sim)
    {
        var evening = new Evening(sim, player: 3);
        var (race, simulator) = (evening.Race, evening.Simulator);
        var said = new List<(double At, int Total)>();
        while (simulator.Time < 340)
        {
            evening.Step(0.2);
            if (!race.Finish.Finished) said.Add((simulator.Time, race.Finish.LapsTotal));
        }
        // These games have no reference lap, and the first lap contains the start: until somebody has done a second one nobody knows.
        var truth = simulator.LapsCompleted(evening.Of(race.Me));
        Assert.Equal((truth, true), (race.Finish.LapsTotal, race.Finish.Finished));
        Assert.All(said, line => Assert.True(line.Total == truth || (line.Total == -1 && line.At < simulator.LineCrossings(evening.Of(race.Me))[2]), $"{line}, truth {truth}"));
        Assert.Single(evening.Events, happened => happened.Kind == RaceEventKind.PlayerFinished);

        // The cars have rolled out long ago, but the result stays.
        Assert.Equal([2, 3], race.Standings.Classes.ToArray().Select(table => table.Count));
        foreach (var table in race.Standings.Classes)
            for (var i = 0; i < table.Count; i++)
            {
                var row = table.Rows[i];
                var (leader, mine) = (evening.FlagOf(table.Rows[0].Car), evening.FlagOf(row.Car));
                Assert.Equal((i + 1, leader.Laps - mine.Laps), (row.ClassPosition, row.LapsDown));
                if (i > 0) Assert.Equal(mine.At - leader.At, row.GapToLeader, 0.01);
                var lap = mine.At - simulator.LineCrossings(evening.Of(row.Car))[mine.Laps - 1];
                Assert.Equal(lap, race.Laps[row.Car].Last, 0.001);
                Assert.Equal(lap, Enumerable.Range(0, race.Sectors.Count).Sum(sector => race.Sectors.Last(row.Car, sector)), 0.001);
            }
        Assert.True(float.IsNaN(race.Delta.Against(DeltaAgainst.SessionBest)));
    }

    /// <summary>Between two timing tables only the player's car moves on: his gaps would shake by a fifth of a second.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Gaps_do_not_shake_between_two_timing_tables(Sim sim)
    {
        var evening = new Evening(sim, player: 4);
        while (evening.Simulator.Time < 210) evening.Step(0.2);
        // Bumper to bumper nothing would be seen of it.
        Assert.True(evening.Race.Standings.TryRow(evening.Race.Me, out var mine) && mine.Interval > 0.5, $"the player is {mine.Interval:F2} s behind");
        var (steps, errors, before) = (new List<float>(), new List<float>(), new float[Frame.MaxCars]);
        for (var frame = 0; frame < 600; frame++)
        {
            evening.Step(1 / 60.0, timing: frame % 12 == 0);
            foreach (var table in evening.Race.Standings.Classes)
                for (var i = 1; i < table.Count; i++)
                {
                    var (row, ahead) = (table.Rows[i], table.Rows[i - 1].Car);
                    if (before[row.Car] > 0 && row.Interval != before[row.Car]) steps.Add(MathF.Abs(row.Interval - before[row.Car]));
                    before[row.Car] = row.Interval;
                    errors.Add(MathF.Abs(row.Interval - evening.Simulator.TrueGap(evening.Of(row.Car), evening.Of(ahead))));
                }
        }
        // Ten seconds, three gaps, five new values per second for each.
        Assert.InRange(steps.Count, 100, 220);
        Assert.True(steps.Max() < 0.05, $"largest step {steps.Max():F3} s");
        Assert.True(errors.Max() < 0.1, $"largest error {errors.Max():F3} s");
    }

    /// <summary>Not even when laps end and places change.</summary>
    [Theory]
    [InlineData(Sim.IRacing)]
    [InlineData(Sim.LeMansUltimate)]
    public void The_boards_leave_no_garbage_while_the_cars_go_round(Sim sim)
    {
        var track = new DemoTrack("Small Park", 2600, new Bend(0.2f, 60, 40), new Bend(0.45f, 90, -70), new Bend(0.75f, 60, 45));
        var simulator = new RaceSimulator(new DemoScript { Track = track, Field = [(DemoScript.Gtp, 5), (DemoScript.Gt3, 7)], Sim = sim, Player = 6, Formation = 10 });
        var (race, frame) = (new RaceState(NoKnowledge.Instance), new Frame());
        RaceModule[] boards = [new PaceBook(race), new RaceFinish(race), new StandingsBoard(race), new SectorBoard(race), new DeltaBoard(race)];
        Drive(150, 0.25);
        Garbage.AssertNone(() => Drive(3, 1 / 60.0));

        long Drive(double seconds, double step)
        {
            var bytes = 0L;
            simulator.RunUntil(simulator.Time + seconds, step, frame, now =>
            {
                race.Update(now, simulator.Info);
                if (!race.Session.Settling) bytes += Garbage.Of(() => Array.ForEach(boards, static board => board.Update()));
            });
            return bytes;
        }
    }
}
