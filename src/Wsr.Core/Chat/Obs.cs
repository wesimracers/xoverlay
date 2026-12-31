using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Core.Chat;

/// <summary>
/// A short talk with OBS Studio through its own remote control (Tools, WebSocket Server Settings). It is opened when there
/// is something to say and closed right after, so OBS may start and stop whenever it likes.
/// </summary>
internal sealed class Obs : IAsyncDisposable
{
    public const string Secret = "obs", UsualAddress = "127.0.0.1:4455";
    private const int UsualPort = 4455;
    private readonly ILiveSocket _socket;
    private readonly TimeProvider _time;
    private int _asked;

    private Obs(ILiveSocket socket, TimeProvider time) => (_socket, _time) = (socket, time);

    /// <param name="address">"127.0.0.1:4455", or the name of another PC.</param>
    /// <exception cref="ChatException">In words for the driver: why it does not work and what to do.</exception>
    public static async Task<Obs> OpenAsync(IWeb web, string address, string password, TimeProvider time, CancellationToken stop)
    {
        ILiveSocket socket;
        try
        {
            socket = await web.OpenAsync(AddressOf(address), [], time, stop).ConfigureAwait(false);
        }
        catch (Exception error) when (error is WebFault or UriFormatException)
        {
            throw new ChatException($"OBS does not answer at {address}. Is it running, and is its WebSocket server switched on (Tools, WebSocket Server Settings)?");
        }
        var obs = new Obs(socket, time);
        try
        {
            var hello = (await obs.HearAsync(0, stop).ConfigureAwait(false)).Get("authentication");
            await obs.SayAsync(1, json =>
            {
                json.WriteNumber("rpcVersion", 1);
                json.WriteNumber("eventSubscriptions", 0);
                if (hello.ValueKind == JsonValueKind.Object) json.WriteString("authentication", Answer(password, hello.Text("salt"), hello.Text("challenge")));
            }, stop).ConfigureAwait(false);
            await obs.HearAsync(2, stop).ConfigureAwait(false);
            return obs;
        }
        catch
        {
            await obs.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Proves that we know the password without sending it.</summary>
    public static string Answer(string password, string salt, string challenge)
    {
        return Hash(Hash(password + salt) + challenge);

        static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>Asks for something. Nothing (every field empty) and false when OBS cannot do it now.</summary>
    // public async Task<(bool Done, JsonElement Answer)> AskAsync(string what, CancellationToken stop, string field = "", string value = "")  // 261227-120102 CLA
    public Task<(bool Done, JsonElement Answer)> AskAsync(string what, CancellationToken stop, string field = "", string value = "") =>  // 261227-120102 CLA
        AskAsync(what, field.Length == 0 ? null : json => json.WriteString(field, value), stop);

    /// <param name="data">Writes what belongs to the request.</param>
    public async Task<(bool Done, JsonElement Answer)> AskAsync(string what, Action<Utf8JsonWriter>? data, CancellationToken stop)
    {
        var number = (++_asked).ToString();
        await SayAsync(6, json =>
        {
            json.WriteString("requestType", what);
            json.WriteString("requestId", number);
            // if (field.Length == 0) return;  // 261227-120102 CLA
            // removed  261227-120102 CLA
            if (data is null) return;
            json.WriteStartObject("requestData");
            // json.WriteString(field, value);  // 261227-120102 CLA
            // removed  261227-120102 CLA
            data(json);
            json.WriteEndObject();
        }, stop).ConfigureAwait(false);
        while (true)
        {
            var answer = await HearAsync(7, stop).ConfigureAwait(false);
            if (answer.Text("requestId") == number) return (answer.Get("requestStatus").Flag("result"), answer.Get("responseData"));
        }
    }

    /// <summary>For the test button: what works and what does not yet.</summary>
    public async Task<string> DescribeAsync(CancellationToken stop)
    {
        var version = (await AskAsync("GetVersion", stop).ConfigureAwait(false)).Answer.Text("obsVersion");
        var (known, replay) = await AskAsync("GetReplayBufferStatus", stop).ConfigureAwait(false);
        return known && replay.Flag("outputActive") ? $"Connected to OBS {version}. The replay buffer is running."
            : $"Connected to OBS {version}. The replay buffer is not running: start it in OBS, or a mark only makes a chapter in your recording.";
    }

    private static string AddressOf(string address)
    {
        address = address.Trim();
        var link = new Uri(address.Contains("://", StringComparison.Ordinal) ? address : "ws://" + address);
        return $"{(link.Scheme == "wss" ? "wss" : "ws")}://{link.Host}:{(link.IsDefaultPort || link.Port <= 0 ? UsualPort : link.Port)}";
    }

    private ValueTask SayAsync(int kind, Action<Utf8JsonWriter> content, CancellationToken stop) => _socket.SendAsync(Json.Write(json =>
    {
        json.WriteNumber("op", kind);
        json.WriteStartObject("d");
        content(json);
        json.WriteEndObject();
    }), binary: false, stop);

    private async Task<JsonElement> HearAsync(int kind, CancellationToken stop)
    {
        while (true)
        {
            var message = await _socket.NextAsync(5, _time, stop).ConfigureAwait(false);
            if (message.Kind == LiveMessageKind.Closed) throw new ChatException(_socket.CloseCode == 4009 ? "OBS does not accept the password. You find it in OBS under Tools, WebSocket Server Settings." : "OBS closed the connection.");
            var json = Json.Parse(message.Data.Span);
            if (json.Number("op") == kind) return json.Get("d");
        }
    }

    public ValueTask DisposeAsync() => _socket.DisposeAsync();
}
