using Wsr.Core.Model;
using Wsr.Core.Setup;
using Wsr.Core.Util;

namespace Wsr.Core.Games.IRacing;

/// <summary>The folder where iRacing keeps its telemetry files. Everything runs on the worker, one file after another, so that other work gets in between.</summary>
public sealed class IbtFiles(string folder, ICarLibrary cars, IWorker worker) : ITelemetryFiles
{
    public static string UsualPlace => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "iRacing", "telemetry");

    /// <summary>The newest files, put together by session: iRacing begins a new one every time the driver gets into the car. One it still writes is left out.</summary>
    public async Task<IReadOnlyList<RecordedSession>> NewestAsync(int files, CancellationToken stop)
    {
        var sessions = new List<List<Head>>();
        foreach (var path in await worker.RunAsync(() => Newest(files), stop).ConfigureAwait(false))
        {
            if (await worker.RunAsync(() => HeadOf(path), stop).ConfigureAwait(false) is not { } head) continue;
            if (sessions.Find(session => session[0].IsSameSession(head)) is { } known) known.Insert(0, head);
            else sessions.Add([head]);
        }
        return [.. sessions.Select(SessionOf)];
    }

    public async Task<IReadOnlyList<TelemetryHead>> HeadsAsync(CancellationToken stop)
    {
        var heads = new List<TelemetryHead>();
        foreach (var path in await worker.RunAsync(() => Newest(int.MaxValue), stop).ConfigureAwait(false))
            if (await worker.RunAsync(() => ShortHeadOf(path), stop).ConfigureAwait(false) is { } head) heads.Add(head);
        return heads;
    }

    private TelemetryHead? ShortHeadOf(string path) => HeadOf(path) is not { } head ? null
        : new TelemetryHead(Sim.IRacing, head.StartedAt, DateTimeOffset.UnixEpoch.AddSeconds(head.ClockStart), NameOf(head.Info.Track), head.Info.PlayerCar.Path, KnowsCar: true, path, new FileInfo(path).Length);

    private string[] Newest(int files)
    {
        try
        {
            if (!Directory.Exists(folder)) return [];
            return [.. new DirectoryInfo(folder).EnumerateFiles("*.ibt").Where(CloudFile.IsHere).OrderByDescending(file => file.LastWriteTimeUtc).Take(files).Select(file => file.FullName)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Error("telemetry folder", error);
            return [];
        }
    }

    /// <summary>All laps, also those that were not driven to the end. A stop begins a new stint, and so does every file.</summary>
    public async Task<IReadOnlyList<RecordedLap>> LapsAsync(RecordedSession session, CancellationToken stop)
    {
        var laps = new List<RecordedLap>();
        foreach (var path in session.Files)
            if (await worker.RunAsync(() => Cut(path, laps.Count == 0 ? 1 : laps[^1].Stint + 1, stop), stop).ConfigureAwait(false) is var (_, more)) laps.AddRange(more);
        return laps;
    }

    public async Task<IReadOnlyList<RecordedRun>> RunsAsync(RecordedSession session, CancellationToken stop)
    {
        var runs = new List<RecordedRun>();
        foreach (var path in session.Files)
            if (await worker.RunAsync(() => Cut(path, 1, stop), stop).ConfigureAwait(false) is var (run, _) && run.Laps.Count > 0) runs.Add(run);
        return runs;
    }

    private (RecordedRun Run, IReadOnlyList<RecordedLap> Laps)? Cut(string path, int stint, CancellationToken stop)
    {
        using var file = IbtFile.Open(path, cars);
        if (file is null) return null;
        try
        {
            var cutter = new LapCutter(file, stint);
            file.Read(LapCutter.Channels, cutter.Take, stop);
            cutter.Finish();
            var info = file.Info;
            return (new RecordedRun(file.StartedAt, KindOf(info, file.Session), info.GameBuild, info.Track, info.PlayerCar, PrintOf(info.Setup), cutter.RunLaps) { Class = info.Driver(file.Player)?.ClassName ?? "", Setup = info.Setup }, cutter.Laps);
        }
        catch (IOException error)
        {
            Log.Error("telemetry file", error);
            return null;
        }
    }

    /// <summary>Driving alone changes the last temperatures, pressures and the tread. All the rest stays as long as nobody touches the setup.</summary>
    private static long PrintOf(SetupSheet? setup) => setup is null ? 0 : StableHash.Of(0, string.Join('\n', setup.Values
        .Where(item => !item.Key.Contains("/Last", StringComparison.Ordinal) && !item.Key.EndsWith("/TreadRemaining", StringComparison.Ordinal))
        .OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => $"{item.Key}={item.Value}")));

    private static SessionKind KindOf(RaceInfo info, int session) => info.Session(session)?.Kind ?? SessionKind.Unknown;

    private Head? HeadOf(string path)
    {
        using var file = IbtFile.Open(path, cars);
        return file is null ? null : new Head(path, file.StartedAt, file.StartedAt.ToUnixTimeSeconds() - file.ClockAtStart, file.Info, file.Session);
    }

    private static RecordedSession SessionOf(List<Head> files)
    {
        var (first, last) = (files[0], files[^1]);
        var kind = KindOf(first.Info, first.Session) switch
        {
            SessionKind.Testing => "Testing", SessionKind.Practice => "Practice", SessionKind.Qualifying => "Qualifying", SessionKind.WarmUp => "Warm-up", SessionKind.Race => "Race", _ => "",
        };
        return new RecordedSession(first.StartedAt, NameOf(first.Info.Track), first.Info.PlayerCar.Path, kind, [.. files.Select(file => file.Path)]) { Setup = last.Info.Setup };
    }

    private static string NameOf(TrackInfo track) => track.Layout.Length > 0 ? $"{track.Name}, {track.Layout}" : track.Name;

    /// <summary>What a file tells before its rows begin.</summary>
    /// <param name="ClockStart">When the clock of the session stood at zero. Files of one session agree about it to a second.</param>
    private sealed record Head(string Path, DateTimeOffset StartedAt, double ClockStart, RaceInfo Info, int Session)
    {
        public bool IsSameSession(Head other) => Session == other.Session && Info.Track.Key == other.Info.Track.Key && Info.PlayerCar.Path == other.Info.PlayerCar.Path && Math.Abs(ClockStart - other.ClockStart) < 120;
    }
}
