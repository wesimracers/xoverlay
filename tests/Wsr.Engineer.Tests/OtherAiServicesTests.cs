using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OtherAiServicesTests
{
    private readonly EngineerSettings _settings = new();
    private VoiceInfo[] _windowsVoices = [new("Zira", "Zira", ["en-US"], true), new("Hazel", "Hazel", ["en-GB"], true), new("Maria", "Maria", ["pt-BR"], true), new("Sabina", "Sabina", ["es-MX"], true)];

    [Theory]
    [InlineData("", "en", "none", "none", "windows")]
    [InlineData("anthropic", "en", "anthropic claude-haiku-5-5", "none", "windows")]
    [InlineData("google", "en", "google gemini-helium", "google", "google")]
    [InlineData("google", "pt-PT", "google gemini-helium", "google", "windows")]
    [InlineData("xai anthropic", "pt-PT", "anthropic claude-haiku-5-5", "xai", "xai")]
    [InlineData("openai", "es-419", "openai quick", "openai", "openai")]
    [InlineData("openai-plan openai google xai", "en", "openai-plan quick", "xai", "xai")]
    public void Automatic_takes_the_best_service_with_a_key(string keys, string language, string brain, string ears, string voice)
    {
        (_settings.Voice.Provider, _settings.Language) = ("", language);
        // A model without a service has no meaning.
        _settings.QuickBrain.Model = _settings.Ears.Model = _settings.Voice.Model = "left over";

        var parts = Make(keys);

        Assert.Equal(brain, parts.Quick.Part is { } quick ? $"{quick.Provider} {parts.Quick.Model}" : "none");
        Assert.Equal((ears, ""), (parts.Ears.Part?.Provider ?? "none", parts.Ears.Model));
        Assert.Equal((voice, voice), (parts.Voice.Part!.Provider, parts.Mouth.Part!.Provider));
        Assert.DoesNotContain("left over", parts.Voice.Model + parts.Mouth.Model, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_any_key_the_engineer_still_speaks_and_says_what_is_missing()
    {
        var parts = Make("");

        Assert.Equal("windows", parts.Voice.Part!.Provider);
        Assert.Equal("", parts.Voice.Missing);
        Assert.Equal("To answer you, the engineer needs a key for ChatGPT, Claude, Gemini or Grok, or a ChatGPT sign-in.", parts.Missing);
        Assert.Equal("To hear you, the engineer needs a key for ChatGPT, Gemini or Grok.", parts.Ears.Missing);
    }

    [Theory]
    [InlineData("xai", "", "xAI can only speak with a key from you. Until then Windows speaks.")]
    [InlineData("anthropic", "anthropic", "Anthropic cannot speak. Choose another service. Until then Windows speaks.")]
    [InlineData("something-old", "", "something-old cannot speak. Choose another service. Until then Windows speaks.")]
    public void A_voice_that_cannot_speak_is_replaced_by_Windows_and_says_why(string voice, string keys, string sentence)
    {
        (_settings.Voice.Provider, _settings.Voice.Model, _settings.VoiceName) = (voice, "some-model", "eve");

        var parts = Make(keys);

        Assert.Equal(("windows", "", "Zira", sentence), (parts.Voice.Part!.Provider, parts.Voice.Model, parts.VoiceName, parts.Voice.Missing));
    }

    [Fact]
    public void A_brain_the_driver_has_chosen_is_not_replaced_behind_his_back()
    {
        _settings.QuickBrain.Provider = "openai-plan";
        _settings.DeepBrain = new ProviderChoice { Provider = "anthropic", Model = "claude-fable-5-2" };

        var parts = Make("anthropic google");

        Assert.Equal((null, "ChatGPT can only think after you have signed in."), (parts.Quick.Part, parts.Quick.Missing));
        Assert.Equal(("anthropic", "claude-fable-5-2", ""), (parts.Deep.Part!.Provider, parts.Deep.Model, parts.Deep.Missing));
        Assert.Equal(parts.Quick.Missing, parts.Missing);
    }

    [Fact]
    public void Whoever_wants_none_gets_none_and_no_complaint()
    {
        _settings.Voice.Provider = _settings.Ears.Provider = _settings.QuickBrain.Provider = _settings.DeepBrain.Provider = "none";

        var parts = Make("google xai");

        Assert.Equal((null, null, null, null, null, ""), (parts.Quick.Part, parts.Deep.Part, parts.Voice.Part, parts.Mouth.Part, parts.Ears.Part, parts.Missing));
    }

    [Fact]
    public void OpenAIs_live_voice_hears_by_itself()
    {
        _settings.Voice.Provider = "openai";
        _settings.Ears.Provider = "google";

        var parts = Make("openai");

        Assert.IsNotType<CascadeVoice>(parts.Voice.Part);
        Assert.Equal(("live-model", "live-model", ""), (parts.Voice.Model, parts.Mouth.Model, parts.Missing));
        // Its clips are made with the live voice too: another model could be another person.
        _settings.Voice.Model = "older-model";
        Assert.Equal(("older-model", "older-model"), (Make("openai").Voice.Model, Make("openai").Mouth.Model));
    }

    [Theory]
    [InlineData("google", "en", Character.CalmPro, "", "Charon")]
    [InlineData("google", "en", Character.Motivator, "", "Puck")]
    [InlineData("google", "en", Character.ToughCoach, "", "Orus")]
    [InlineData("google", "en", Character.ToughCoach, "Kore", "Kore")]
    // The name of a voice of another service.
    [InlineData("google", "en", Character.CalmPro, "leo", "Charon")]
    [InlineData("windows", "en", Character.ToughCoach, "", "Hazel")]
    [InlineData("windows", "pt-BR", Character.CalmPro, "", "Maria")]
    [InlineData("windows", "es-419", Character.Motivator, "", "Sabina")]
    public void The_voice_fits_language_and_character_unless_the_driver_has_chosen_one(string voice, string language, Character character, string chosen, string expected)
    {
        (_settings.Voice.Provider, _settings.Language, _settings.Character, _settings.VoiceName) = (voice, language, character, chosen);

        var parts = Make("google");

        Assert.Equal((expected, ""), (parts.VoiceName, parts.Voice.Missing));
    }

    [Fact]
    public void A_voice_without_the_drivers_language_speaks_all_the_same_and_says_so()
    {
        _settings.Language = "pt-PT";
        var windows = Make("google");
        // The Brazilian voice, not the first one of the list.
        Assert.Equal(("Maria", "Windows has no voice for European Portuguese. You can add one in the Windows settings under Speech."), (windows.VoiceName, windows.Voice.Missing));
        _settings.Voice.Provider = "google";
        var google = Make("google");
        Assert.Equal(("google", "Charon", "Google has no voice made for European Portuguese, so it may sound foreign."), (google.Voice.Part!.Provider, google.VoiceName, google.Voice.Missing));
        // Windows needs a moment to list its voices. Until then none is missing.
        (_settings.Voice.Provider, _windowsVoices) = ("windows", []);
        Assert.Equal(("windows", "", ""), (Make("").Voice.Part!.Provider, Make("").VoiceName, Make("").Voice.Missing));
    }

    [Fact]
    public void The_list_of_services_says_what_they_really_can()
    {
        var services = Services("openai openai-plan anthropic google xai");
        foreach (var service in AiServices.All)
        {
            Assert.Equal((service.Id, service.Thinks), (service.Id, services.Brain(service.Id) is not null));
            Assert.Equal((service.Id, service.SpeaksClips), (service.Id, services.Mouth(service.Id) is not null));
            _settings.Ears.Provider = service.Id;
            Assert.Equal((service.Id, service.Hears), (service.Id, services.Make(_settings).Ears.Part?.Provider == service.Id));
            Assert.True(services.IsReady(service.Id));
        }
        Assert.Equal(["windows"], AiServices.All.Where(service => Services("").IsReady(service.Id)).Select(service => service.Id));
    }

    private EngineerParts Make(string keys) => Services(keys).Make(_settings);

    private AiServices Services(string keys) => new(new FakeWeb(), new OtherAiKeys([.. AiServices.All.Select(service => service.Id).Except(keys.Split(' '))]), new OtherAiTill(),
        new OtherParts(id => new Brain(id), () => new EarsOfOpenAi(), () => new Mouth("openai", [new("ash", "Ash", [], false)]), () => new LiveVoice(), () => new Mouth("windows", _windowsVoices)));

    private sealed class Brain(string provider) : IBrain
    {
        public string Provider => provider;
        public IReadOnlyList<string> Recommended(bool quick) => quick ? ["quick", "second"] : ["deep"];
        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken stop) => throw new NotSupportedException();
        public ValueTask WarmUpAsync(BrainRequest stablePart, CancellationToken stop) => throw new NotSupportedException();
        public IAsyncEnumerable<BrainEvent> RunAsync(BrainRequest request, CancellationToken stop) => throw new NotSupportedException();
    }

    private sealed class EarsOfOpenAi : ISpeechToText
    {
        public string Provider => "openai";
        public int SampleRate => 24_000;
        public Task<ISpeechToTextSession> OpenAsync(string model, string language, IReadOnlyList<string> words, CancellationToken stop) => throw new NotSupportedException();
    }

    private sealed class Mouth(string provider, IReadOnlyList<VoiceInfo> voices) : ITextToSpeech
    {
        public string Provider => provider;
        public int SampleRate => 24_000;
        public IReadOnlyList<VoiceInfo> Voices => voices;
        public bool Exact => provider == "windows";
        public TimeSpan LeadTime => default;
        public IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, CancellationToken stop) => throw new NotSupportedException();
    }

    private sealed class LiveVoice : ILiveVoice
    {
        public string Provider => "openai";
        public LiveVoiceTraits Traits { get; } = new(24_000, 24_000, false, true, null);
        public IReadOnlyList<VoiceInfo> Voices => [];
        public IReadOnlyList<string> Models => ["live-model"];
        public Task<ILiveVoiceSession> ConnectAsync(LiveVoiceRequest request, CancellationToken stop) => throw new NotSupportedException();
    }
}
