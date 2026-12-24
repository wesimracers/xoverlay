namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// Everything that changes when OpenAI brings out something new: names, prices and voices. Read from OpenAI's own pages on
/// 23 December 2026. A model that is not in here works too, only its price is unknown.
/// </summary>
internal static class OpenAiModels
{
    public const string Key = "openai", Plan = "openai-plan";
    public const string Ears = "gpt-transcribe";

    /// <summary>1.2 first. 1.1 stays: 1.2 sometimes talks on for ten seconds when it is interrupted.</summary>
    public static readonly string[] Live = ["gpt-live-1.2", "gpt-live-1.1"];
    public static readonly string[] Quick = ["gpt-6-luna", "gpt-6.2-sol"], Deep = ["gpt-6.2-sol", "gpt-6.3-astra", "gpt-6.1-terra"];

    /// <param name="Fresh">US dollars per million tokens, like the other three.</param>
    /// <param name="AlwaysThinks">Thinking cannot be switched off.</param>
    private sealed record Price(string Model, decimal Fresh, decimal Cached, decimal Written, decimal Output, bool AlwaysThinks = false);

    private static readonly Price[] Brains =
    [
        new("gpt-6-luna", 0.10m, 0.01m, 0.125m, 0.50m),
        new("gpt-6.1-terra", 1, 0.05m, 1.25m, 5),
        new("gpt-6.2-sol", 2, 0.10m, 2.50m, 10, AlwaysThinks: true),
        new("gpt-6.3-astra", 8, 0.40m, 10, 40, AlwaysThinks: true),
    ];

    public static readonly VoiceInfo[] Voices =
    [
        new("meridian", "Meridian, North American", ["en"], Feminine: false),
        new("gleam", "Gleam, North American", ["en"], Feminine: true),
        new("vesper", "Vesper, British", ["en"], Feminine: false),
        new("halo", "Halo, British", ["en"], Feminine: true),
        new("stone", "Stone, Irish", ["en"], Feminine: false),
        new("willow", "Willow, Irish", ["en"], Feminine: true),
        new("ripple", "Ripple, Australian", ["en"], Feminine: false),
        new("pearl", "Pearl, Australian", ["en"], Feminine: true),
        new("quartz", "Quartz, Australian", ["en"], Feminine: true),
        new("cinder", "Cinder, Southern US", ["en"], Feminine: false),
        new("delta", "Delta, Southern US", ["en"], Feminine: true),
        new("beacon", "Beacon, Filipino", ["en"], Feminine: false),
        new("aabha", "Aabha, Indian", ["en"], Feminine: true),
        new("tempo", "Tempo, Brazilian", ["pt-BR"], Feminine: false),
        new("bossa", "Bossa, Brazilian", ["pt-BR"], Feminine: true),
        new("lino", "Lino, Spain", ["es-ES"], Feminine: false),
        new("senda", "Senda, Spain", ["es-ES"], Feminine: true),
        new("destello", "Destello, Mexican", ["es-419"], Feminine: false),
        new("luciernaga", "Luciérnaga, Mexican", ["es-419"], Feminine: true),
        new("compas", "Compás, Argentine", ["es-419"], Feminine: false),
        new("hornero", "Hornero, Argentine", ["es-419"], Feminine: false),
        new("calandria", "Calandria, Argentine", ["es-419"], Feminine: true),
    ];

    private static decimal? PerMinute(string model) => model switch
    {
        "gpt-live-1.2" or "gpt-live-1.1" => 0.05m,
        Ears => 0.0045m,
        _ => null,
    };

    public static bool AlwaysThinks(string model) => Array.Exists(Brains, brain => brain.Model == model && brain.AlwaysThinks);

    /// <summary>The voice asked for, or one that speaks this language. OpenAI has none for Portugal: the Brazilian ones come closest.</summary>
    public static string VoiceFor(string voice, string language) =>
        voice.Length > 0 ? voice : (Voices.FirstOrDefault(known => known.Languages.Contains(language)) ?? Voices.First(known => known.Languages[0].StartsWith(language is "pt-PT" ? "pt" : "en", StringComparison.Ordinal))).Name;

    /// <summary>Adds what it cost, as far as the price is known. A ChatGPT plan costs nothing per answer.</summary>
    public static AiUsage Priced(AiUsage used) => used with
    {
        CostUsd = used.Provider == Plan ? 0
            : PerMinute(used.Model) is { } minute ? minute * (decimal)used.Seconds / 60
            : Array.Find(Brains, brain => brain.Model == used.Model) is { } price
                ? ((used.FreshTokens * price.Fresh) + (used.CachedTokens * price.Cached) + (used.CacheWriteTokens * price.Written) + (used.OutputTokens * price.Output)) / 1_000_000
            : null,
    };
}
