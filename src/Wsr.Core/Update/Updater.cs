using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Net;
using Wsr.Core.Util;

namespace Wsr.Core.Update;

public enum UpdateStep : byte
{
    /// <summary>Not looked yet, or nobody could say.</summary>
    Unknown,
    Looking,
    /// <summary>There is nothing newer for this PC.</summary>
    Newest,
    Found, Fetching,
}

/// <param name="Text">For the driver, one or two short sentences.</param>
/// <param name="News">The newer version, null when there is none.</param>
/// <param name="Share">How much of it is here, 0..1.</param>
public sealed record UpdateState(UpdateStep Step, string Text, UpdateNews? News = null, float Share = 0);

/// <summary>
/// Looks for a new version, fetches it and proves that it is ours. It never installs anything by itself, and whatever goes
/// wrong on the way means the same: the version that runs stays. One call at a time.
/// </summary>
public sealed class Updater(IWeb web, UpdateSeal trust, ProgramFile program, UpdateMemory memory, Version running, Version windows, TimeProvider clock)
{
    private const int MostListBytes = 64 << 10, MostSealBytes = 1 << 10, MostHops = 5;
    private const string NobodyKnows = "Could not find out whether there is a newer version. wesimracers tries again later.";
    private volatile UpdateState _state = memory.Unwanted.Length > 0 ? new(UpdateStep.Newest, WentBack(memory, running)) : new(UpdateStep.Unknown, "Not looked for a newer version yet.");

    /// <summary>On the thread that was at work, after every change of <see cref="State"/>.</summary>
    public event Action? Changed;

    public UpdateState State
    {
        get => _state;
        private set
        {
            _state = value;
            Changed?.Invoke();
        }
    }

    /// <summary>A day has passed since the last answer, or somebody has set the clock back.</summary>
    public bool Due => (clock.GetUtcNow() - memory.Looked).TotalDays is >= 1 or < 0;

    public async Task LookAsync(CancellationToken stop)
    {
        State = new(UpdateStep.Looking, "Looking for a newer version.");
        try
        {
            var list = await ReadAsync(UpdateNews.Address, MostListBytes, stop).ConfigureAwait(false);
            var seal = await ReadAsync(UpdateNews.Address + ".sig", MostSealBytes, stop).ConfigureAwait(false);
            memory.Looked = clock.GetUtcNow();
            State = Judge(list.Span, Encoding.ASCII.GetString(seal.Span));
            memory.Save();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Log.Info($"looking for a new version: {error.GetType().Name}");
            if (State.Step == UpdateStep.Looking) State = new(UpdateStep.Unknown, NobodyKnows);
        }
    }

    /// <summary>The signature comes first: before it fits, not even the reading of the list is worth a risk.</summary>
    private UpdateState Judge(ReadOnlySpan<byte> list, string seal)
    {
        const double clocksMayDifferByDays = 2;
        if (!trust.Fits(list, seal) || UpdateNews.Read(list) is not { Sound: true } news)
        {
            Log.Warn("The list of updates was not made by us and is ignored.");
            return new(UpdateStep.Unknown, "The answer from GitHub was not made by us, so it was ignored. You keep the version you have.");
        }
        var now = clock.GetUtcNow();
        if (news.Published < memory.Newest || news.Expires < now || (news.Published - now).TotalDays > clocksMayDifferByDays) return new(UpdateStep.Unknown, NobodyKnows);
        memory.Newest = news.Published;
        if (news.Version <= running) return new(UpdateStep.Newest, "You have the newest version.");
        if (windows < news.MinWindows) return new(UpdateStep.Newest, $"You have the newest version for your Windows. {news.Version} needs a newer Windows.");
        if (news.Version <= memory.UnwantedVersion) return new(UpdateStep.Newest, WentBack(memory, running));
        return new(UpdateStep.Found, $"Version {news.Version} is out.", news);
    }

    private static string WentBack(UpdateMemory memory, Version running) => memory.DidNotStart
        ? $"{memory.Unwanted} did not start on this PC, so {running} is back. Nothing is lost. The version after it will be offered again."
        : $"You went back from {memory.Unwanted}. The version after it will be offered again.";

    /// <summary>
    /// Puts the found version beside the program. The answer holds the file, so that nobody can exchange it after the check:
    /// keep it until <see cref="TakeOver"/> is done. Null when it failed; <see cref="State"/> then says why.
    /// </summary>
    public async Task<IDisposable?> FetchAsync(CancellationToken stop)
    {
        if (State is not { Step: UpdateStep.Found, News: { } news }) return null;
        try
        {
            State = new(UpdateStep.Fetching, $"Fetching {news.Version}.", news);
            await DownloadAsync(news, stop).ConfigureAwait(false);
            var file = new FileStream(program.Next, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (await IsOursAsync(file, news, stop).ConfigureAwait(false)) return file;
            await file.DisposeAsync().ConfigureAwait(false);
            Stay("The new version arrived damaged and was thrown away. You keep the version you have.");
        }
        catch (UnauthorizedAccessException)
        {
            Stay("wesimracers may not write into the folder it runs from. Fetch the new version from the project page.");
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            Log.Info($"fetching {news.Version}: {error.GetType().Name}");
            Stay("The new version did not arrive. Try again later.");
        }
        return null;
    }

    private static async Task<bool> IsOursAsync(FileStream file, UpdateNews news, CancellationToken stop)
    {
        try
        {
            return file.Length == news.Size && Convert.ToHexString(await SHA256.HashDataAsync(file, stop).ConfigureAwait(false)).Equals(news.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private async Task DownloadAsync(UpdateNews news, CancellationToken stop)
    {
        using var answer = await GetAsync(news.Url, stop).ConfigureAwait(false);
        await using var file = new FileStream(program.Next, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[64 << 10];
        var size = 0L;
        while (size <= news.Size && await answer.Body.ReadAsync(buffer, stop).ConfigureAwait(false) is > 0 and var read)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
            size += read;
            if (size * 100 / news.Size != (size - read) * 100 / news.Size) State = State with { Share = Math.Min(1, (float)size / news.Size) };
        }
        file.Flush(flushToDisk: true);
    }

    /// <summary>The new version is not used after all. The driver can try it again.</summary>
    public void Stay(string why)
    {
        program.CleanUp(keepPrevious: true);
        State = new(UpdateStep.Found, why, State.News);
    }

    /// <summary>The fetched version takes the place of the running one. The app then starts it and ends.</summary>
    public void TakeOver()
    {
        memory.Goes(running.ToString(), State.News!.Version.ToString());
        try
        {
            program.TakeNext();
        }
        catch
        {
            memory.GoesBack("", didNotStart: false);
            throw;
        }
    }

    private async Task<ReadOnlyMemory<byte>> ReadAsync(string address, int most, CancellationToken stop)
    {
        using var answer = await GetAsync(address, stop).ConfigureAwait(false);
        return await answer.ReadAllAsync(stop, most).ConfigureAwait(false);
    }

    /// <summary>GitHub sends every download on to another address, once or twice.</summary>
    private async Task<WebAnswer> GetAsync(string address, CancellationToken stop)
    {
        for (var hops = 0; hops <= MostHops; hops++)
        {
            var answer = await web.SendAsync(WebCall.Get(address), stop).ConfigureAwait(false);
            if (answer.Good) return answer;
            var (status, next) = (answer.Status, answer.Header("Location"));
            answer.Dispose();
            if (status is < 300 or >= 400 || next.Length == 0 || !Uri.TryCreate(new Uri(address), next, out var target) || target.Scheme != "https") throw new WebFault(WebFaultKind.Other, $"GitHub answers with status {status}.");
            address = target.AbsoluteUri;
        }
        throw new WebFault(WebFaultKind.Other, "The way to the file has no end.");
    }
}
