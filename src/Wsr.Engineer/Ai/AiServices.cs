using Wsr.Core.Doctor;
using Wsr.Core.Net;
using Wsr.Core.Settings;
using Wsr.Engineer.Ai.Anthropic;
using Wsr.Engineer.Ai.Google;
using Wsr.Engineer.Ai.OpenAi;
using Wsr.Engineer.Ai.XAi;
using Wsr.Engineer.Ears;

namespace Wsr.Engineer.Ai;

public enum AiAccess : byte { Free, Key, SignIn }

/// <summary>What one service can do, for the settings page.</summary>
/// <param name="Id">As in the settings.</param>
/// <param name="Speaks">Makes sound from a text.</param>
public sealed record AiService(string Id, string Name, AiAccess Access, bool Thinks, bool Hears, bool Speaks);

/// <param name="Part">Null when the driver wants none or something is missing.</param>
/// <param name="Model">Empty = the usual one of the service.</param>
/// <param name="Missing">One sentence for the driver. Empty = nothing is missing.</param>
public sealed record Chosen<T>(T? Part, string Model, string Missing) where T : class
{
    /// <summary>Of an AI that thinks: how it shall work.</summary>
    public Manner Manner { get; init; } = Manner.Usual;
}

/// <param name="Quick">Another AI that answers while he drives. Nobody when he has not chosen one.</param>
/// <param name="Deep">His brain, for everything else, and while he drives too when there is no other.</param>
/// <param name="Mouth">The same voice as <paramref name="Voice"/>, for calls that are prepared.</param>
/// <param name="Ears">Listens for a voice that cannot hear itself.</param>
/// <param name="VoiceName">For <paramref name="Voice"/> and <paramref name="Mouth"/>.</param>
public sealed record EngineerParts(Chosen<IBrain> Quick, Chosen<IBrain> Deep, Chosen<ILiveVoice> Voice, Chosen<ITextToSpeech> Mouth, Chosen<ISpeechToText> Ears, string VoiceName)
{
    /// <summary>
    /// Writes down what the mouth has said, before that is kept: of the same service, whoever hears the driver. The free ears of this PC take "box"
    /// in a Portuguese or Spanish sentence for something else, and would throw away every third of the sentences that he has paid for.
    /// </summary>
    public ISpeechToText? Checker { get; init; }

    /// <summary>The service that gets to hear the driver. Null when nobody can.</summary>
    public string? Listener => Voice.Part is null or CascadeVoice or OtherEars ? Ears.Part?.Provider : Voice.Part.Provider;

    /// <summary>The one thing to tell the driver first.</summary>
    public string Missing => new[] { Deep.Missing, Ears.Missing, Voice.Missing, Quick.Missing }.FirstOrDefault(sentence => sentence.Length > 0) ?? "";
}

/// <summary>Who can do what, and the parts of the engineer for the settings of the driver. Making a part opens no connection.</summary>
/// <param name="here">The free ears of this PC, null where there can be none.</param>
public sealed class AiServices(IWeb web, ICredentials credentials, ISpending spending, ITextToSpeech windows, LocalEars? here = null)
{
    /// <summary>The order for "automatic": what costs nothing extra, then whoever begins to answer, to speak or to understand first.</summary>
    private static readonly string[] Brains = ["openai-plan", "anthropic", "openai", "google", "xai"], Voices = ["xai", "google", "openai"], Ears = ["google", "xai", "openai"];

    public static IReadOnlyList<AiService> All { get; } =
    [
        new("openai", "OpenAI", AiAccess.Key, Thinks: true, Hears: true, Speaks: true),
        new("openai-plan", "ChatGPT", AiAccess.SignIn, Thinks: true, Hears: false, Speaks: false),
        new("anthropic", "Anthropic", AiAccess.Key, Thinks: true, Hears: false, Speaks: false),
        new("google", "Google", AiAccess.Key, Thinks: true, Hears: true, Speaks: true),
        new("xai", "xAI", AiAccess.Key, Thinks: true, Hears: true, Speaks: true),
        new("windows", "Windows", AiAccess.Free, Thinks: false, Hears: false, Speaks: true),
        new(LocalEars.Id, "This PC", AiAccess.Free, Thinks: false, Hears: true, Speaks: false),
    ];

    /// <summary>What the brains are asked and answer goes in there, as long as somebody keeps it.</summary>
    public DebugBook Book { get; init; } = DebugBook.None;

    /// <summary>There is a key or a sign-in for it, or it needs none.</summary>
    public bool IsReady(string id) => id == LocalEars.Id ? here is { IsThere: true } : All.Any(service => service.Id == id && (service.Access == AiAccess.Free || credentials.Has(id)));

    private const string NoEars = "To hear you he needs his free ears (page Engineer) or a key for ChatGPT, Gemini or Grok.";

    /// <summary>Also for the list of models in the settings. Null when the service cannot think.</summary>
    public IBrain? Brain(string id)
    {
        IBrain? brain = id switch
        {
            "openai" or "openai-plan" => new OpenAiBrain(web, credentials, spending, plan: id == "openai-plan"),
            "anthropic" => new AnthropicBrain(web, credentials, spending),
            "google" => new GeminiBrain(web, credentials, spending),
            "xai" => new GrokBrain(web, credentials, spending),
            _ => null,
        };
        return brain is null ? null : new BookedBrain(brain, Book);
    }

    /// <summary>Also for the list of voices in the settings. Null when the service cannot speak.</summary>
    public ITextToSpeech? Mouth(string id) => id switch
    {
        "openai" => new OpenAiMouth(web, credentials, spending),
        "google" => new GeminiMouth(web, credentials, spending),
        "xai" => new GrokMouth(web, credentials, spending),
        "windows" => windows,
        _ => null,
    };

    public EngineerParts Make(EngineerSettings settings)
    {
        var (mouth, silent) = ChooseMouth(settings);
        var ears = ChooseEars(settings.Ears, mouth?.Provider);
        var deep = ChooseBrain(settings.DeepBrain, quick: false);
        var quick = settings.HasAnother(deep.Part?.Provider ?? "") ? ChooseBrain(settings.QuickBrain, quick: true) : new(null, "", "");
        if (mouth is null) return new(quick, deep, new(null, "", silent), new(null, "", silent), ears, "");

        var model = mouth.Provider == settings.Voice.Provider ? settings.Voice.Model : "";
        var name = VoiceNameFor(mouth.Voices, settings);
        var checker = EarsOf(mouth.Provider);
        // OpenAI's live voice hears the driver itself. It also makes the clips: another model could be another person.
        if (mouth.Provider == "openai")
        {
            if (model.Length == 0) model = OpenAiModels.Live[0];
            var live = new GptLiveVoice(web, credentials, spending);
            // Whoever has said that this PC listens must not be heard by anybody else, also not while its ears are missing.
            return settings.Ears.Provider != LocalEars.Id ? new(quick, deep, new(live, model, silent), new(mouth, model, silent), ears with { Missing = "" }, name) { Checker = checker }
                : new(quick, deep, new(ears.Part is { } own ? new OtherEars(live, own, ears.Model) : new CascadeVoice(null, "", mouth), model, silent), new(mouth, model, silent), ears, name) { Checker = checker };
        }
        // Two sentences at once only where the mouth is ours: whether others can do it is not known.
        var voice = new CascadeVoice(ears.Part, ears.Model, mouth, mouth.Provider == "windows" ? 1 : 2);
        return new(quick, deep, new(voice, model, silent), new(mouth, model, silent), ears, name) { Checker = checker };
    }

    /// <summary>The voice the driver has chosen, otherwise one for his language. The first three of every list are meant for the three characters.</summary>
    public static string VoiceNameFor(IReadOnlyList<VoiceInfo> voices, EngineerSettings settings)
    {
        var fitting = Fitting(voices, settings.Language);
        // He has chosen George, and then he speaks Portuguese: George is for English.
        if ((fitting.Count == 0 ? voices : fitting).Any(voice => voice.Name == settings.VoiceName)) return settings.VoiceName;
        return fitting.Count == 0 ? "" : fitting[Math.Min((int)settings.Character, fitting.Count - 1)].Name;
    }

    /// <summary>For the chat: a voice for the same language and, where there is a choice, not the one with which the engineer speaks.</summary>
    public static string OtherVoiceFor(IReadOnlyList<VoiceInfo> voices, EngineerSettings settings)
    {
        var (his, fitting) = (VoiceNameFor(voices, settings), Fitting(voices, settings.Language));
        return (fitting.FindLast(voice => voice.Name != his) ?? fitting.LastOrDefault())?.Name ?? "";
    }

    /// <summary>For a driver from Portugal a Brazilian voice is still better than none.</summary>
    private static List<VoiceInfo> Fitting(IReadOnlyList<VoiceInfo> voices, string language)
    {
        var (exact, family) = (voices.Where(voice => Speaks(voice, language)).ToList(), language.Split('-')[0]);
        return exact.Count > 0 ? exact : [.. voices.Where(voice => voice.Languages.Any(spoken => spoken.StartsWith(family, StringComparison.Ordinal)))];
    }

    /// <summary>Who mends the program: the AI he has chosen for that, or his brain.</summary>
    public Chosen<IBrain> ForTheWorkshop(EngineerSettings settings) => ChooseBrain(settings.WorkshopBrain.Provider.Length > 0 ? settings.WorkshopBrain : settings.DeepBrain, quick: false);

    private Chosen<IBrain> ChooseBrain(BrainChoice choice, bool quick)
    {
        var (id, missing) = Choose(choice.Provider, Brains, service => service.Thinks, "think", "For more than the usual questions he needs a key for ChatGPT, Claude, Gemini or Grok, or a ChatGPT sign-in.");
        if (Brain(id) is not { } brain) return new(null, "", missing);
        var model = choice is { Provider.Length: > 0, Model.Length: > 0 } ? choice.Model : brain.Recommended(quick) is [var best, ..] ? best : "";
        // An old file names only a company for the car, and says elsewhere that it has to be quick.
        return new(brain, model, "") { Manner = quick && choice.Model.Length == 0 ? Manner.Quick : new Manner(choice.Effort, choice.Still, choice.Fast) };
    }

    /// <summary>Automatic = the service that also speaks: one key and one bill. Then this PC, because it is free and keeps the voice of the driver to itself.</summary>
    private Chosen<ISpeechToText> ChooseEars(ProviderChoice choice, string? voice)
    {
        var (id, missing) = Choose(choice.Provider, [.. Ears.Where(id => id == voice), LocalEars.Id, .. Ears], service => service.Hears, "listen", NoEars);
        return new(EarsOf(id), choice.Provider.Length > 0 ? choice.Model : "", missing);
    }

    private ISpeechToText? EarsOf(string id) => id switch
    {
        "openai" => new OpenAiEars(web, credentials, spending),
        "google" => new GeminiEars(web, credentials, spending),
        "xai" => new GrokEars(web, credentials, spending),
        LocalEars.Id => here,
        _ => null,
    };

    /// <summary>The engineer is never silent for want of a key: until there is one, Windows speaks.</summary>
    private (ITextToSpeech? Mouth, string Missing) ChooseMouth(EngineerSettings settings)
    {
        // Windows lists its voices only some time after it was asked the first time. Until then nobody can say that one is missing.
        bool Fits(ITextToSpeech? mouth) => mouth is not null && (mouth.Voices.Count == 0 || mouth.Voices.Any(voice => Speaks(voice, settings.Language)));

        var choice = settings.Voice.Provider;
        if (choice.Length == 0) choice = Voices.FirstOrDefault(id => IsReady(id) && Fits(Mouth(id))) ?? "windows";
        var (id, missing) = Choose(choice, [], service => service.Speaks, "speak", "");
        if (missing.Length > 0) return (windows, $"{missing} Until then Windows speaks.");
        var mouth = Mouth(id);
        if (mouth is null || Fits(mouth)) return (mouth, "");
        var language = settings.Language switch { "pt-BR" => "Brazilian Portuguese", "pt-PT" => "European Portuguese", "es-ES" => "Spanish from Spain", "es-419" => "Latin American Spanish", _ => "English" };
        return (mouth, id == "windows" ? $"Windows has no voice for {language}. Install one below, under How he talks." : $"{AiFaults.NameOf(id)} has no voice made for {language}, so it may sound foreign.");
    }

    /// <summary>The service for a job: the one the driver has chosen, or the first one that is ready.</summary>
    private (string Id, string Missing) Choose(string choice, IEnumerable<string> order, Func<AiService, bool> can, string job, string nobody)
    {
        if (choice == "none") return ("", "");
        if (choice.Length == 0) return order.FirstOrDefault(IsReady) is { } first ? (first, "") : ("", nobody);
        if (All.FirstOrDefault(service => service.Id == choice) is not { } chosen || !can(chosen)) return ("", $"{AiFaults.NameOf(choice)} cannot {job}. Choose another service.");
        if (IsReady(choice)) return (choice, "");
        return ("", chosen.Access switch
        {
            AiAccess.SignIn => $"{chosen.Name} can only {job} after you have signed in.",
            AiAccess.Free => "This PC can only listen with the free ears. Get them on the page Engineer.",
            _ => $"{chosen.Name} can only {job} with a key from you.",
        });
    }

    /// <summary>Voices name their country, "en-GB" or "es-MX". The settings know one English, and one Spanish for all of Latin America.</summary>
    public static bool Speaks(VoiceInfo voice, string language) => voice.Languages.Count == 0 || voice.Languages.Any(spoken => spoken == language || language switch
    {
        "en" => spoken.StartsWith("en-", StringComparison.Ordinal),
        "es-419" => spoken.StartsWith("es-", StringComparison.Ordinal) && spoken != "es-ES",
        _ => false,
    });
}
