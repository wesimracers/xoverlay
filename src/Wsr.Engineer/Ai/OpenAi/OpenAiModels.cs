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
        new("meridian", "Meridian, North American", ["en"]),
        new("gleam", "Gleam, North American", ["en"]),
        new("vesper", "Vesper, British", ["en"]),
        new("halo", "Halo, British", ["en"]),
        new("stone", "Stone, Irish", ["en"]),
        new("willow", "Willow, Irish", ["en"]),
        new("ripple", "Ripple, Australian", ["en"]),
        new("pearl", "Pearl, Australian", ["en"]),
        new("quartz", "Quartz, Australian", ["en"]),
        new("cinder", "Cinder, Southern US", ["en"]),
        new("delta", "Delta, Southern US", ["en"]),
        new("beacon", "Beacon, Filipino", ["en"]),
        new("aabha", "Aabha, Indian", ["en"]),
        new("tempo", "Tempo, Brazilian", ["pt-BR"]),
        new("bossa", "Bossa, Brazilian", ["pt-BR"]),
        new("lino", "Lino, Spain", ["es-ES"]),
        new("senda", "Senda, Spain", ["es-ES"]),
        new("destello", "Destello, Mexican", ["es-419"]),
        new("luciernaga", "Luciérnaga, Mexican", ["es-419"]),
        new("compas", "Compás, Argentine", ["es-419"]),
        new("hornero", "Hornero, Argentine", ["es-419"]),
        new("calandria", "Calandria, Argentine", ["es-419"]),
    ];

    /// <summary>The voice asked for, or one that speaks this language. OpenAI has none for Portugal: the Brazilian ones come closest.</summary>
    public static string VoiceFor(string voice, string language)
    {
        if (voice.Length > 0) return voice;
        var spoken = language == "pt-PT" ? "pt-BR" : language;
        return (Voices.FirstOrDefault(known => known.Languages.Contains(spoken)) ?? Voices[0]).Name;
    }
}
