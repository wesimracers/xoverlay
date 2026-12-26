using System.Runtime.CompilerServices;
using System.Text.Json;
using Wsr.Core.Demo;
using Wsr.Core.Doctor;
using Wsr.Core.Settings;
using Wsr.Core.Util;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;
using Wsr.Engineer.Proof;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>What stands behind "wesimracers.exe --talk": it runs in real time, so there is one race with few cars and few questions.</summary>
public sealed class TrialTests : WithFolder
{
    private static readonly DemoScript Few = new() { Field = [(DemoScript.Gt3, 4)], Player = 2, RaceSeconds = 1800, Seed = 3 };

    [Fact]
    public async Task What_the_engineer_answers_on_trial_stands_in_the_result_with_the_sentence_that_was_stopped_and_it_ends_when_the_money_is_spent()
    {
        var brain = new Writer("Keep your rhythm and stay calm. The gap ahead is 99 seconds. Car 999 is right behind you.", "Stay calm.");
        List<string> told = [];
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, brain), limit: 0.004m) { Scenes = Asked("Gap ahead?", "What would you do now?", "And then?") };

        Assert.False(await trial.RunAsync(_folder, RunAtOnce.Instance, told.Add, CancellationToken.None));

        var result = JsonElement.Parse(File.ReadAllBytes(Path.Combine(_folder, "result.json")));
        var (plain, thought) = (result.GetProperty("answers")[0], result.GetProperty("answers")[1]);
        Assert.Equal(2, result.GetProperty("answers").GetArrayLength());
        Assert.Equal("answer.gap-ahead", plain.GetProperty("by").GetString());
        Assert.NotEqual("", plain.GetProperty("answer").GetString());
        Assert.Equal("ai", thought.GetProperty("by").GetString());
        Assert.StartsWith("Keep your rhythm", thought.GetProperty("answer").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("ninety", thought.GetProperty("answer").GetString(), StringComparison.Ordinal);
        Assert.Equal(["spoken", "changed", "stopped"], thought.GetProperty("check").EnumerateArray().Take(3).Select(fate => fate.GetProperty("fate").GetString()));
        var (ready, begins) = (thought.GetProperty("ready_s").GetDouble(), thought.GetProperty("first_s").GetDouble());
        Assert.InRange(ready, 0.2, 10);
        // In a corner he waits a moment before he begins.
        Assert.InRange(begins, ready - 0.02, ready + 4);
        Assert.InRange(result.GetProperty("cents").GetDouble(), 0.4, 1.2);
        var page = File.ReadAllText(Path.Combine(_folder, "result.md"));
        Assert.Contains("It has stopped after 2 questions. One more could cost more than is left of the 0.4 cents.", page, StringComparison.Ordinal);
        Assert.Matches("- not spoken: \"Car 999 is right behind you.\", because .*There is no such car in this session", page);
        Assert.Matches("- put right: \"The gap ahead is 99 seconds.\" is spoken as \"The gap ahead is [a-z -]+.\", because .*ahead.gap_s is ", page);
        Assert.Equal("One more could cost more than is left of the 0.4 cents.", told[^1]);
        // Whoever reads it has to be able to see whether an answer is right.
        var truth = Assert.Single(result.GetProperty("truth").EnumerateArray()).GetProperty("data");
        Assert.InRange(truth.GetProperty("ahead").GetProperty("gap_s").GetDouble(), 0.1, 90);
        Assert.Contains("\n- ahead: car ", page[page.IndexOf("## What was true", StringComparison.Ordinal)..], StringComparison.Ordinal);
        // The setup is invented too, so nobody keeps its numbers from him, and whoever judges what he says about it has to know them.
        Assert.Contains("230 N/mm", brain.Background, StringComparison.Ordinal);
        Assert.Contains("- values: ", page, StringComparison.Ordinal);
        Assert.Contains("front_spring 230 N/mm", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_login_that_is_refused_ends_it_at_once_and_the_page_does_not_take_the_words_of_the_PC_for_those_of_the_AI()
    {
        var brain = new Writer("Stay calm.") { Fault = AiErrorKind.BadKey };
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, brain), limit: 1) { Scenes = Asked("What would you do now?", "And then?") };
        List<string> told = [];
        Assert.False(await trial.RunAsync(_folder, RunAtOnce.Instance, told.Add, CancellationToken.None));

        var page = File.ReadAllText(Path.Combine(_folder, "result.md"));
        Assert.Contains("**The AI has not answered once. Anthropic does not accept your key. Check it on the engineer page.**", page, StringComparison.Ordinal);
        Assert.Contains("It has stopped after one question. Anthropic does not accept your key.", page, StringComparison.Ordinal);
        Assert.Contains("| PC, the AI failed |", page, StringComparison.Ordinal);
        Assert.Contains("- 0.00 cents of 100;", page, StringComparison.Ordinal);
        Assert.StartsWith("Anthropic does not accept your key.", told[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_service_that_does_not_answer_is_asked_three_times_and_what_it_has_thought_until_then_counts()
    {
        var brain = new Writer("Stay calm.") { Fault = AiErrorKind.Overloaded, Thinks = 0.4 };
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, brain), limit: 1) { Scenes = Asked("What would you do now?", "Gap ahead?", "Why am I slow?", "What does brake bias do?", "And then?") };
        Assert.False(await trial.RunAsync(_folder, RunAtOnce.Instance, static _ => { }, CancellationToken.None));

        var result = JsonElement.Parse(File.ReadAllBytes(Path.Combine(_folder, "result.json")));
        Assert.Equal("It has stopped after 4 questions. The AI has left the last 3 without a whole answer. Anthropic is overloaded at the moment.", result.GetProperty("end").GetString());
        Assert.True(result.GetProperty("cents_are_estimated").GetBoolean());
        Assert.All(result.GetProperty("answers").EnumerateArray().Where(answer => answer.TryGetProperty("fault", out _)), answer => Assert.InRange(answer.GetProperty("tokens_written").GetInt32(), 40, 2000));
    }

    [Theory]
    [InlineData("claude-sonnet-5-6", 0.01, false)]
    [InlineData("claude-nova-7", 0.05, true)]
    public async Task It_ends_before_the_question_that_could_go_over_the_limit_also_when_nobody_knows_the_price(string model, double limit, bool isEstimated)
    {
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, new Writer("Stay calm."), model), (decimal)limit) { Scenes = Asked("What would you do now?", "And then?", "Why?", "What does brake bias do?") };
        Assert.False(await trial.RunAsync(_folder, RunAtOnce.Instance, static _ => { }, CancellationToken.None));

        var result = JsonElement.Parse(File.ReadAllBytes(Path.Combine(_folder, "result.json")));
        Assert.Equal(2, result.GetProperty("answers").GetArrayLength());
        Assert.InRange(result.GetProperty("cents").GetDouble(), limit * 50, limit * 100);
        Assert.Equal(isEstimated, result.GetProperty("cents_are_estimated").GetBoolean());
    }

    [Fact]
    public async Task The_speaker_that_nobody_hears_falls_silent_also_after_it_was_cut_off_in_the_middle()
    {
        using var speaker = new TalkTrial.Nowhere();
        for (var i = 0; i < 20; i++)
        {
            speaker.Play(new byte[400_000], 24_000);
            await Task.Delay(1);
            speaker.Stop();
            speaker.Play(new byte[4_800], 24_000);
            await speaker.WhenSilentAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public void A_page_that_another_program_holds_ends_no_trial_that_has_cost_money()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "result.md"));
        List<string> told = [];
        new TalkSheet(_folder, 1, "", told.Add).Write([], default, "");
        Assert.StartsWith("result.md cannot be replaced now", Assert.Single(told), StringComparison.Ordinal);
        Assert.StartsWith("# The engineer on trial", File.ReadAllText(Path.Combine(_folder, "result.md.new")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_folder, "result.json")));
    }

    [Fact]
    public async Task Without_a_login_the_page_says_so_and_the_PC_answers_alone()
    {
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, null), limit: 1) { Scenes = Asked("What does brake bias do?") };
        Assert.False(await trial.RunAsync(_folder, RunAtOnce.Instance, static _ => { }, CancellationToken.None));
        Assert.Contains("No AI took part: there is no login for one on this PC.** Paste a key.", File.ReadAllText(Path.Combine(_folder, "result.md")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_the_PC_answers_alone_comes_in_the_language_of_the_question_too()
    {
        List<string> told = [];
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, null), limit: 1) { Scenes = Asked("Dá pra ir até o fim com esse combustível?", "Do I have enough fuel to the end?") };
        await trial.RunAsync(_folder, RunAtOnce.Instance, told.Add, CancellationToken.None);
        var answers = JsonElement.Parse(File.ReadAllBytes(Path.Combine(_folder, "result.json"))).GetProperty("answers").EnumerateArray().Select(answer => (By: answer.GetProperty("by").GetString(), Said: answer.GetProperty("answer").GetString()!)).ToList();
        Assert.All(answers, answer => Assert.Equal("answer.fuel", answer.By));
        Assert.Contains("voltas", answers[0].Said, StringComparison.Ordinal);
        Assert.Contains("laps", answers[1].Said, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ears_on_trial_say_what_they_wrote_and_what_was_made_of_it_and_the_words_are_counted_where_the_truth_lies_beside_the_file()
    {
        foreach (var name in (string[])["1", "2", "3"]) File.WriteAllBytes(Path.Combine(_folder, name + ".wav"), Wav.Write(new short[8000], 16_000));
        File.WriteAllText(Path.Combine(_folder, "1.txt"), "How many laps can I do with 5 litres?");
        File.WriteAllText(Path.Combine(_folder, "2.txt"), "Quantas voltas faltam?");
        File.WriteAllText(Path.Combine(_folder, "3.wav"), "no sound");
        var ears = new Writers(("How many labs can I do with five litres?", "How many laps can I do with five litres?"), ("Quantas voltas faltam?", "Quantas voltas faltam?"));

        Assert.True(await HearTrial.RunAsync(_folder, new EngineerSettings(), new(ears, "nano", ""), static _ => { }, CancellationToken.None));

        var heard = JsonElement.Parse(File.ReadAllBytes(Path.Combine(_folder, "heard.json"))).EnumerateArray().ToList();
        Assert.Equal((9, 1, 0), (heard[0].GetProperty("words").GetInt32(), heard[0].GetProperty("wrong").GetInt32(), heard[0].GetProperty("wrong_after_repair").GetInt32()));
        Assert.Equal("How many labs can I do with five litres?", heard[0].GetProperty("heard").GetString());
        Assert.Equal("question laps", heard[1].GetProperty("understood_by_the_pc").GetString());
        Assert.Equal("This is not a sound file.", heard[2].GetProperty("fault").GetString());
        var page = File.ReadAllText(Path.Combine(_folder, "heard.md"));
        Assert.Contains("91.7 % of 12 words right, 100.0 % after our repair", page, StringComparison.Ordinal);
        Assert.Contains(", ears: pc, nano\n", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ears_that_could_not_hear_one_file_are_no_success_and_silence_is_told()
    {
        File.WriteAllText(Path.Combine(_folder, "1.wav"), "no sound");
        Assert.False(await HearTrial.RunAsync(_folder, new EngineerSettings(), new(new Writers(("", "")), "", ""), static _ => { }, CancellationToken.None));
        File.WriteAllBytes(Path.Combine(_folder, "2.wav"), Wav.Write(new short[8000], 16_000));
        Assert.True(await HearTrial.RunAsync(_folder, new EngineerSettings(), new(new Writers(("", "")), "", ""), static _ => { }, CancellationToken.None));
        Assert.Contains("| 2 | 0.5 s | 0.00 s | - | (nothing) |", File.ReadAllText(Path.Combine(_folder, "heard.md")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ears_that_do_not_work_are_not_tried_with_every_file()
    {
        for (var i = 1; i <= 9; i++) File.WriteAllBytes(Path.Combine(_folder, $"{i}.wav"), Wav.Write(new short[8000], 16_000));
        List<string> told = [];
        Assert.False(await HearTrial.RunAsync(_folder, new EngineerSettings(), new(new Deaf(), "", ""), told.Add, CancellationToken.None));
        Assert.Equal((4, "The other files were not tried."), (told.Count, told[^1]));
    }

    [Theory]
    [InlineData("O carro tá na curva cinco.", "O carro está na curva 5.", 6, 0)]
    [InlineData("Paro agora?", "Para agora.", 2, 1)]
    [InlineData("Fico na pista?", "", 3, 3)]
    public void A_number_in_digits_and_a_short_form_are_no_mistakes(string said, string heard, int words, int wrong) => Assert.Equal((words, wrong), WordCount.Of(said, heard, Engineer.Words.Language.Brazil));

    /// <summary>A service that never answers.</summary>
    private sealed class Deaf : ISpeechToText
    {
        public string Provider => "openai";
        public int SampleRate => 16_000;
        public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) => throw AiFaults.New(AiErrorKind.Timeout, Provider, "");
    }

    /// <summary>Ears that write down one text after the other. The first question comes twice, because it also wakes them up.</summary>
    private sealed class Writers(params (string Raw, string Repaired)[] texts) : ISpeechToText
    {
        private int _asked;
        public string Provider => "pc";
        public int SampleRate => 16_000;
        public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) => Task.FromResult<ISpeechToTextSession>(new Sheet(texts[Math.Max(0, _asked++ - 1)]));

        private sealed class Sheet((string Raw, string Repaired) text) : ISpeechToTextSession
        {
            public string AsHeard => text.Raw == text.Repaired ? "" : text.Raw;
            public void Send(ReadOnlySpan<byte> pcm)
            {
            }

            public Task<string> FinishAsync(CancellationToken stop) => Task.FromResult(text.Repaired);
            public ValueTask DisposeAsync() => default;
        }
    }

    private static TalkScene[] Asked(params string[] questions) => [new("Race", "en", Few, IsPractice: false, [new("first laps", 250, [.. questions.Select(question => new TalkQuestion(question, "a good answer"))])])];

    private static EngineerParts Parts(ISpending purse, ITextToSpeech mouth, Writer? brain, string model = "claude-sonnet-5-6")
    {
        brain?.Purse = purse;
        return new(new(null, "", ""), new(brain, model, brain is null ? "Paste a key." : ""), new(null, "", ""), new(mouth, "", ""), new(null, "", ""), "");
    }

    /// <summary>Writes one answer after the other, the last one again and again, and each costs a third of a cent.</summary>
    private sealed class Writer(params string[] answers) : IBrain
    {
        private int _asked;
        public ISpending? Purse { get; set; }
        /// <summary>It never answers, and this is why.</summary>
        public AiErrorKind? Fault { get; init; }
        /// <summary>Seconds until then. Nobody has counted what it cost.</summary>
        public double Thinks { get; init; }
        /// <summary>What it was told that seldom changes.</summary>
        public string Background { get; private set; } = "";
        public string Provider => "anthropic";
        public IReadOnlyList<string> Recommended(bool quick) => ["claude-sonnet-5-6"];
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult(Recommended(false));
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
        {
            await Task.Delay(TimeSpan.FromSeconds(Thinks), stop);
            Background = request.Background;
            if (Fault is { } why)
            {
                if (Thinks > 0) Purse!.Add(new AiUsage("anthropic", request.Model, FreshTokens: 1500, Guessed: true));
                throw AiFaults.New(why, Provider, "");
            }
            var answer = answers[Math.Min(_asked++, answers.Length - 1)];
            yield return new BrainText(answer);
            Purse!.Add(new AiUsage("anthropic", request.Model, FreshTokens: 1500, OutputTokens: 120));
            yield return new BrainDone(StopReason.Finished, new BrainTurn(request.CacheKey, request.Model, answer, [], default));
        }
    }
}
