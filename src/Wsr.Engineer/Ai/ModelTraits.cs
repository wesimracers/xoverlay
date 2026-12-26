using Wsr.Core.Settings;

namespace Wsr.Engineer.Ai;

/// <summary>What a model can be told, so that nothing is offered to the driver and nothing is sent that its service refuses.</summary>
/// <param name="Name">As people call it, "Sonnet 5.6".</param>
/// <param name="Most">The highest effort it knows. The lowest is always low.</param>
/// <param name="StillUpTo">The highest effort at which its thinking can be switched off, null when it always thinks.</param>
/// <param name="FastTimes">How many times the price is when it runs on faster machines, 0 when there are none for it.</param>
/// <param name="Hurries">It always thinks, but keeps it short when it is asked to.</param>
public sealed record ModelTraits(string Name, Effort Most, Effort? StillUpTo, float FastTimes, bool Hurries)
{
    /// <summary>By the start of their names, the longer ones first. Read from the pages of the services in December 2026.</summary>
    private static readonly (string Provider, string Model, Effort Most, Effort? StillUpTo, float FastTimes)[] Known =
    [
        ("anthropic", "claude-fable-5-2", Effort.Max, null, 2), ("anthropic", "claude-fable", Effort.Max, null, 0),
        ("anthropic", "claude-opus-5-6", Effort.Max, null, 0), ("anthropic", "claude-opus-5-5", Effort.Max, null, 2), ("anthropic", "claude-opus-5", Effort.Max, Effort.High, 0), ("anthropic", "claude-opus-4", Effort.Max, Effort.Max, 0),
        ("anthropic", "claude-sonnet-5-6", Effort.Max, null, 0), ("anthropic", "claude-sonnet-5-5", Effort.Max, Effort.High, 0), ("anthropic", "claude-haiku", Effort.Max, Effort.High, 0),
        ("openai", "gpt-6-luna", Effort.High, Effort.Max, 2), ("openai", "gpt-6.1-terra", Effort.High, Effort.Max, 2), ("openai", "", Effort.High, null, 2),
        ("openai-plan", "gpt-6-luna", Effort.High, Effort.Max, 0), ("openai-plan", "gpt-6.1-terra", Effort.High, Effort.Max, 0),
        // The least these know is a moment of thinking.
        ("google", "gemini-helium", Effort.ExtraHigh, Effort.Max, 0), ("google", "gemini-3.5-flash-lite", Effort.High, Effort.Max, 0), ("google", "gemini-4-neon", Effort.ExtraHigh, null, 0),
        ("xai", "grok-4.3", Effort.Medium, Effort.Max, 2), ("xai", "grok-4.7", Effort.ExtraHigh, null, 2),
    ];

    public IEnumerable<Effort> Efforts => Enum.GetValues<Effort>().Where(effort => effort <= Most);

    public bool CanBeStill(Effort effort) => StillUpTo >= effort;

    /// <summary>What comes closest to it with this model.</summary>
    public Manner Fitting(Manner wanted)
    {
        var effort = wanted.Effort > Most ? Most : wanted.Effort;
        return new Manner(effort, wanted.Still && CanBeStill(effort), wanted.Fast && FastTimes > 0) { Hurries = wanted.Still && Hurries };
    }

    /// <summary>One we have never heard of can be asked for everything up to high.</summary>
    public static ModelTraits Of(string provider, string model)
    {
        var known = Array.Find(Known, known => known.Provider == provider && model.StartsWith(known.Model, StringComparison.Ordinal));
        return known.Provider is null ? new(NameOf(model), Effort.High, null, 0, false) : new(NameOf(model), known.Most, known.StillUpTo, known.FastTimes, provider == "anthropic" && known.StillUpTo is null);
    }

    /// <summary>"claude-sonnet-5-6" is "Sonnet 5.6", "gpt-6.2-sol" is "GPT-6.2 Sol".</summary>
    private static string NameOf(string model)
    {
        List<string> words = [];
        foreach (var part in model.Split('-', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "claude") continue;
            // "5-6" is a version, "2026" the day of a copy.
            if (words.Count > 0 && part.Length <= 2 && part.All(char.IsAsciiDigit) && words[^1].All(char.IsAsciiDigit)) words[^1] += "." + part;
            else words.Add(char.ToUpperInvariant(part[0]) + part[1..]);
        }
        return string.Join(' ', words).Replace("Gpt ", "GPT-", StringComparison.Ordinal);
    }
}
