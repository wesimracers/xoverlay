using System.Runtime.CompilerServices;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.Google;

/// <summary>Google's voices. They read a text word for word and send the sound while it is being made.</summary>
internal sealed class GeminiMouth(IWeb web, ICredentials credentials, ISpending spending) : ITextToSpeech
{
    private const string Usual = "gemini-3.8-flash-lite-tts";
    /// <summary>Spoken Portuguese from Portugal is not promised for these voices, so they do not offer it.</summary>
    private static readonly string[] Languages = ["en", "pt-BR", "es-ES", "es-419"];
    private readonly AiAccount _account = new("google", web, credentials, spending);
    /// <summary>The language by name is an extra that the guide does not mention. When it is refused, the voice hears from the text what language it is.</summary>
    private volatile bool _guesses;

    public string Provider => "google";

    public int SampleRate => 24_000;

    public IReadOnlyList<VoiceInfo> Voices { get; } =
    [
        new("Charon", "Charon, informative", Languages, Feminine: false),
        new("Puck", "Puck, upbeat", Languages, Feminine: false),
        new("Orus", "Orus, firm", Languages, Feminine: false),
        new("Kore", "Kore, firm", Languages, Feminine: true),
        new("Sulafat", "Sulafat, warm", Languages, Feminine: true),
        new("Achird", "Achird, friendly", Languages, Feminine: false),
    ];

    public bool Exact => true;

    public TimeSpan LeadTime => TimeSpan.FromSeconds(5);

    /// <summary>Asks for something small: the sentence then uses the same connection.</summary>
    public void GetReady(string voice, string language)
    {
        _ = OpenAheadAsync();

        async Task OpenAheadAsync()
        {
            try
            {
                await _account.ReadAsync(WebCall.Get($"{GeminiBrain.Home}/models/{Usual}", GeminiBrain.HeadersFor(await _account.KeyAsync(default))), default);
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
        if (model.Length == 0) model = Usual;
        if (voice.Length == 0) voice = Voices[0].Name;
        // About fifteen letters a second and 25 tokens of sound: what it costs when it is cut off before Google has counted.
        var usage = new AiUsage("google", model, FreshTokens: words.Length / 4, AudioOutTokens: words.Length * 25 / 15, Guessed: true);
        using var answer = await AskAsync(words, model, voice, language, usage, stop);
        var whole = false;
        try
        {
            var samples = new WholeSamples();
            await foreach (var entry in _account.EntriesAsync(answer, stop))
            {
                switch (entry.Text("event_type"))
                {
                    case "step.delta" when entry.At("delta").Text("type") == "audio" && entry.At("delta").At("data") is { ValueKind: JsonValueKind.String } data && data.TryGetBytesFromBase64(out var sound):
                        yield return samples.Take(sound);
                        break;
                    case "interaction.completed":
                        whole = entry.At("interaction").Text("status") == "completed";
                        if (entry.At("interaction").At("usage") is { ValueKind: JsonValueKind.Object } counted)
                            usage = usage with { FreshTokens = counted.Number("total_input_tokens"), AudioOutTokens = counted.Number("total_output_tokens"), Guessed = false };
                        break;
                    case "error": throw AiFaults.From(entry, "google");
                }
                if (whole) break;
            }
        }
        finally
        {
            _account.Bill(usage);
        }
        if (!whole) throw AiFaults.New(AiErrorKind.Network, "google", "cut_off");
    }

    private async Task<WebAnswer> AskAsync(string words, string model, string voice, string language, AiUsage usage, CancellationToken stop)
    {
        var key = await _account.KeyAsync(stop);
        try
        {
            if (!_guesses)
            {
                try
                {
                    return await _account.SendAsync(Call(language), stop);
                }
                catch (AiException error) when (error.Error.Kind == AiErrorKind.BadRequest)
                {
                }
            }
            var answer = await _account.SendAsync(Call(""), stop);
            _guesses = true;
            return answer;
        }
        catch (OperationCanceledException)
        {
            // Interrupted before the first sound: Google was already at work.
            _account.Bill(usage);
            throw;
        }

        WebCall Call(string language) => new("POST", GeminiBrain.Home + "/interactions?alt=sse")
        {
            Headers = GeminiBrain.HeadersFor(key),
            Patience = TimeSpan.FromSeconds(8),
            Body = AiJson.Write(json =>
            {
                json.WriteStartObject();
                json.WriteString("model", model);
                json.WriteBoolean("store", false);
                json.WriteBoolean("stream", true);
                json.WriteStartArray("input");
                json.WriteStartObject();
                json.WriteString("type", "user_input");
                json.WriteStartArray("content");
                json.WriteStartObject();
                json.WriteString("type", "text");
                json.WriteString("text", words);
                json.WriteEndObject();
                json.WriteEndArray();
                json.WriteEndObject();
                json.WriteEndArray();
                json.WriteStartObject("response_format");
                json.WriteString("type", "audio");
                json.WriteString("mime_type", "audio/l16");
                json.WriteNumber("sample_rate", 24_000);
                json.WriteEndObject();
                json.WriteStartObject("generation_config");
                json.WriteStartArray("speech_config");
                json.WriteStartObject();
                json.WriteString("voice", voice);
                if (language.Length > 0) json.WriteString("language", language == "en" ? "en-US" : language);
                json.WriteEndObject();
                json.WriteEndArray();
                json.WriteEndObject();
                json.WriteEndObject();
            }),
        };
    }
}
