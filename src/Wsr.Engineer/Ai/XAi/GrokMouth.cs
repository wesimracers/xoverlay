using System.Runtime.CompilerServices;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.XAi;

/// <summary>
/// xAI's voices: word for word, any voice in any language, first sound after a quarter of a second. The line stays open
/// for a moment after a sentence, because the next one of the same answer usually follows at once.
/// </summary>
internal sealed class GrokMouth(IWeb web, ICredentials credentials, ISpending spending) : ITextToSpeech
{
    private static readonly string[] Languages = ["en", "pt-BR", "pt-PT", "es-ES", "es-419"];
    private readonly AiAccount _account = new("xai", web, credentials, spending);
    private Line? _idle;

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

    public async IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, [EnumeratorCancellation] CancellationToken stop)
    {
        if (MouthParts.Speakable(text) is not { Length: > 0 } words) yield break;
        if (voice.Length == 0) voice = Voices[0].Name;
        var address = $"wss://api.grok.com/v1/tts?language={(language == "es-419" ? "es-MX" : language)}&voice={Uri.EscapeDataString(voice)}&codec=pcm&sample_rate=24000&optimize_streaming_latency=1";
        WebHeader[] headers = [new("Authorization", $"Bearer {await _account.KeyAsync(stop)}")];
        var line = TakeIdle(address);
        var fresh = line is null;
        var samples = new WholeSamples();
        var taken = false;
        var whole = false;
        try
        {
            while (!whole)
            {
                JsonElement message;
                try
                {
                    line ??= new Line(address, await _account.ConnectAsync(address, headers, stop));
                    if (!taken)
                    {
                        await _account.SendAsync(line.Socket, Say(words), stop);
                        await _account.SendAsync(line.Socket, """{"type":"text.done"}"""u8.ToArray(), stop);
                        taken = true;
                    }
                    // The first sound comes in less than a second, so an old line that is silent for two is dead.
                    message = await _account.NextAsync(line.Socket, stop, patience: fresh ? 8 : 2);
                }
                catch (AiException) when (!fresh && line is not null)
                {
                    // The line from the last sentence was dead already. Nothing has been heard yet, so once more on a new one.
                    await line.Socket.DisposeAsync();
                    (line, fresh, taken) = (null, true, false);
                    continue;
                }
                fresh = true;
                switch (message.Text("type"))
                {
                    case "audio.delta" when message.At("delta") is { ValueKind: JsonValueKind.String } data && data.TryGetBytesFromBase64(out var sound):
                        yield return samples.Take(sound);
                        break;
                    case "audio.done": whole = true; break;
                    case "error": throw AiFaults.From(message, "xai");
                }
            }
        }
        finally
        {
            if (taken) _account.Bill(new AiUsage("xai", "grok-tts", Characters: words.Length));
            // As a new object, so that the clock of an earlier sentence does not close it.
            if (whole) _ = KeepAsync(new Line(address, line!.Socket));
            else if (line is not null) await line.Socket.DisposeAsync();
        }
    }

    private static ReadOnlyMemory<byte> Say(string words) => AiJson.Write(json =>
    {
        json.WriteStartObject();
        json.WriteString("type", "text.delta");
        json.WriteString("delta", words);
        json.WriteEndObject();
    });

    private Line? TakeIdle(string address)
    {
        if (Interlocked.Exchange(ref _idle, null) is not { } line) return null;
        if (line.Address == address) return line;
        _ = line.Socket.DisposeAsync().AsTask();
        return null;
    }

    private async Task KeepAsync(Line line)
    {
        if (Interlocked.Exchange(ref _idle, line) is { } older) await older.Socket.DisposeAsync();
        await Task.Delay(Linger);
        if (Interlocked.CompareExchange(ref _idle, null, line) == line) await line.Socket.DisposeAsync();
    }

    private sealed class Line(string address, ILiveSocket socket)
    {
        public string Address => address;
        public ILiveSocket Socket => socket;
    }
}
