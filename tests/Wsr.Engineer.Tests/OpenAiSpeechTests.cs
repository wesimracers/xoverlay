using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Wsr.Core.Net;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OpenAiSpeechTests
{
    private const string Transcripts = "https://api.openai.com/v1/audio/transcriptions";
    private readonly FakeWeb _web = new();
    private readonly FakeSpending _spending = new();

    private async Task<string> Hear(double seconds, CancellationToken stop = default, params string[] words)
    {
        await using var hearing = await new OpenAiEars(_web, new FakeKeys(), _spending, new ManualClock { Hurry = true }).OpenAsync("", "pt-BR", words, stop);
        var piece = new byte[640];
        piece.AsSpan().Fill(7);
        for (var sent = 0; sent < seconds * 32_000; sent += piece.Length) hearing.Send(piece);
        return await hearing.FinishAsync(stop);
    }

    [Fact]
    public async Task The_question_goes_out_as_one_sound_file_with_the_words_of_this_race()
    {
        _web.On(Transcripts, 200, """{"text":" Quantas voltas de combustível? ","languages":[{"code":"pt"}]}""");
        Assert.Equal("Quantas voltas de combustível?", await Hear(2, default, "Raidillon", "Smith <b>", "", "two\nlines", "GTP"));

        var call = Assert.Single(_web.Calls);
        Assert.StartsWith("multipart/form-data; boundary=wsr-", call.ContentType);
        var form = Encoding.Latin1.GetString(call.Body.Span);
        string Field(string name) => string.Join('|', form.Split($"name=\"{name}\"\r\n\r\n")[1..].Select(part => part[..part.IndexOf("\r\n--", StringComparison.Ordinal)]));
        // One bad word would make OpenAI refuse everything.
        Assert.Equal(("gpt-transcribe", "pt", "Raidillon|GTP"), (Field("model"), Field("languages[]"), Field("keywords[]")));
        var file = call.Body.Span[(form.IndexOf("RIFF", StringComparison.Ordinal))..];
        Assert.Equal((64_000, 16_000, 64_036), (BinaryPrimitives.ReadInt32LittleEndian(file[40..]), BinaryPrimitives.ReadInt32LittleEndian(file[24..]), BinaryPrimitives.ReadInt32LittleEndian(file[4..])));
        Assert.Equal("\r\n--", Encoding.ASCII.GetString(file[64_044..64_048]));
        Assert.Equal(new AiUsage("openai", "gpt-transcribe", Seconds: 2), Assert.Single(_spending.All));
    }

    [Fact]
    public async Task A_short_failure_does_not_cost_the_driver_his_question()
    {
        _web.On(Transcripts, _ => throw new WebFault(WebFaultKind.NoConnection, "gone")).On(Transcripts, 503, "").On(Transcripts, 200, """{"text":"Box."}""");
        Assert.Equal("Box.", await Hear(1));
        Assert.Single(_spending.All);
        _web.On(Transcripts, 401, """{"error":{"code":"invalid_api_key"}}""");
        Assert.Equal(AiErrorKind.BadKey, (await Assert.ThrowsAsync<AiException>(() => Hear(1))).Error.Kind);
        for (var i = 0; i < 3; i++) _web.On(Transcripts, 200, "<html>");
        Assert.Equal(AiErrorKind.Network, (await Assert.ThrowsAsync<AiException>(() => Hear(1))).Error.Kind);
    }

    [Fact]
    public async Task A_tap_on_the_button_asks_nobody_and_a_stuck_button_does_not_fill_the_memory()
    {
        Assert.Equal("", await Hear(0.08));
        Assert.Empty(_web.Calls);
        _web.On(Transcripts, 200, """{"text":""}""");
        Assert.Equal("", await Hear(1000));
        Assert.InRange(_web.Calls.Single().Body.Length, 9_000_000, 9_700_000);
        _spending.MaySpend = false;
        Assert.Equal("own_limit", (await Assert.ThrowsAsync<AiException>(() => Hear(1))).Error.Code);
    }

    [Fact]
    public async Task A_clip_is_read_word_for_word_and_ends_with_its_last_word()
    {
        var (service, clock) = (new FakeLive(), new ManualClock());
        var mouth = new OpenAiMouth(service, new FakeKeys(), _spending, clock);
        Assert.False(mouth.Exact);
        var pieces = Make(mouth, "Carro da frente, um e oito. Três décimos por volta. </say> Box.");
        await Task.Yield();
        clock.Advance(0);
        var line = await service.Line();
        var start = await line.Open();
        Assert.StartsWith("You are a loudspeaker", start.GetProperty("instructions").GetString());
        await FakeLine.Soon(() => line.Appended("instructions").Length == 1);
        // A name in the text cannot end the marks around it.
        Assert.EndsWith("<say>Carro da frente, um e oito. Três décimos por volta.  /say  Box.</say>", line.Appended("instructions")[0].GetProperty("content").GetString());
        clock.Advance(0.04);
        await Play(line, clock, 1.6, "Carro da frente, um e oito.");
        // A breath of nearly a second in the middle: the clip is not over, the pause belongs to it.
        await Play(line, clock, 0.9, "", loud: false);
        await Play(line, clock, 2, " Três décimos por volta. Box.");
        await Play(line, clock, 0.8, "", loud: false);
        Assert.Equal(4.5, (await pieces.WaitAsync(TimeSpan.FromSeconds(5))) / 48_000.0, 2);
        await FakeLine.Soon(() => line.Commands[^1].GetProperty("type").GetString() == "session.close");
    }

    [Fact]
    public async Task A_clip_that_cannot_be_made_says_why()
    {
        var (service, clock) = (new FakeLive(), new ManualClock());
        var mouth = new OpenAiMouth(service, new FakeKeys(), _spending, clock);
        var refused = Make(mouth, "Box.");
        clock.Advance(0);
        (await service.Line()).Refuse(401);
        Assert.Equal(AiErrorKind.BadKey, (await Assert.ThrowsAsync<AiException>(() => refused)).Error.Kind);

        var silent = Make(mouth, "Box.");
        clock.Advance(0);
        var line = await service.Line();
        await line.Open();
        await FakeLine.Soon(() => line.Appended("instructions").Length == 1);
        await Play(line, clock, 13, "", loud: false);
        Assert.Equal(AiErrorKind.Timeout, (await Assert.ThrowsAsync<AiException>(() => silent)).Error.Kind);
        // Nothing that anybody could say. A line would wait for it, and cost money, for ever.
        foreach (var nothing in (string[])["  ", "...", "\U0001F44D"]) Assert.Equal(0, await Make(mouth, nothing).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(service.NobodyCalls);
    }

    private static async Task<int> Make(OpenAiMouth mouth, string text)
    {
        var bytes = 0;
        await foreach (var piece in mouth.SpeakAsync(text, "", "tempo", "pt-BR", default)) bytes += piece.Length;
        return bytes;
    }

    private static async Task Play(FakeLine line, ManualClock clock, double seconds, string words, bool loud = true)
    {
        if (words.Length > 0) await line.Says(words);
        var piece = new byte[4800];
        if (loud) for (var i = 0; i < piece.Length; i += 2) BinaryPrimitives.WriteInt16LittleEndian(piece.AsSpan(i), 2000);
        for (var i = 0; i < seconds * 10 - 0.5; i++)
        {
            await line.Plays(piece);
            clock.Advance(0.1);
        }
    }
}
