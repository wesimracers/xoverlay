using System.Buffers;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Core.Overlays;
using Wsr.Core.Ui;

namespace Wsr.Core.Chat;

/// <summary>The driver's heart rate from his watch or chest strap, through the service Pulsoid.</summary>
internal static class Pulsoid
{
    /// <summary>Names of what is stored: a login or a token, and the id of a widget. The id is private too: whoever has it sees his pulse.</summary>
    public const string Secret = "pulsoid", Widget = "pulsoid-widget";
    public const string Right = "data:heart_rate:read";
    private const string Address = "wss://dev.pulsoid.net/api/v2/data/real_time?types=heart_rate,ingestion_pause", Widgets = "https://pulsoid.net/v1/api/public/rpc";
    private const string Hint = "Is the strap on, and the app Pulsoid open on your phone?";
    /// <summary>After this time without a beat the number is gone from the screen: an old pulse is a wrong one.</summary>
    private const double TooOld = 30;
    private const double SilentLine = 300;
    private static readonly SearchValues<char> InIds = SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    /// <summary>The key in what is stored: a login from the browser, or a token that the user has pasted.</summary>
    public static string KeyIn(string stored) => stored.StartsWith('{') ? Login.KeyIn(stored) : stored;

    /// <summary>The id of a widget in its address, in that of the page on which he sets it up, or alone. Empty = there is none.</summary>
    public static string WidgetIn(string pasted)
    {
        const string before = "/widget/view/";
        const int length = 36;
        var at = pasted.IndexOf(before, StringComparison.OrdinalIgnoreCase);
        if (at >= 0)
        {
            var id = pasted[(at + before.Length)..];
            var end = id.AsSpan().IndexOfAnyExcept(InIds);
            return end < 0 ? id : id[..end];
        }
        for (var i = 0; i + length <= pasted.Length; i++)
            if (Guid.TryParseExact(pasted.AsSpan(i, length), "D", out _)) return pasted.Substring(i, length);
        return "";
    }

    /// <summary>With a login or a token.</summary>
    /// <param name="show">Gets every new value, and <see cref="HeartRate.None"/> when it is too old.</param>
    public static Task RunAsync(IWeb web, string token, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop) =>
        HoldAsync(over => OpenAsync(web, token, time, over), show, tell, time, stop);

    /// <summary>With the public address of a widget, as OBS does it. Needs no login and no paid plan.</summary>
    /// <inheritdoc cref="RunAsync"/>
    public static Task WatchAsync(IWeb web, string widget, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop) =>
        HoldAsync(over => OpenWidgetAsync(web, widget, time, over), show, tell, time, stop);

    private static async Task HoldAsync(Func<CancellationToken, Task<ILiveSocket>> open, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop)
    {
        var silent = false;
        try
        {
            await Line.HoldAsync("Pulsoid", async over =>
            {
                // A strap that lies on the table says nothing for hours. That the line to it is opened anew now and then is no news.
                var goesOn = silent;
                silent = false;
                if (!goesOn) tell(Health.Waiting, "Connecting to Pulsoid.");
                await using var socket = await open(over).ConfigureAwait(false);
                if (!goesOn) tell(Health.Waiting, "Waiting for your heart rate. " + Hint);
                await ListenAsync(socket, show, tell, time, over).ConfigureAwait(false);
                silent = true;
            }, tell, time, stop).ConfigureAwait(false);
        }
        finally
        {
            show(HeartRate.None);
        }
    }

    private static async Task<ILiveSocket> OpenAsync(IWeb web, string token, TimeProvider time, CancellationToken stop)
    {
        try
        {
            return await web.OpenAsync(Address, [new WebHeader("Authorization", "Bearer " + token)], time, stop).ConfigureAwait(false);
        }
        catch (WebFault fault) when (fault.Status is 400 or 401 or 402 or 403)
        {
            throw new ChatException(fault.Status == 402 ? "Pulsoid wants a paid plan for this token. The address of a widget works without one." : "The Pulsoid login has ended. Please sign in again.");
        }
    }

    /// <summary>Every widget has a line of its own to the pulse. Where it is changes from time to time, so it is asked for anew whenever the old one has ended.</summary>
    private static async Task<ILiveSocket> OpenWidgetAsync(IWeb web, string widget, TimeProvider time, CancellationToken stop)
    {
        const int notFound = -33404;
        var (status, answer) = await web.JsonAsync(new WebCall("POST", Widgets)
        {
            Headers = [new WebHeader("x-rpc-method", "getWidget")],
            Body = Json.Write(json =>
            {
                json.WriteString("jsonrpc", "2.0");
                json.WriteString("method", "getWidget");
                json.WriteStartObject("params");
                json.WriteString("widgetId", widget);
                json.WriteEndObject();
                json.WriteString("id", "1");
            }),
        }, stop).ConfigureAwait(false);
        if (answer.Get("error").Number("code") == notFound) throw new ChatException("This address is wrong: Pulsoid knows no such widget. Please copy it there once more.");
        if (status != 200 || answer.Get("result").ValueKind != JsonValueKind.Object) throw new WebFault(WebFaultKind.Other, $"Pulsoid did not tell about the widget ({status}).");
        var address = answer.Get("result").Text("ramielUrl");
        if (!address.StartsWith("wss://", StringComparison.Ordinal)) throw new ChatException("This widget of Pulsoid brings no heart rate. Please take the address of another one.");
        return await web.OpenAsync(address, [new WebHeader("Origin", "https://pulsoid.net")], time, stop).ConfigureAwait(false);
    }

    /// <summary>Returns when nothing has come for so long that the line may be dead without knowing it.</summary>
    private static async Task ListenAsync(ILiveSocket socket, Action<HeartRate> show, Action<Health, string> tell, TimeProvider time, CancellationToken stop)
    {
        // Silence is normal while the strap is off: the number goes, the line stays.
        await using var old = time.CreateTimer(_ =>
        {
            show(HeartRate.None);
            tell(Health.Waiting, "No heart rate arrives. " + Hint);
        }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        while (true)
        {
            LiveMessage message;
            try
            {
                message = await socket.NextAsync(SilentLine, time, stop).ConfigureAwait(false);
            }
            catch (WebFault fault) when (fault.Kind == WebFaultKind.Timeout)
            {
                return;
            }
            if (message.Kind == LiveMessageKind.Closed) throw new WebFault(WebFaultKind.Closed, $"Pulsoid closed the line ({socket.CloseCode}).");
            var json = Json.Parse(message.Data.Span);
            if (BeatsIn(json) is >= 20 and <= 250 and var beats)
            {
                old.Change(TimeSpan.FromSeconds(TooOld), Timeout.InfiniteTimeSpan);
                show(new HeartRate((int)beats, time.GetTimestamp() / (double)time.TimestampFrequency));
                tell(Health.Good, "Your heart rate arrives.");
            }
            else if (DateTimeOffset.TryParse(json.Get("ingestionPause").Text("ends_at"), out var end)) tell(Health.Waiting, $"Pulsoid takes no data from you until {end.ToLocalTime():HH:mm}.");
        }
    }

    /// <summary>With a login it is {"heartRate":{"bpm":63}}. Widgets get {"data":{"heartRate":63}}, in older ones the name has an underscore, and some get the bare number.</summary>
    private static double BeatsIn(JsonElement json)
    {
        if (json.ValueKind == JsonValueKind.Number) return json.TryGetDouble(out var alone) ? alone : double.NaN;
        var data = json.Get("data");
        return data.Number("heartRate") is > 0 and var beats ? beats : data.Number("heart_rate") is > 0 and var older ? older : json.Get("heartRate").Number("bpm");
    }
}
