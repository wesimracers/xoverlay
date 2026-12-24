using System.Diagnostics;
using Wsr.Core.Demo;
using Wsr.Core.Games;
using Wsr.Core.Knowledge;
using Wsr.Core.Model;
using Wsr.Core.Race;
using Wsr.Core.Recording;
using Wsr.Core.Util;

namespace Wsr.Lab;

/// <summary>
/// Plays a recording into a race state and prints what came out, and whether it is what the live race state had noticed.
/// Without a recording it makes one of an invented race with 64 cars at 60 frames per second and measures what that costs.
/// </summary>
internal static class ReplayReport
{
    public static int Run(string path, string namelessCopy)
    {
        if (namelessCopy.Length > 0) Nameless.Copy(path, namelessCopy);
        using var replay = new ReplayReader(path);
        var race = new RaceState(replay.Knowledge);
        var (frame, frames, cars, seen) = (new Frame(), 0, 0, 0L);
        var noticed = new Dictionary<RaceEventKind, int>();
        var clock = Stopwatch.StartNew();
        replay.Feed(race, frame, each: state =>
        {
            frames++;
            cars = Math.Max(cars, state.Frame.CarCount);
            while (state.Events.TryNext(ref seen, out var happened)) noticed[happened.Kind] = noticed.GetValueOrDefault(happened.Kind) + 1;
        });
        clock.Stop();
        var (size, seconds, info) = (new FileInfo(path).Length, replay.EndClock - replay.About.Clock, race.Info);
        Console.WriteLine($"{info.Track.Name} {info.Track.Layout}, {info.PlayerCar.Name}, {race.Session.Name}, {info.Sim} {info.GameBuild}");
        Console.WriteLine($"recorded {replay.About.At:yyyy-MM-dd HH:mm} by version {replay.About.App}: {TimeSpan.FromSeconds(seconds):h\\:mm\\:ss}, {frames} frames, up to {cars} cars, {size / 1e6:F1} MB = {size * 3600 / seconds / 1e6:F1} MB per hour, {replay.Damaged} damaged pieces");
        Console.WriteLine($"played in {clock.Elapsed.TotalSeconds:F1} s, {seconds / clock.Elapsed.TotalSeconds:F0} times as fast as the race");
        if (race.Me >= 0) Console.WriteLine($"my car: place {frame.PlayerCar.Position} ({frame.PlayerCar.ClassPosition} in class), {frame.PlayerCar.LapsCompleted} laps, best {frame.PlayerCar.BestLap:F3}, {race.Laps[race.Me].All.Length} laps and {race.Pits[race.Me].Stops.Length} stops in the books, {frame.Player.Incidents} points");
        var live = replay.Events.GroupBy(happened => happened.Kind).ToDictionary(kind => kind.Key, kind => kind.Count());
        foreach (var kind in live.Keys.Union(noticed.Keys).Order())
            Console.WriteLine($"  {kind,-18} live {live.GetValueOrDefault(kind),6}   replay {noticed.GetValueOrDefault(kind),6}{(live.GetValueOrDefault(kind) == noticed.GetValueOrDefault(kind) ? "" : "   DIFFERENT")}");
        return 0;
    }

    public static int Demo(string scene, double seconds)
    {
        var folder = Directory.CreateTempSubdirectory("wsr-replay").FullName;
        var script = DemoScript.Busy with { Sim = scene == "lmu" ? Sim.LeMansUltimate : Sim.IRacing };
        var (simulator, frame, worker) = (new RaceSimulator(script), new Frame(), new Timed());
        var race = new RaceState(NoKnowledge.Instance);
        using var recorder = new Recorder(folder, worker);
        recorder.Set(on: true, mostBytes: long.MaxValue);
        race.Ending += _ => recorder.End();
        var costs = new List<double>((int)(seconds * 60) + 1);
        simulator.RunUntil(seconds, 1 / 60.0, frame, _ =>
        {
            var started = Stopwatch.GetTimestamp();
            recorder.Before(race, frame, simulator.Info);
            var cost = Stopwatch.GetElapsedTime(started);
            race.Update(frame, simulator.Info);
            started = Stopwatch.GetTimestamp();
            recorder.After(race);
            costs.Add((cost + Stopwatch.GetElapsedTime(started) - worker.TakeTime()).TotalMicroseconds);
        });
        race.End();
        costs.Sort();
        Console.WriteLine($"race thread: {costs[costs.Count / 2]:F1} us per frame, 99 of 100 below {costs[costs.Count * 99 / 100]:F1} us; worker {worker.Total.TotalMilliseconds / seconds:F2} ms per second");
        var file = RecordingFolder.All(folder).Single().FullName;
        Run(file, "");
        foreach (var step in new[] { 0, 0.05, 0.1, 0.2, 10, 0, 0.05, 0.1, 0.2, 10 })
        {
            var clock = Stopwatch.StartNew();
            using var replay = new ReplayReader(file) { Step = step };
            var opened = clock.Elapsed.TotalMilliseconds;
            var again = new RaceState(replay.Knowledge);
            var frames = 0;
            replay.Feed(again, new Frame(), each: _ => frames++);
            Console.WriteLine($"step {step}: {frames} frames in {clock.Elapsed.TotalMilliseconds:F0} ms, opened in {opened:F1} ms, my laps {string.Join(' ', again.Laps[again.Me].All.ToArray().Select(lap => lap.Time.ToString("F3")))} fuel {again.Fuel.PerLap:F4}");
        }
        Directory.Delete(folder, recursive: true);
        return 0;
    }

    /// <summary>Does the jobs at once and tells how long they took.</summary>
    private sealed class Timed : IWorker
    {
        private TimeSpan _last;
        public TimeSpan Total { get; private set; }

        public void Run(Action job)
        {
            var started = Stopwatch.GetTimestamp();
            job();
            _last += Stopwatch.GetElapsedTime(started);
        }

        public TimeSpan TakeTime()
        {
            var last = _last;
            Total += last;
            _last = default;
            return last;
        }
    }
}
