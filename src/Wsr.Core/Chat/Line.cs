using Wsr.Core.Net;
using Wsr.Core.Ui;
using Wsr.Core.Util;

namespace Wsr.Core.Chat;

/// <summary>Only the driver can help here: a login that has ended, a wrong key, a closed door. Trying again would change nothing.</summary>
/// <param name="text">For the driver: what is wrong and what to do.</param>
public sealed class ChatException(string text) : Exception(text);

/// <summary>What every line to a service needs: it is opened again when it breaks, and nothing waits for ever.</summary>
internal static class Line
{
    private const double StableAfter = 60;

    /// <summary>Talks with a service until <paramref name="stop"/>. When a talk ends or breaks, the next one starts after 1, 2, 4 ... seconds.</summary>
    /// <param name="talk">One connection from opening to end. Returns when the service asked for a new one.</param>
    public static async Task HoldAsync(string service, Func<CancellationToken, Task> talk, Action<Health, string> tell, TimeProvider time, CancellationToken stop, double longestPause = 60)
    {
        var pause = 1.0;
        while (!stop.IsCancellationRequested)
        {
            var started = time.GetTimestamp();
            try
            {
                await talk(stop).ConfigureAwait(false);
            }
            catch (Exception) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (ChatException trouble)
            {
                tell(Health.Attention, trouble.Message);
                return;
            }
            catch (Exception error)
            {
                if (error is not WebFault) Log.Error($"chat {service}", error);
                tell(Health.Waiting, error is WebFault { Kind: WebFaultKind.Certificate }
                    ? $"Windows does not trust the connection to {service}. Is the clock of this PC right?"
                    : $"No connection to {service}. It is tried again by itself.");
            }
            if (time.GetElapsedTime(started).TotalSeconds > StableAfter) pause = 1;
            if (!await SleepAsync(pause + Random.Shared.NextDouble(), time, stop).ConfigureAwait(false)) return;
            pause = Math.Min(pause * 2, longestPause);
        }
    }

    /// <summary>False when it was stopped.</summary>
    public static async Task<bool> SleepAsync(double seconds, TimeProvider time, CancellationToken stop)
    {
        await Task.Delay(TimeSpan.FromSeconds(seconds), time, stop).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return !stop.IsCancellationRequested;
    }

    /// <summary>Gives a piece of work so many seconds; after them it has failed.</summary>
    public static async Task<T> WithinAsync<T>(double seconds, Func<CancellationToken, Task<T>> work, TimeProvider time, CancellationToken stop)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds), time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, limit.Token);
        try
        {
            return await work(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new WebFault(WebFaultKind.Timeout, "Nothing came in time.");
        }
    }

    /// <summary>An honest hole in the feed instead of a hidden one. Below five seconds it is not worth a word.</summary>
    /// <param name="heardAt">The last sign of life from the service, 0 = this is the first time.</param>
    public static void SayGap(this IChatSink to, ChatPlatform platform, long heardAt, TimeProvider time)
    {
        var gap = heardAt == 0 ? 0 : time.GetElapsedTime(heardAt).TotalSeconds;
        if (gap < 5) return;
        to.Add(new ChatMessage(platform, $"gap-{time.GetTimestamp()}", "") { Kind = ChatKind.System, Text = $"{(gap < 90 ? $"{gap:F0} seconds" : $"{gap / 60:F0} minutes")} of {platform} chat are missing here" });
    }

    public static Task<ILiveSocket> OpenAsync(this IWeb web, string address, IReadOnlyList<WebHeader> headers, TimeProvider time, CancellationToken stop) =>
        WithinAsync(15, limit => web.ConnectAsync(address, headers, limit), time, stop);

    /// <summary>The next message. Silence for longer than <paramref name="patience"/> means the line is dead, also when it does not know it yet (after the PC slept).</summary>
    public static Task<LiveMessage> NextAsync(this ILiveSocket socket, double patience, TimeProvider time, CancellationToken stop) =>
        WithinAsync(patience, limit => socket.ReceiveAsync(limit).AsTask(), time, stop);
}
