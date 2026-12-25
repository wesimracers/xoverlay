using System.Text.Json.Serialization;
using Wsr.Core.Knowledge;
using Wsr.Core.Util;

namespace Wsr.Core.Setup;

/// <summary>A word of the driver's for what his car does: "sleepy" is no grip.</summary>
/// <param name="Word">As he says it, in small letters.</param>
/// <param name="Where">Where in the corner, when he has said that too.</param>
/// <param name="Uses">How often he has said it since. 0 = never: the engineer tells him then once what he takes it for.</param>
public sealed record OwnWord(string Word, Feeling Means, FeelingPhase Where, int Uses)
{
    /// <summary>What a word can mean: what bothers him, and never "better" or "nothing".</summary>
    public static bool CanMean(Feeling feeling) => feeling is >= Feeling.Understeer and not Feeling.Good;
}

internal sealed record OwnWordsDocument : KnowledgeDocument
{
    public IReadOnlyList<OwnWord> Words { get; init; } = [];
}

/// <summary>What the driver's own words for his car mean. Only what he has said or written himself gets in here, and it goes with everything else that is erased. Changed on the worker, read by anybody.</summary>
internal sealed class OwnWords(IKnowledge knowledge)
{
    public const int Most = 40;
    private static readonly KnowledgeKey Key = new("own-words", Model.Sim.None);

    /// <summary>As they were saved last, for whoever keeps nothing: then they live until the app ends. Kept, and gone from the store: he has erased them.</summary>
    private volatile Last _last = new([], IsKept: true);

    private sealed record Last(IReadOnlyList<OwnWord> Words, bool IsKept);

    /// <summary>In the order in which he has told them.</summary>
    public IReadOnlyList<OwnWord> All => Load() ?? (_last is { IsKept: false } last ? last.Words : []);

    private IReadOnlyList<OwnWord>? Load() => knowledge.Load(Key, OwnWordsJson.Default.OwnWordsDocument)?.Words;

    /// <summary>A new word, or another meaning of one that is there. When there are too many, the least used one goes, and never the new one.</summary>
    public void Learn(string word, Feeling means, FeelingPhase where)
    {
        word = OwnText.Clean(word).ToLowerInvariant();
        if (word.Length == 0 || !OwnWord.CanMean(means)) return;
        var others = All.Where(other => other.Word != word).ToList();
        if (others.Count >= Most) others.Remove(others.MinBy(other => other.Uses)!);
        Save([.. others, new OwnWord(word, means, where, 0)]);
    }

    public void Forget(string word) => Save([.. All.Where(other => other.Word != word)]);

    public void Use(string word) => Save([.. All.Select(other => other.Word == word ? other with { Uses = other.Uses + 1 } : other)]);

    private void Save(IReadOnlyList<OwnWord> words)
    {
        knowledge.Save(Key, new OwnWordsDocument { Words = words }, OwnWordsJson.Default.OwnWordsDocument);
        _last = new Last(words, Load() is not null);
    }
}

[JsonSourceGenerationOptions(NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true, IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(OwnWordsDocument))]
internal sealed partial class OwnWordsJson : JsonSerializerContext;
