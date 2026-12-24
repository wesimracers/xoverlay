using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;

namespace Wsr.Core.Chat;

/// <summary>The driver's heart rate from his watch or chest strap, through the service Pulsoid.</summary>
internal static class Pulsoid
{
    public const string Secret = "pulsoid", Right = "data:heart_rate:read";
    private const string Address = "wss://dev.pulsoid.net/api/v2/data/real_time?types=heart_rate,ingestion_pause";
    /// <summary>After this time without a beat the number is gone from the screen: an old pulse is a wrong one.</summary>
    private const double TooOld = 30;
    private const double SilentLine = 300;

    /// <summary>The key in what is stored: a login from the browser, or a token that the user has pasted.</summary>
    public static string KeyIn(string stored) => stored.StartsWith('{') ? Login.KeyIn(stored) : stored;

    /// <param name="show">Gets every new value, and <see cref="HeartRate.None"/> when it is too old.</param>
    public static Task RunAsync(IWeb web, string token, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop) =>
        Line.HoldAsync("Pulsoid", async over =>
        {
            tell(Health.Waiting, "Connecting to Pulsoid.");
            try
            {
                await using var socket = await OpenAsync(web, token, time, over).ConfigureAwait(false);
                tell(Health.Waiting, "Connected. Waiting for your heart rate: is the watch or the strap on?");
                await ListenAsync(socket, show, tell, time, over).ConfigureAwait(false);
            }
            finally
            {
                show(HeartRate.None);
            }
        }, tell, time, stop);

    private static async Task<ILiveSocket> OpenAsync(IWeb web, string token, TimeProvider time, CancellationToken stop)
    {
        try
        {
            return await web.OpenAsync(Address, [new WebHeader("Authorization", "Bearer " + token)], time, stop).ConfigureAwait(false);
        }
        catch (WebFault fault) when (fault.Status is 400 or 401 or 402 or 403)
        {
            throw new ChatException(fault.Status == 402 ? "Pulsoid wants a paid plan for this token. Sign in with your browser instead." : "The Pulsoid login has ended. Please sign in again.");
        }
    }

    private static async Task ListenAsync(ILiveSocket socket, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop)
    {
        // Silence is normal while the watch is off: the number goes, the line stays.
        await using var old = time.CreateTimer(_ =>
        {
            show(HeartRate.None);
            tell(Health.Waiting, "No heart rate arrives. Is the watch or the strap on?");
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        while (true)
        {
            var message = await socket.NextAsync(SilentLine, time, stop).ConfigureAwait(false);
            if (message.Kind == LiveMessageKind.Closed) throw new WebFault(WebFaultKind.Closed, $"Pulsoid closed the line ({socket.CloseCode}).");
            var json = Json.Parse(message.Data.Span);
            if (json.Get("heartRate").Number("bpm") is >= 20 and <= 250 and var beats)
            {
                old.Change(TimeSpan.FromSeconds(TooOld), Timeout.InfiniteTimeSpan);
                show(new HeartRate((int)beats, time.GetTimestamp() / (double)time.TimestampFrequency));
                tell(Health.Good, "Your heart rate arrives.");
            }
            else if (DateTimeOffset.TryParse(json.Get("ingestionPause").Text("ends_at"), out var end)) tell(Health.Waiting, $"Pulsoid takes no data from you until {end.ToLocalTime():HH:mm}.");
        }
    }
}
