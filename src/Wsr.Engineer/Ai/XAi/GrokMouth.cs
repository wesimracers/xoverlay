using System.Runtime.CompilerServices;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.XAi;

/// <summary>
/// xAI's voices: word for word, any voice in any language, first sound after a quarter of a second. An open line costs
/// nothing, so it is opened when the button goes down and stays for a moment after a sentence.
/// </summary>
internal sealed class GrokMouth(IWeb web, ICredentials credentials, ISpending spending) : ITextToSpeech, IDisposable
{
    private static readonly string[] Languages = ["en", "pt-BR", "pt-PT", "es-ES", "es-419"];
    private readonly AiAccount _account = new("xai", web, credentials, spending);
    private Line? _idle;
    private volatile bool _isOver;

    public string Provider => "xai";

    public int SampleRate => 24_000;

    public IReadOnlyList<VoiceInfo> Voices { get; } =
    [
        new("leo", "Leo", Languages, Feminine: false),
        new("eve", "Eve", Languages, Feminine: true),
        new("rex", "Rex", Languages, Feminine: false),
        new("ara", "Ara", Languages, Feminine: true),
    ];

    public bool Exact => true;

    public TimeSpan LeadTime => TimeSpan.FromSeconds(2);

    /// <summary>How long an unused line stays open.</summary>
    internal TimeSpan Linger { get; init; } = TimeSpan.FromSeconds(20);

    public void GetReady(string voice, string language)
    {
        _ = OpenAheadAsync(AddressOf(voice, language));

        async Task OpenAheadAsync(string address)
        {
            try
            {
                var key = await _account.KeyAsync(default);
                await KeepAsync(TakeIdle(address) ?? await OpenAsync(address, key, default));
            }
            catch (AiException)
            {
                // The sentence itself will say what is wrong.
            }
        }
    }

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        if (Spoken.Only(text) is not { Length: > 0 } words) yield break;
        var (line, message) = await BeginAsync(AddressOf(voice, language), words, stop);
        var samples = new WholeSamples();
        var whole = false;
        try
        {
            while (true)
            {
                switch (message.Text("type"))
                {
                    case "audio.delta" when message.At("delta") is { ValueKind: JsonValueKind.String } data && data.TryGetBytesFromBase64(out var sound):
                        yield return samples.Take(sound);
                        break;
                    case "audio.done": whole = true; break;
                }
                if (whole) break;
                message = await NextAsync(line, patience: 8, stop);
            }
        }
        finally
        {
            if (whole) _ = KeepAsync(line);
            else line.Close();
        }
    }

    /// <summary>Sends the sentence and waits for the first message about it. A kept line may have died meanwhile: then the sentence goes out once more on a new one.</summary>
    private async Task<(Line Line, JsonElement First)> BeginAsync(string address, string words, CancellationToken stop)
    {
        var key = await _account.KeyAsync(stop);
        // The first sound comes in less than a second, so an old line that is silent for two is dead.
        if (TakeIdle(address) is { } old)
        {
            try
            {
                return (old, await AskAsync(old, words, patience: 2, stop));
            }
            catch (AiException)
            {
            }
        }
        var line = await OpenAsync(address, key, stop);
        return (line, await AskAsync(line, words, patience: 8, stop));
    }

    private async Task<JsonElement> AskAsync(Line line, string words, int patience, CancellationToken stop)
    {
        var usage = new AiUsage("xai", "grok-tts", Characters: words.Length);
        try
        {
            await _account.SendAsync(line.Socket, Say(words), stop);
            await _account.SendAsync(line.Socket, """{"type":"text.done"}"""u8.ToArray(), stop);
            var first = await NextAsync(line, patience, stop);
            _account.Bill(usage);
            return first;
        }
        catch (Exception error)
        {
            // Interrupted before the first sound: it costs the same.
            if (error is OperationCanceledException) _account.Bill(usage);
            line.Close();
            throw;
        }
    }

    private async Task<JsonElement> NextAsync(Line line, int patience, CancellationToken stop)
    {
        var message = await _account.NextAsync(line.Socket, stop, patience);
        return message.Text("type") != "error" ? message : throw AiFaults.From(message, "xai");
    }

    private static ReadOnlyMemory<byte> Say(string words) => AiJson.Write(json =>
    {
        json.WriteStartObject();
        json.WriteString("type", "text.delta");
        json.WriteString("delta", words);
        json.WriteEndObject();
    });

    private string AddressOf(string voice, string language) =>
        $"wss://api.grok.com/v1/tts?language={(language == "es-419" ? "es-MX" : language)}&voice={Uri.EscapeDataString(voice.Length > 0 ? voice : Voices[0].Name)}&codec=pcm&sample_rate=24000&optimize_streaming_latency=1";

    private async Task<Line> OpenAsync(string address, string key, CancellationToken stop) => new(address, await _account.ConnectAsync(address, [new("Authorization", $"Bearer {key}")], stop));

    private Line? TakeIdle(string address)
    {
        if (Interlocked.Exchange(ref _idle, null) is not { } line) return null;
        if (line.Address == address) return line;
        line.Close();
        return null;
    }

    /// <summary>Nobody will speak with it any more: it hangs up now, and does not wait for another sentence after the present one.</summary>
    public void Dispose()
    {
        _isOver = true;
        Interlocked.Exchange(ref _idle, null)?.Close();
    }

    private async Task KeepAsync(Line line)
    {
        if (_isOver)
        {
            line.Close();
            return;
        }
        // As a new object, so that the clock of an earlier sentence does not close it.
        var kept = new Line(line.Address, line.Socket);
        Interlocked.Exchange(ref _idle, kept)?.Close();
        if (_isOver) Dispose();
        await Task.Delay(Linger);
        if (Interlocked.CompareExchange(ref _idle, null, kept) == kept) kept.Close();
    }

    private sealed class Line(string address, ILiveSocket socket)
    {
        public string Address => address;
        public ILiveSocket Socket => socket;

        /// <summary>Nobody waits for it: saying goodbye can take a second, and the next sentence is already waiting.</summary>
        public void Close() => _ = socket.DisposeAsync().AsTask();
    }
}
