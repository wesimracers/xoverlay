using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Wsr.Core.Model;

namespace Wsr.Core.Knowledge;

/// <summary>What a stored document is about. Empty parts mean "any".</summary>
/// <param name="Topic">Short lower-case name, becomes the file name: "pace", "pit-loss", "incidents".</param>
/// <param name="Track">Key from <see cref="TrackInfo.Key"/>.</param>
/// <param name="Car">Car path as the game names it, or a class name for topics shared by a class.</param>
public readonly record struct KnowledgeKey(string Topic, Sim Sim, string Track = "", string Car = "");

/// <summary>
/// What the app has learned and keeps for next time: only on this PC, can be erased, never sent anywhere. Reading is
/// immediate (small files, kept in memory), writing happens later on a background thread. A damaged or newer file is
/// treated as missing and never overwritten.
/// </summary>
public interface IKnowledge
{
    T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument;

    /// <summary>
    /// Stores a document. The caller must not change it afterwards. The JSON context needs NumberHandling =
    /// AllowNamedFloatingPointLiterals, because unknown numbers are NaN; without it this throws at once, not later on the worker.
    /// </summary>
    void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument;
}

/// <summary>
/// Every stored document says when and with which game version it was made: a new build can make old numbers wrong.
/// What an older file does not have arrives as null or 0 in an init-only property, whatever its start value is.
/// </summary>
public abstract record KnowledgeDocument
{
    public string GameBuild { get; init; } = "";
    /// <summary>Filled in by the store, like <see cref="Format"/>.</summary>
    public DateTimeOffset SavedAt { get; init; }
    public int Format { get; init; } = 1;
    /// <summary>The newest format this version of the app can read. A document whose numbers get another meaning overrides it with the next number; older ones then arrive with their old <see cref="Format"/>.</summary>
    [JsonIgnore]
    public virtual int Understands => 1;
}

/// <summary>Knows all that is stored, and what comes new as long as it lives itself. For a race that is only looked at: nothing of it is kept.</summary>
public sealed class BorrowedKnowledge(IKnowledge known) : IKnowledge
{
    private readonly Dictionary<KnowledgeKey, KnowledgeDocument> _new = [];

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => _new.TryGetValue(key, out var found) ? found as T : known.Load(key, type);

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument => _new[key] = document;
}

/// <summary>Remembers nothing. For tests and for people who switch learning off.</summary>
public sealed class NoKnowledge : IKnowledge
{
    public static readonly NoKnowledge Instance = new();

    public T? Load<T>(KnowledgeKey key, JsonTypeInfo<T> type) where T : KnowledgeDocument => null;

    public void Save<T>(KnowledgeKey key, T document, JsonTypeInfo<T> type) where T : KnowledgeDocument
    {
    }
}
