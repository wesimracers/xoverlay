namespace Wsr.Engineer.Ai.OpenAi;

/// <summary>
/// The names that change when OpenAI brings out something new, read from its own pages on 23 December 2026. A model that is
/// not in here works too. Prices are in the cost book, with those of everybody else.
/// </summary>
internal static class OpenAiModels
{
    public const string Key = "openai", Plan = "openai-plan";
    public const string Ears = "gpt-transcribe";

    /// <summary>1.2 first. 1.1 stays: 1.2 sometimes talks on for ten seconds when it is interrupted.</summary>
    public static readonly string[] Live = ["gpt-live-1.2", "gpt-live-1.1"];
    public static readonly string[] Quick = ["gpt-6-luna", "gpt-6.2-sol"], Deep = ["gpt-6.2-sol", "gpt-6.3-astra", "gpt-6.1-terra"];

    /// <summary>Their thinking cannot be switched off.</summary>
    public static readonly string[] Thinkers = ["gpt-6.2-sol", "gpt-6.3-astra"];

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

    /// <summary>The voice asked for, or one that speaks this language. OpenAI has none for Portugal: the Brazilian ones come closest.</summary>
    public static string VoiceFor(string voice, string language)
    {
        if (voice.Length > 0) return voice;
        var spoken = language == "pt-PT" ? "pt-BR" : language;
        return (Voices.FirstOrDefault(known => known.Languages.Contains(spoken)) ?? Voices[0]).Name;
    }
}
