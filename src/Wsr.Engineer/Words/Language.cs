namespace Wsr.Engineer.Words;

/// <summary>What the engineer speaks. Brazil and Portugal, Spain and Latin America differ in number words and in half of the racing words.</summary>
public enum Language : byte { English, Brazil, Portugal, Spain, LatinAmerica }

public static class Languages
{
    private static readonly string[] Codes = ["en", "pt-BR", "pt-PT", "es-ES", "es-419"];

    /// <summary>The code of the settings and of the voice services, "pt-BR".</summary>
    public static string Code(this Language language) => Codes[(int)language];

    /// <summary>Unknown text gives English.</summary>
    public static Language Parse(string code) => (Language)Math.Max(0, Array.IndexOf(Codes, code));

    internal static bool IsPortuguese(this Language language) => language is Language.Brazil or Language.Portugal;

    internal static bool IsSpanish(this Language language) => language is Language.Spain or Language.LatinAmerica;
}
