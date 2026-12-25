using System.Diagnostics;
using Wsr.App.Host;
using Wsr.Core.Demo;
using Wsr.Core.Games.IRacing;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Setup;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>Old telemetry is read on real Windows: beside games, and not out of a cloud.</summary>
[Collection(WholeRaces.Name)]
public sealed class DayOneLearningTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wsr-learning").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static AppSettings Settings(bool? reads) => new() { Recording = { OldTelemetry = reads } };

    private LearningService Service(SlowWorker worker, IReadOnlyList<string> games, out KnowledgeStore knowledge)
    {
        knowledge = new KnowledgeStore(Path.Combine(_folder, "knowledge"), RunAtOnce.Instance);
        var files = new IbtFiles(_folder, NoCars.Instance, worker);
        return new LearningService(new Learning(_folder, knowledge, files, NoCars.Instance, worker), worker, games, () => [("iRacing", _folder, "*.ibt"), ("Le Mans Ultimate", Path.Combine(_folder, "none"), "*.duckdb")]);
    }

    /// <summary>What the window thread does once a second, a little faster.</summary>
    private static void Wait(LearningService service, Func<bool> done, string what)
    {
        var started = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(started.Elapsed.TotalSeconds < 30, $"Waited in vain until {what}. It says: {service.State.Text}");
            service.Check();
            Thread.Sleep(50);
        }
    }

    [Fact]
    public void Only_when_the_driver_has_said_yes_his_old_files_are_read_and_the_first_race_has_a_number()
    {
        for (var i = 0; i < 2; i++) OldDrive.Write(Path.Combine(_folder, $"{i}.ibt"), laps: 4, DateTimeOffset.Now.AddDays(-2 - i), seed: i);
        using var worker = new SlowWorker();
        using var service = Service(worker, ["no-such-game"], out var knowledge);
        Assert.Equal((2, "iRacing"), service.Found);
        foreach (var no in (bool?[])[null, false])
        {
            service.Apply(Settings(no));
            for (var i = 0; i < 5; i++) service.Check();
            Assert.Equal((ServiceHealth.Off, ""), (service.State.Health, service.State.Text));
        }
        service.Apply(Settings(true));
        Wait(service, () => service.State.Text == "2 sessions, 1 car, 1 track. All of it is read.", "all is read");
        var (race, frame, simulator) = (new RaceState(knowledge), new Frame(), new RaceSimulator(OldDrive.Script(3)));
        simulator.RunUntil(20, 0.1, frame, _ => race.Update(frame, OldDrive.Facts(simulator)));
        Assert.True(race.Fuel is { LapsKnown: 0, PerLap: > 1 } && race.Track.Ready);

        // Off and on again: once more, for a driver who has erased what was learned.
        knowledge.Erase();
        service.Apply(Settings(false));
        service.Apply(Settings(true));
        Assert.Empty(knowledge.Places);
        Wait(service, () => knowledge.Places.Count > 0, "it is read once more");
        Wait(service, () => service.State.Text.EndsWith("All of it is read.", StringComparison.Ordinal), "it is done");
    }

    [Fact]
    public void Beside_a_game_nothing_is_read()
    {
        OldDrive.Write(Path.Combine(_folder, "old.ibt"), laps: 3, DateTimeOffset.Now.AddDays(-2));
        using var worker = new SlowWorker();
        using var service = Service(worker, ["PING"], out _);
        using var game = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            service.Apply(Settings(true));
            for (var i = 0; i < 20; i++)
            {
                service.Check();
                Thread.Sleep(50);
            }
            Assert.Equal((ServiceHealth.Waiting, "It is read while no game runs."), (service.State.Health, service.State.Text));
        }
        finally
        {
            game.Kill();
        }
    }

    [Fact]
    public async Task What_lies_only_in_the_cloud_is_not_fetched()
    {
        var (here, there) = (Path.Combine(_folder, "here.ibt"), Path.Combine(_folder, "there.ibt"));
        OldDrive.Write(here, laps: 1, DateTimeOffset.Now.AddDays(-2));
        OldDrive.Write(there, laps: 1, DateTimeOffset.Now.AddDays(-3));
        File.SetAttributes(there, File.GetAttributes(there) | FileAttributes.Offline);
        var head = Assert.Single(await new IbtFiles(_folder, NoCars.Instance, RunAtOnce.Instance).HeadsAsync(default));
        Assert.Equal((here, true), (head.File, head.KnowsCar));
        File.SetAttributes(there, FileAttributes.Normal);
    }

    /// <summary>The thread exists only while there is work, and somebody who gives it more at the last moment is not forgotten.</summary>
    [Fact]
    public void The_slow_worker_does_everything_and_goes_away()
    {
        using var worker = new SlowWorker();
        var (done, names) = (0, new HashSet<string?>());
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 1000; i++)
                worker.Run(() =>
                {
                    done++;
                    names.Add(Thread.CurrentThread.Name);
                });
            var expected = (round + 1) * 1000;
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref done) == expected, 10_000));
            Thread.Sleep(round == 1 ? 2300 : 10);
        }
        Assert.Equal(["old telemetry"], names);
    }
}
