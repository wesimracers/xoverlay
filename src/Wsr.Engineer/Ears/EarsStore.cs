using System.IO.Compression;
using Wsr.Core.Net;
using Wsr.Core.Ui.Pages;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Ears;

/// <summary>
/// The files of the free ears on this PC: fetched only when the driver has asked for them, never beside a game, and gone with one click.
/// Until a file has arrived as a whole and is proven it has another name, so nothing half finished can be used. What has arrived stays:
/// after a broken line, a race or the end of the app it goes on from there.
/// </summary>
/// <param name="folder">Theirs alone.</param>
/// <param name="freeSpace">Tests have a small drive.</param>
/// <param name="called">In the log: the workshop fetches its tools in the same way.</param>
public sealed class EarsStore(IWeb web, string folder, IReadOnlyList<EarsDownload> downloads, TimeProvider clock, Func<string, long>? freeSpace = null, string called = "free ears") : IDisposable
{
    private const string Arriving = ".part";
    /// <summary>Bytes that stay free on the drive.</summary>
    private const long Spare = 200 << 20;
    /// <summary>In seconds: how long the first wait is, and the longest one.</summary>
    private const double BusyPause = 20, LostPause = 5, LongestPause = 300;
    private readonly long _size = downloads.Sum(download => download.File.Size);
    private readonly Lock _gate = new();
    private volatile EarsState _state = new(EarsStep.Missing);
    private CancellationTokenSource _stop = new();
    /// <summary>The driver has asked for it and it is not all there yet. What an earlier evening has begun counts too.</summary>
    private volatile bool _isWanted = downloads.Any(download => File.Exists(Path.Combine(folder, download.File.Name + Arriving)));
    private volatile bool _isReady = downloads.All(download => IsHere(folder, download));

    public string Folder => folder;

    /// <summary>All files are there. Whether they are still what they were, <see cref="EarsParts.Hold"/> finds out before they are used.</summary>
    public bool IsReady => _isReady;

    public EarsState State => _isReady ? new(EarsStep.Ready) : _state;

    /// <summary>Bytes that have to be made free on the drive first, 0 = there is room.</summary>
    public long Lacks => Math.Max(0, _size - Here + downloads.Sum(download => download.Inside.Sum(file => file.Size)) + Spare - (freeSpace ?? SafeFile.FreeSpace)(folder));

    /// <summary>What is going on in the background.</summary>
    internal Task Work { get; private set; } = Task.CompletedTask;

    /// <summary>The driver wants them.</summary>
    public void Get()
    {
        if (_isReady || (_isWanted && !Work.IsCompleted)) return;
        _isWanted = true;
        Tell(EarsStep.Fetching, "");
        InTurn(FetchAsync);
    }

    /// <summary>He wants them no more, or not now: nothing of them stays.</summary>
    public void Remove()
    {
        (_isWanted, _isReady) = (false, false);
        Tell(EarsStep.Missing, "");
        InTurn(_ =>
        {
            if (Directory.Exists(folder)) SafeFile.Patiently(() => Directory.Delete(folder, recursive: true));
            // What was going on may have ended with the last file in its place, or has told how far it is when he had ended it already.
            _isReady = false;
            if (!_isWanted) Tell(EarsStep.Missing, "");
            return Task.CompletedTask;
        });
    }

    /// <summary>One of the files is gone or is not what it was. Only this one has to come again, when the driver wants it.</summary>
    public void Spoiled(string name)
    {
        Log.Warn($"{called}: {name} is damaged or gone");
        (_isWanted, _isReady) = (false, false);
        InTurn(_ =>
        {
            var place = Path.Combine(folder, name);
            if (File.Exists(place)) SafeFile.Patiently(() => File.Delete(place));
            return Task.CompletedTask;
        });
        Tell(EarsStep.Stopped, "One of his files is damaged or gone. A virus scanner may be the reason. Please get it again.");
    }

    /// <summary>Once per second: a game has the line, the drive and the processor for itself.</summary>
    /// <param name="gameRuns">Only asked while something is to be fetched.</param>
    public void Look(Func<bool> gameRuns)
    {
        if (!_isWanted || _isReady) return;
        if (!gameRuns())
        {
            if (Work.IsCompleted) InTurn(FetchAsync);
            return;
        }
        _stop.Cancel();
        Tell(EarsStep.Waiting, "A game is running. It goes on when you have finished.");
    }

    /// <summary>What has arrived stays for the next start.</summary>
    public void Dispose() => _stop.Cancel();

    /// <summary>One thing after the other: whatever is new ends what was going on. Any thread.</summary>
    private void InTurn(Func<CancellationToken, Task> job)
    {
        lock (_gate)
        {
            _stop.Cancel();
            _stop = new CancellationTokenSource();
            Work = RunAsync(Work, job, _stop.Token);
        }
    }

    private async Task RunAsync(Task before, Func<CancellationToken, Task> job, CancellationToken stop)
    {
        await before.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            await job(stop).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Whoever has ended it has said why.
        }
        catch (Exception error)
        {
            Log.Error(called, error);
            GiveUp(error is not (IOException or UnauthorizedAccessException) ? "That did not work. The log says why." : Lacks > 0 ? "The drive is full. Make some room and try again." : "Windows could not save the files. Please try again.");
        }
    }

    private async Task FetchAsync(CancellationToken stop)
    {
        for (var failures = 0; ; failures++)
        {
            var before = Here;
            var (pause, why) = (LostPause, "The line was interrupted.");
            try
            {
                foreach (var download in downloads)
                    if (!IsHere(folder, download) && await BringAsync(download, stop).ConfigureAwait(false) is { } busy) (pause, why) = (busy, "The server is busy.");
                _isReady = downloads.All(download => IsHere(folder, download));
                if (_isReady || !_isWanted) return;
            }
            catch (WebFault fault) when (fault.Kind is WebFaultKind.NoConnection or WebFaultKind.Timeout or WebFaultKind.Closed)
            {
                Log.Info($"{called}: {fault.Message}");
            }
            catch (WebFault fault)
            {
                GiveUp(fault.Message);
                return;
            }
            if (Here > before) failures = 0;
            pause = Math.Min(LongestPause, pause * Math.Pow(2, Math.Min(failures, 10)));
            Tell(EarsStep.Waiting, $"{why} It goes on by itself in {(pause < 60 ? $"{pause:0} seconds" : $"{pause / 60:0} minutes")}.");
            await Task.Delay(TimeSpan.FromSeconds(pause), clock, stop).ConfigureAwait(false);
        }
    }

    /// <returns>Seconds to wait, when the server has no time now. Null when the file is there and proven.</returns>
    private async Task<double?> BringAsync(EarsDownload download, CancellationToken stop)
    {
        var arriving = PlaceOf(download.File) + Arriving;
        for (var again = false; ; again = true)
        {
            if (await LoadAsync(download, arriving, stop).ConfigureAwait(false) is { } busy) return busy;
            using (var file = new FileStream(arriving, FileMode.Open, FileAccess.Read, FileShare.Read))
                if (EarsParts.IsRight(file, download.File)) break;
            File.Delete(arriving);
            if (again) throw new WebFault(WebFaultKind.Other, "The files arrive damaged. Please try again another day.");
        }
        stop.ThrowIfCancellationRequested();
        if (download.Inside.Length > 0) Unpack(download, arriving);
        else SafeFile.Patiently(() => File.Move(arriving, PlaceOf(download.File), overwrite: true));
        return null;
    }

    private async Task<double?> LoadAsync(EarsDownload download, string arriving, CancellationToken stop)
    {
        Directory.CreateDirectory(folder);
        await using var file = new FileStream(arriving, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        if (file.Length > download.File.Size) file.SetLength(0);
        if (file.Length == download.File.Size) return null;
        var from = file.Length;
        using var answer = await web.FollowAsync(from == 0 ? WebCall.Get(download.Address) : WebCall.Get(download.Address, new WebHeader("Range", $"bytes={from}-")), stop).ConfigureAwait(false);
        if (answer.Status is 408 or 429 or >= 500) return Math.Max(BusyPause, AiFaults.WaitOf(answer, clock.GetUtcNow())?.TotalSeconds ?? 0);
        // Not every server goes on in the middle. Then it begins again.
        var goesOn = answer.Status == 206 && answer.Header("Content-Range").StartsWith($"bytes {from}-", StringComparison.OrdinalIgnoreCase);
        if (from > 0 && !goesOn && answer.Status is 206 or 416)
        {
            // It has lost its place, and would lose it every time. The next call asks for all of it.
            file.SetLength(0);
            throw new WebFault(WebFaultKind.Closed, "The server does not go on where it was.");
        }
        if (!goesOn && answer.Status != 200) throw new WebFault(WebFaultKind.Other, $"The server does not give out the files (answer {answer.Status}). Please try again another day.");
        if (goesOn) Log.Info($"{called}: {download.File.Name} goes on after {from >> 20} MB");
        else file.SetLength(0);
        file.Seek(0, SeekOrigin.End);
        var (buffer, told) = (new byte[64 << 10], -1L);
        while (file.Length < download.File.Size)
        {
            if (await answer.Body.ReadAsync(buffer, stop).ConfigureAwait(false) is not (> 0 and var read)) throw new WebFault(WebFaultKind.Closed, "The answer broke off.");
            await file.WriteAsync(buffer.AsMemory(0, (int)Math.Min(read, download.File.Size - file.Length)), stop).ConfigureAwait(false);
            if (file.Length >> 20 == told) continue;
            told = file.Length >> 20;
            Tell(EarsStep.Fetching, "");
        }
        file.Flush(flushToDisk: true);
        return null;
    }

    /// <summary>The names in the zip decide nothing: only ours are taken, and only into our folder.</summary>
    private void Unpack(EarsDownload download, string zip)
    {
        using (var pack = ZipFile.OpenRead(zip))
            foreach (var wanted in download.Inside)
            {
                var place = PlaceOf(wanted);
                pack.Entries.First(entry => entry.Name == wanted.Name).ExtractToFile(place + Arriving, overwrite: true);
                using (var file = new FileStream(place + Arriving, FileMode.Open, FileAccess.Read, FileShare.Read))
                    if (!EarsParts.IsRight(file, wanted)) throw new InvalidDataException($"{wanted.Name} is not the one that was in the package.");
                SafeFile.Patiently(() => File.Move(place + Arriving, place, overwrite: true));
            }
        File.Delete(zip);
    }

    private void GiveUp(string why)
    {
        _isWanted = false;
        Tell(EarsStep.Stopped, why);
    }

    private void Tell(EarsStep step, string text) => _state = new(step, text, (float)Here / _size, _size);

    /// <summary>Bytes that have arrived.</summary>
    private long Here => downloads.Sum(download => IsHere(folder, download) ? download.File.Size : new FileInfo(PlaceOf(download.File) + Arriving) is { Exists: true } part ? part.Length : 0);

    private static bool IsHere(string folder, EarsDownload download) =>
        download.Kept.All(file => new FileInfo(Path.Combine(folder, file.Name)) is { Exists: true } there && there.Length == file.Size);

    private string PlaceOf(EarsFile file) => Path.Combine(folder, file.Name);
}
