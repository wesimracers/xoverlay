using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.Google;
using Wsr.Engineer.Ai.XAi;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OtherAiMouthTests
{
    private const string GoogleCall = "https://generativelanguage.googleapis.com/v1beta/interactions?alt=sse", XAiLine = "wss://api.grok.com/v1/tts?";
    private const string Done = """{"interaction":{"status":"completed","usage":{"total_input_tokens":9,"total_output_tokens":50}},"event_type":"interaction.completed"}""";
    private readonly FakeWeb _web = new();
    private readonly OtherAiTill _till = new();

    [Fact]
    public async Task Google_speaks_a_sentence_while_it_is_still_being_made()
    {
        _web.On(GoogleCall, _ => OtherAi.Stream(
            """{"index":0,"step":{"type":"model_output"},"event_type":"step.start"}""", GoogleSound([1, 2, 3]), GoogleSound([4]), GoogleSound([5, 6]), Done, "[DONE]"));

        var pieces = await ListenAsync(new GeminiMouth(_web, new OtherAiKeys(), _till), "Box this lap 🏁. Fuel <only>, 25 °C + 2.", "Kore", "pt-BR");

        // Never half a sample, or everything after it would be noise.
        Assert.All(pieces, piece => Assert.Equal(0, piece.Length % 2));
        Assert.Equal([1, 2, 3, 4, 5, 6], pieces.SelectMany(piece => piece));
        var body = JsonElement.Parse(_web.Calls.Single().Body.Span);
        Assert.Equal("gemini-3.8-flash-lite-tts", body.GetProperty("model").GetString());
        Assert.Equal("Box this lap . Fuel only, 25 °C + 2.", body.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("""{"speech_config":[{"voice":"Kore","language":"pt-BR"}]}""", body.GetProperty("generation_config").GetRawText());
        Assert.Equal([new AiUsage("google", "gemini-3.8-flash-lite-tts", FreshTokens: 9, AudioOutTokens: 50)], _till.Usages);
    }

    [Fact]
    public async Task A_language_Google_does_not_accept_is_left_out_from_then_on()
    {
        _web.On(GoogleCall, 400, """{"error":{"code":"parameter_unknown","message":"Unknown parameter: language"}}""");
        for (var i = 0; i < 2; i++) _web.On(GoogleCall, _ => OtherAi.Stream(GoogleSound([1, 2]), Done));
        var mouth = new GeminiMouth(_web, new OtherAiKeys(), _till);

        Assert.Single(await ListenAsync(mouth, "Box now.", "", "en"));
        Assert.Single(await ListenAsync(mouth, "Box now.", "", "en"));

        Assert.Equal([true, false, false], _web.Calls.Select(call => FakeWeb.BodyOf(call).Contains("en-US", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("""{"interaction":{"status":"failed"},"event_type":"interaction.completed"}""", AiErrorKind.Network)]
    [InlineData("""{"error":{"code":"service_unavailable","message":"Busy."},"event_type":"error"}""", AiErrorKind.Overloaded)]
    [InlineData("", AiErrorKind.Network)]
    public async Task A_sentence_of_Google_that_breaks_off_is_an_error_and_not_a_short_sentence(string end, AiErrorKind kind)
    {
        _web.On(GoogleCall, _ => OtherAi.Stream(GoogleSound([1, 2]), end));

        var error = await Assert.ThrowsAsync<AiException>(() => ListenAsync(new GeminiMouth(_web, new OtherAiKeys(), _till), "Box this lap.", "", "en"));

        Assert.Equal(kind, error.Error.Kind);
        Assert.True(Assert.Single(_till.Usages) is { AudioOutTokens: > 0, Guessed: true });
    }

    [Fact]
    public async Task XAi_speaks_one_sentence_after_the_other_on_the_same_line()
    {
        var line = _web.Live(XAiLine);
        var mouth = new GrokMouth(_web, new OtherAiKeys(), _till);

        var first = ListenAsync(mouth, "Você | tem 2 voltas.", "", "es-419");
        Assert.Equal("""{"type":"text.delta","delta":"Você tem 2 voltas."}""", await line.Sent());
        Assert.Equal("""{"type":"text.done"}""", await line.Sent());
        line.Arrive(XAiSound([1, 2, 3]));
        line.Arrive("""{"type":"something.new"}""");
        line.Arrive(XAiSound([4]));
        line.Arrive("""{"type":"audio.done","trace_id":"a"}""");
        Assert.Equal([1, 2, 3, 4], (await first).SelectMany(piece => piece));
        var second = ListenAsync(mouth, "Box now.", "leo", "es-419");
        await line.Sent();
        await line.Sent();
        line.Arrive(XAiSound([5, 6]));
        line.Arrive("""{"type":"audio.done"}""");
        Assert.Equal([5, 6], (await second).SelectMany(piece => piece));

        Assert.Equal(XAiLine + "language=es-MX&voice=leo&codec=pcm&sample_rate=24000&optimize_streaming_latency=1", line.Address);
        Assert.Contains(new WebHeader("Authorization", "Bearer key-of-xai"), line.Headers);
        Assert.Equal([new AiUsage("xai", "grok-tts", Characters: 18), new AiUsage("xai", "grok-tts", Characters: 8)], _till.Usages);
    }

    [Fact]
    public async Task The_way_is_open_before_the_first_sentence_is_there()
    {
        var line = _web.Live(XAiLine);
        _web.On("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash-lite-tts", 200, "{}");
        var grok = new GrokMouth(_web, new OtherAiKeys(), _till);

        grok.GetReady("eve", "pt-PT");
        new GeminiMouth(_web, new OtherAiKeys(), _till).GetReady("", "pt-BR");

        Assert.Contains("language=pt-PT&voice=eve&", line.Address, StringComparison.Ordinal);
        Assert.Single(_web.Calls);
        Assert.Empty(_till.Usages);
        line.Arrive(XAiSound([1, 2]));
        line.Arrive("""{"type":"audio.done"}""");
        Assert.Single(await ListenAsync(grok, "Fica mais duas voltas.", "eve", "pt-PT"));
        // Without internet nothing happens at all.
        grok.GetReady("leo", "en");
        _till.MaySpend = false;
        Assert.Equal("own_limit", (await Assert.ThrowsAsync<AiException>(() => ListenAsync(grok, "Box now.", "", "en"))).Error.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("""{"type":"error","message":"Session expired."}""")]
    public async Task A_line_that_died_since_the_last_sentence_is_replaced_without_the_driver_noticing(string? lastWord)
    {
        var old = _web.Live(XAiLine);
        var fresh = _web.Live(XAiLine);
        var mouth = new GrokMouth(_web, new OtherAiKeys(), _till);
        old.Arrive(XAiSound([1, 2]));
        old.Arrive("""{"type":"audio.done"}""");
        await ListenAsync(mouth, "Box now.", "", "en");
        if (lastWord is not null) old.Arrive(lastWord);
        old.Close(1006);
        fresh.Arrive(XAiSound([3, 4]));
        fresh.Arrive("""{"type":"audio.done"}""");

        var pieces = await ListenAsync(mouth, "Stay out.", "", "en");

        Assert.Equal([3, 4], pieces.SelectMany(piece => piece));
        Assert.True(old.Disposed);
        Assert.Contains("Stay out.", await fresh.Sent(), StringComparison.Ordinal);
        Assert.Equal(2, _till.Usages.Count);
    }

    [Fact]
    public async Task A_line_that_breaks_in_the_middle_of_a_sentence_is_an_error()
    {
        var line = _web.Live(XAiLine);
        line.Arrive(XAiSound([1, 2]));
        line.Close(1006);

        var error = await Assert.ThrowsAsync<AiException>(() => ListenAsync(new GrokMouth(_web, new OtherAiKeys(), _till), "Box now.", "", "en"));

        Assert.Equal((AiErrorKind.Network, true), (error.Error.Kind, error.Error.Retryable));
        Assert.True(line.Disposed);
    }

    [Fact]
    public async Task An_interrupted_sentence_takes_its_line_with_it()
    {
        var line = _web.Live(XAiLine);
        var next = _web.Live(XAiLine);
        var mouth = new GrokMouth(_web, new OtherAiKeys(), _till);
        line.Arrive(XAiSound([1, 2]));
        using var stop = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in mouth.SpeakAsync("A long story.", "", "", "en", stop.Token)) await stop.CancelAsync();
        });

        // Its rest must not come out in the next sentence.
        Assert.True(line.Disposed);
        next.Arrive(XAiSound([3, 4]));
        next.Arrive("""{"type":"audio.done"}""");
        Assert.Equal([3, 4], (await ListenAsync(mouth, "Box now.", "", "en")).SelectMany(piece => piece));
        Assert.Equal(2, _till.Usages.Count);
    }

    [Fact]
    public async Task A_sentence_interrupted_before_its_first_sound_is_paid_all_the_same()
    {
        _web.Live(XAiLine);

        foreach (var mouth in new ITextToSpeech[] { new GeminiMouth(new Deaf(), new OtherAiKeys(), _till), new GrokMouth(_web, new OtherAiKeys(), _till) })
        {
            using var stop = new CancellationTokenSource(30);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (var _ in mouth.SpeakAsync("Box this lap.", "", "", "en", stop.Token)) { }
            });
        }

        Assert.Equal([("google", true), ("xai", false)], _till.Usages.Select(usage => (usage.Provider, usage.Guessed)));
    }

    [Fact]
    public async Task An_unused_line_closes_by_itself()
    {
        var line = _web.Live(XAiLine);
        line.Arrive("""{"type":"audio.done"}""");

        await ListenAsync(new GrokMouth(_web, new OtherAiKeys(), _till) { Linger = TimeSpan.FromMilliseconds(20) }, "Box now.", "", "en");

        await OtherAi.Until(() => line.Disposed, "the line closes");
    }

    /// <summary>"Off" means no connection, also in the seconds after a sentence.</summary>
    [Fact]
    public async Task A_mouth_that_is_not_needed_any_more_hangs_up_at_once_and_keeps_no_line_after_that()
    {
        var (line, next) = (_web.Live(XAiLine), _web.Live(XAiLine));
        line.Arrive("""{"type":"audio.done"}""");
        next.Arrive("""{"type":"audio.done"}""");
        var mouth = new GrokMouth(_web, new OtherAiKeys(), _till);
        await ListenAsync(mouth, "Box now.", "", "en");
        Assert.False(line.Disposed);
        mouth.Dispose();
        await OtherAi.Until(() => line.Disposed, "the unused line closes");
        await ListenAsync(mouth, "Box now.", "", "en");
        await OtherAi.Until(() => next.Disposed, "the last one too");
    }

    [Theory]
    [InlineData("  <>|*  ")]
    [InlineData("")]
    public async Task Nothing_to_say_costs_nothing(string text)
    {
        Assert.Empty(await ListenAsync(new GeminiMouth(_web, new OtherAiKeys(), _till), text, "", "en"));
        Assert.Empty(await ListenAsync(new GrokMouth(_web, new OtherAiKeys(), _till), text, "", "en"));
        Assert.Empty(_web.Calls);
        Assert.Empty(_till.Usages);
    }

    [Fact]
    public async Task Above_the_drivers_own_limit_nobody_speaks_also_not_on_a_line_that_is_open()
    {
        var line = _web.Live(XAiLine);
        line.Arrive("""{"type":"audio.done"}""");
        var speaking = new GrokMouth(_web, new OtherAiKeys(), _till);
        await ListenAsync(speaking, "Box now.", "", "en");
        _till.MaySpend = false;

        foreach (var mouth in new ITextToSpeech[] { new GeminiMouth(_web, new OtherAiKeys(), _till), speaking })
            Assert.Equal("own_limit", (await Assert.ThrowsAsync<AiException>(() => ListenAsync(mouth, "Box now.", "", "en"))).Error.Code);

        Assert.Empty(_web.Calls);
        Assert.Single(_till.Usages);
    }

    private static string GoogleSound(byte[] pcm) => $$$"""{"index":0,"delta":{"type":"audio","mime_type":"audio/l16","data":"{{{Convert.ToBase64String(pcm)}}}"},"event_type":"step.delta"}""";

    private static string XAiSound(byte[] pcm) => $$"""{"type":"audio.delta","delta":"{{Convert.ToBase64String(pcm)}}"}""";

    private static async Task<List<byte[]>> ListenAsync(ITextToSpeech mouth, string text, string voice, string language)
    {
        var pieces = new List<byte[]>();
        await foreach (var piece in mouth.SpeakAsync(text, "", voice, language, default)) pieces.Add(piece.ToArray());
        return pieces;
    }

    /// <summary>A service that takes the call and says nothing.</summary>
    private sealed class Deaf : IWeb
    {
        public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
        {
            await Task.Delay(Timeout.Infinite, stop);
            throw new InvalidOperationException();
        }

        public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) => throw new NotSupportedException();
    }
}
