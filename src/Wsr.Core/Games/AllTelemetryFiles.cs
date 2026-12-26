namespace Wsr.Core.Games;

/// <summary>The telemetry files of all games as one list, newest first. The ending of the file says whose it is.</summary>
public sealed class AllTelemetryFiles(params IReadOnlyList<(string Ending, ITelemetryFiles Files)> games) : ITelemetryFiles
{
    public async Task<IReadOnlyList<RecordedSession>> NewestAsync(int files, CancellationToken stop)
    {
        var found = new List<RecordedSession>();
        foreach (var (_, game) in games) found.AddRange(await game.NewestAsync(files, stop).ConfigureAwait(false));
        return [.. found.OrderByDescending(session => session.At).Take(files)];
    }

    public async Task<IReadOnlyList<TelemetryHead>> HeadsAsync(CancellationToken stop)
    {
        var found = new List<TelemetryHead>();
        foreach (var (_, game) in games) found.AddRange(await game.HeadsAsync(stop).ConfigureAwait(false));
        return [.. found.OrderByDescending(head => head.At)];
    }

    public Task<IReadOnlyList<RecordedLap>> LapsAsync(RecordedSession session, CancellationToken stop) => Of(session).LapsAsync(session, stop);

    public Task<IReadOnlyList<RecordedRun>> RunsAsync(RecordedSession session, CancellationToken stop) => Of(session).RunsAsync(session, stop);

    private ITelemetryFiles Of(RecordedSession session) => games.First(game => session.Files[0].EndsWith(game.Ending, StringComparison.OrdinalIgnoreCase)).Files;
}
