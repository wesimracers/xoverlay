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
        Assert.InRange(thought.GetProperty("first_s").GetDouble(), 0.2, 10);
        Assert.InRange(result.GetProperty("cents").GetDouble(), 0.4, 1.2);
        var page = File.ReadAllText(Path.Combine(_folder, "result.md"));
        Assert.Contains("because 0.00 dollars are spent", page, StringComparison.Ordinal);
        Assert.Contains("not spoken: \"Car 999 is right behind you.\"", page, StringComparison.Ordinal);
        Assert.Equal("The money for this trial is spent.", told[^1]);
    }

    [Fact]
    public async Task Without_a_login_the_page_says_so_and_the_PC_answers_alone()
    {
        var trial = new TalkTrial(new AppSettings(), (purse, mouth, book) => Parts(purse, mouth, null), limit: 1) { Scenes = Asked("What does brake bias do?") };
        Assert.False(await trial.RunAsync(_folder, RunAtOnce.Instance, static _ => { }, CancellationToken.None));
        Assert.Contains("No AI took part: there is no login for one on this PC.** Paste a key.", File.ReadAllText(Path.Combine(_folder, "result.md")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("The gap is {ahead.gap_s}.", "The gap is four point two seconds.", "spoken")]
    [InlineData("You keep P4 with 3.8 seconds.", "You keep P four with three point eight seconds.", "spoken")]
    [InlineData("The gap is 9.9 seconds.", "The gap is three point eight seconds.", "changed")]
    [InlineData("Box this lap for 20 litres.", "I would box this lap for twenty litres.", "changed")]
    [InlineData("Your rear tyres are worn out.", "Save some fuel on the straight.", "stopped")]
    public void Digits_and_paths_are_no_other_words_but_another_word_or_number_is(string written, string said, string fate)
    {
        var one = Assert.Single(SentenceFate.Of([written], said, Engineer.Words.Language.English));
        Assert.Equal(fate, one.IsStopped ? "stopped" : one.IsChanged ? "changed" : "spoken");
    }

    [Fact]
    public async Task Ears_on_trial_say_what_they_wrote_and_what_was_made_of_it_and_the_words_are_counted_where_the_truth_lies_beside_the_file()
    {
        foreach (var name in (string[])["1", "2", "3"]) File.WriteAllBytes(Path.Combine(_folder, name + ".wav"), Wav.Write(new short[8000], 16_000));
        File.WriteAllText(Path.Combine(_folder, "1.txt"), "How many laps can I do with 5 litres?");
        File.WriteAllText(Path.Combine(_folder, "2.txt"), "Quantas voltas faltam?");
        File.WriteAllText(Path.Combine(_folder, "3.wav"), "no sound");
        var ears = new Writers(("How many labs can I do with five litres?", "How many laps can I do with five litres?"), ("Quantas voltas faltam?", "Quantas voltas faltam?"));

        Assert.True(await HearTrial.RunAsync(_folder, new EngineerSettings(), new(ears, "", ""), static _ => { }, CancellationToken.None));

        var heard = JsonElement.Parse(File.ReadAllBytes(Path.Combine(_folder, "heard.json"))).EnumerateArray().ToList();
        Assert.Equal((9, 1, 0), (heard[0].GetProperty("words").GetInt32(), heard[0].GetProperty("wrong").GetInt32(), heard[0].GetProperty("wrong_after_repair").GetInt32()));
        Assert.Equal("How many labs can I do with five litres?", heard[0].GetProperty("heard").GetString());
        Assert.Equal("question laps", heard[1].GetProperty("understood_by_the_pc").GetString());
        Assert.Equal("This is not a sound file.", heard[2].GetProperty("fault").GetString());
        Assert.Contains("91.7 % of 12 words right, 100.0 % after our repair", File.ReadAllText(Path.Combine(_folder, "heard.md")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("O carro tá na curva cinco.", "O carro está na curva 5.", 6, 0)]
    [InlineData("Paro agora?", "Para agora.", 2, 1)]
    [InlineData("Fico na pista?", "", 3, 3)]
    public void A_number_in_digits_and_a_short_form_are_no_mistakes(string said, string heard, int words, int wrong) => Assert.Equal((words, wrong), WordCount.Of(said, heard, Engineer.Words.Language.Brazil));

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

    private static EngineerParts Parts(ISpending purse, ITextToSpeech mouth, Writer? brain)
    {
        brain?.Purse = purse;
        return new(new(null, "", ""), new(brain, "claude-sonnet-5-6", brain is null ? "Paste a key." : ""), new(null, "", ""), new(mouth, "", ""), new(null, "", ""), "");
    }

    /// <summary>Writes one answer after the other, the last one again and again, and each costs a third of a cent.</summary>
    private sealed class Writer(params string[] answers) : IBrain
    {
        private int _asked;
        public ISpending? Purse { get; set; }
        public string Provider => "anthropic";
        public IReadOnlyList<string> Recommended(bool quick) => ["claude-sonnet-5-6"];
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => Task.FromResult(Recommended(false));
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => default;

        public async IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, [EnumeratorCancellation] CancellationToken stop)
        {
            await Task.Yield();
            var answer = answers[Math.Min(_asked++, answers.Length - 1)];
            yield return new BrainText(answer);
            Purse!.Add(new AiUsage("anthropic", request.Model, FreshTokens: 1500, OutputTokens: 120));
            yield return new BrainDone(StopReason.Finished, new BrainTurn(request.CacheKey, request.Model, answer, [], default));
        }
    }
}
