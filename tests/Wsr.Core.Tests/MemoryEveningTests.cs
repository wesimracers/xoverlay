using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.History;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Settings;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>From the memory of the game to the list of races, with the real reader.</summary>
public sealed class MemoryEveningTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Practice_and_race_in_iracing_leave_an_entry_each_and_recordings_that_give_the_same_results()
    {
        using var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.Apply(new AppSettings());
        _ = memory.History.All;
        var race = new RaceState(memory.Recorder.Listen(memory.Knowledge));
        var seen = new Dictionary<long, string>();
        var evening = new IRacingEvening(new DemoScript { Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 2)], Player = 0, Formation = 3 });
        evening.Info = evening.Info with { Sessions = [new(0, SessionKind.Practice, "PRACTICE", 7200, -1), new(1, SessionKind.Race, "RACE", 3600, -1)] };
        var (frame, clock) = (new Frame(), 100.0);
        Play(120, session: 0);
        evening.Game.WriteText(evening.Text(session: 1));
        Thread.Sleep(1001 - DateTime.Now.Millisecond);      // a session is named after the second in which it began
        Play(100, session: 1);
        race.End();

        Assert.Equal([SessionKind.Practice, SessionKind.Race], memory.History.All.Select(entry => entry.Kind).Order());
        foreach (var entry in memory.History.All)
        {
            using var replay = new ReplayReader(Path.Combine(memory.Recordings, Assert.Single(entry.Recordings)));
            replay.Feed(new RaceState(replay.Knowledge), frame, each: again => Assert.Equal(seen[again.Frame.Tick], Results(again)));
            Assert.Equal((entry.EventKey, 0), (replay.Info.EventKey, replay.Damaged));
        }

        void Play(double seconds, int session)
        {
            for (var until = evening.Simulator.Time + seconds; evening.Simulator.Time < until; clock += 0.2)
            {
                evening.Simulator.Step(0.2, evening.Truth);
                evening.Truth.SessionIndex = session;
                evening.Game.Take(evening.Truth, null);
                if (evening.Game.TextNumber == 0) evening.Game.WriteText(evening.Text());
                evening.Game.Publish();
                if (evening.Reader.Read(frame) != ReadResult.Fresh) continue;
                frame.Clock = clock;
                memory.Before(race, frame, evening.Reader.Info);
                race.Update(frame, evening.Reader.Info);
                memory.After(race);
                seen[frame.Tick] = Results(race);
            }
        }

    }

    /// <summary>The timing table comes five times per second, the instruments of the own car more often. Every car is measured as often as there are tables, not more.</summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void A_race_in_lmu_and_rfactor_2_gives_the_same_results_again(Sim sim)
    {
        using var memory = new RaceMemory(_folder, RunAtOnce.Instance);
        memory.Apply(new AppSettings());
        _ = memory.History.All;
        var race = new RaceState(memory.Recorder.Listen(memory.Knowledge));
        var (game, simulator, truth) = (new FakeGame(sim), new RaceSimulator(new DemoScript { Sim = sim, Field = [(DemoScript.Gtp, 2), (DemoScript.Gt3, 2)], Player = 0 }), new Frame());
        var (seen, tables, measured, rival) = (new Dictionary<long, string>(), 0, new HashSet<double>(), -1);
        for (var step = 0; simulator.Time < 200; step++)
        {
            simulator.Step(1 / 15.0, truth);
            game.Show(simulator, truth);
            game.Now += 1 / 15.0;
            if (step % 3 == 0) game.WriteTiming();
            game.WriteInstruments();
            if (game.Reader.Read(game.Frame) != ReadResult.Fresh) continue;
            game.Frame.Clock = game.Now;
            memory.Before(race, game.Frame, game.Reader.Info);
            race.Update(game.Frame, game.Reader.Info);
            memory.After(race);
            seen[game.Frame.Tick] = Results(race);
            if (rival < 0) rival = game.IndexOf(game.Cars[1].Driver);
            if (step % 3 == 0) tables++;
            measured.Add(game.Frame.Cars[rival].SeenAt);
        }
        race.End();
        Assert.InRange(measured.Count, tables - 2, tables);
        var entry = Assert.Single(memory.History.All);
        using var replay = new ReplayReader(Path.Combine(memory.Recordings, Assert.Single(entry.Recordings)));
        replay.Feed(new RaceState(replay.Knowledge), truth, each: again => Assert.Equal(seen[again.Frame.Tick], Results(again)));
        Assert.Equal(0, replay.Damaged);
    }

    private static string Results(RaceState race) => $"{race.Now:R} {race.Frame.SessionTime:R} {race.Info.Version} " + string.Join(' ', Enumerable.Range(0, race.Frame.CarCount).Select(car => $"{race.Laps[car].All.Length} {race.Laps[car].Last:R} {race.Status[car]} {race.Frame.Cars[car].RaceDistance:R}"));
}
