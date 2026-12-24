using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.Google;
using Wsr.Engineer.Ai.XAi;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OtherAiEarsTests
{
    private const string GoogleLine = "wss://generativelanguage.googleapis.com/ws/", XAiLine = "wss://api.grok.com/v1/stt?";
    /// <summary>A tenth of a second.</summary>
    private static readonly byte[] Sound = new byte[3200];
    private readonly FakeWeb _web = new();
    private readonly OtherAiTill _till = new();

    [Fact]
    public async Task Google_hears_a_question_word_for_word()
    {
        var line = _web.Live(GoogleLine);
        line.Arrive("""{"setupComplete":{}}""");

        await using (var hearing = await GoogleEars().OpenAsync("", "pt-BR", ["undercut", "Interlagos"], default))
        {
            Assert.DoesNotContain("key", line.Address, StringComparison.Ordinal);
            Assert.Contains(new WebHeader("x-goog-api-key", "key-of-google"), line.Headers);
            var setup = JsonElement.Parse(await line.Sent()).GetProperty("setup");
            Assert.Equal("models/gemini-transcribe-live-1", setup.GetProperty("model").GetString());
            Assert.Equal("""{"languageCodes":["pt-BR"],"customVocabulary":["undercut","Interlagos"],"mode":"VERBATIM"}""", setup.GetProperty("inputAudioTranscription").GetRawText());
            Assert.Equal("""{"realtimeInput":{"activityStart":{}}}""", await line.Sent());
            // The microphone gives pieces of any size. Together they leave as a tenth of a second.
            hearing.Send(Sound.AsSpan(0, 1000));
            hearing.Send(Sound.AsSpan(0, 2200));
            Assert.Equal(3200, JsonElement.Parse(await line.Sent()).GetProperty("realtimeInput").GetProperty("audio").GetProperty("data").GetBytesFromBase64().Length);
            line.Arrive("""{"serverContent":{"interimInputTranscription":{"text":"Qual é a"}}}""");
            line.Arrive("""{"serverContent":{"inputTranscription":{"text":"Qual é a diferença"}}}""");
            hearing.Send(Sound.AsSpan(0, 10));

            var text = hearing.FinishAsync(default);

            Assert.Contains("audio", await line.Sent(), StringComparison.Ordinal);
            Assert.Equal("""{"realtimeInput":{"activityEnd":{}}}""", await line.Sent());
            Assert.False(text.IsCompleted);
            line.Arrive("not json");
            line.Arrive("""{"serverContent":{"inputTranscription":{"text":" para o Muñoz?"}}}""");
            line.Arrive("""{"serverContent":{"turnComplete":true}}""");
            Assert.Equal("Qual é a diferença para o Muñoz?", await text);
        }
        Assert.True(line.Disposed);
        Assert.Equal([new AiUsage("google", "gemini-transcribe-live-1", Seconds: 3210 / 32_000.0)], _till.Usages);
    }

    [Theory]
    [InlineData("""{"interimInputTranscription":{"text":"Can I make it"}}""", """{"generationComplete":true}""", """{"turnComplete":true}""", """{"inputTranscription":{"text":"Can I make it to the end?"}}""")]
    [InlineData("""{"interimInputTranscription":{"text":"Can I make it"}}""", """{"inputTranscription":{"text":"Can I make it to the end?"}}""", """{"generationComplete":true}""")]
    [InlineData("""{"generationComplete":true}""", """{"inputTranscription":{"text":"Can I make it to the end?"}}""", """{"turnComplete":true}""")]
    public async Task The_last_words_may_come_after_Google_has_said_that_it_is_done(params string[] messages)
    {
        var line = _web.Live(GoogleLine);
        line.Arrive("""{"setupComplete":{}}""");
        await using var hearing = await GoogleEars(patience: 600).OpenAsync("", "en", [], default);
        hearing.Send(Sound);
        var text = hearing.FinishAsync(default);
        for (var i = 0; i < 4; i++) await line.Sent();

        foreach (var message in messages)
        {
            line.Arrive($$"""{"serverContent":{{message}}}""");
            await Task.Delay(10);
        }

        Assert.Equal("Can I make it to the end?", await text);
    }

    [Fact]
    public async Task XAi_hears_a_question_with_a_long_pause_in_it()
    {
        var line = _web.Live(XAiLine);
        line.Arrive("""{"type":"transcript.created"}""");

        await using (var hearing = await XAiEars().OpenAsync("", "es-419", ["box box", new string('x', 51)], default))
        {
            Assert.Equal(XAiLine + "sample_rate=16000&encoding=pcm&interim_results=true&endpointing=5000&language=es&keyterm=box%20box", line.Address);
            Assert.Contains(new WebHeader("Authorization", "Bearer key-of-xai"), line.Headers);
            hearing.Send(Sound);
            hearing.Send(Sound);
            var text = hearing.FinishAsync(default);
            Assert.Equal(("[3200 bytes]", "[3200 bytes]", """{"type":"audio.done"}"""), (await line.Sent(), await line.Sent(), await line.Sent()));
            line.Arrive("""{"type":"transcript.partial","text":"¿Cuánto","is_final":false,"speech_final":false,"start":0.0,"duration":0.5}""");
            line.Arrive("""{"type":"transcript.done","text":"¿Cuánto falta para la parada?","duration":7.1}""");
            Assert.Equal("¿Cuánto falta para la parada?", await text);
        }
        Assert.Equal([new AiUsage("xai", "grok-stt", Seconds: 0.2)], _till.Usages);
    }

    [Fact]
    public async Task Names_with_any_letters_do_not_make_the_engineer_deaf()
    {
        string[] names = ["Łukasz Żółć", "山田 太郎", "", "\ud83d", "🏁", "J.\u202EP. O'Neil-\r\nMüller | <b>"];
        var google = _web.Live(GoogleLine);
        google.Arrive("""{"setupComplete":{}}""");
        var xai = _web.Live(XAiLine);
        xai.Arrive("""{"type":"transcript.created"}""");

        await using var first = await GoogleEars().OpenAsync("", "en", names, default);
        await using var second = await XAiEars().OpenAsync("", "en", names, default);

        Assert.Contains("""
            "customVocabulary":["Łukasz Żółć","山田 太郎","J.P. O'Neil- Müller b"]
            """, await google.Sent(), StringComparison.Ordinal);
        Assert.EndsWith("&keyterm=%C5%81ukasz%20%C5%BB%C3%B3%C5%82%C4%87&keyterm=%E5%B1%B1%E7%94%B0%20%E5%A4%AA%E9%83%8E&keyterm=J.P.%20O%27Neil-%20M%C3%BCller%20b", xai.Address, StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_the_last_word_does_not_come_the_best_text_so_far_has_to_do()
    {
        var line = _web.Live(XAiLine);
        line.Arrive("""{"type":"transcript.created"}""");
        await using var hearing = await XAiEars(patience: 0.05).OpenAsync("", "en", [], default);
        hearing.Send(Sound);
        // Guesses, a certain piece, the whole sentence, and a second sentence after a pause.
        line.Arrive("""{"type":"transcript.partial","text":"what's","is_final":false,"speech_final":false,"start":0.0}""");
        line.Arrive("""{"type":"transcript.partial","text":"what's the","is_final":true,"speech_final":false,"start":0.0}""");
        line.Arrive("""{"type":"transcript.partial","text":"cap","is_final":false,"speech_final":false,"start":3.0}""");
        line.Arrive("""{"type":"transcript.partial","text":"What's the gap","is_final":true,"speech_final":true,"start":0.24}""");
        line.Arrive("""{"type":"transcript.partial","text":"to the car","is_final":false,"speech_final":false,"start":9.5}""");
        line.Arrive("""{"type":"transcript.partial","text":"to the car ahead?","is_final":false,"speech_final":false,"start":9.5}""");
        await Task.Delay(50);

        Assert.Equal("What's the gap to the car ahead?", await hearing.FinishAsync(default));
    }

    [Fact]
    public async Task A_first_text_that_comes_late_is_worth_waiting_for()
    {
        var line = _web.Live(GoogleLine);
        line.Arrive("""{"setupComplete":{}}""");
        await using var hearing = await GoogleEars(patience: 0.2).OpenAsync("", "en", [], default);
        hearing.Send(Sound);
        var text = hearing.FinishAsync(default);
        await Task.Delay(300);
        line.Arrive("""{"serverContent":{"inputTranscription":{"text":"Fuel?"},"turnComplete":true}}""");

        Assert.Equal("Fuel?", await text);
    }

    [Fact]
    public async Task A_language_Google_does_not_know_is_left_out_from_then_on()
    {
        var refused = _web.Live(GoogleLine);
        var second = _web.Live(GoogleLine);
        var third = _web.Live(GoogleLine);
        refused.Close(1007, "Request contains an invalid argument.");
        second.Arrive("""{"setupComplete":{}}""");
        third.Arrive("""{"setupComplete":{}}""");
        var ears = GoogleEars();

        await (await ears.OpenAsync("", "es-419", [], default)).DisposeAsync();
        await (await ears.OpenAsync("", "es-419", [], default)).DisposeAsync();

        Assert.True(refused.Disposed);
        Assert.Contains("\"languageCodes\":[\"es-419\"]", await refused.Sent(), StringComparison.Ordinal);
        Assert.Contains("\"languageCodes\":[]", await second.Sent(), StringComparison.Ordinal);
        Assert.Contains("\"languageCodes\":[]", await third.Sent(), StringComparison.Ordinal);
        Assert.Empty(_till.Usages);
    }

    [Theory]
    [InlineData(1007, "API key not valid. Please pass a valid API key.", AiErrorKind.BadKey)]
    [InlineData(1008, "models/gemini-ears-9 is not found for API version v1beta", AiErrorKind.BadRequest)]
    [InlineData(1008, "", AiErrorKind.BadKey)]
    [InlineData(1011, "You exceeded your current quota, please check your plan and billing details.", AiErrorKind.LimitReached)]
    [InlineData(1011, "Internal error encountered.", AiErrorKind.Overloaded)]
    [InlineData(1006, "", AiErrorKind.Network)]
    public async Task A_line_that_Google_closes_says_why(int code, string reason, AiErrorKind kind)
    {
        for (var i = 0; i < 2; i++) _web.Live(GoogleLine).Close(code, reason);

        var error = await Assert.ThrowsAsync<AiException>(() => GoogleEars().OpenAsync("gemini-ears-9", "en", [], default));

        Assert.Equal(kind, error.Error.Kind);
        Assert.DoesNotContain(reason.Length > 0 ? reason : "-", error.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_line_that_breaks_while_the_driver_talks_is_an_error_and_is_paid_only_once()
    {
        var line = _web.Live(XAiLine);
        line.Arrive("""{"type":"transcript.created"}""");
        var hearing = await XAiEars().OpenAsync("", "en", [], default);
        hearing.Send(Sound);
        await line.Sent();
        line.Close(1006);

        var error = await Assert.ThrowsAsync<AiException>(() => hearing.FinishAsync(default));
        await hearing.DisposeAsync();
        await hearing.DisposeAsync();
        hearing.Send(Sound);

        Assert.Equal((AiErrorKind.Network, true), (error.Error.Kind, error.Error.Retryable));
        Assert.Single(_till.Usages);
    }

    [Fact]
    public async Task A_question_thrown_away_ends_at_once()
    {
        var line = _web.Live(GoogleLine);
        line.Arrive("""{"setupComplete":{}}""");
        var hearing = await GoogleEars().OpenAsync("", "en", [], default);
        hearing.Send(Sound);
        using var stop = new CancellationTokenSource();
        var text = hearing.FinishAsync(stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => text);
        await hearing.DisposeAsync();
        Assert.True(line.Disposed);
    }

    [Fact]
    public async Task A_microphone_that_gives_no_sound_is_noticed_at_once_and_costs_nothing()
    {
        var line = _web.Live(GoogleLine);
        line.Arrive("""{"setupComplete":{}}""");
        await using (var hearing = await GoogleEars(patience: 600).OpenAsync("", "en", [], default))
            Assert.Equal("", await hearing.FinishAsync(default));
        Assert.Empty(_till.Usages);
    }

    [Fact]
    public async Task The_reason_of_the_other_side_counts_more_than_that_nothing_can_be_sent_any_more()
    {
        await using var hearing = await new GeminiEars(new BadLine(refuse: 0), new OtherAiKeys(), _till).OpenAsync("", "en", [], default);
        hearing.Send(Sound);

        var error = await Assert.ThrowsAsync<AiException>(() => hearing.FinishAsync(default));

        Assert.Equal((AiErrorKind.LimitReached, false), (error.Error.Kind, error.Error.Retryable));
    }

    [Theory]
    [InlineData(400, "", AiErrorKind.BadKey)]
    [InlineData(401, "", AiErrorKind.BadKey)]
    [InlineData(403, """{"code":"The caller does not have permission","error":"Your team has used all available credits."}""", AiErrorKind.NoCredit)]
    [InlineData(429, "", AiErrorKind.RateLimited)]
    public async Task A_line_that_XAi_refuses_says_why(int status, string answer, AiErrorKind kind)
    {
        var error = await Assert.ThrowsAsync<AiException>(() => new GrokEars(new BadLine(status, answer), new OtherAiKeys(), _till).OpenAsync("", "en", [], default));

        Assert.Equal(kind, error.Error.Kind);
    }

    private GeminiEars GoogleEars(double patience = 5) => new(_web, new OtherAiKeys(), _till) { Patience = TimeSpan.FromSeconds(patience) };

    private GrokEars XAiEars(double patience = 5) => new(_web, new OtherAiKeys(), _till) { Patience = TimeSpan.FromSeconds(patience) };

    /// <summary>A line that is refused, or one that is closed as soon as the first sound comes.</summary>
    private sealed class BadLine(int refuse, string answer = "") : IWeb, ILiveSocket
    {
        private int _received;

        public int CloseCode => 1011;
        public string CloseReason => "You exceeded your current quota, please check your plan and billing details.";

        public Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop) => throw new NotSupportedException();

        public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) =>
            refuse > 0 ? throw new WebFault(WebFaultKind.Refused, "refused", refuse) { Answer = answer } : Task.FromResult<ILiveSocket>(this);

        public ValueTask SendAsync(ReadOnlyMemory<byte> data, bool binary, CancellationToken stop) =>
            data.Length > 2000 ? throw new WebFault(WebFaultKind.Closed, "closed") : default;

        public ValueTask<LiveMessage> ReceiveAsync(CancellationToken stop) =>
            new(_received++ == 0 ? new LiveMessage(LiveMessageKind.Text, """{"setupComplete":{}}"""u8.ToArray()) : new LiveMessage(LiveMessageKind.Closed, default));

        public ValueTask DisposeAsync() => default;
    }
}
