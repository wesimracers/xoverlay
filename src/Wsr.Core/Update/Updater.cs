using System.Security.Cryptography;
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
    /// <summary>Why something was stopped, or not begun.</summary>
    public const string AfterTheRace = "A game is running, so this waits. Try again after the race.";
    private const int MostListBytes = 64 << 10, MostHops = 5;
    private const string NobodyKnows = "Could not find out whether there is a newer version. wesimracers tries again later.";
    private volatile UpdateState? _state;

    /// <summary>On the thread that was at work, after every change of <see cref="State"/>.</summary>
    public event Action? Changed;

    /// <summary>After a start it is what the last look has found.</summary>
    public UpdateState State
    {
        get => _state ??= trust.Open(memory.List) is { } news ? Judge(news) : new(UpdateStep.Unknown, "Nobody has looked for a newer version yet.");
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
        // What was found stays on the page while the app looks again, and also when it reaches nobody.
        if (State.News is null) State = new(UpdateStep.Looking, "Looking for a newer version.");
        try
        {
            using var answer = await GetAsync(UpdateNews.Address, stop).ConfigureAwait(false);
            State = Learn(await answer.ReadAllAsync(stop, MostListBytes).ConfigureAwait(false));
            memory.Save();
        }
        catch (Exception error)
        {
            Log.Info($"looking for a new version: {error.GetType().Name}");
            if (State.Step == UpdateStep.Looking) State = new(UpdateStep.Unknown, NobodyKnows);
        }
    }

    private UpdateState Learn(ReadOnlyMemory<byte> file)
    {
        memory.Looked = clock.GetUtcNow();
        if (trust.Open(file.Span) is not { } news)
        {
            Log.Warn("The list of updates was not made by us and is ignored.");
            return State.News is null ? new(UpdateStep.Unknown, "The answer from GitHub was not made by us, so it was ignored. You keep the version you have.") : State;
        }
        var state = Judge(news);
        // One from the wrong time takes back what was known, but it does not count as the newest one seen.
        if (state.Step == UpdateStep.Unknown) memory.List = [];
        else (memory.List, memory.Newest) = (file.ToArray(), news.Published);
        return state;
    }

    /// <summary>What a genuine list means for this PC.</summary>
    private UpdateState Judge(UpdateNews news)
    {
        const double clocksMayDifferByDays = 2;
        var now = clock.GetUtcNow();
        if (news.Published < memory.Newest || news.Expires < now || (news.Published - now).TotalDays > clocksMayDifferByDays) return new(UpdateStep.Unknown, NobodyKnows);
        if (news.Version <= running) return new(UpdateStep.Newest, "You have the newest version.");
        if (windows < news.MinWindows) return new(UpdateStep.Newest, $"You have the newest version for your Windows. {news.Version} needs a newer Windows.");
        if (memory.Unwanted is { } unwanted && news.Version <= unwanted)
            return new(UpdateStep.Newest, $"{(memory.DidNotStart ? $"{unwanted} did not start on this PC, so {running} is back. Nothing is lost." : $"You went back from {unwanted}.")} The version after it will be offered again.");
        return new(UpdateStep.Found, $"Version {news.Version} is out.", news);
    }

    /// <summary>
    /// Puts the found version beside the program. The answer holds the file, so that nobody can write into it after the check:
    /// keep it until <see cref="TakeOver"/> is done. Null when it failed; <see cref="State"/> then says why.
    /// </summary>
    /// <param name="stop">A game has started.</param>
    public async Task<IDisposable?> FetchAsync(CancellationToken stop)
    {
        if (State is not { Step: UpdateStep.Found, News: { } news }) return null;
        try
        {
            State = new(UpdateStep.Fetching, $"Fetching {news.Version}.", news);
            await DownloadAsync(news, stop).ConfigureAwait(false);
            var file = new FileStream(program.Next, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (IsOurs(file, news)) return file;
            file.Dispose();
            Stay("The new version arrived damaged and was thrown away. You keep the version you have.");
        }
        catch (OperationCanceledException)
        {
            Stay(AfterTheRace);
        }
        catch (UnauthorizedAccessException)
        {
            Stay("wesimracers may not write into the folder it runs from. Fetch the new version from the project page.");
        }
        catch (IOException error)
        {
            Log.Info($"fetching {news.Version}: {error.GetType().Name}");
            Stay("The new version did not arrive. Try again later.");
        }
        return null;
    }

    private static bool IsOurs(FileStream file, UpdateNews news)
    {
        try
        {
            return file.Length == news.Size && Convert.ToHexString(SHA256.HashData(file)).Equals(news.Sha256, StringComparison.OrdinalIgnoreCase);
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
        program.CleanUp();
        State = new(UpdateStep.Found, why, State.News);
    }

    /// <summary>The fetched version takes the place of the running one. The app then starts it and ends.</summary>
    public void TakeOver()
    {
        memory.Tries(State.News!.Version);
        program.TakeNext();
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
