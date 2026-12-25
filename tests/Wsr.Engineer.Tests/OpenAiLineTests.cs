using Wsr.Core.Net;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OpenAiLineTests
{
    /// <summary>On a slow connection words wait on this PC after they were spoken. Nobody can have understood them yet, so the question is not complete.</summary>
    [Fact]
    public async Task The_line_knows_whether_the_drivers_words_have_left_the_PC()
    {
        var service = new FakeLive();
        var opening = LiveLine.OpenAsync(service, new WebHeader("Authorization", "Bearer key"), """{"type":"session.start","session":{}}"""u8.ToArray(), "gpt-live", new FakeSpending(), new FakeTime(), default);
        var far = await service.Line();
        var opened = far.Open();
        var line = await opening;
        line.Listen(_ => { });
        await opened;

        var jam = far.Jam = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        line.Hear(new byte[960]);
        line.HearSilence();
        Assert.False(line.HasSentAll);
        await Task.Delay(20);
        Assert.False(line.HasSentAll);

        far.Jam = null;
        jam.SetResult();
        await FakeLine.Soon(() => line.HasSentAll);
        line.Close();
    }
}
