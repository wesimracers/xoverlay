using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.History;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Review;
using Wsr.Core.Settings;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Xunit.Abstractions;

namespace Wsr.Core.Tests;

public sealed class ReviewAttackTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"wsr-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private sealed class Later : IWorker
    {
        private readonly Queue<Action> _jobs = new();
        public void Run(Action job) => _jobs.Enqueue(job);
        public void Finish()
        {
            while (_jobs.TryDequeue(out var job)) job();
        }
    }

    [Fact]
    public void What_an_entry_costs_the_race_thread_after_a_day()
    {
        var worker = new Later();
        using var memory = new RaceMemory(_folder, worker);
        memory.Apply(new AppSettings { Recording = new RecordingSettings { On = true } });
        memory.Calls = () => [.. Enumerable.Range(1, 600).Select(i => new CallNote(i, "Hold. Thirty seconds each way.", "", null))];
        var (simulator, race, frame) = (new RaceSimulator(DemoScript.Busy with { Player = 40 }), new RaceState(NoKnowledge.Instance), new Frame());
        void Step(double ahead = 0)
        {
            simulator.Step(0.1, frame);
            frame.Clock += ahead;
            memory.Before(race, frame, simulator.Info);
            race.Update(frame, simulator.Info);
        }

        for (var i = 0; i < 9000; i++)
        {
            Step();
            memory.After(race);
        }
        worker.Finish();
        for (var car = 0; car < simulator.CarCount; car++)
        {
            var last = race.Laps[car].All[^1];
            for (var i = 1; i <= 840; i++) race.Laps[car].Add(last with { Number = last.Number + i, EndedAt = last.EndedAt + (i * last.Time) });
            for (var i = 1; i <= 30; i++) race.Pits[car].Add(new PitStop(i * 25, 1000 + (i * 2500), 60, 40, 'D', 'D', false, 60, float.NaN, true, 10, 1));
        }
        foreach (var round in (int[])[1, 2, 3])
        {
            Step(400 * round);
            var (watch, bytes) = (Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
            memory.After(race);
            output.WriteLine($"entry {round}: {watch.Elapsed.TotalMilliseconds:F2} ms, {(GC.GetAllocatedBytesForCurrentThread() - bytes) / 1024} KB on the race thread");
            watch.Restart();
            worker.Finish();
            output.WriteLine($"   the worker: {watch.Elapsed.TotalMilliseconds:F1} ms");
        }
        output.WriteLine(string.Join(", ", Directory.GetFiles(Path.Combine(_folder, "history")).Select(file => $"{new FileInfo(file).Length / 1024} KB")));
    }
}
