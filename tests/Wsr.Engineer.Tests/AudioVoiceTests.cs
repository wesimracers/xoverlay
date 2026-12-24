using System.Runtime.InteropServices;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Audio;

namespace Wsr.Engineer.Tests;

public sealed class AudioVoiceTests
{
    private static VoiceInfo Voice(string name, string language, bool feminine = false) => new(name, name, [language], feminine);

    private static async Task<short[]> Say(LocalVoice voice, string text, string language, string name = "", CancellationToken stop = default)
    {
        var all = new List<short>();
        await foreach (var piece in voice.SpeakAsync(text, "", name, language, stop)) all.AddRange(MemoryMarshal.Cast<byte, short>(piece.Span));
        return [.. all];
    }

    [Theory]
    [InlineData("pt-BR", "", "Maria")]
    [InlineData("pt-PT", "", "Helia")]
    [InlineData("es-ES", "", "Helena")]
    [InlineData("es-419", "", "Sabina")]
    [InlineData("en", "", "Aria (Natural)")]
    [InlineData("en", "Hazel", "Hazel")]
    [InlineData("pt-BR", "Helia", "Helia")]
    [InlineData("pt-BR", "Hazel", "Maria")]
    [InlineData("de-DE", "", "Katja")]
    public void The_voice_fits_the_language_first_and_the_wish_second(string language, string wished, string expected)
    {
        VoiceInfo[] voices = [Voice("Hazel", "en-GB"), Voice("David", "en-US"), Voice("Aria (Natural)", "en-US"), Voice("Helia", "pt-PT"), Voice("Maria", "pt-BR"),
            Voice("Helena", "es-ES"), Voice("Sabina", "es-MX"), Voice("Katja", "de-AT")];
        Assert.Equal(expected, voices[VoiceChoice.Rank(voices, wished, language)[0]].Name);
    }

    [Theory]
    [InlineData("pt-BR", "Helia")]
    [InlineData("es-ES", "Sabina")]
    [InlineData("es-419", "Sabina")]
    [InlineData("en", "Catherine")]
    public void The_neighbour_country_helps_out_but_never_another_language(string language, string expected)
    {
        VoiceInfo[] voices = [Voice("Hortense", "fr-FR"), Voice("Helena", "es-AR"), Voice("Sabina", "es-MX"), Voice("Helia", "pt-PT"), Voice("Catherine", "en-AU")];
        Assert.Equal(expected, voices[VoiceChoice.Rank(voices, "", language)[0]].Name);
        Assert.Empty(VoiceChoice.Rank(voices, "Hortense", "it-IT"));
        Assert.Empty(VoiceChoice.Rank([new VoiceInfo("Nobody", "Nobody", [], false)], "Nobody", "en"));
        // No wish is not the wish for a voice without a name.
        Assert.Equal([1, 0], VoiceChoice.Rank([Voice("", "en-GB"), Voice("Mark", "en-US")], "", "en"));
        // Old voices name the language twice, with and without the country. That makes them no better.
        Assert.Equal([0, 1], VoiceChoice.Rank([Voice("Mark", "en-US"), new VoiceInfo("Sam", "Sam", ["en-US", "en"], false)], "", "en"));
    }

    [Theory]
    [InlineData("Microsoft Zira Desktop - English (United States)", "Zira")]
    [InlineData("Microsoft Maria", "Maria")]
    [InlineData("IVONA 2 Ricardo", "IVONA 2 Ricardo")]
    public void Voices_have_short_names(string name, string expected) => Assert.Equal(expected, VoiceChoice.ShortName(name));

    [Fact]
    public async Task A_sentence_comes_at_24_kHz_without_the_silence_around_it()
    {
        var engine = new FakeEngine(16000, Voice("Maria", "pt-BR"));
        var sound = await Say(new LocalVoice(() => engine), "box nesta volta", "pt-BR");
        Assert.InRange(sound.Length / 24000.0, 0.4, 0.42);
        Assert.InRange(Tones.Strength(sound.AsSpan(2000, 4800), 440), 0.29, 0.31);
        Assert.Empty(await Say(new LocalVoice(() => engine), "  ", "pt-BR"));
    }

    [Fact]
    public async Task When_one_engine_fails_the_other_reads_the_same_sentence()
    {
        var first = new FakeEngine(24000, Voice("Maria", "pt-BR"), Voice("Daniel", "pt-BR")) { Broken = true };
        var second = new FakeEngine(24000, Voice("Daniel", "pt-BR"), Voice("Maria", "pt-BR"));
        var voice = new LocalVoice(() => first, () => throw new InvalidOperationException("this one does not even start"), () => second);
        Assert.NotEmpty(await Say(voice, "box", "pt-BR", "Maria"));
        Assert.Equal(["Maria: box"], second.Said);
        Assert.Equal(["Maria", "Daniel"], voice.Voices.Select(one => one.Name));
        second.Broken = true;
        var failure = await Assert.ThrowsAsync<AiException>(() => Say(voice, "box", "pt-BR"));
        Assert.Equal("voice-failed", failure.Error.Code);
    }

    [Fact]
    public async Task An_engine_that_hangs_costs_one_sentence_and_is_not_asked_again_until_it_comes_back()
    {
        var (first, second) = (new FakeEngine(24000, Voice("Maria", "pt-BR")), new FakeEngine(24000, Voice("Maria", "pt-BR")));
        first.Works.Reset();
        var voice = new LocalVoice(() => first, () => second) { Hopeless = TimeSpan.FromSeconds(0.3) };
        var failure = await Assert.ThrowsAsync<AiException>(() => Say(voice, "box", "pt-BR"));
        Assert.Equal((AiErrorKind.Timeout, true), (failure.Error.Kind, failure.Error.Retryable));
        Assert.NotEmpty(await Say(voice, "box", "pt-BR"));
        Assert.Equal(["Maria: box"], second.Said);
        second.Works.Reset();
        await Assert.ThrowsAsync<AiException>(() => Say(voice, "box", "pt-BR"));
        failure = await Assert.ThrowsAsync<AiException>(() => Say(voice, "box", "pt-BR"));
        Assert.Contains("Restart the PC", failure.Message, StringComparison.Ordinal);
        first.Works.Set();
        second.Works.Set();
        await Tones.Until(() => first.Disposed && second.Disposed, "the threads left behind have cleaned up");
        // They were only slow, as everything is when Windows has just started: they may read again.
        Assert.NotEmpty(await Say(voice, "copy", "pt-BR"));
        Assert.Equal("Maria: copy", first.Said[^1]);
    }

    [Fact]
    public async Task Sentences_that_waited_behind_a_hanging_one_are_read_by_the_next_engine()
    {
        var (first, second) = (new FakeEngine(24000, Voice("Maria", "pt-BR")), new FakeEngine(24000, Voice("Maria", "pt-BR")));
        first.Works.Reset();
        var voice = new LocalVoice(() => first, () => second) { Hopeless = TimeSpan.FromSeconds(0.3) };
        var lost = Say(voice, "one", "pt-BR");
        var others = Task.WhenAll(Say(voice, "two", "pt-BR"), Say(voice, "three", "pt-BR"));
        await Assert.ThrowsAsync<AiException>(() => lost);
        Assert.All(await others, Assert.NotEmpty);
        Assert.Equal(["Maria: two", "Maria: three"], second.Said);
        first.Works.Set();
    }

    [Fact]
    public async Task Many_sentences_at_once_only_take_their_time()
    {
        // Together they take longer than anybody waits for one of them, and each one alone has five times the time it needs.
        var engine = new FakeEngine(24000, Voice("Zira", "en-US")) { Takes = 100 };
        var voice = new LocalVoice(() => engine) { Hopeless = TimeSpan.FromSeconds(1) };
        await Task.WhenAll(Enumerable.Range(0, 12).Select(number => Say(voice, $"sentence {number}", "en")));
        Assert.Equal(12, engine.Said.Count);
    }

    [Fact]
    public async Task An_engine_that_hangs_while_it_is_looked_up_does_not_hide_the_voices_of_the_other()
    {
        using var stuck = new ManualResetEventSlim();
        var good = new FakeEngine(24000, Voice("Zira", "en-US"));
        var voice = new LocalVoice(() => { stuck.Wait(); throw new InvalidOperationException(); }, () => good) { Hopeless = TimeSpan.FromSeconds(0.3) };
        // The first sentence, asked for while the search hangs, only comes later.
        Assert.NotEmpty(await Say(voice, "box", "en"));
        Assert.Single(voice.Voices);
        stuck.Set();
    }

    [Fact]
    public async Task Without_a_voice_for_the_language_the_user_learns_where_to_get_one()
    {
        var installed = new List<VoiceInfo> { Voice("Zira", "en-US") };
        var voice = new LocalVoice(() => new FakeEngine(24000, [.. installed]));
        var failure = await Assert.ThrowsAsync<AiException>(() => Say(voice, "box nesta volta", "pt-BR"));
        Assert.Contains("Add voices", failure.Message, StringComparison.Ordinal);
        failure = await Assert.ThrowsAsync<AiException>(() => Say(new LocalVoice(), "box", "en"));
        Assert.Equal("no-voice", failure.Error.Code);
        // He adds one and tries again.
        installed.Add(Voice("Maria", "pt-BR"));
        Assert.NotEmpty(await Say(voice, "box nesta volta", "pt-BR"));
    }

    [Fact]
    public async Task Everything_is_put_away_when_nobody_speaks()
    {
        var engines = new List<FakeEngine>();
        var voice = new LocalVoice(() =>
        {
            var engine = new FakeEngine(24000, Voice("Zira", "en-US"));
            engines.Add(engine);
            return engine;
        }) { RestAfter = TimeSpan.FromSeconds(0.1) };
        await Tones.Until(() => voice.Voices.Count == 1, "the list of voices");
        await Tones.Until(() => engines[^1].Disposed, "the engine is put away");
        var before = engines.Count;
        await Say(voice, "box", "en");
        Assert.Equal(["Zira: box"], engines[before].Said);
        await Tones.Until(() => engines[before].Disposed, "the engine is put away again");
    }

    [Fact]
    public async Task A_sentence_that_nobody_wants_any_more_is_not_spoken()
    {
        var engine = new FakeEngine(24000, Voice("Zira", "en-US"));
        engine.Works.Reset();
        var voice = new LocalVoice(() => engine);
        using var stop = new CancellationTokenSource();
        var first = Say(voice, "one", "en");
        var second = Say(voice, "two", "en", stop: stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        engine.Works.Set();
        await first;
        await Say(voice, "three", "en");
        Assert.Equal(["Zira: one", "Zira: three"], engine.Said);
    }
}
