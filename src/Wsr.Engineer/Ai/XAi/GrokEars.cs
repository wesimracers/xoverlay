using System.Text;
using System.Text.Json;
using Wsr.Core.Net;

namespace Wsr.Engineer.Ai.XAi;

/// <summary>xAI's recogniser: the settings are in the address, the sound goes as plain bytes.</summary>
internal sealed class GrokEars(IWeb web, ICredentials credentials, ISpending spending) : ISpeechToText
{
    private readonly AiAccount _account = new("xai", web, credentials, spending);

    public string Provider => "xai";

    public int SampleRate => 16_000;

    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(2);

    public async Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop)
    {
        // A pause for breath must not end the question, the button does that: so the longest silence the service knows.
        var address = new StringBuilder("wss://api.grok.com/v1/stt?sample_rate=16000&encoding=pcm&interim_results=true&endpointing=5000&language=");
        // Without a country Portuguese is Brazilian here and Spanish is Mexican.
        address.Append(language switch { "pt-BR" => "pt", "es-419" => "es", _ => language });
        if (model.Length > 0) address.Append("&model=").Append(Uri.EscapeDataString(model));
        foreach (var word in words.Select(Spoken.Only).Where(word => word.Length is > 0 and <= 50).Take(100)) address.Append("&keyterm=").Append(Uri.EscapeDataString(word));
        var key = await _account.KeyAsync(stop);
        var socket = await _account.ConnectAsync(address.ToString(), [new("Authorization", $"Bearer {key}")], stop);
        try
        {
            while ((await _account.NextAsync(socket, stop, patience: 8)).Text("type") != "transcript.created")
            {
            }
        }
        catch
        {
            await socket.DisposeAsync();
            throw;
        }
        var hearing = new Hearing(_account, socket) { Patience = Patience };
        hearing.Start();
        return hearing;
    }

    private sealed class Hearing(AiAccount account, ILiveSocket socket) : SocketHearing(account, "grok-stt", socket, 16_000)
    {
        private readonly List<(double From, string Text)> _parts = [];

        protected override string Heard => string.Join(' ', _parts.Select(part => part.Text.Trim()));

        protected override ReadOnlyMemory<byte> End => """{"type":"audio.done"}"""u8.ToArray();

        protected override bool Hear(JsonElement message)
        {
            var text = message.Text("text");
            switch (message.Text("type"))
            {
                case "error": throw AiFaults.From(message, "xai");
                // Every text says from which second on it is meant: first a guess, then a certain piece, then the whole sentence once more.
                case "transcript.partial": Replace(message.At("start") is { ValueKind: JsonValueKind.Number } from ? from.GetDouble() : 0, text); break;
                // The whole question, always the last message.
                case "transcript.done":
                    if (text.Length > 0) Replace(0, text);
                    return true;
            }
            return false;
        }

        /// <summary>Pieces are about three seconds long, and their beginnings are measured anew each time.</summary>
        private void Replace(double from, string text)
        {
            _parts.RemoveAll(part => part.From > from - 1);
            _parts.Add((from, text));
        }
    }
}
