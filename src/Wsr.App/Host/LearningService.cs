using Wsr.App.Native;
using Wsr.Core.Knowledge;
using Wsr.Core.Settings;
using Wsr.Core.Ui;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;

namespace Wsr.App.Host;

/// <param name="IsOpen">It has not been done yet.</param>
internal sealed record OtherReading(Func<bool> IsOpen, Func<CancellationToken, Task> ReadAsync);

/// <summary>
/// Reads the old telemetry files of the driver when he has said yes: only while no game runs and nothing fills the screen. As
/// soon as that changes it stops, and goes on when he is done.
/// </summary>
/// <param name="worker">The one that the readers of <paramref name="learning"/> use.</param>
/// <param name="games">Their programs.</param>
/// <param name="places">Game, folder and ending of the files.</param>
/// <param name="also">Something else that wants to look through them once, when all the learning is done.</param>
// internal sealed class LearningService(Learning learning, SlowWorker worker, IReadOnlyList<string> games, Func<IReadOnlyList<(string Game, string Folder, string Files)>> places) : IAppService, IOldTelemetry  // 261226-201731 CLA
internal sealed class LearningService(Learning learning, SlowWorker worker, IReadOnlyList<string> games, Func<IReadOnlyList<(string Game, string Folder, string Files)>> places, OtherReading? also = null) : IAppService, IOldTelemetry  // 261226-201731 CLA
{
    /// <summary>Milliseconds: without a game before it begins again, after Windows has started, and between two looks for a game while it reads.</summary>
    private const long Calm = 20_000, WindowsStarts = 180_000;
    private const int LookEvery = 250;
    private readonly Lazy<(int, string)> _found = new(() => Count(places()));
    private Task? _work;
    private CancellationTokenSource? _over;
    private long _busyAt = -Calm;
    private float _mostFuel;
    private bool _known, _on, _again, _hasWorked, _failed;

    public string Name => "Old telemetry";
    public string Page => "General";

    /// <summary>When all was read long ago it is not worth a place on Home.</summary>
    public ServiceState State => !_on || !(_hasWorked || learning.HasWork) ? ServiceState.Off with { Text = "" }
        : _failed ? new ServiceState(Health.Waiting, "It could not be read. The log says why.")
        : new ServiceState(_work is null && learning.State?.IsDone != true ? Health.Waiting : Health.Good, learning.State?.Text ?? "It is read while no game runs.");

    public (int Files, string Games) Found => _found.Value;

    string IOldTelemetry.State => learning.State?.Text ?? "";

    private static (int, string) Count(IReadOnlyList<(string Game, string Folder, string Files)> places)
    {
        var (count, games) = (0, new List<string>());
        foreach (var (game, folder, files) in places)
        {
            try
            {
                if (folder.Length == 0 || !Directory.Exists(folder) || new DirectoryInfo(folder).EnumerateFiles(files).Count(CloudFile.IsHere) is not (> 0 and var here)) continue;
                count += here;
                games.Add(game);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Log.Error("looking for old telemetry", error);
            }
        }
        return (count, Format.List(games));
    }

    public void Apply(AppSettings settings)
    {
        var on = settings.Recording is { On: true, OldTelemetry: true };
        // Off and on again means: once more.
        _again |= _known && on && !_on && learning.State is { IsDone: true };
        (_known, _on, _mostFuel) = (true, on, settings.Race.MostFuelPerLap);
        if (!on) _over?.Cancel();
    }

    public void Check()
    {
        if (_work is { IsCompleted: true } done)
        {
            _failed = done.IsFaulted;
            if (done.Exception is { } error) Log.Error("old telemetry", error.GetBaseException());
            (_work, _over) = (null, null);
        }
        if (_work is not null || !_on || _failed) return;
        if (_again) learning.Forget();
        _again = false;
        // if (!learning.HasWork) return;  // 261226-201731 CLA
        if (!learning.HasWork && also?.IsOpen() != true) return;  // 261226-201731 CLA
        if (IsBusy()) _busyAt = Environment.TickCount64;
        if (Environment.TickCount64 - _busyAt < Calm) return;
        (_over, _hasWorked) = (new CancellationTokenSource(), true);
        _work = WorkAsync(_over);
    }

    private async Task WorkAsync(CancellationTokenSource over)
    {
        // var work = learning.GoOnAsync(_mostFuel, over.Token);  // 261226-201731 CLA
        var work = learning.HasWork ? learning.GoOnAsync(_mostFuel, over.Token) : also!.ReadAsync(over.Token);  // 261226-201731 CLA
        while (!work.IsCompleted)
        {
            // Nobody would hear of it in time from somebody who looks once a second.
            if (IsBusy()) over.Cancel();
            await Task.WhenAny(work, Task.Delay(LookEvery)).ConfigureAwait(false);
        }
        await work.ConfigureAwait(false);
    }

    private bool IsBusy() => Environment.TickCount64 < WindowsStarts || Programs.Runs(games) || (Shell32.SHQueryUserNotificationState(out var state) == 0 && state is >= 2 and <= 4);

    public bool Handle(AppCommand command) => false;

    public void Dispose()
    {
        _over?.Cancel();
        worker.Dispose();
    }
}
