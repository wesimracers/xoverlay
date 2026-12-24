using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Finds voices that can read a language. A voice from the neighbour country is better than none, a voice of another
/// language is worse: nobody understands it at 250 km/h.
/// </summary>
public static class VoiceChoice
{
    /// <summary>Who comes next when the exact country is missing. Countries of the same language that are not listed come last.</summary>
    private static readonly string[][] Neighbours =
    [
        ["en", "en-US", "en-GB", "en-AU", "en-CA", "en-IE"],
        ["pt-BR", "pt-PT"],
        ["pt-PT", "pt-BR"],
        ["es-ES", "es-MX", "es-US", "es-419"],
        ["es-419", "es-MX", "es-US", "es-AR", "es-CO", "es-CL", "es-PE"],
    ];

    /// <summary>
    /// Numbers of the voices that fit, best first: the wished one if it speaks the language at all, then the right country,
    /// then the ones Windows calls natural. Empty when no voice speaks it.
    /// </summary>
    public static IReadOnlyList<int> Rank(IReadOnlyList<VoiceInfo> voices, string wished, string language)
    {
        var order = Array.Find(Neighbours, row => row[0].Equals(language, StringComparison.OrdinalIgnoreCase)) ?? [language];
        return [.. Enumerable.Range(0, voices.Count)
            .Select(number => (Number: number, Distance: voices[number].Languages.Min(spoken => Distance(spoken, language, order)) ?? int.MaxValue))
            .Where(voice => voice.Distance < int.MaxValue)
            .OrderByDescending(voice => voices[voice.Number].Name == wished)
            .ThenBy(voice => voice.Distance)
            .ThenByDescending(voice => voices[voice.Number].Name.Contains("Natural", StringComparison.OrdinalIgnoreCase))
            .Select(voice => voice.Number)];
    }

    /// <summary>"Microsoft Zira Desktop - English (United States)" is Zira.</summary>
    public static string ShortName(string name)
    {
        var end = name.IndexOf(" - ", StringComparison.Ordinal);
        return (end < 0 ? name : name[..end]).Replace("Microsoft ", "", StringComparison.Ordinal).Replace(" Desktop", "", StringComparison.Ordinal).Trim();
    }

    private static int? Distance(string spoken, string language, string[] order)
    {
        var place = Array.FindIndex(order, known => known.Equals(spoken, StringComparison.OrdinalIgnoreCase));
        if (place >= 0) return place;
        return Root(spoken).Equals(Root(language), StringComparison.OrdinalIgnoreCase) ? order.Length : null;
    }

    private static string Root(string tag) => tag.Split('-')[0];
}
