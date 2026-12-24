using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Tests;

/// <summary>The app is restarted in front of the memory of the games, with the real readers.</summary>
public sealed class DayOneReaderTests : IDisposable
{
    private static readonly DemoScript Small = new() { Field = [(DemoScript.Gtp, 3), (DemoScript.Lmp2, 2), (DemoScript.Gt3, 4)], Player = 1, FuelAtStart = 0.15f, RaceSeconds = 3600 };
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>
    /// These games only have a list of cars, in any order. While the app was away two drivers have left, the list has turned
    /// round, somebody new has come, and in one car a team mate has taken over.
    /// </summary>
    [Theory]
    [InlineData(Sim.LeMansUltimate)]
    [InlineData(Sim.RFactor2)]
    public void Everybody_keeps_his_laps_when_the_list_of_cars_has_another_order_after_the_restart(Sim sim)
    {
        var (game, truth, frame) = (new FakeGame(sim), new RaceSimulator(Small with { Sim = sim }), new Frame());
        var wall = new WallClock(() => game.Now);
        var app = new AppRun(_folder, game.Reader, () => game.Now, time: wall);
        Play(420, app);
        var (then, session) = (app.Race.Info, app.Race.Info.Session(0)!);
        app.Crash();
        Play(425, null);
        var gone = game.Cars.Where(car => car.Slot is 92 or 96).ToList();
        game.Cars.RemoveAll(gone.Contains);
        game.Cars.Reverse();
        game.Cars.Find(car => car.Slot == 95)!.Driver = "Second driver";
        game.Cars.Insert(0, new FakeCar { Slot = 70, Driver = "Late guest", Vehicle = "Guests 2026 #99:LM", Class = "GT3", Control = 2, Laps = 1, Distance = 900, Place = 10 });
        Play(440, null);
        using var second = new AppRun(_folder, game.NewReader(), () => game.Now, time: wall);
        Play(600, second);
        game.Cars.Add(gone[0]);
        Play(700, second);

        var race = second.Race;
        Assert.StartsWith("Back after a restart", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.Equal((session.TimeLimit, 60, true), (race.Info.Session(0)!.TimeLimit, Math.Round(race.Session.GreenAt), race.Session.SawStart));
        for (var i = 0; i < truth.CarCount; i++)
        {
            Assert.Equal((then.Driver(i)!.EntryId, then.Driver(i)!.ClassId, then.Driver(i)!.ClassName), (race.Info.Driver(i)!.EntryId, race.Info.Driver(i)!.ClassId, race.Info.Driver(i)!.ClassName));
            if (i == 6) continue;       // has left for good
            var real = int.Parse(then.Driver(i)!.CarNumber);
            var (lines, laps) = (truth.LineCrossings(real), race.Laps[i].All.ToArray());
            Assert.Equal(truth.LapsCompleted(real), laps[^1].Number, 1.0);
            Assert.Equal(1, laps[0].Number);
            foreach (var lap in laps)
                if ((lap.Marks & LapMarks.Incomplete) == 0) Assert.Equal(lines[lap.Number] - lines[lap.Number - 1], lap.Time, 0.25);
            Assert.Equal(truth.Stops(real), race.Pits[i].Count);
        }
        Assert.Equal("Second driver", race.Info.Driver(5)!.Name);
        Assert.Equal(9, Array.FindIndex([.. race.Info.Drivers], driver => driver?.Name == "Late guest"));

        void Play(double until, AppRun? app)
        {
            for (var step = 0; truth.Time < until; step++)
            {
                truth.Step(0.1, frame);
                game.Show(truth, frame);
                game.Now += 0.1;
                if (step % 2 == 0) game.WriteTiming();
                game.WriteInstruments();
                app?.Step();
            }
        }
    }

    [Fact]
    public void In_iracing_the_name_of_the_event_brings_the_race_back()
    {
        var evening = new IRacingEvening(Small);
        evening.Info = evening.Info with { Sessions = [new(0, SessionKind.Practice, "PRACTICE", 7200, -1), new(1, SessionKind.Race, "RACE", 3600, -1)] };
        var clock = 100.0;
        var wall = new WallClock(() => clock);
        var app = new AppRun(_folder, evening.Reader, () => clock, time: wall);
        Play(200, 0, app);
        evening.Game.WriteText(evening.Text(session: 1));
        Play(500, 1, app);
        app.Crash();
        Play(560, 1, null);
        using var second = new AppRun(_folder, new IRacingReader(evening.Game, NoCars.Instance, RunAtOnce.Instance), () => clock, time: wall);
        Play(800, 1, second);
        Assert.StartsWith("Back after a restart", second.Comeback!.Note, StringComparison.Ordinal);
        Assert.Equal((SessionKind.Race, 2), (second.Race.Session.Kind, RecordingFolder.All(second.Memory.Recordings).Count()));
        for (var car = 0; car < evening.Simulator.CarCount; car++)
        {
            var (lines, laps) = (evening.Simulator.LineCrossings(car), second.Race.Laps[car].All.ToArray());
            Assert.True(laps.Length > 3);
            foreach (var lap in laps)
                if ((lap.Marks & LapMarks.Incomplete) == 0) Assert.Equal(lines[lap.Number] - lines[lap.Number - 1], lap.Time, 0.02);
        }

        void Play(double until, int session, AppRun? app)
        {
            for (; evening.Simulator.Time < until; clock += 0.1)
            {
                evening.Simulator.Step(0.1, evening.Truth);
                evening.Truth.SessionIndex = session;
                evening.Game.Take(evening.Truth, null);
                if (evening.Game.TextNumber == 0) evening.Game.WriteText(evening.Text());
                evening.Game.Publish();
                app?.Step();
            }
        }
    }
}
