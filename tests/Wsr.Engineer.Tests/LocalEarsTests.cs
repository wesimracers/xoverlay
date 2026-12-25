using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Wsr.Core.Ui.Pages;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ears;
using Wsr.Engineer.Garage;
using Wsr.Engineer.Words;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

/// <summary>The free ears with a pretend helper: what the driver gets when it answers, falls over, hangs or never comes.</summary>
public sealed class LocalEarsTests : WithFolder
{
    private readonly FakeWeb _web = new();
    private readonly ConcurrentQueue<PretendHelper> _started = new();
    private readonly EarsStore _store;
    private readonly LocalEars _ears;
    private string _obstacle = "";
    /// <summary>What the next helper does, else it hears "box this lap".</summary>
    private readonly Queue<Action<Stream, Stream>> _scripts = new();

    public LocalEarsTests()
    {
        _store = new EarsStore(_web, Path.Combine(_folder, "ears"), [], TimeProvider.System);
        _ears = Ears(TimeProvider.System);
    }

    private LocalEars Ears(TimeProvider clock) => new(_store, _ =>
    {
        var helper = new PretendHelper(_scripts.TryDequeue(out var script) ? script : Hears("Box this lap."));
        _started.Enqueue(helper);
        return helper;
    }, () => _obstacle, clock);

    public override void Dispose()
    {
        _ears.Dispose();
        base.Dispose();
    }

    /// <summary>A helper that works, and says one text after the other.</summary>
    private static Action<Stream, Stream> Hears(params string[] texts) => (input, output) =>
    {
        EarsLine.Write(output, EarsLine.Ready, []);
        foreach (var text in texts)
        {
            if (EarsLine.Read(input) is not { Kind: EarsLine.Sound }) return;
            Say(output, text);
        }
        EarsLine.Read(input);
    };

    private static void Say(Stream output, string text, float certainty = 0.95f) => EarsLine.Write(output, EarsLine.Text, [.. MemoryMarshal.AsBytes(new[] { certainty }.AsSpan()), .. Encoding.UTF8.GetBytes(text)]);

    /// <summary>Silence, and then somebody speaks.</summary>
    internal static byte[] Voice(double seconds = 1)
    {
        var sound = new short[(int)(seconds * LocalEars.Rate)];
        for (var i = sound.Length / 3; i < sound.Length; i++) sound[i] = (short)(8000 * Math.Sin(i * 0.2));
        return MemoryMarshal.AsBytes(sound.AsSpan()).ToArray();
    }

    private static async Task<string> AskAsync(LocalEars ears, byte[]? sound = null, string language = "en", CancellationToken stop = default)
    {
        await using var session = await ears.OpenAsync("", language, [], stop);
        foreach (var piece in (sound ?? Voice()).Chunk(640)) session.Send(piece);
        return await session.FinishAsync(stop).WaitAsync(TimeSpan.FromSeconds(20), stop);
    }

    private static async Task<AiError> FailsAsync(LocalEars ears) => (await Assert.ThrowsAsync<AiException>(() => AskAsync(ears))).Error;

    [Fact]
    public async Task They_sleep_until_somebody_asks_and_the_question_waits_until_they_are_awake()
    {
        using var loaded = new ManualResetEventSlim();
        _scripts.Enqueue((input, output) =>
        {
            loaded.Wait();
            Hears("Box this lap?", "gap ahead")(input, output);
        });
        Assert.False(_ears.IsAwake);
        var question = AskAsync(_ears);
        Assert.True(_ears.IsAwake);
        await Task.Delay(50);
        Assert.False(question.IsCompleted);
        loaded.Set();
        Assert.Equal("Box this lap?", await question);
        Assert.Equal("gap ahead", await AskAsync(_ears));
        Assert.Single(_started);
        Assert.Equal(900, _ears.Cost.Memory);
        _ears.Sleep();
        Assert.Equal((false, true), (_ears.IsAwake, _started.First().IsGone));
        // The race asks every second, and what has ended would answer with an error every time.
        Assert.Equal(default, _ears.Cost);
    }

    [Fact]
    public async Task What_keeps_them_from_listening_is_said_in_words()
    {
        _obstacle = "Too little memory.";
        Assert.Equal(("ears_off", "Too little memory.", false), await FailsAsync(_ears) is var off ? (off.Code, off.Message, off.Retryable) : default);
        _store.Remove();
        await _store.Work;
        Assert.Equal("no_ears", (await FailsAsync(_ears)).Code);
        Assert.Empty(_started);
    }

    [Fact]
    public async Task A_helper_that_falls_over_costs_one_question_and_the_next_one_gets_a_fresh_one()
    {
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            EarsLine.Read(input);
        });
        Assert.Equal(("ears_lost", true), await FailsAsync(_ears) is var lost ? (lost.Code, lost.Retryable) : default);
        Assert.False(_ears.IsAwake);
        Assert.Equal("Box this lap.", await AskAsync(_ears));
        Assert.Equal(2, _started.Count);
    }

    [Fact]
    public async Task Over_the_radio_the_driver_does_not_even_have_to_ask_again()
    {
        _scripts.Enqueue((_, _) => { });
        var voice = new CascadeVoice(_ears, "", new NoMouth());
        await using var talk = await voice.ConnectAsync(new LiveVoiceRequest("", "", "en", "", "", []), default);
        await talk.BeginListenAsync(default, default);
        talk.Send(Voice());
        await talk.EndListenAsync(answer: true, default);
        await foreach (var news in talk.EventsAsync(default))
        {
            Assert.Equal("Box this lap.", Assert.IsType<LiveHeard>(news).Text);
            break;
        }
        Assert.Equal(2, _started.Count);
    }

    [Fact]
    public async Task A_helper_that_takes_too_long_to_wake_up_is_no_fault_of_an_AI()
    {
        _scripts.Enqueue((input, _) => EarsLine.Read(input));
        await using var talk = await new CascadeVoice(_ears, "", new NoMouth()) { LongestWait = TimeSpan.FromMilliseconds(100) }.ConnectAsync(new LiveVoiceRequest("", "", "en", "", "", []), default);
        await talk.BeginListenAsync(default, default);
        talk.Send(Voice());
        await talk.EndListenAsync(answer: true, default);
        await foreach (var news in talk.EventsAsync(default))
        {
            Assert.Equal(LocalEars.Lost, Assert.IsType<LiveFailed>(news).Error.Code);
            break;
        }
        // It goes on waking up, for the next question.
        Assert.True(_ears.IsAwake);
    }

    [Fact]
    public async Task A_helper_that_hangs_is_ended_and_he_says_so()
    {
        var clock = new FakeTime(running: 0);
        using var ears = Ears(clock);
        using var asked = new ManualResetEventSlim();
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            EarsLine.Read(input);
            asked.Set();
            EarsLine.Read(input);
        });
        var question = FailsAsync(ears);
        asked.Wait();
        await clock.Until(() => question.IsCompleted, step: 1);
        Assert.Equal("ears_lost", (await question).Code);
        Assert.True(_started.Single().IsGone);
        Assert.InRange(clock.Seconds, 20, 30);
    }

    /// <summary>Beside a game that needs every core each question cost two pictures, and behind everybody else none, with the same time to the answer.</summary>
    [Fact]
    public async Task It_works_behind_everybody_else_and_comes_forward_only_when_an_answer_is_late()
    {
        var clock = new FakeTime(running: 0);
        using var ears = Ears(clock);
        using var goOn = new ManualResetEventSlim();
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            EarsLine.Read(input);
            Say(output, "How is my fuel?");
            EarsLine.Read(input);
            goOn.Wait();
            Say(output, "Box this lap?");
            EarsLine.Read(input);
        });
        Assert.Equal("How is my fuel?", await AskAsync(ears));
        var helper = _started.Single();
        Assert.DoesNotContain(true, helper.Hurries);
        var question = AskAsync(ears);
        await clock.Until(() => helper.Hurries.Contains(true));
        Assert.InRange(clock.Seconds, 1, 3);
        goOn.Set();
        Assert.Equal("Box this lap?", await question);
        Assert.False(helper.Hurries.Last());
    }

    [Fact]
    public async Task A_damaged_file_is_thrown_away_and_he_knows_what_to_do()
    {
        Directory.CreateDirectory(_store.Folder);
        foreach (var name in (string[])["bad.onnx", "good.onnx"]) await File.WriteAllTextAsync(Path.Combine(_store.Folder, name), "x");
        _scripts.Enqueue((_, output) => EarsLine.Write(output, EarsLine.Damaged, "bad.onnx"u8));
        var error = await FailsAsync(_ears);
        Assert.Equal(("ears_off", false), (error.Code, error.Retryable));
        Assert.Contains("The page Engineer gets it again", error.Message, StringComparison.Ordinal);
        await _store.Work;
        Assert.Equal(EarsStep.Stopped, _store.State.Step);
        Assert.False(_ears.IsThere);
        Assert.Equal(["good.onnx"], Directory.GetFiles(_store.Folder).Select(file => Path.GetFileName(file)));
    }

    [Fact]
    public async Task When_Windows_does_not_let_it_start_he_hears_why()
    {
        using var ears = new LocalEars(_store, _ => throw new Win32Exception(5), () => "", TimeProvider.System);
        Assert.Contains("Windows does not let", (await FailsAsync(ears)).Message, StringComparison.Ordinal);
        Assert.False(ears.IsAwake);
    }

    [Fact]
    public async Task Of_several_questions_each_gets_its_own_answer_and_nobody_works_on_those_that_were_given_up()
    {
        using var go = new ManualResetEventSlim();
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            while (EarsLine.Read(input) is { Content: var question })
            {
                go.Wait();
                Say(output, $"{question.Length - 2} bytes in {Encoding.ASCII.GetString(question.AsSpan(0, 2))}");
            }
        });
        using var over = new CancellationTokenSource();
        var first = AskAsync(_ears, Voice(1));
        var second = AskAsync(_ears, Voice(2), stop: over.Token);
        var third = AskAsync(_ears, Voice(3), "pt-BR");
        await over.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        go.Set();
        Assert.Equal(("32000 bytes in en", "96000 bytes in pt"), (await first, await third));
    }

    [Theory]
    [InlineData("Yeah.", 0.7f, "")]
    [InlineData("Okay.", 0.8f, "")]
    [InlineData("Thank you.", 0.75f, "")]
    [InlineData("Okay, thanks.", 0.93f, "Okay, thanks.")]
    [InlineData("Obrigado.", 0.99f, "Obrigado.")]
    [InlineData("Obrigado.", 0.8f, "")]
    [InlineData("No, no.", 0.75f, "")]
    [InlineData("Não.", 0.82f, "Não.")]
    [InlineData("\u3046\u3093\u3002", 0.97f, "")]
    [InlineData("50.", 0.9f, "50.")]
    [InlineData("I'm not sure", 0.3f, "")]
    // "Nope" and "pior", when they are not understood.
    [InlineData("Yep.", 0.8f, "")]
    [InlineData("Sure.", 0.75f, "")]
    // Real recordings: somebody claps, a pig grunts, somebody sneezes.
    [InlineData("All right.", 0.54f, "")]
    [InlineData("Alright.", 0.63f, "")]
    [InlineData("Yahoo", 0.81f, "")]
    // These a driver has to be heard with. Of 2,408 noises one became a "no" that is believed, and none a "yes".
    [InlineData("No.", 0.55f, "")]
    [InlineData("Yes.", 0.6f, "")]
    [InlineData("Remind me on lap twenty.", 0.7f, "Remind me on lap twenty.")]
    public async Task A_word_that_noise_becomes_counts_only_when_it_was_clearly_heard(string text, float certainty, string heard)
    {
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            EarsLine.Read(input);
            Say(output, text, certainty);
            EarsLine.Read(input);
        });
        Assert.Equal(heard, await AskAsync(_ears));
    }

    /// <summary>A "yes" can set something in the game. What only makes sense with another word than the one that was heard is a guess.</summary>
    [Theory]
    [InlineData("Yes.", 0.92f, "Yes.", true)]
    [InlineData("Box this lap.", 0.6f, "Box this lap.", false)]
    // Out of a short "no" it makes that too, and believes it.
    [InlineData("Yeah.", 0.95f, "Yeah.", false)]
    [InlineData("Fuel for ten lots", 0.92f, "Fuel for ten laps", false)]
    public async Task How_sure_they_are_goes_with_the_words(string text, float certainty, string said, bool isSure)
    {
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            EarsLine.Read(input);
            Say(output, text, certainty);
            EarsLine.Read(input);
        });
        await using var talk = await new CascadeVoice(_ears, "", new NoMouth()).ConnectAsync(new LiveVoiceRequest("", "", "en", "", "", []), default);
        await talk.BeginListenAsync(default, default);
        talk.Send(Voice());
        await talk.EndListenAsync(answer: true, default);
        await foreach (var news in talk.EventsAsync(default))
        {
            if (news is not LiveQuestion asked) continue;
            Assert.Equal((said, certainty, isSure), (asked.Text, asked.Certainty, Noise.IsSure(asked.Text, asked.AsHeard, asked.Certainty)));
            break;
        }
    }

    [Fact]
    public async Task Without_a_voice_in_it_nothing_is_even_listened_to()
    {
        var chance = new Random(5);
        var hiss = new short[LocalEars.Rate * 2];
        for (var i = 0; i < hiss.Length; i++) hiss[i] = (short)chance.Next(-900, 900);
        // An engine at constant speed: loud, with its overtones, but the same from beginning to end.
        var engine = hiss.Select((sample, i) => (short)((sample / 4) + (5000 * Math.Sin(i * 0.17)) + (3000 * Math.Sin(i * 0.34)) + (2000 * Math.Sin(i * 0.085)))).ToArray();
        foreach (var sound in new[] { [], new short[LocalEars.Rate], hiss, engine }) Assert.Equal("", await AskAsync(_ears, MemoryMarshal.AsBytes(sound.AsSpan()).ToArray()));
        // Somebody who speaks beside the engine is heard.
        for (var i = engine.Length / 2; i < engine.Length * 3 / 4; i++) engine[i] = (short)Math.Clamp(engine[i] * 3, short.MinValue, short.MaxValue);
        Assert.Equal("Box this lap.", await AskAsync(_ears, MemoryMarshal.AsBytes(engine.AsSpan()).ToArray()));
    }

    [Fact]
    public async Task A_quiet_voice_is_heard_also_from_a_microphone_whose_silence_is_not_zero()
    {
        var sound = MemoryMarshal.Cast<byte, short>(Voice()).ToArray().Select(sample => (short)((sample / 40) + 700)).ToArray();
        Assert.Equal("Box this lap.", await AskAsync(_ears, MemoryMarshal.AsBytes(sound.AsSpan()).ToArray()));
    }

    [Theory]
    [InlineData("en", "Tell me when the fuel is below five flaps.", "Tell me when the fuel is below five laps.")]
    [InlineData("en", "What's my best lot?", "What's my best lap?")]
    [InlineData("en", "Thanks and the jack behind.", "Thanks and the gap behind.")]
    [InlineData("en", "What about third year in turn five?", "What about third gear in turn five?")]
    [InlineData("en", "Remind me in 15 maps.", "Remind me in 15 laps.")]
    // Only a number makes a lap of it.
    [InlineData("en", "Remind me on that twenty.", "Remind me on lap twenty.")]
    [InlineData("en", "Remind me on that corner.", "Remind me on that corner.")]
    [InlineData("pt-BR", "Me avisa na volta 10.", "Me avisa na volta 10.")]
    [InlineData("pt-BR", "Me avisa em 10 votos.", "Me avisa em 10 voltas.")]
    [InlineData("pt-BR", "Me avisa quando faltarem 10 votos.", "Me avisa quando faltarem 10 voltas.")]
    [InlineData("pt-BR", "Me lembro na rota 22.", "Me lembra na volta 22.")]
    [InlineData("pt-BR", "Paro nesta bota?", "Paro nesta volta?")]
    // Whether he has to come in is the question of every race.
    [InlineData("en", "Do we bux this lap?", "Do we box this lap?")]
    [InlineData("pt-BR", "Foque nesta volta.", "Box nesta volta.")]
    [InlineData("pt-BR", "Entrou nessa volta.", "Entro nessa volta.")]
    [InlineData("pt-BR", "O líder entrou nessa volta?", "O líder entrou nessa volta?")]
    [InlineData("pt-BR", "E de volta eu paro.", "Em que volta eu paro.")]
    [InlineData("es-ES", "Boxen esta vuelta.", "Box en esta vuelta.")]
    [InlineData("es-ES", "Paron esta vuelta.", "Paro en esta vuelta.")]
    [InlineData("es-419", "Pero ahora.", "Paro ahora.")]
    [InlineData("es-419", "Pero ahora está lloviendo.", "Pero ahora está lloviendo.")]
    [InlineData("pt-PT", "Lembre-me da volta 30.", "Lembra-me da volta 30.")]
    // How the car feels.
    [InlineData("en", "It's pushing on the weight in.", "It's pushing on the way in.")]
    [InlineData("en", "I had wheels went on exit.", "I had wheelspin on exit.")]
    [InlineData("pt-BR", "A trazer escapa.", "A traseira escapa.")]
    [InlineData("pt-PT", "Pode enfrentar de saída.", "Foge de frente de saída.")]
    [InlineData("es-ES", "Se va de moco.", "Se va de morro.")]
    [InlineData("es-ES", "Subía en la entrada.", "Subvira en la entrada.")]
    [InlineData("es-ES", "¿Cuántas vueltas que dan?", "¿Cuántas vueltas quedan?")]
    [InlineData("es-ES", "El coche subirá mucho en la entrada de la curva 3.", "El coche subvira mucho en la entrada de la curva 3.")]
    [InlineData("es-419", "¿Cómo van las chantas?", "¿Cómo van las llantas?")]
    // A brain gets what was heard, as long as nobody here understands it.
    [InlineData("en", "Is a lot of fuel left for the later part?", "Is a lot of fuel left for the later part?")]
    public async Task Words_that_only_sound_alike_are_put_right_where_that_makes_sense(string language, string heard, string meant)
    {
        _scripts.Enqueue(Hears(heard));
        Assert.Equal(meant, await AskAsync(_ears, language: language));
    }

    [Fact]
    public async Task What_he_dictates_for_others_stays_as_it_was_heard()
    {
        _scripts.Enqueue(Hears("Your best lot?", "Your best lot?"));
        Assert.Equal("Your best lap?", await AskAsync(_ears));
        await using var dictated = await _ears.Dictation.OpenAsync("", "en", [], default);
        dictated.Send(Voice());
        Assert.Equal("Your best lot?", await dictated.FinishAsync(default));
    }

    [Fact]
    public void A_long_sound_is_cut_only_in_a_pause_and_nothing_of_it_is_lost()
    {
        // Somebody talks for 25 seconds and takes a breath after 6.5, 13 and 19 seconds.
        var sound = new float[25 * LocalEars.Rate];
        double[] pauses = [6.5, 13, 19];
        for (var i = 0; i < sound.Length; i++) sound[i] = pauses.Any(at => Math.Abs((i / (double)LocalEars.Rate) - at) < 0.15) ? 0 : (float)(0.3 * Math.Sin(i * 0.2));
        var parts = Noise.PartsOf(sound).Select(part => part.GetOffsetAndLength(sound.Length)).ToList();
        Assert.Equal(pauses, parts.Skip(1).Select(part => Math.Round(part.Offset / (double)LocalEars.Rate, 1)));
        Assert.Equal(sound.Length, parts.Sum(part => part.Length));
        // The library cannot take less than some hundredths of a second.
        for (var length = 1; length < sound.Length; length += 7919) Assert.True(length <= 8 * LocalEars.Rate ? Noise.PartsOf(sound[..length]).Count() == 1 : Noise.PartsOf(sound[..length]).All(part => part.GetOffsetAndLength(length).Length >= LocalEars.Rate / 4));
    }

    /// <summary>What a driver has really said must come through as it is, above all what only a brain can answer.</summary>
    [Theory]
    [InlineData("heard.txt")]
    [InlineData("said.txt")]
    [InlineData("for-a-brain.txt")]
    [InlineData("puzzles.txt")]
    public void What_was_really_said_is_never_changed(string sentences)
    {
        foreach (var line in Words.Picture.Lines(sentences)) Assert.Equal(line[1], NearSounds.Repair(line[1], Languages.Parse(line[0]), []));
    }

    /// <summary>The search in a minute of talk took a core of the processor for one or two seconds, beside a game.</summary>
    [Fact]
    public void In_a_long_story_nobody_looks_for_words_that_only_sound_alike()
    {
        const string slip = "What's my best lot?", meant = "What's my best lap?";
        Assert.Equal(meant, NearSounds.Repair(slip, Language.English, []));
        var story = string.Join(' ', Enumerable.Repeat(meant, 5).Append(slip));
        Assert.Equal(story, NearSounds.Repair(story, Language.English, []));
    }

    [Fact]
    public void The_name_of_a_rival_or_a_corner_is_never_taken_for_another_word()
    {
        const string said = "How far behind is the jack?";
        Assert.Equal("How far behind is the gap?", NearSounds.Repair(said, Language.English, []));
        Assert.Equal(said, NearSounds.Repair(said, Language.English, ["Jack Example", "Fox Corner"]));
        // And a word of his own for the car stays his.
        Assert.Equal("Se va de trompa.", NearSounds.Repair("Se va de tumba.", Language.Spain, []));
        Assert.Equal("Se va de tumba.", NearSounds.Repair("Se va de tumba.", Language.Spain, ["tumba"]));
    }

    /// <summary>He says "it may have been this" to the AI, which knows better what makes sense.</summary>
    [Fact]
    public async Task What_it_may_have_been_instead_comes_along()
    {
        _scripts.Enqueue((input, output) =>
        {
            EarsLine.Write(output, EarsLine.Ready, []);
            EarsLine.Read(input);
            EarsLine.Write(output, EarsLine.Text, EarsLine.Pack(0.8f, "How are my gunners?", "How are my tyres?"));
            EarsLine.Read(input);
        });
        await using var session = await _ears.OpenAsync("", "en", [], default);
        session.Send(Voice());
        Assert.Equal("How are my gunners?", await session.FinishAsync(default));
        Assert.Equal(("How are my tyres?", "", 0.8f), (session.Other, session.AsHeard, session.Certainty));
    }

    /// <summary>The better ones arrive while he hears with the former ones, and later he takes them away again.</summary>
    [Fact]
    public async Task He_hears_with_the_former_ones_as_long_as_the_better_ones_are_missing()
    {
        const string file = "a model";
        _web.On("https://ears.example/", 200, file);
        using var better = new EarsStore(_web, Path.Combine(_folder, "better"), [new("https://ears.example/model", new("model", file.Length, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(file)))))], TimeProvider.System);
        List<string> folders = [];
        using var ears = new LocalEars(better, folder =>
        {
            folders.Add(Path.GetFileName(folder));
            return new PretendHelper((input, output) =>
            {
                EarsLine.Write(output, EarsLine.Ready, []);
                for (var text = "Yes."; EarsLine.Read(input) is not null; text = "Box this lap.") Say(output, text, 0.6f);
            });
        }, () => "", TimeProvider.System) { Former = _store };
        // The former ones are less certain also when they are right.
        Assert.Equal("Yes.", await AskAsync(ears));
        Assert.Equal("Box this lap.", await AskAsync(ears));
        better.Get();
        await better.Work;
        Assert.Equal("", await AskAsync(ears));
        better.Remove();
        await better.Work;
        Assert.Equal("Yes.", await AskAsync(ears));
        Assert.Equal(["ears", "better", "ears"], folders);
    }

    /// <summary>A repair must not make a yes or a verdict about his car out of something else.</summary>
    [Fact]
    public void No_near_sound_answers_a_question_of_the_engineer()
    {
        foreach (var language in Enum.GetValues<Language>())
            foreach (var (heard, said) in NearSounds.For(language))
                Assert.True((Answers(said, language) & ~Answers(string.Join(' ', heard), language)) == 0 && Hearing.Understand(said, language).Kind != HeardKind.Reply, $"{language}: {string.Join(' ', heard)} = {said}");

        static Says Answers(string words, Language language) => GarageWords.Read(words, language) is { } read ? read.Has & (Says.Yes | Says.Better | Says.Worse | Says.Same | Says.Done) : Says.None;
    }

    /// <summary>What it is told to do runs on a thread of its own, as in the real one.</summary>
    internal sealed class PretendHelper : IEarsHelper
    {
        private readonly AnonymousPipeServerStream _in = new(PipeDirection.Out), _out = new(PipeDirection.In);

        public PretendHelper(Action<Stream, Stream> script)
        {
            var (input, output) = (new AnonymousPipeClientStream(PipeDirection.In, _in.ClientSafePipeHandle), new AnonymousPipeClientStream(PipeDirection.Out, _out.ClientSafePipeHandle));
            new Thread(() =>
            {
                try
                {
                    script(input, output);
                }
                catch (IOException)
                {
                }
                input.Dispose();
                output.Dispose();
            }) { IsBackground = true }.Start();
        }

        public Stream Input => _in;
        public Stream Output => _out;
        public (TimeSpan, float) Cost => IsGone ? throw new InvalidOperationException("Windows knows no such program.") : (TimeSpan.FromSeconds(1), 900);
        public bool IsGone { get; private set; }
        /// <summary>Whenever it was told how much of the processor it gets.</summary>
        public ConcurrentQueue<bool> Hurries { get; } = [];
        public void Hurry(bool on) => Hurries.Enqueue(on);

        public void Dispose()
        {
            IsGone = true;
            // The end of the input ends the script, and that ends the output.
            _in.Dispose();
        }
    }
}
