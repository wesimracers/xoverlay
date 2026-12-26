using System.Runtime.InteropServices;
using System.Text;
using Wsr.Core.Doctor;
using Wsr.Core.Race;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Talk;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What the switch "Debug" keeps of a talk: a stranger reads what was said, hears it, and sees why it went as it did.</summary>
public sealed class DebugTalkTests : WithFolder
{
    private const string Hard = "Can we make it to the end without another stop?", Fuel = "Fuel for eleven and a half laps.";

    private string Root => Path.Combine(_folder, "debug");

    private DebugBook On(TimeProvider clock)
    {
        var book = new DebugBook(Root, RunAtOnce.Instance, clock);
        book.Set(true, 5000);
        return book;
    }

    private TalkStage Stage() => new(prepare: stage => stage.Book = On(stage.Clock));

    private string Place => Assert.Single(Directory.GetDirectories(Root));

    /// <summary>The lines without their time.</summary>
    private string[] Talk => [.. File.ReadAllLines(Path.Combine(Place, "talk.txt")).Select(line => line[19..])];

    // ---- the talk ----

    [Fact]
    public void Every_press_is_there_as_a_sound_and_everything_that_was_said_as_one_text()
    {
        var stage = Stage();
        stage.Ask(Hard).UntilSilent();
        stage.Ask("And where are we?").Until(() => stage.Speaker.Words.Count > 9, "some words of the answer").Down("Thanks.");
        stage.Radio.Direct = (_, _) => true;
        stage.Run(0.8).Up();
        stage.UntilSilent();
        stage.Ask("", held: 0.1).Run(2);
        stage.Ask("The rear steps out in the slow corners.").UntilSilent();

        Assert.Equal(
        [
            $"YOU        {Hard}  [not one of the sentences he knows, so the AI is asked; heard by stage; voice/001_180001.wav, 0.9 s]",
            $"HE         {Fuel}  [answer of the AI, began after 1.5 s]",
            "YOU        And where are we?  [question position; heard by stage; voice/002_180006.wav, 0.9 s]",
            $"HE         Fuel for ...  [answer of the AI, began after 1.5 s, cut off: \"{Fuel}\"]",
            "YOU        Thanks.  [noted; heard by stage; voice/003_180009.wav, 0.7 s]",
            "YOU        (a short tap)",
            "YOU        The rear steps out in the slow corners.  [how his car feels; heard by stage; voice/004_180013.wav, 0.9 s]",
        ], Talk);
        // All that the microphone has heard, as a file that every program plays.
        var (sound, rate) = Wav.Read(File.ReadAllBytes(Path.Combine(Place, "voice", "001_180001.wav")));
        Assert.Equal(24_000, rate);
        Assert.InRange(sound.Length / 2.0 / rate, 0.9, 1.0);
    }

    /// <summary>"I asked him, and he said that he does not know": the AI knew something, and it was wrong.</summary>
    [Fact]
    public void What_the_check_did_not_let_through_is_there_with_the_reason()
    {
        var stage = Stage();
        stage.Brain.Answers = _ => ["You are nineteen seconds behind him."];
        stage.Ask(Hard).UntilSilent();
        // A wrong number is put right.
        Assert.Matches("^PUT RIGHT  You are nineteen seconds behind him\\.  \\[answer of the AI, spoken as \".*\": .*nineteen.*\\]$", Assert.Single(Talk, line => line.StartsWith("PUT RIGHT", StringComparison.Ordinal)));
        // Everything else he gets one chance to say better.
        stage.Brain.Answers = _ => ["You are leading the race."];
        stage.Ask(Hard).UntilSilent();
        var held = Talk.Where(line => line.StartsWith("HELD BACK", StringComparison.Ordinal)).ToArray();
        Assert.True(held.Length == 2, string.Join('\n', Talk));
        Assert.All(held, line => Assert.Matches("^HELD BACK  You are leading the race\\.  \\[answer of the AI, not let through: .*\\]$", line));
        Assert.StartsWith("HE ", Talk[^1], StringComparison.Ordinal);
    }

    /// <summary>A live voice is given our words and may choose others. What the driver has heard is what it has said.</summary>
    [Fact]
    public void When_a_voice_uses_words_of_its_own_these_are_there_too()
    {
        var stage = Stage();
        stage.Voice.OnSentence = () => Trouble.Lies;
        stage.Ask(Hard).UntilSilent();
        stage.Voice.OnSentence = () => Trouble.None;
        stage.Ask(Hard).UntilSilent();
        var his = Talk.Where(line => line.StartsWith("HE ", StringComparison.Ordinal)).ToArray();
        Assert.EndsWith(", in the words of the voice: \"Fuel for twelve and a half laps.\"]", his[0], StringComparison.Ordinal);
        Assert.EndsWith("s]", his[1], StringComparison.Ordinal);
    }

    /// <summary>When an answer sounded wrong it must be possible to tell whether the AI wrote it or the check made it.</summary>
    [Fact]
    public void What_the_check_has_changed_or_stopped_is_there_with_the_reason()
    {
        var stage = Stage();
        stage.Brain.Answers = _ => ["Keep going. We have fuel for 25 laps in the tank. Car 999 is right behind you."];
        stage.Ask(Hard).UntilSilent();
        Assert.Matches("^PUT RIGHT  We have fuel for 25 laps in the tank\\.  \\[answer of the AI, spoken as \"We have fuel for eleven and a half laps in the tank\\.\": .*fuel.left_laps is 11.5.*\\]$", Talk[1]);
        Assert.Matches("^HELD BACK  Car 999 is right behind you\\.  \\[answer of the AI, not let through: .*There is no such car in this session.*\\]$", Talk[2]);
        Assert.StartsWith("HE         Keep going. We have fuel for eleven and a half laps in the tank.  [answer of the AI", Talk[3], StringComparison.Ordinal);
    }

    /// <summary>Whoever speaks as soon as he presses loses his first word when the microphone needs a moment, and then he looks for the fault in the ears.</summary>
    [Fact]
    public void How_much_was_lost_while_the_microphone_woke_up_is_there()
    {
        var stage = Stage();
        stage.Microphone.WakesUpAfter = 0.4;
        stage.Ask(Hard, held: 1.2).UntilSilent();
        Assert.EndsWith(", 0.7 s, without the first 0.40 s, because the microphone had to wake up]", Talk[0], StringComparison.Ordinal);
    }

    [Fact]
    public void What_nobody_understood_is_there_too_with_the_reason()
    {
        var stage = Stage();
        stage.Voice.OnQuestion = () => Trouble.Fails;
        stage.Ask(Hard).UntilSilent();
        stage.Voice.OnQuestion = () => Trouble.Hangs;
        stage.Ask(Hard).Run(1);
        stage.Voice.OnQuestion = () => Trouble.None;
        stage.Ask(Hard).UntilSilent();

        var you = Talk.Where(line => line.StartsWith("YOU", StringComparison.Ordinal)).ToArray();
        Assert.StartsWith("YOU        (nothing was understood)  [No connection to stage.; voice/001_", you[0], StringComparison.Ordinal);
        Assert.StartsWith("YOU        (he went on before it was understood)  [voice/002_", you[1], StringComparison.Ordinal);
        Assert.StartsWith($"YOU        {Hard}  [", you[2], StringComparison.Ordinal);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(Place, "voice")).Length);
    }

    [Fact]
    public void Without_ears_the_reason_is_there_and_a_note_for_himself_is_kept_like_any_other_word()
    {
        var stage = new TalkStage(prepare: stage => (stage.Book, stage.HasVoice) = (On(stage.Clock), false));
        stage.Ask(Hard).UntilSilent();
        stage.Radio.IsForHimself = () => true;
        stage.Ask("Brake earlier in turn one.").UntilSilent();
        Assert.Equal("YOU        (nobody can hear him)  [To hear you, the engineer needs a key.]", Talk[0]);
        Assert.StartsWith("YOU        (a note for himself)  [voice/001_", Talk[^1], StringComparison.Ordinal);
        Assert.Equal(16_000, Wav.Read(File.ReadAllBytes(Assert.Single(Directory.GetFiles(Path.Combine(Place, "voice"))))).SampleRate);
    }

    [Fact]
    public void While_it_is_off_the_radio_keeps_no_sound_and_writes_nothing()
    {
        var stage = new TalkStage(prepare: stage => stage.Book = new DebugBook(Root, RunAtOnce.Instance, stage.Clock));
        stage.Ask(Hard).UntilSilent();
        Assert.False(Directory.Exists(Root));
    }

    // ---- his own calls ----

    [Fact]
    public void What_he_kept_to_himself_stands_there_with_the_reason_and_a_forecast_with_its_end()
    {
        var race = new DirectorRace(set: settings => settings.Engineer.SilentKinds.Add("stops"));
        race.Director.Calls.Book = On(new FakeTime());
        race.To(5, 0.05f);
        race.Goal = new PaceGoal(GoalKind.Hold, GoalReason.NobodyNear, -1, 12, 14, float.NaN, 1);
        race.Stops(14).Window = (5, 14);
        Planted.Set(race.Race.Strategy, nameof(StrategyDesk.NetPosition), 3);
        Assert.True(race.Until(() => race.Times("goal.hold") == 1), race.Story());
        Planted.Set(race.Race.Strategy, nameof(StrategyDesk.NetPosition), 4);
        race.Run(3);
        Assert.Contains("HELD BACK  Stop any time from lap five to lap fourteen.  [switched off by the driver, after 0 s; window.any]", Talk);
        var wrong = Assert.Single(Talk, line => line.StartsWith("WAS WRONG  ", StringComparison.Ordinal));
        Assert.EndsWith("said on lap 5; goal.hold]", wrong, StringComparison.Ordinal);
    }

    // ---- the free ears ----

    [Fact]
    public async Task How_sure_the_free_ears_were_stands_beside_what_they_heard()
    {
        (string Text, float Certainty)[] heard = [("Box the slap.", 0.63f), ("Yeah.", 0.4f), ("How is my fuel?", 0.97f), ("See you at the finish!", 0.9f)];
        using var ears = new LocalEars(new EarsStore(new FakeWeb(), Path.Combine(_folder, "ears"), [], TimeProvider.System), _ => new LocalEarsTests.PretendHelper((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            foreach (var (text, certainty) in heard)
            {
                if (EarsLine.Read(input) is null) return;
                EarsLine.Write(output, EarsLine.Text, [.. MemoryMarshal.AsBytes(new[] { certainty }.AsSpan()), .. Encoding.UTF8.GetBytes(text)]);
            }
            EarsLine.Read(input);
        }), () => "", TimeProvider.System) { Book = On(new FakeTime()) };

        for (var i = 0; i < 3; i++) await AskAsync(ears, LocalEarsTests.Voice());
        await AskAsync(ears, new byte[32_000]);
        // What he dictates for his chat is read there by everybody, and is none of the engineer's business.
        await AskAsync(ears.Dictation, LocalEarsTests.Voice());

        Assert.Equal(
        [
            "EARS       Box the slap.  [63 % certain, understood as \"Box this lap.\"]",
            "EARS       Yeah.  [40 % certain, taken for noise]",
            "EARS       How is my fuel?  [97 % certain]",
            "EARS       (no voice)  [nothing in the sound rises above the noise, so it was not listened to]",
        ], Talk);

        static async Task AskAsync(ISpeechToText ears, byte[] sound)
        {
            await using var session = await ears.OpenAsync("", "en", [], CancellationToken.None);
            session.Send(sound);
            await session.FinishAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
        }
    }

    // ---- what an AI was asked ----

    [Fact]
    public async Task What_an_AI_was_asked_and_answered_is_there_and_never_the_key()
    {
        const string address = "https://api.anthropic.com/v1/messages", secret = "sk-ant-secret-";
        var (web, clock) = (new FakeWeb(), new FakeTime());
        var book = On(clock);
        var brain = new AiServices(web, new OtherAiKeys { Key = secret }, new FakeSpending(), new StageMouth(null!, "windows")) { Book = book }.Brain("anthropic")!;
        web.On(address, _ => Says("Eleven laps."));
        List<BrainItem> history = [new RaceFacts("""{"fuel":{"left_laps":"11.5"}}"""), new DriverSaid("How is my fuel?")];
        var (_, done) = await brain.RunAsync(OtherAi.Ask("claude-haiku-5-5", history));
        history.AddRange([done.Turn, new EngineerSaid("Yellow flag."), new DriverSaid("And now?")]);
        web.On(address, 401, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key: ???"}}""".Replace("???", secret, StringComparison.Ordinal));
        await brain.FailAsync(OtherAi.Ask("claude-haiku-5-5", history));
        book.Set(false, 5000);

        var text = File.ReadAllText(Path.Combine(Place, "ai.txt")).ReplaceLineEndings("\n");
        var parts = text.Split("---- ", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, parts.Length);
        Assert.EndsWith("""
            RULES: You are a calm race engineer.
            RACE DATA: {"fuel":{"left_laps":"11.5"}}
            DRIVER: How is my fuel?


            """.ReplaceLineEndings("\n"), parts[0], StringComparison.Ordinal);
        Assert.Contains("Finished\nEleven laps.\n", parts[1], StringComparison.Ordinal);
        // The conversation goes along with every question. Here it stands once.
        Assert.EndsWith("\nHE HAS SAID: Yellow flag.\nDRIVER: And now?\n\n", parts[2], StringComparison.Ordinal);
        Assert.DoesNotContain("How is my fuel", parts[2], StringComparison.Ordinal);
        Assert.Contains("failed: BadKey, ", parts[3], StringComparison.Ordinal);
        foreach (var file in Directory.GetFiles(Place, "*", SearchOption.AllDirectories)) Assert.DoesNotContain(secret, File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Contains(web.Calls, call => call.Headers.Any(header => header.Value.Contains(secret, StringComparison.Ordinal)));

        // Whoever gets the next folder does not have this one.
        clock.Advance(60);
        book.Set(true, 5000);
        web.On(address, _ => Says("Ten laps."));
        await brain.RunAsync(OtherAi.Ask("claude-haiku-5-5", history));
        book.Set(false, 5000);
        var next = File.ReadAllText(Path.Combine(Directory.GetDirectories(Root).Order(StringComparer.Ordinal).Last(), "ai.txt"));
        Assert.Contains("RULES: You are a calm race engineer.", next, StringComparison.Ordinal);
        Assert.Contains("DRIVER: How is my fuel?", next, StringComparison.Ordinal);

        static Core.Net.WebAnswer Says(string text) => OtherAi.Stream(
            """{"type":"message_start","message":{"usage":{"input_tokens":10,"output_tokens":1}}}""",
            """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}""",
            """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"???"}}""".Replace("???", text, StringComparison.Ordinal),
            """{"type":"content_block_stop","index":0}""",
            """{"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":5}}""",
            """{"type":"message_stop"}""");
    }
}
