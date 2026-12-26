using System.Text.Json;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai;
using Wsr.Engineer.Ears;
using Wsr.Tests;

namespace Wsr.Engineer.Tests;

public sealed class OtherAiServicesTests
{
    private const string Deaf = "To hear you he needs his free ears (page Engineer) or a key for ChatGPT, Gemini or Grok.";
    private readonly EngineerSettings _settings = new();
    /// <summary>The free ones are on this PC.</summary>
    private bool _hasEars;
    private VoiceInfo[] _windowsVoices = [new("Zira", "Zira", ["en-US"]), new("Hazel", "Hazel", ["en-GB"]), new("Maria", "Maria", ["pt-BR"]), new("Sabina", "Sabina", ["es-MX"])];

    [Theory]
    [InlineData("", "en", "none", "none", "windows")]
    [InlineData("anthropic", "en", "anthropic claude-sonnet-5-6", "none", "windows")]
    [InlineData("google", "en", "google gemini-4-neon", "google", "google")]
    [InlineData("google", "pt-PT", "google gemini-4-neon", "google", "windows")]
    [InlineData("xai anthropic", "pt-PT", "anthropic claude-sonnet-5-6", "xai", "xai")]
    [InlineData("openai", "es-419", "openai gpt-6.2-sol", "openai", "openai")]
    [InlineData("openai-plan openai google xai", "en", "openai-plan gpt-6.2-sol", "xai", "xai")]
    public void Automatic_takes_the_best_service_with_a_key(string keys, string language, string brain, string ears, string voice)
    {
        (_settings.Voice.Provider, _settings.Language) = ("", language);
        // A model without a service has no meaning.
        _settings.DeepBrain.Model = _settings.Ears.Model = _settings.Voice.Model = "left over";

        var parts = Make(keys);

        Assert.Equal((brain, Manner.Usual), (parts.Deep.Part is { } deep ? $"{deep.Provider} {parts.Deep.Model}" : "none", parts.Deep.Manner));
        // Another one while he drives is his own wish.
        Assert.Null(parts.Quick.Part);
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
        Assert.Equal("For more than the usual questions he needs a key for ChatGPT, Claude, Gemini or Grok, or a ChatGPT sign-in.", parts.Missing);
        Assert.Equal(Deaf, parts.Ears.Missing);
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
        _settings.DeepBrain = new BrainChoice { Provider = "anthropic", Model = "claude-fable-5-2" };

        var parts = Make("anthropic google");

        Assert.Equal((null, "ChatGPT can only think after you have signed in."), (parts.Quick.Part, parts.Quick.Missing));
        Assert.Equal(("anthropic", "claude-fable-5-2", ""), (parts.Deep.Part!.Provider, parts.Deep.Model, parts.Deep.Missing));
        Assert.Equal(parts.Quick.Missing, parts.Missing);
    }

    /// <summary>The versions before knew two jobs, and for each a company and perhaps a model. What he chose himself stays, and the rest becomes the new start.</summary>
    [Theory]
    [InlineData("", "", "", "", "claude-sonnet-5-6, Medium", "nobody")]
    // Claude for both jobs, the models left as they were: that was no wish for the weakest one in the car.
    [InlineData("anthropic", "", "anthropic", "", "claude-sonnet-5-6, Medium", "nobody")]
    [InlineData("anthropic", "", "", "", "claude-sonnet-5-6, Medium", "nobody")]
    [InlineData("", "", "anthropic", "claude-opus-5-6", "claude-opus-5-6, Medium", "nobody")]
    [InlineData("anthropic", "claude-haiku-5-5", "", "", "claude-sonnet-5-6, Medium", "claude-haiku-5-5, Medium")]
    [InlineData("google", "", "", "", "claude-sonnet-5-6, Medium", "gemini-helium, Low, without thinking")]
    [InlineData("none", "", "none", "", "nobody", "nobody")]
    public void Old_settings_mean_what_they_meant(string quick, string quickModel, string deep, string deepModel, string brain, string inTheCar)
    {
        var file = $$$"""{"engineer":{"quickBrain":{"provider":"{{{quick}}}","model":"{{{quickModel}}}"},"deepBrain":{"provider":"{{{deep}}}","model":"{{{deepModel}}}"} } }""";
        var parts = Services("anthropic google").Make(JsonSerializer.Deserialize(file, SettingsJson.Default.AppSettings)!.Engineer);
        Assert.Equal((brain, inTheCar), (Who(parts.Deep), Who(parts.Quick)));

        static string Who(Chosen<IBrain> one) => one.Part is null ? "nobody" : $"{one.Model}, {one.Manner.Effort}{(one.Manner.Still ? ", without thinking" : "")}";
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
        Assert.Equal(("gpt-live-1.2", "gpt-live-1.2", ""), (parts.Voice.Model, parts.Mouth.Model, parts.Missing));
        // Its clips are made with the live voice too: another model could be another person.
        _settings.Voice.Model = "older-model";
        Assert.Equal(("older-model", "older-model"), (Make("openai").Voice.Model, Make("openai").Mouth.Model));
    }

    [Theory]
    // Whoever has got them wants them. Only a key that speaks and listens for the same money goes before them.
    [InlineData("", "windows", "", true, "windows", "pc", "")]
    [InlineData("google", "windows", "", true, "windows", "pc", "")]
    [InlineData("google", "google", "", true, "google", "google", "")]
    [InlineData("google", "google", "pc", true, "google", "pc", "")]
    [InlineData("google", "none", "", true, "none", "pc", "")]
    [InlineData("google", "windows", "google", true, "windows", "google", "")]
    [InlineData("google", "windows", "none", true, "windows", "none", "")]
    [InlineData("openai", "openai", "", true, "openai", "openai", "")]
    [InlineData("openai", "openai", "pc", true, "openai", "pc", "")]
    // Without them everything is as it was. Chosen on purpose nobody else listens in their place.
    [InlineData("", "windows", "", false, "windows", "none", Deaf)]
    [InlineData("google", "windows", "", false, "windows", "google", "")]
    [InlineData("google", "google", "pc", false, "google", "none", "This PC can only listen with the free ears. Get them on the page Engineer.")]
    [InlineData("openai", "openai", "pc", false, "openai", "none", "This PC can only listen with the free ears. Get them on the page Engineer.")]
    public void The_free_ears_listen_when_they_are_there_and_nobody_who_speaks_does_it_too(string keys, string voice, string ears, bool areThere, string speaks, string listens, string missing)
    {
        (_settings.Voice.Provider, _settings.Ears.Provider, _hasEars) = (voice, ears, areThere);

        var parts = Make(keys);

        Assert.Equal((speaks, listens, missing), (parts.Mouth.Part?.Provider ?? "none", parts.Listener ?? "none", parts.Ears.Missing));
        // To the voice of OpenAI nothing of the driver goes when he has chosen others.
        if (ears == "pc" && voice == "openai") Assert.True(parts.Voice.Part is OtherEars or CascadeVoice);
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

    /// <summary>He has to know at once who it is. The third character speaks with the third voice, and in Mexico nobody wants to hear the one from Spain.</summary>
    [Theory]
    [InlineData("en", Character.CalmPro, "", "Mark")]
    [InlineData("en", Character.ToughCoach, "", "Zira")]
    [InlineData("en", Character.CalmPro, "Mark", "Zira")]
    [InlineData("es-419", Character.CalmPro, "", "Raul")]
    [InlineData("pt-PT", Character.CalmPro, "", "Maria")]
    [InlineData("it-IT", Character.CalmPro, "", "")]
    public void The_chat_has_another_voice_than_the_engineer_where_there_is_a_choice(string language, Character character, string chosen, string expected)
    {
        VoiceInfo[] voices = [.. new[] { ("David", "en-US"), ("Zira", "en-US"), ("Mark", "en-US"), ("Sabina", "es-MX"), ("Raul", "es-MX"), ("Pablo", "es-ES"), ("Maria", "pt-BR") }.Select(voice => new VoiceInfo(voice.Item1, "", [voice.Item2]))];
        Assert.Equal(expected, AiServices.OtherVoiceFor(voices, new EngineerSettings { Language = language, Character = character, VoiceName = chosen }));
    }

    [Fact]
    public void A_voice_without_the_drivers_language_speaks_all_the_same_and_says_so()
    {
        _settings.Language = "pt-PT";
        var windows = Make("google");
        // The Brazilian voice, not the first one of the list.
        Assert.Equal(("Maria", "Windows has no voice for European Portuguese. Install one below, under How he talks."), (windows.VoiceName, windows.Voice.Missing));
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
        _hasEars = true;
        var services = Services("openai openai-plan anthropic google xai");
        foreach (var service in AiServices.All)
        {
            Assert.Equal((service.Id, service.Thinks), (service.Id, services.Brain(service.Id) is not null));
            Assert.Equal((service.Id, service.Speaks), (service.Id, services.Mouth(service.Id) is not null));
            _settings.Ears.Provider = service.Id;
            Assert.Equal((service.Id, service.Hears), (service.Id, services.Make(_settings).Ears.Part?.Provider == service.Id));
            Assert.True(services.IsReady(service.Id));
        }
        _hasEars = false;
        Assert.Equal(["windows"], AiServices.All.Where(service => Services("").IsReady(service.Id)).Select(service => service.Id));
    }

    /// <summary>The free ears hear "fox nesta volta" where a voice has said "box nesta volta": of 130 right sentences, 46 would have been made twice, paid twice and thrown away.</summary>
    [Theory]
    [InlineData("openai", "")]
    [InlineData("openai", "pc")]
    [InlineData("google", "pc")]
    [InlineData("xai", "pc")]
    public void What_a_paid_voice_has_said_is_written_down_by_its_own_service_whoever_hears_the_driver(string voice, string ears)
    {
        (_hasEars, _settings.Voice.Provider, _settings.Ears.Provider) = (true, voice, ears);
        Assert.Equal(voice, Make(voice).Checker!.Provider);
        _settings.Voice.Provider = "windows";
        Assert.Null(Make(voice).Checker);
    }

    private EngineerParts Make(string keys) => Services(keys).Make(_settings);

    private AiServices Services(string keys) => new(new FakeWeb(), new OtherAiKeys([.. AiServices.All.Select(service => service.Id).Except(keys.Split(' '))]), new FakeSpending(),
        new WindowsVoice(_windowsVoices), new LocalEars(new EarsStore(new FakeWeb(), Path.Combine(Path.GetTempPath(), "wsr-no-such-folder"), _hasEars ? [] : EarsParts.All, TimeProvider.System), _ => throw new NotSupportedException(), () => "", TimeProvider.System));

    private sealed class WindowsVoice(IReadOnlyList<VoiceInfo> voices) : ITextToSpeech
    {
        public string Provider => "windows";
        public int SampleRate => 24_000;
        public IReadOnlyList<VoiceInfo> Voices => voices;
        public bool Exact => true;
        public IAsyncEnumerable<ReadOnlyMemory<byte>> SpeakAsync(string text, string model, string voice, string language, CancellationToken stop) => throw new NotSupportedException();
    }
}
