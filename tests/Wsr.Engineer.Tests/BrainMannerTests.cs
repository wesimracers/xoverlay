using System.Text.Json;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>
/// The driver chooses the model, how hard it thinks, whether it thinks at all, and how fast. Whatever he chooses: nothing is asked for that the service
/// refuses, and what it refuses all the same ends in an answer and not in silence.
/// </summary>
public sealed class BrainMannerTests
{
    private const string Claude = "https://api.anthropic.com/v1/messages";
    private static readonly string[] Yes =
    [
        """{"type":"message_start","message":{"usage":{"input_tokens":1000,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":1}}}""",
        """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Yes."}}""",
        """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":100}}""", """{"type":"message_stop"}""",
    ];
    private readonly FakeWeb _web = new();
    private readonly FakeSpending _till = new();

    /// <summary>So many good answers.</summary>
    private void Answers(int count)
    {
        for (var i = 0; i < count; i++) _web.On(Claude, _ => OtherAi.Stream(Yes));
    }

    private JsonElement Sent(int call) => JsonElement.Parse(_web.Calls.ElementAt(call).Body.Span);

    private static BrainRequest Ask(string model, Manner manner, bool isWaitedFor = true) => OtherAi.Ask(model, [new DriverSaid("Can I catch him?")], manner) with { IsWaitedFor = isWaitedFor };

    /// <summary>What Claude answers with an error: thinking switched off where it cannot be, a speed the model does not have, and thinking off at the highest efforts.</summary>
    [Fact]
    public async Task Claude_is_never_asked_for_what_a_model_does_not_know()
    {
        var brain = OtherAi.Brain("anthropic", _web, _till);
        var asked = 0;
        foreach (var model in (string[])[.. brain.Recommended(quick: false), "claude-opus-5-5", "claude-sonnet-5-5", "claude-opus-5", "claude-opus-4-8", "claude-of-next-year"])
            foreach (var effort in Enum.GetValues<Effort>())
                foreach (var (still, fast) in new[] { (false, false), (true, false), (false, true), (true, true) })
                {
                    Answers(1);
                    Assert.Equal("Yes.", (await brain.RunAsync(Ask(model, new Manner(effort, still, fast)))).Text);
                    var body = Sent(asked++);
                    var (thinks, level) = (body.GetProperty("thinking").GetProperty("type").GetString(), body.GetProperty("output_config").GetProperty("effort").GetString());
                    var mayBeOff = model switch { "claude-haiku-5-5" or "claude-opus-5" => "disabled", "claude-opus-4-8" => "disabled", "claude-sonnet-5-5" => "between_tools", _ => "" };
                    Assert.True(thinks == "adaptive" || (still && thinks == mayBeOff && (level is "low" or "medium" or "high" || model == "claude-opus-4-8")), $"{model} {effort} {still}: {thinks} at {level}");
                    Assert.Equal(fast && model is "claude-fable-5-2" or "claude-opus-5-5", body.TryGetProperty("speed", out _));
                    if (model == "claude-of-next-year") Assert.Contains(level, new[] { "low", "medium", "high" });
                }
    }

    /// <summary>Sonnet 5.6 thinks for seconds before its first word, and that cannot be switched off. Then words have to do, at the end of the rules and only on his wish.</summary>
    /// <param name="isWaitedFor">"He drives and waits for your voice" is wrong for the summary of a race and for a page that the workshop makes. There it may think.</param>
    [Theory]
    [InlineData("claude-sonnet-5-6", true, true, true)]
    [InlineData("claude-opus-5-6", true, true, true)]
    [InlineData("claude-sonnet-5-6", true, false, false)]
    [InlineData("claude-sonnet-5-6", false, true, false)]
    [InlineData("claude-haiku-5-5", true, true, false)]
    public async Task A_model_that_always_thinks_is_asked_to_keep_it_short(string model, bool still, bool isWaitedFor, bool isAsked)
    {
        Answers(1);
        await OtherAi.Brain("anthropic", _web, _till).RunAsync(Ask(model, new Manner(Effort.Low, still), isWaitedFor));
        var body = Sent(0);
        Assert.Equal(isAsked, body.GetProperty("system").EnumerateArray().Last().GetProperty("text").GetString()!.TrimEnd().EndsWith("look up before you reply.", StringComparison.Ordinal));
        Assert.Equal(model == "claude-haiku-5-5" ? "disabled" : "adaptive", body.GetProperty("thinking").GetProperty("type").GetString());
    }

    /// <summary>The app is older than the model, or the service has changed its mind.</summary>
    [Fact]
    public async Task What_a_service_refuses_is_asked_once_more_without_it_and_then_left_out()
    {
        _web.On(Claude, 400, """{"type":"error","error":{"type":"invalid_request_error","message":"thinking.type: this model does not know it"}}""");
        Answers(2);
        var brain = OtherAi.Brain("anthropic", _web, _till);
        Assert.Equal("Yes.", (await brain.RunAsync(Ask("claude-sonnet-5-6", Manner.Usual))).Text);
        Assert.Equal("Yes.", (await brain.RunAsync(Ask("claude-sonnet-5-6", Manner.Usual))).Text);
        Assert.Equal([true, false, false], Enumerable.Range(0, 3).Select(call => Sent(call).TryGetProperty("thinking", out _)));
        Assert.Equal(3, _web.Calls.Count);
    }

    /// <summary>What was refused lay somewhere else: his choice must not be gone for the rest of the evening because of it.</summary>
    [Fact]
    public async Task A_refusal_for_another_reason_takes_none_of_his_wishes_away()
    {
        for (var i = 0; i < 2; i++) _web.On(Claude, 400, """{"type":"error","error":{"type":"invalid_request_error","message":"messages.3.content.0: something else"}}""");
        Answers(1);
        var brain = OtherAi.Brain("anthropic", _web, _till);
        await Assert.ThrowsAsync<AiException>(() => brain.RunAsync(Ask("claude-sonnet-5-6", new Manner(Effort.High))));
        await brain.RunAsync(Ask("claude-sonnet-5-6", new Manner(Effort.High)));
        Assert.Equal("high", Sent(2).GetProperty("output_config").GetProperty("effort").GetString());
    }

    /// <summary>Models go, and some never come to an account. That is no reason to ask the same once more without his wishes.</summary>
    [Theory]
    [InlineData("anthropic", 404, """{"type":"error","error":{"type":"not_found_error","message":"model: some-model"}}""")]
    [InlineData("google", 404, """{"error":{"code":"not_found","message":"models/some-model is not found"}}""")]
    [InlineData("xai", 404, """{"code":"Some requested entity was not found","error":"The model some-model does not exist or your team does not have access to it."}""")]
    [InlineData("xai", 404, "")]
    public async Task A_model_that_is_gone_is_known_as_such(string service, int status, string answer)
    {
        _web.On("https://", status, answer);
        var fault = (await Assert.ThrowsAsync<AiException>(() => OtherAi.Brain(service, _web, _till).RunAsync(Ask("some-model", Manner.Usual)))).Error;
        Assert.Equal((AiErrorKind.BadRequest, true, false), (fault.Kind, fault.NoModel, fault.Retryable));
        Assert.EndsWith("does not have this model, or not any more. Choose another one on the engineer page.", fault.Message, StringComparison.Ordinal);
        Assert.Single(_web.Calls);
    }

    [Fact]
    public async Task When_the_fast_machines_are_full_he_goes_on_with_the_others_and_pays_no_more_for_them()
    {
        Answers(1);
        var brain = OtherAi.Brain("anthropic", _web, _till);
        await brain.RunAsync(Ask("claude-opus-5-5", new Manner(Effort.Medium, Fast: true)));
        _web.On(Claude, 429, """{"type":"error","error":{"type":"rate_limit_error","message":"fast mode"}}""");
        Answers(2);
        await brain.RunAsync(Ask("claude-opus-5-5", new Manner(Effort.Medium, Fast: true)));
        await brain.RunAsync(Ask("claude-opus-5-5", new Manner(Effort.Medium, Fast: true)));
        Assert.Equal([true, true, false, false], Enumerable.Range(0, 4).Select(call => Sent(call).TryGetProperty("speed", out _)));
        Assert.Equal([true, false, false], _till.All.Select(usage => usage.Fast));
        var (fast, usual) = (PriceList.CostOf(_till.All.First(), new DateOnly(2026, 12, 20)).Usd, PriceList.CostOf(_till.All.ElementAt(1), new DateOnly(2026, 12, 20)).Usd);
        Assert.Equal(2 * usual, fast);
    }

    /// <summary>Rules, look-ups, what seldom changes and the talk come again with the next question and cost a tenth then. The race of this moment does not: keeping it would only cost.</summary>
    [Fact]
    public async Task What_comes_again_is_kept_by_the_service_and_the_race_of_now_is_not()
    {
        Answers(2);
        BrainItem[] talk = [new DriverSaid("Fuel?"), new EngineerSaid("Eleven laps.")];
        var request = OtherAi.Ask("claude-sonnet-5-6", [.. talk, new RaceFacts("""{"ahead":{"gap_s":1.2}}"""), new DriverSaid("Can I catch him?")], Manner.Usual) with { Background = """{"track":{"name":"Spa"}}""", Lasting = talk.Length };
        var brain = OtherAi.Brain("anthropic", _web, _till);
        // While he still talks, everything before his question is read in: the same letters up to the last mark, or nothing of it is found again.
        await brain.WarmUpAsync(request with { History = talk }, default);
        await brain.RunAsync(request);
        var (warm, body) = (Sent(0), Sent(1));
        var before = body.GetRawText()[..body.GetRawText().LastIndexOf("\"cache_control\"", StringComparison.Ordinal)];
        Assert.Contains(before[before.IndexOf("\"messages\"", StringComparison.Ordinal)..], warm.GetRawText(), StringComparison.Ordinal);
        Assert.False(body.TryGetProperty("cache_control", out _));
        var parts = body.GetProperty("messages").EnumerateArray().SelectMany(message => message.GetProperty("content").EnumerateArray()).ToList();
        Assert.Equal(["Spa", "Eleven laps."], parts.Where(part => part.TryGetProperty("cache_control", out _)).Select(part => part.GetRawText().Contains("Spa", StringComparison.Ordinal) ? "Spa" : part.GetProperty("text").GetString()));
        Assert.Contains("gap_s", parts[^1].GetRawText(), StringComparison.Ordinal);
        // Claude takes four marks and no more.
        Assert.InRange(body.GetRawText().Split("\"cache_control\"").Length - 1, 3, 4);
    }
}
