using Wsr.Engineer.Ai;

namespace Wsr.Engineer.Audio;

/// <summary>
/// Finds voices that can read a language. A voice from the neighbour country is better than none, a voice of another
/// language is worse: nobody understands it at 250 km/h.
/// </summary>
public static class VoiceChoice
{
    /// <summary>Who comes next when the country in front is missing. Countries of the same language that are not listed come last.</summary>
    private static readonly string[][] Neighbours =
    [
        ["en-US", "en-GB", "en-AU", "en-CA", "en-IE"],
        ["pt-BR", "pt-PT"],
        ["pt-PT", "pt-BR"],
        ["es-ES", "es-MX", "es-US", "es-419"],
        ["es-419", "es-MX", "es-US", "es-AR", "es-CO", "es-CL", "es-PE"],
    ];

    /// <summary>
    /// Places of the voices that fit, best first: the wished one if it speaks the language at all, then the right country,
    /// then the ones Windows calls natural. Empty when no voice speaks it.
    /// </summary>
    public static IReadOnlyList<int> Rank(IReadOnlyList<VoiceInfo> voices, string wished, string language)
    {
        // The settings say "en" without a country.
        var order = Array.Find(Neighbours, row => row[0].StartsWith(language, StringComparison.OrdinalIgnoreCase)) ?? [language];
        var scores = new int[voices.Count];
        var fitting = new List<int>();
        for (var i = 0; i < voices.Count; i++)
        {
            var distance = Distance(voices[i], language, order);
            if (distance < 0) continue;
            scores[i] = wished.Length > 0 && voices[i].Name == wished ? -1 : (distance * 2) + (voices[i].Name.Contains("Natural", StringComparison.OrdinalIgnoreCase) ? 0 : 1);
            var place = fitting.Count;
            while (place > 0 && scores[fitting[place - 1]] > scores[i]) place--;
            fitting.Insert(place, i);
        }
        return fitting;
    }

    /// <summary>"Microsoft Zira Desktop - English (United States)" is Zira.</summary>
    public static string ShortName(string name)
    {
        var end = name.IndexOf(" - ", StringComparison.Ordinal);
        return (end < 0 ? name : name[..end]).Replace("Microsoft ", "", StringComparison.Ordinal).Replace(" Desktop", "", StringComparison.Ordinal).Trim();
    }

    /// <summary>0 = exactly this country, higher = further away, -1 = another language.</summary>
    private static int Distance(VoiceInfo voice, string language, string[] order)
    {
        var nearest = -1;
        foreach (var spoken in voice.Languages)
        {
            var place = Array.FindIndex(order, known => known.Equals(spoken, StringComparison.OrdinalIgnoreCase));
            if (place < 0 && Root(spoken).Equals(Root(language), StringComparison.OrdinalIgnoreCase)) place = order.Length;
            if (place >= 0 && (nearest < 0 || place < nearest)) nearest = place;
        }
        return nearest;
    }

    private static string Root(string tag) => tag.Split('-')[0];
}
