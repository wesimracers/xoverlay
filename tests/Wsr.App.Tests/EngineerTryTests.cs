using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Wsr.App.Tools;
using Wsr.App.Windows;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Proof;
using Wsr.Tests;

namespace Wsr.App.Tests;

/// <summary>The engineer on trial from a command line, "--talk" and "--hear", as far as Windows has a part in it. What he is asked and what is made of it: TrialTests.</summary>
public sealed class EngineerTryTests : WithFolder
{
    private string Own => Path.Combine(_folder, "own");
    private string Result => Path.Combine(_folder, "result");

    [Fact]
    public void The_way_to_the_AI_stays_open_until_the_last_question_and_what_it_got_to_see_is_kept()
    {
        Directory.CreateDirectory(Own);
        File.WriteAllText(Path.Combine(Own, "settings.json"), """{"engineer":{"on":true,"deepBrain":{"provider":"anthropic","model":"claude-sonnet-5-6"}}}""");
        new SecretStore(Own).Write("anthropic", "sk-invented-0123456789");
        var line = new Line();

        // Every answer costs a cent and a half, so there is no room for a second one.
        Assert.Equal(1, EngineerTry.Talk(Result, Own, ["cents=2,5", "--data", Own], () => line));

        Assert.Equal((1, true), (line.Asked, line.IsClosed));
        var page = File.ReadAllText(Path.Combine(Result, "result.md"));
        Assert.Contains("1 answered by the AI", page, StringComparison.Ordinal);
        Assert.Contains("> Stay calm and keep your rhythm.", page, StringComparison.Ordinal);
        Assert.Contains("One more could cost more than is left of the 2.5 cents.", File.ReadAllText(Path.Combine(Result, "progress.txt")), StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(Path.Combine(Result, "debug"), "ai.txt", SearchOption.AllDirectories));
        foreach (var file in Directory.GetFiles(Result, "*", SearchOption.AllDirectories)) Assert.DoesNotContain("0123456789", File.ReadAllText(file), StringComparison.Ordinal);
    }

    /// <summary>The same questions with less thinking show what is quick enough and still good. Nothing of it stays in his settings.</summary>
    [Theory]
    [InlineData("effort=low thinking=little", "claude-sonnet-5-6, effort low, with little thinking", true)]
    [InlineData("thinking=automatic effort=High", "claude-sonnet-5-6, effort high", false)]
    public void He_can_be_asked_with_less_thinking_than_is_set(string how, string shown, bool hurries)
    {
        Directory.CreateDirectory(Own);
        var saved = Path.Combine(Own, "settings.json");
        File.WriteAllText(saved, """{"engineer":{"on":true,"deepBrain":{"provider":"anthropic","model":"claude-sonnet-5-6"}}}""");
        var before = File.ReadAllText(saved);
        new SecretStore(Own).Write("anthropic", "sk-invented-0123456789");

        EngineerTry.Talk(Result, Own, ["cents=2,5", .. how.Split(' '), "--data", Own], () => new Line());

        var page = File.ReadAllText(Path.Combine(Result, "result.md"));
        Assert.Contains(shown, page, StringComparison.Ordinal);
        Assert.Equal(hurries, page.Contains("little thinking", StringComparison.Ordinal));
        Assert.Equal(before, File.ReadAllText(saved));
    }

    /// <summary>His limit has ended the trial before the last scene: it can be asked alone, and he does not pay for the others twice.</summary>
    [Fact]
    public void The_questions_of_one_scene_can_be_asked_alone()
    {
        Directory.CreateDirectory(Own);
        File.WriteAllText(Path.Combine(Own, "settings.json"), """{"engineer":{"on":true,"deepBrain":{"provider":"anthropic","model":"claude-sonnet-5-6"}}}""");
        new SecretStore(Own).Write("anthropic", "sk-invented-0123456789");
        EngineerTry.Talk(Result, Own, ["cents=2,5", "only=setup", "--data", Own], () => new Line());
        var page = File.ReadAllText(Path.Combine(Result, "result.md"));
        Assert.Contains("**1. It pushes in the slow corners. What do we change?**", page, StringComparison.Ordinal);
        Assert.DoesNotContain("Gap ahead?", page, StringComparison.Ordinal);

        var line = new Line();
        Assert.Equal(1, EngineerTry.Talk(Path.Combine(Result, "other"), Own, ["only=zebra"], () => line));
        Assert.Equal(0, line.Asked);
        Assert.Contains("there is no scene \"zebra\". There are Race, Practice, Setup.", File.ReadAllText(Path.Combine(Result, "other", "progress.txt")), StringComparison.Ordinal);
    }

    [Fact]
    public void Another_AI_that_answers_while_he_drives_is_asked_with_less_thinking_too()
    {
        var engineer = new EngineerSettings();
        Assert.True(EngineerTry.Changes(engineer, "effort=high") && EngineerTry.Changes(engineer, "thinking=little"));
        Assert.All([engineer.DeepBrain, engineer.QuickBrain], brain => Assert.Equal((Effort.High, true), (brain.Effort, brain.Still)));
    }

    [Theory]
    [InlineData("cents=abc")]
    [InlineData("cents=-5")]
    [InlineData("cent=50")]
    [InlineData("50")]
    [InlineData("effort=2")]
    [InlineData("thinking=lots")]
    public void Whoever_names_a_limit_that_nobody_understands_is_asked_nothing_and_pays_nothing(string limit)
    {
        var line = new Line();
        Assert.Equal(1, EngineerTry.Talk(Result, Own, [limit], () => line));
        Assert.Equal(0, line.Asked);
        Assert.Contains($"Nothing was asked: \"{limit}\"", File.ReadAllText(Path.Combine(Result, "progress.txt")), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(Result, "result.md")));
    }

    [Fact]
    public void A_folder_that_cannot_be_written_is_told_and_nothing_crashes()
    {
        Assert.Equal(2, EngineerTry.Talk(Path.Combine(RefusingDisk(), "result"), Own, [], () => new Line()));
        Assert.Equal(2, EngineerTry.Hear(RefusingDisk(), Own));
    }

    [Fact]
    public async Task A_sound_that_is_closed_to_him_does_not_keep_him_from_the_next_one()
    {
        foreach (var name in (string[])["1", "2"]) File.WriteAllBytes(Path.Combine(_folder, name + ".wav"), Wav.Write(new short[8000], 16_000));
        var closed = new FileInfo(Path.Combine(_folder, "1.wav"));
        var rights = closed.GetAccessControl();
        rights.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ReadData, AccessControlType.Deny));
        closed.SetAccessControl(rights);
        List<string> told = [];

        Assert.True(await HearTrial.RunAsync(_folder, new EngineerSettings(), new Chosen<ISpeechToText>(new Hearing(), "", ""), told.Add, CancellationToken.None));

        Assert.Equal(["1 of 2: 1 -> This file cannot be opened. Another program holds it, or it is closed to you.", "2 of 2: 2 -> How is my fuel?"], told);
    }

    private sealed class Hearing : ISpeechToText, ISpeechToTextSession
    {
        public string Provider => "pc";
        public int SampleRate => 16_000;
        public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) => Task.FromResult<ISpeechToTextSession>(this);
        public void Send(ReadOnlySpan<byte> pcm)
        {
        }

        public Task<string> FinishAsync(CancellationToken stop) => Task.FromResult("How is my fuel?");
        public ValueTask DisposeAsync() => default;
    }

    /// <summary>The internet with Claude at its end. Nobody answers any more once it is closed.</summary>
    private sealed class Line : IWeb, IDisposable
    {
        public int Asked { get; private set; }
        public bool IsClosed { get; private set; }

        public async Task<WebAnswer> SendAsync(WebCall call, CancellationToken stop)
        {
            await Task.Delay(50, stop);
            ObjectDisposedException.ThrowIf(IsClosed, this);
            if (!FakeWeb.BodyOf(call).Contains("\"stream\":true", StringComparison.Ordinal)) return FakeWeb.Reply(200, """{"usage":{"input_tokens":0,"output_tokens":0}}""");
            Asked++;
            var answer = new StringBuilder();
            foreach (var entry in (string[])
            [
                """{"type":"message_start","message":{"usage":{"input_tokens":0,"output_tokens":1}}}""",
                """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""",
                """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Stay calm and keep your rhythm."}}""",
                """{"type":"content_block_stop","index":0}""",
                """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":1500}}""",
                """{"type":"message_stop"}""",
            ]) answer.Append("data: ").Append(entry).Append("\n\n");
            return FakeWeb.Reply(200, answer.ToString());
        }

        public Task<ILiveSocket> ConnectAsync(string address, IReadOnlyList<WebHeader> headers, CancellationToken stop) => throw new WebFault(WebFaultKind.NoConnection, "There is none.");
        public void Dispose() => IsClosed = true;
    }
}
