using Wsr.Core.Games;
using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Knowledge;

/// <summary>How far the old telemetry is read.</summary>
/// <param name="Read">Cars on tracks that are done, of <paramref name="Pairs"/>.</param>
/// <param name="EnoughForToday">The share of this evening is used up.</param>
public sealed record LearningState(int Sessions, int Cars, int Tracks, int Pairs, int Read, bool EnoughForToday)
{
    public bool IsDone => Read == Pairs;

    /// <summary>"214 sessions, 9 cars, 31 tracks."</summary>
    public string Found => Sessions == 0 ? "There is no old telemetry on this PC." : $"{Many(Sessions, "session")}, {Many(Cars, "car")}, {Many(Tracks, "track")}.";

    /// <summary>For the driver.</summary>
    public string Text => Sessions == 0 ? Found : IsDone ? $"{Found} All of it is read."
        : EnoughForToday ? $"{Found} {100 * Read / Pairs} % is read, that is enough for today." : $"{Found} {100 * Read / Pairs} % is read, the rest follows while no game runs.";

    private static string Many(int count, string what) => $"{count} {what}{(count == 1 ? "" : "s")}";
}

/// <summary>
/// So that the app knows the driver on day one: reads the telemetry files that the games have written before it came. Of
/// every car on every track the newest three drives, those first that he drove last. It is work for the background: it can
/// be stopped at any moment and goes on where it was, and reads only a certain amount on one evening. Nothing leaves the PC.
/// </summary>
/// <param name="folder">The data folder of the app.</param>
/// <param name="files">With a worker that may be slow.</param>
/// <param name="worker">The same one.</param>
public sealed class Learning(string folder, IKnowledge knowledge, ITelemetryFiles files, ICarLibrary cars, IWorker worker, TimeProvider? time = null)
{
    /// <summary>Drives that count for one car on one track, and files that are opened to find them: some are only a lap to the pits and back.</summary>
    private const int Drives = 3, MostFiles = 8;
    private const long PerEvening = 2L << 30;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly LearningLog _log = new(Path.Combine(folder, "old-telemetry.txt"), (time ?? TimeProvider.System).GetLocalNow());
    private IReadOnlyList<Pair>? _pairs;
    private volatile LearningState? _state;

    /// <summary>One car on one track.</summary>
    /// <param name="Files">The newest first.</param>
    private sealed record Pair(string Name, Sim Sim, IReadOnlyList<TelemetryHead> Files);

    /// <summary>Null until the files were counted. Any thread.</summary>
    public LearningState? State => _state;

    /// <summary>Gets every drive that was read and still counts for the car, except races: for the comparison of setups. On the worker.</summary>
    public Action<Sim, RecordedRun>? Driven { get; set; }

    /// <summary>The driver wants all of it to be read again.</summary>
    public void Forget() => _log.Forget();

    /// <summary>Reads until everything is done, the share of this evening is used up, or somebody stops it.</summary>
    /// <param name="mostFuel">See <see cref="Settings.RaceSettings.MostFuelPerLap"/>.</param>
    /// <exception cref="OperationCanceledException">It was stopped. The pair it was reading begins again next time.</exception>
    public async Task GoOnAsync(float mostFuel, CancellationToken stop)
    {
        // Once in a run of the app: what the games write meanwhile is not old.
        if (_pairs is null)
        {
            var heads = (await files.HeadsAsync(stop).ConfigureAwait(false)).Where(head => head.At < _log.Since).ToList();
            _pairs = [.. heads.GroupBy(head => (head.Sim, head.Track, head.Car)).Select(pair => new Pair($"{pair.Key.Sim} {pair.Key.Track} {pair.Key.Car}", pair.Key.Sim, [.. pair.OrderByDescending(head => head.At)])).OrderByDescending(pair => pair.Files[0].At)];
            _state = new LearningState(SessionsIn(heads), heads.Select(head => (head.Sim, head.Car)).Distinct().Count(), heads.Select(head => (head.Sim, head.Track)).Distinct().Count(), _pairs.Count, 0, false);
        }
        foreach (var pair in _pairs)
        {
            _state = _state! with { Read = _pairs.Count(known => _log.IsDone(known.Name)), EnoughForToday = false };
            if (_log.IsDone(pair.Name)) continue;
            var runs = new List<RecordedRun>();
            foreach (var head in pair.Files.Take(MostFiles))
            {
                if (runs.Count == Drives) break;
                if (head.Bytes > PerEvening) continue;
                if (_log.ReadOn(_time.GetLocalNow()) + head.Bytes > PerEvening)
                {
                    if (runs.Count > 0) break;
                    _state = _state with { EnoughForToday = true };
                    return;
                }
                _log.Note(_time.GetLocalNow(), head.Bytes);
                runs.AddRange(await RunsOf(head, stop).ConfigureAwait(false));
            }
            runs.Reverse();
            await worker.RunAsync(() => Teach(pair.Sim, runs, mostFuel, stop), stop).ConfigureAwait(false);
            _log.Finish(pair.Name);
        }
        _state = _state! with { Read = _pairs.Count, EnoughForToday = false };
    }

    /// <summary>A file that nobody understands must not keep the others from being read.</summary>
    private async Task<IEnumerable<RecordedRun>> RunsOf(TelemetryHead head, CancellationToken stop)
    {
        try
        {
            var runs = await files.RunsAsync(new RecordedSession(head.At, head.Track, head.Car, "", [head.File]), stop).ConfigureAwait(false);
            return runs.Where(LearningDrive.IsWorthIt);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Error("reading old telemetry", error);
            return [];
        }
    }

    private static int SessionsIn(List<TelemetryHead> heads)
    {
        var sessions = 0;
        foreach (var pair in heads.GroupBy(head => (head.Sim, head.Track, head.Car)))
        {
            var last = DateTimeOffset.MinValue;
            foreach (var head in pair.OrderBy(head => head.Began))
            {
                if (head.Began - last > TimeSpan.FromMinutes(2)) sessions++;
                last = head.Began;
            }
        }
        return sessions;
    }

    private bool Teach(Sim sim, List<RecordedRun> runs, float mostFuel, CancellationToken stop)
    {
        try
        {
            var today = _time.GetLocalNow();
            // iRacing's versions are dates.
            var drive = new LearningDrive(knowledge, cars, sim, mostFuel, sim == Sim.IRacing ? $"{today:yyyy.MM.dd}" : "");
            if (runs.Count > 0) drive.Teach(runs, stop);
            foreach (var run in runs)
                if (run is { Kind: not SessionKind.Race, Car.Path.Length: > 0 } && !drive.IsOutdated(run)) Driven?.Invoke(sim, run);
            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.Error("learning from old telemetry", error);
            return false;
        }
    }
}
