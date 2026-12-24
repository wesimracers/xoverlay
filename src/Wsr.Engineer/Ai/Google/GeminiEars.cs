using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.Google;

/// <summary>Google's recogniser: word for word, with a list of racing words that are easily misheard.</summary>
internal sealed class GeminiEars(IWeb web, ICredentials credentials, ISpending spending) : ISpeechToText
{
    private const string Address = "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent", Usual = "gemini-transcribe-live-1";
    private readonly AiAccount _account = new("google", web, credentials, spending);
    /// <summary>A language the service does not know by this name. From then on it finds out by itself what is spoken.</summary>
    private volatile string _unknown = "?";

    public string Provider => "google";

    public int SampleRate => 16_000;

    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
    {
        if (model.Length == 0) model = Usual;
        if (language == _unknown) language = "";
        try
        {
            return await ConnectAsync(model, language, words, stop);
        }
        catch (AiException error) when (error.Error.Kind == AiErrorKind.BadRequest && language.Length > 0)
        {
            var hearing = await ConnectAsync(model, "", words, stop);
            _unknown = language;
            return hearing;
        }
    }

    private async Task<ISpeechToTextSession> ConnectAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
    {
        var key = await _account.KeyAsync(stop);
        var socket = await _account.ConnectAsync(Address, [new("x-goog-api-key", key)], stop);
        try
        {
            await _account.SendAsync(socket, Setup(model, language, words), stop);
            while ((await _account.NextAsync(socket, stop, patience: 8)).At("setupComplete").ValueKind != JsonValueKind.Object)
            {
            }
            await _account.SendAsync(socket, """{"realtimeInput":{"activityStart":{}}}"""u8.ToArray(), stop);
        }
        catch
        {
            await socket.DisposeAsync();
            throw;
        }
        var hearing = new Hearing(_account, model, socket) { Patience = Patience };
        hearing.Start();
        return hearing;
    }

    private static ReadOnlyMemory<byte> Setup(string model, string language, IReadOnlyList<string> words) => AiJson.Write(json =>
    {
        json.WriteStartObject();
        json.WriteStartObject("setup");
        json.WriteString("model", $"models/{model}");
        json.WriteStartObject("generationConfig");
        json.WriteStartArray("responseModalities");
        json.WriteStringValue("TEXT");
        json.WriteEndArray();
        json.WriteEndObject();
        json.WriteStartObject("realtimeInputConfig");
        json.WriteStartObject("automaticActivityDetection");
        json.WriteBoolean("disabled", true);
        json.WriteEndObject();
        json.WriteEndObject();
        json.WriteStartObject("inputAudioTranscription");
        json.WriteStartArray("languageCodes");
        if (language.Length > 0) json.WriteStringValue(language == "en" ? "en-US" : language);
        json.WriteEndArray();
        json.WriteStartArray("customVocabulary");
        foreach (var word in words.Select(Spoken.Only).Where(word => word.Length > 0).Take(1000)) json.WriteStringValue(word);
        json.WriteEndArray();
        json.WriteString("mode", "VERBATIM");
        json.WriteEndObject();
        json.WriteEndObject();
        json.WriteEndObject();
    });

    private sealed class Hearing(AiAccount account, string model, ILiveSocket socket) : SocketHearing(account, model, socket, 16_000)
    {
        private readonly List<string> _certain = [];
        private string _latest = "";
        private bool _over;

        protected override string Heard => string.Join(' ', _certain.Append(_latest));

        protected override ReadOnlyMemory<byte> End => """{"realtimeInput":{"activityEnd":{}}}"""u8.ToArray();

        /// <summary>
        /// A preliminary text replaces the one before, a final one is added. Google does not promise that the last text comes
        /// before the signs that all is done, so this listens on as long as the text is only preliminary.
        /// </summary>
        protected override bool Hear(JsonElement message)
        {
            var content = message.At("serverContent");
            if (content.At("interimInputTranscription").Text("text") is { Length: > 0 } preliminary) _latest = preliminary;
            if (content.At("inputTranscription").Text("text") is { Length: > 0 } final)
            {
                _certain.Add(final.Trim());
                _latest = "";
            }
            var last = content.At("turnComplete").ValueKind == JsonValueKind.True;
            _over |= AllSent && (last || content.At("generationComplete").ValueKind == JsonValueKind.True);
            return _over && _latest.Length == 0 && (last || _certain.Count > 0);
        }

        protected override ReadOnlyMemory<byte>? Wrap(ReadOnlyMemory<byte> pcm) => AiJson.Write(json =>
        {
            json.WriteStartObject();
            json.WriteStartObject("realtimeInput");
            json.WriteStartObject("audio");
            json.WriteString("mimeType", "audio/pcm;rate=16000");
            json.WriteBase64String("data", pcm.Span);
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        });
    }
}
