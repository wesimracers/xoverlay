using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Knowledge;

namespace Wsr.Tests;

/// <summary>What was learned, kept as text like on the disk. Another race with the same one is the next evening.</summary>
/// <param name="below">What was known before. Nothing is written there.</param>
internal sealed class KeptKnowledge(KeptKnowledge? below = null) : IKnowledge
{
    public readonly Dictionary<KnowledgeKey, string> Texts = [];

    /// <summary>A damaged text is none.</summary>
    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
        if (!Texts.TryGetValue(key, out var text)) return below?.Load(key, type);
        try
        {
            return JsonSerializer.Deserialize(text, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => Texts[key] = JsonSerializer.Serialize(document, type);
}
